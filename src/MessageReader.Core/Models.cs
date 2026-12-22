using System.Globalization;

namespace MessageReader.Core;

public sealed record CanFrame(double Time, int Channel, uint Id, bool Extended, bool Fd,
    bool Remote, string Direction, byte[] Data, int Dlc)
{
    public string Key => $"{Channel}:{Id:X}:{Extended}";
    public string IdText => $"0x{Id:X}{(Extended ? "x" : "")}";
    public string DataText => Convert.ToHexString(Data.AsSpan()).Chunk(2).Select(c => new string(c)).Aggregate("", (a, b) => a.Length == 0 ? b : a + " " + b);
}

public sealed class LogData
{
    public List<CanFrame> Frames { get; } = [];
    public List<string> Warnings { get; } = [];
    public long SkippedObjects { get; set; }
    public double Start => Frames.Count == 0 ? 0 : Frames[0].Time;
    public double End => Frames.Count == 0 ? 0 : Frames[^1].Time;
    public void Finish()
    {
        // Stable sorting retains file order when multiple messages share a timestamp.
        var sorted = Frames.Select((f, i) => (f, i)).OrderBy(x => x.f.Time).ThenBy(x => x.i).Select(x => x.f).ToArray();
        Frames.Clear(); Frames.AddRange(sorted);
        if (Frames.Count == 0) throw new InvalidDataException("文件中没有可读取的 CAN / CAN FD 报文。");
    }
    public void Warn(string text) { if (Warnings.Count < 50) Warnings.Add(text); }
}

public sealed class DbcMessage
{
    public uint Id { get; init; }
    public bool Extended { get; init; }
    public string Name { get; init; } = "";
    public int Length { get; init; }
    public List<DbcSignal> Signals { get; } = [];
}

public sealed class DbcSignal
{
    public string Name { get; init; } = "";
    public int StartBit { get; init; }
    public int Length { get; init; }
    public bool LittleEndian { get; init; }
    public bool Signed { get; init; }
    public double Factor { get; init; }
    public double Offset { get; init; }
    public string Unit { get; init; } = "";
    public bool Multiplexer { get; init; }
    public long? MuxValue { get; init; }
    public string? MuxSignal { get; set; }
    public List<(long Min, long Max)> MuxRanges { get; } = [];
    public int ValueType { get; set; }
    public Dictionary<long, string> Choices { get; } = [];

    public bool TryRaw(ReadOnlySpan<byte> data, out ulong raw)
    {
        raw = 0;
        if (Length is < 1 or > 64 || StartBit < 0) return false;
        int bit = StartBit;
        for (int i = 0; i < Length; i++)
        {
            if (bit < 0 || bit / 8 >= data.Length) return false;
            ulong b = (ulong)((data[bit / 8] >> (bit % 8)) & 1);
            if (LittleEndian) { raw |= b << i; bit++; }
            else { raw = (raw << 1) | b; bit = bit % 8 == 0 ? bit + 15 : bit - 1; }
        }
        return true;
    }
    public double Physical(ulong raw)
    {
        double value;
        if (ValueType == 1) value = BitConverter.Int32BitsToSingle(unchecked((int)raw));
        else if (ValueType == 2) value = BitConverter.Int64BitsToDouble(unchecked((long)raw));
        else if (Signed)
        {
            long signed = Length == 64 ? unchecked((long)raw) : unchecked((long)(raw << (64 - Length))) >> (64 - Length);
            value = signed;
        }
        else value = raw;
        return value * Factor + Offset;
    }
    public string Format(double value, ulong raw)
    {
        long key = unchecked((long)raw);
        if (Signed && Length < 64) key = unchecked((long)(raw << (64 - Length))) >> (64 - Length);
        string number = value.ToString("G9", CultureInfo.InvariantCulture);
        return Choices.TryGetValue(key, out string? label) ? $"{number} {Unit} ({label})" : $"{number} {Unit}".Trim();
    }
}

public sealed record DecodedValue(DbcSignal Signal, ulong Raw, double Value);
public readonly record struct Sample(double Time, double Value);

public sealed class SignalSeries
{
    public required string Key { get; init; }
    public required string Name { get; init; }
    public required string Message { get; init; }
    public required string Unit { get; init; }
    public required int Channel { get; init; }
    public List<Sample> Samples { get; } = [];
    public int IndexAt(double time)
    {
        int lo = 0, hi = Samples.Count;
        while (lo < hi) { int mid = lo + (hi - lo) / 2; if (Samples[mid].Time <= time) lo = mid + 1; else hi = mid; }
        return lo - 1;
    }
}

public sealed class Recording
{
    public LogData Log { get; }
    public DbcDatabase Database { get; }
    public List<SignalSeries> Series { get; } = [];
    public List<List<CanFrame>> MessageFrames { get; } = [];
    public Recording(LogData log, DbcDatabase db, CancellationToken token = default)
    {
        Log = log; Database = db;
        var series = new Dictionary<string, SignalSeries>();
        var groups = new Dictionary<string, List<CanFrame>>();
        int index = 0;
        foreach (var frame in log.Frames)
        {
            if ((index++ & 4095) == 0) token.ThrowIfCancellationRequested();
            if (!groups.TryGetValue(frame.Key, out var group)) groups[frame.Key] = group = [];
            group.Add(frame);
            var message = db.Find(frame);
            if (message == null) continue;
            foreach (var decoded in db.Decode(frame))
            {
                string key = frame.Key + ":" + decoded.Signal.Name;
                if (!series.TryGetValue(key, out var s))
                    series[key] = s = new SignalSeries { Key = key, Name = decoded.Signal.Name, Message = message.Name, Channel = frame.Channel, Unit = decoded.Signal.Unit };
                if (double.IsFinite(decoded.Value)) s.Samples.Add(new Sample(frame.Time, decoded.Value));
            }
        }
        Series.AddRange(series.Values.OrderBy(s => s.Channel).ThenBy(s => s.Message).ThenBy(s => s.Name));
        MessageFrames.AddRange(groups.Values.OrderBy(g => g[0].Channel).ThenBy(g => g[0].Id));
    }
    public static int FrameIndexAt(IReadOnlyList<CanFrame> frames, double time)
    {
        int lo = 0, hi = frames.Count;
        while (lo < hi) { int mid = lo + (hi - lo) / 2; if (frames[mid].Time <= time) lo = mid + 1; else hi = mid; }
        return lo - 1;
    }
}
