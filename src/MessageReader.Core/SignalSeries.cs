namespace MessageReader.Core;

public sealed partial class SignalSeries
{
    private (double From, double To, double Pixels, IReadOnlyList<Sample> Points)? plot;
    private (double From, double To, double Low, double High)? range;

    private IEnumerable<Sample> Range(double from, double to, double scale)
    {
        if (Samples.Count == 0 || Samples[^1].Time < from || Samples[0].Time > to) yield break;
        int begin = Math.Max(0, IndexAt(from)), end = IndexAt(to);
        // Keep same-time events at the left boundary, including an initial spike.
        if (Samples[begin].Time == from) begin = IndexAt(Math.BitDecrement(from)) + 1;
        if (Samples is IndexedSamples indexed)
        {
            foreach (var point in indexed.Range(begin, end, from, scale)) yield return point;
        }
        else
        {
            for (int i = begin; i <= end; i++) yield return Samples[i];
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
        if (Samples is IndexedSamples) range = (from, to, low, high);
        return (low, high);
    }

    // Preserve the first and last sample and both extrema per physical column.
    // Only the rendered envelope is cached. CSV still enumerates every sample.
    public IReadOnlyList<Sample> Plot(double from, double to, double pixels)
    {
        if (plot is { } hit && hit.From == from && hit.To == to && hit.Pixels == pixels) return hit.Points;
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
        foreach (var point in Range(from, to, scale))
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
        if (Samples is IndexedSamples) plot = (from, to, pixels, points);
        return points;
    }
}
