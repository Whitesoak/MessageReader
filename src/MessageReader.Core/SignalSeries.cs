namespace MessageReader.Core;

public sealed partial class SignalSeries
{
    private (double From, double To, double Low, double High)? range;
    private const int Chunk = 512;
    private (int FirstExtreme, int LastExtreme)[]? overview;

    // ASC samples already live in memory. Keep just two indices per complete
    // chunk for interactive previews and exact automatic Y bounds.
    internal void BuildOverview(CancellationToken token)
    {
        if (Samples.Count < Chunk) return;
        overview = new (int, int)[Samples.Count / Chunk];
        for (int block = 0; block < overview.Length; block++)
        {
            token.ThrowIfCancellationRequested();
            int start = block * Chunk, low = start, high = start;
            for (int i = start + 1; i < start + Chunk; i++)
            {
                if (Samples[i].Value < Samples[low].Value) low = i;
                if (Samples[i].Value > Samples[high].Value) high = i;
            }
            overview[block] = (Math.Min(low, high), Math.Max(low, high));
        }
    }

    private IEnumerable<Sample> Range(double from, double to, double scale, bool preview = false, CancellationToken token = default)
    {
        if (Samples.Count == 0 || Samples[^1].Time < from || Samples[0].Time > to) yield break;
        int begin = Math.Max(0, IndexAt(from)), end = IndexAt(to);
        // Keep same-time events at the left boundary, including an initial spike.
        if (Samples[begin].Time == from) begin = IndexAt(Math.BitDecrement(from)) + 1;
        if (Samples is IndexedSamples indexed)
        {
            foreach (var point in indexed.Range(begin, end, from, scale, preview, token)) yield return point;
        }
        else
        {
            for (int i = begin; i <= end; i++)
            {
                if (i % Chunk == 0)
                {
                    token.ThrowIfCancellationRequested();
                    if (overview != null && end - i >= Chunk - 1 && (preview || scale == 0))
                    {
                        var pair = overview[i / Chunk];
                        yield return Samples[i];
                        yield return Samples[pair.FirstExtreme];
                        yield return Samples[pair.LastExtreme];
                        i += Chunk - 1;
                    }
                }
                yield return Samples[i];
            }
        }
    }

    public (double Low, double High) ValueRange(double from, double to)
    {
        if (range is { } hit && hit.From == from && hit.To == to) return (hit.Low, hit.High);
        double low = double.PositiveInfinity, high = double.NegativeInfinity;
        foreach (var sample in Range(from, to, 0))
        {
            low = Math.Min(low, sample.Value);
            high = Math.Max(high, sample.Value);
        }
        if (Samples is IndexedSamples || overview != null) range = (from, to, low, high);
        return (low, high);
    }

    public bool NeedsPreview(double from, double to) =>
        (Samples is IndexedSamples || overview != null) && Samples.Count > 65536 && IndexAt(to) - IndexAt(from) > 65536;

    // The final envelope retains both extrema per physical column. During
    // interaction, the preview only decodes the two partial boundary blocks.
    public IReadOnlyList<Sample> Plot(double from, double to, double pixels, bool preview = false, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        if (to <= from || pixels <= 0) return Array.Empty<Sample>();
        double scale = pixels / (to - from);
        List<Sample> points = [];
        Sample last = default, low = default, high = default;
        int count = 0, min = 0, max = 0;
        double column = double.NaN;
        void EndColumn()
        {
            if (count < 2) return;
            if (max < min) { (min, max) = (max, min); (low, high) = (high, low); }
            if (min > 0 && min < count - 1) points.Add(low);
            if (max > 0 && max < count - 1 && max != min) points.Add(high);
            points.Add(last);
        }
        foreach (var point in Range(from, to, scale, preview, token))
        {
            double current = Math.Floor((point.Time - from) * scale);
            if (current != column)
            {
                EndColumn();
                points.Add(point);
                column = current;
                low = high = point;
                count = min = max = 0;
            }
            if (point.Value < low.Value) { low = point; min = count; }
            if (point.Value > high.Value) { high = point; max = count; }
            last = point;
            count++;
        }
        EndColumn();
        return points;
    }
}
