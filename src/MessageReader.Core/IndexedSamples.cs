using System.Collections;

namespace MessageReader.Core;

// Only block summaries are permanent. Trace, cursors and CSV always use the
// original data, including multiplexed signals with gaps and repeated times.
internal sealed class IndexedSamples(FrameGroup group, DbcMessage message, DbcSignal signal) : IReadOnlyList<Sample>
{
    private readonly record struct Summary(int Page, int Start, Sample First, Sample Last, Sample Low, Sample High, bool HighFirst);
    private readonly List<Summary> blocks = [];
    private readonly DbcSignal[] selectors = Selectors(message, signal);
    private Sample first, last;
    private (int Page, Sample[] Points) cached = (-1, []);
    public int Count { get; private set; }

    private static DbcSignal[] Selectors(DbcMessage message, DbcSignal signal)
    {
        var chain = new List<DbcSignal>();
        while (signal.MuxSignal != null)
        {
            var selector = message.Signals.First(s => s.Name == signal.MuxSignal);
            if (chain.Contains(selector)) throw new InvalidDataException($"信号 {signal.Name} 的多路复用定义存在循环。");
            chain.Add(selector);
            signal = selector;
        }
        return chain.ToArray();
    }

    private bool Decode(FrameBlock block, int i, out Sample sample)
    {
        sample = default;
        if ((block.Flags(i) & 2) != 0) return false;
        var bytes = block.Data(i);
        DbcSignal branch = signal;
        foreach (var selector in selectors)
        {
            if (!selector.TryRaw(bytes, out ulong key) || !branch.AcceptsMux(unchecked((long)key))) return false;
            branch = selector;
        }
        if (!signal.TryRaw(bytes, out ulong raw)) return false;
        sample = new(block.Time(i), signal.Physical(raw));
        return double.IsFinite(sample.Value);
    }

    internal void Index(FrameBlock block, int page)
    {
        int start = Count, low = 0, high = 0;
        Sample head = default, min = default, max = default;
        for (int i = 0; i < block.Count; i++)
        {
            if (!Decode(block, i, out var point)) continue;
            if (Count == 0) first = point;
            if (Count == start) head = point;
            if (Count == start || point.Value < min.Value) { min = point; low = i; }
            if (Count == start || point.Value > max.Value) { max = point; high = i; }
            last = point;
            Count++;
        }
        if (Count != start) blocks.Add(new(page, start, head, last, min, max, high < low));
    }

    private int End(int page) => page + 1 < blocks.Count ? blocks[page + 1].Start : Count;
    private int PageAt(int index) => FrameList.Partition(blocks.Count, i => blocks[i].Start <= index) - 1;

    private Sample[] Points(int page)
    {
        lock (blocks)
        {
            if (cached.Page == page) return cached.Points;
            var points = new Sample[End(page) - blocks[page].Start];
            var block = group.Read(blocks[page].Page);
            int n = 0;
            for (int i = 0; i < block.Count; i++)
                if (Decode(block, i, out var sample)) points[n++] = sample;
            cached = (page, points);
            return points;
        }
    }
    public Sample this[int index]
    {
        get
        {
            ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)index, (uint)Count);
            if (index == 0) return first;
            if (index == Count - 1) return last;
            int page = PageAt(index);
            return Points(page)[index - blocks[page].Start];
        }
    }

    public int IndexAt(double time)
    {
        int page = FrameList.Partition(blocks.Count, i => blocks[i].Last.Time <= time);
        if (page == blocks.Count) return Count - 1;
        var data = Points(page);
        return blocks[page].Start + FrameList.Partition(data.Length, i => data[i].Time <= time) - 1;
    }

    public IEnumerator<Sample> GetEnumerator()
    {
        for (int page = 0; page < blocks.Count; page++)
            foreach (var sample in Points(page)) yield return sample;
    }
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    public IEnumerable<Sample> Range(int begin, int end, double from, double scale, bool preview, CancellationToken token)
    {
        for (int page = PageAt(begin); page < blocks.Count && blocks[page].Start <= end; page++)
        {
            token.ThrowIfCancellationRequested();
            var info = blocks[page];
            int stop = End(page);
            if (preview && info.Start >= begin && stop - 1 <= end)
            {
                yield return info.First;
                yield return info.HighFirst ? info.High : info.Low;
                yield return info.HighFirst ? info.Low : info.High;
                yield return info.Last;
                continue;
            }
            double previous = page == 0 ? first.Time : blocks[page - 1].Last.Time;
            // Only skip decoding if the complete block lies in a single physical
            // pixel. Retain both extrema in their original sequence.
            if (info.Start > begin && stop <= end &&
                Math.Floor((previous - from) * scale) == Math.Floor((info.Last.Time - from) * scale))
            {
                yield return info.HighFirst ? info.High : info.Low;
                yield return info.HighFirst ? info.Low : info.High;
                // The last sample is needed for the step to the next column.
                if (scale != 0) yield return info.Last;
            }
            else
            {
                var data = Points(page);
                int limit = Math.Min(end + 1, stop) - info.Start;
                for (int i = Math.Max(0, begin - info.Start); i < limit; i++) yield return data[i];
            }
        }
    }
}
