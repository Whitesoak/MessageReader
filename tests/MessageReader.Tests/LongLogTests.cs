using System.Buffers.Binary;
using System.Diagnostics;
using MessageReader.Core;

internal static class LongLogTests
{
    public static void Run(string temp, DbcDatabase db, LogData asc, LogData blf)
    {
        static void Check(bool value, string description)
        {
            if (!value) throw new InvalidOperationException(description);
        }
        var reference = new Recording(asc, db);
        var paged = new Recording(blf, db);
        static void CheckPreview(SignalSeries series, double begin, double end, int width)
        {
            var preview = series.Plot(begin, end, width, preview: true);
            var exact = series.Plot(begin, end, width);
            Check(preview[0] == exact[0] && preview[^1] == exact[^1], "Preview lost boundary samples");
            Check(preview.Min(p => p.Value) == exact.Min(p => p.Value) && preview.Max(p => p.Value) == exact.Max(p => p.Value), "Preview lost extrema");
            Check(series.ValueRange(begin, end) == (exact.Min(p => p.Value), exact.Max(p => p.Value)), "Automatic Y differs from exact data");
            Check(preview.SequenceEqual(preview.OrderBy(p => p.Time)), "Preview samples reordered");
            try
            {
                series.Plot(begin, end, width, token: new CancellationToken(true));
                throw new InvalidOperationException("Plot ignored cancellation");
            }
            catch (OperationCanceledException) { }
        }
        foreach (var s in reference.Series)
        {
            CheckPreview(s, 0, 60, 600);
            CheckPreview(s, 1.23, 55, 75);
        }
        Check(paged.Series.Count == reference.Series.Count, "BLF signal count");
        foreach (var s in paged.Series)
        {
            var expected = reference.Series.Single(r => r.Key == s.Key).Samples;
            Check(s.Samples.Count == expected.Count, "BLF multiplexed sample count");
            int i = 0;
            foreach (var sample in s.Samples)
            {
                Check(Math.Abs(sample.Time - expected[i].Time) < 2e-6 && sample.Value == expected[i].Value, "BLF sample parity");
                i++;
            }
        }
        Check(TimeNavigation.FormatElapsed(86400) == "24:00:00.000" &&
            TimeNavigation.TryParseTime("31:06:39.999", out double time) && Math.Abs(time - 111999.999) < 1e-8 &&
            !TimeNavigation.TryParseTime("24:60:00", out _) && !TimeNavigation.TryParseTime("1:02:NaN", out _), "Day boundary");

        string file = Path.Combine(temp, $"test-{Guid.NewGuid():N}.blf");
        try
        {
            const int count = 270000;
            Generate(file, count, disorder: true);
            string shortened = file + ".short.blf";
            try
            {
                using (var input = File.OpenRead(file))
                using (var copy = new FileStream(shortened, FileMode.CreateNew))
                {
                    byte[] firstContainer = new byte[144 + 32 + 8192 * 48];
                    input.ReadExactly(firstContainer);
                    copy.Write(firstContainer);
                }
                try { using var truncated = LogReader.Load(shortened); throw new Exception("Accepted a truncated BLF at a container boundary"); }
                catch (InvalidDataException) { }
            }
            finally { File.Delete(shortened); }
            using var log = LogReader.Load(file);
            Check(log.Frames.Count == count && log.IndexBytes == count * 22, "Paged record size and count");
            Check(log.Frames[0].Time == 0 && log.Frames[1].Time == 0 && BitConverter.ToInt32(log.Frames[1].Data) == count - 1 &&
                Recording.FrameIndexAt(log.Frames, 0) == 1, "Stable order across external merge runs");
            var recording = new Recording(log, db);
            var tx = recording.TraceFrames(f => f.Direction == "Tx" && f.Id == 256, 2);
            var expected = Enumerable.Range(0, count - 1).Where(i => i % 32 == 16 && i > 2000).ToArray();
            Check(tx.Count == expected.Length && Recording.FrameIndexAt(tx, 0) == -1, "Filtered frame count");
            for (int i = 0; i < tx.Count; i++)
                Check(BitConverter.ToInt32(tx[i].Data) == expected[i], "Filtered chronological order");
            var group = recording.MessageFrames.First(g => g[0].Id == 256);
            var txGroup = Recording.FilterGroup(group, f => f.Direction == "Tx");
            Check(txGroup.Count == (count + 15) / 32 && txGroup[^1].Time == tx[^1].Time, "Mixed direction in a block");
            Check(Recording.FrameIndexAt(txGroup, txGroup[2049].Time) == 2049, "Filtered time lookup across blocks");
            var voltage = recording.Series.Single(s => s.Name == "PackVoltage");
            var all = voltage.Samples.ToArray();
            Check(all.Length == group.Count && voltage.IndexAt(all[5000].Time) == 5000, "DBC random access");
            var plain = new SignalSeries { Samples = all, Name = "", Message = "", Unit = "", Key = "", Channel = 1 };
            foreach (var (begin,end,width) in new[] { (0d,300d,2), (2.55,233.7,512), (191.0,193.0,1000) })
            {
                CheckPreview(voltage, begin, end, width);
                Check(plain.ValueRange(begin,end) == voltage.ValueRange(begin,end), "Overview extrema");
                Check(plain.Plot(begin,end,width).SequenceEqual(voltage.Plot(begin,end,width)), "Exact pixel envelope across blocks");
            }
        }
        finally { File.Delete(file); }
    }

