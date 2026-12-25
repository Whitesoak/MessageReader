using System.Globalization;

namespace MessageReader.Core;

public sealed record CanFrame(double Time, int Channel, uint Id, bool Extended, bool Fd,
    bool Remote, string Direction, byte[] Data, int Dlc)
{
    public string Key => $"{Channel}:{Id:X}:{Extended}";
    public string IdText => $"0x{Id:X}{(Extended ? "x" : "")}";
    public string DataText => Convert.ToHexString(Data.AsSpan()).Chunk(2).Select(c => new string(c)).Aggregate("", (a, b) => a.Length == 0 ? b : a + " " + b);
}

public sealed class LogData : IDisposable
{
    internal List<CanFrame> MemoryFrames { get; } = [];
    internal FrameStore? Store { get; init; }
    private IReadOnlyList<CanFrame>? chronological;
    public IReadOnlyList<CanFrame> Frames => chronological ?? MemoryFrames;
    public long IndexBytes => Store?.Bytes ?? 0;
    public void Dispose() => Store?.Dispose();
    public List<string> Warnings { get; } = [];
    public long SkippedObjects { get; set; }
    public double Start { get; private set; }
    public double End { get; private set; }
    public void Finish()
    {
        if (Store != null) chronological = Store.Chronological(null);
        else if (MemoryFrames.Count != 0)
        {
            chronological = MemoryFrames.OrderBy(f => f.Time).ToArray();
            MemoryFrames.Clear();
            MemoryFrames.TrimExcess();
        }
        if (Frames.Count == 0) throw new InvalidDataException("文件中没有可读取的 CAN / CAN FD 报文。");
        Start = Store == null ? Frames[0].Time : Store.Groups.Min(g => g.Time(0));
        End = Store == null ? Frames[^1].Time : Store.Groups.Max(g => g.Blocks[^1].LastTime);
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
    internal bool AcceptsMux(long value)
    {
        if (MuxRanges.Count == 0) return value == MuxValue;
        foreach (var range in MuxRanges)
            if (range.Min <= value && value <= range.Max) return true;
        return false;
    }

    public bool TryRaw(ReadOnlySpan<byte> data, out ulong raw)
    {
        raw = 0;
        if (Length is < 1 or > 64 || StartBit < 0) return false;
        if (LittleEndian && StartBit <= data.Length * 8 - Length && (StartBit & 7) + Length <= 64)
        {
            int offset = StartBit >> 3;
            int bytes = ((StartBit & 7) + Length + 7) >> 3;
            for (int i = bytes - 1; i >= 0; i--) raw = (raw << 8) | data[offset + i];
            raw >>= StartBit & 7;
            if (Length < 64) raw &= (1UL << Length) - 1;
            return true;
        }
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

public sealed partial class SignalSeries
{
    public required string Key { get; init; }
    public required string Name { get; init; }
    public required string Message { get; init; }
    public required string Unit { get; init; }
    public required int Channel { get; init; }
    public IReadOnlyList<Sample> Samples { get; init; } = Array.Empty<Sample>();
    public int IndexAt(double time)
    {
        if (Samples is IndexedSamples indexed) return indexed.IndexAt(time);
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
    public List<IReadOnlyList<CanFrame>> MessageFrames { get; } = [];
    public Recording(LogData log, DbcDatabase db, CancellationToken token = default, IProgress<double>? progress = null)
    {
        Log = log; Database = db;
        if (log.Store != null)
        {
            int frames = 0, lastProgress = -1;
            var decoded = new List<SignalSeries>();
            foreach (var group in log.Store.Groups)
            {
                token.ThrowIfCancellationRequested();
                var frame = group[0];
                var message = db.Find(frame);
                if (message != null)
                {
                    var indexes = message.Signals.Select(s => new IndexedSamples(group, message, s)).ToArray();
                    for (int p = 0; p < group.Blocks.Count; p++)
                    {
                        token.ThrowIfCancellationRequested();
                        var block = group.Read(p);
                        foreach (var samples in indexes) samples.Index(block, p);
                        frames += block.Count;
                        int percent = (int)(frames * 100.0 / log.Frames.Count);
                        if (percent != lastProgress) { progress?.Report(percent / 100.0); lastProgress = percent; }
                    }
                    for (int i = 0; i < indexes.Length; i++)
                    {
                        var s = message.Signals[i];
                        if (indexes[i].Count != 0)
                            decoded.Add(new SignalSeries { Key = frame.Key + ":" + s.Name, Name = s.Name, Message = message.Name,
                                Channel = frame.Channel, Unit = s.Unit, Samples = indexes[i] });
                    }
                }
                else frames += group.Count;
            }
            Series.AddRange(decoded.OrderBy(s => s.Channel).ThenBy(s => s.Message).ThenBy(s => s.Name));
            MessageFrames.AddRange(log.Store.Groups.OrderBy(g => g[0].Channel).ThenBy(g => g[0].Id));
            return;
        }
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
                    series[key] = s = new SignalSeries { Key = key, Name = decoded.Signal.Name, Message = message.Name, Channel = frame.Channel, Unit = decoded.Signal.Unit, Samples = new List<Sample>() };
                if (double.IsFinite(decoded.Value)) ((List<Sample>)s.Samples).Add(new Sample(frame.Time, decoded.Value));
            }
        }
        Series.AddRange(series.Values.OrderBy(s => s.Channel).ThenBy(s => s.Message).ThenBy(s => s.Name));
        MessageFrames.AddRange(groups.Values.OrderBy(g => g[0].Channel).ThenBy(g => g[0].Id));
    }
    // Predicates are evaluated once per channel, ID, direction and frame type.
    public IReadOnlyList<CanFrame> TraceFrames(Func<CanFrame, bool> include, double? after = null) =>
        Log.Store?.Chronological(include, after) ?? Log.Frames.Where(f => !(f.Time <= after) && include(f)).ToList();
    public static IReadOnlyList<CanFrame> FilterGroup(IReadOnlyList<CanFrame> group, Func<CanFrame, bool> include) =>
        group is FrameGroup paged ? paged.Filter(include) : group.Where(include).ToList();
    public static int FrameIndexAt(IReadOnlyList<CanFrame> frames, double time)
    {
        if (frames is FrameList indexed) return indexed.IndexAt(time);
        int lo = 0, hi = frames.Count;
        while (lo < hi) { int mid = lo + (hi - lo) / 2; if (frames[mid].Time <= time) lo = mid + 1; else hi = mid; }
        return lo - 1;
    }
}