    public static void Inspect(string path, string? dbc = null)
    {
        var clock = Stopwatch.StartNew();
        using var log = LogReader.Load(path);
        Console.WriteLine($"BLF {new FileInfo(path).Length} bytes, {log.Frames.Count} frames, {log.SkippedObjects} skipped, t={log.Start:F9}..{log.End:F9} s, index {log.IndexBytes} bytes, {clock.Elapsed.TotalSeconds:F1} s");
        var recording = new Recording(log, dbc == null ? new DbcDatabase() : DbcDatabase.Load(dbc));
        Console.WriteLine($"{recording.MessageFrames.Count} groups, {recording.Series.Count} signals, {clock.Elapsed.TotalSeconds:F1} s");
        if (recording.MessageFrames.Sum(g => g.Count) != log.Frames.Count) throw new Exception("Frame count mismatch");
        foreach (double t in new[] { log.Start, 7200, 43200, 86400, log.End }.Where(t => t >= log.Start && t <= log.End))
        {
            int i = Recording.FrameIndexAt(log.Frames, t);
            var frame = log.Frames[i];
            if (frame.Time > t || i + 1 < log.Frames.Count && log.Frames[i + 1].Time <= t) throw new Exception("Lookup mismatch");
            Console.WriteLine($"At {t:F9} s, frame {i + 1}, timestamp {frame.Time:F9} s");
        }
        var final = log.Frames[^1];
        var filtered = recording.TraceFrames(f => f.Channel == final.Channel && f.Id == final.Id && f.Extended == final.Extended);
        if (filtered[^1].Time != log.End || !filtered[^1].Data.SequenceEqual(final.Data)) throw new Exception("Filtered tail mismatch");
        if (recording.Series.FirstOrDefault() is { } series)
        {
            Console.WriteLine($"First signal: {series.Samples.Count} samples, last at {series.Samples[^1].Time:F9} s");
        }
        Console.WriteLine($"PASS. Peak working set {Process.GetCurrentProcess().PeakWorkingSet64 / 1048576} MiB, {clock.Elapsed.TotalSeconds:F1} s.");
    }

    public static void Generate(string path, int frames, bool disorder = false)
    {
        using var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write);
        byte[] header = new byte[144];
        "LOGG"u8.CopyTo(header);
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(4), header.Length);
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(32), frames);
        output.Write(header);
        const int perBlock = 8192;
        byte[] block = new byte[32 + perBlock * 48];
        "LOBJ"u8.CopyTo(block);
        block[4] = 16; block[6] = 1; block[12] = 10;
        for (int start = 0; start < frames; start += perBlock)
        {
            int count = Math.Min(perBlock, frames - start);
            BinaryPrimitives.WriteInt32LittleEndian(block.AsSpan(8), count * 48 + 32);
            BinaryPrimitives.WriteInt32LittleEndian(block.AsSpan(24), count * 48);
            for (int j = 0; j < count; j++)
            {
                int i = start + j;
                var f = block.AsSpan(32 + j * 48, 48);
                "LOBJ"u8.CopyTo(f);
                f[4] = 32; f[6] = 1; f[8] = 48; f[12] = 1; f[16] = 2;
                long millis = disorder && i == frames - 1 ? 0 : i;
                BinaryPrimitives.WriteInt64LittleEndian(f[24..], millis * 1000000);
                f[32] = 1; f[34] = (byte)(i / 16 % 2); f[35] = 8;
                BinaryPrimitives.WriteInt32LittleEndian(f[36..], 256 + i % 16);
                BinaryPrimitives.WriteInt32LittleEndian(f[40..], i);
            }
            output.Write(block, 0, count * 48 + 32);
        }
        output.Position = 0;
        BinaryPrimitives.WriteInt64LittleEndian(header.AsSpan(16), output.Length);
        BinaryPrimitives.WriteInt64LittleEndian(header.AsSpan(24), output.Length);
        output.Write(header);
    }
}
