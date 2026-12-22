namespace MessageReader.Core;

/// <summary>Shared recording cursor and time viewport, independent of any WPF view.</summary>
public sealed class TimeNavigation
{
    public double Start { get; }
    public double End { get; }
    public double Cursor { get; private set; }
    public double? Minimum { get; private set; }
    public double? Maximum { get; private set; }
    public double ViewStart => Minimum ?? Start;
    public double ViewEnd => Maximum ?? (End > Start ? End : Start + 1e-6);

    public TimeNavigation(double start, double end)
    {
        if (!double.IsFinite(start) || !double.IsFinite(end) || end < start) throw new ArgumentOutOfRangeException(nameof(end));
        Start = start; End = end; Cursor = start;
    }
    public void SetView(double? minimum, double? maximum, bool centerCursor = false)
    {
        double low = minimum ?? Start, high = maximum ?? (End > Start ? End : Start + 1e-6);
        if (!double.IsFinite(low) || !double.IsFinite(high) || !double.IsFinite(high - low) || high - low < 1e-12) throw new ArgumentException("时间范围无效：最小值必须小于最大值。");
        if (End > Start)
        {
            double span = high - low;
            if (span >= End - Start) { low = Start; high = End; }
            else
            {
                low = Math.Clamp(low, Start, End - span);
                high = low + span;
            }
        }
        Minimum = minimum.HasValue ? low : null;
        Maximum = maximum.HasValue ? high : null;
        if (centerCursor) Cursor = Math.Clamp(low + (high - low) / 2, Start, End);
    }
    public void Seek(double time, bool followViewport)
    {
        if (!double.IsFinite(time)) throw new ArgumentOutOfRangeException(nameof(time));
        Cursor = Math.Clamp(time, Start, End);
        double span = ViewEnd - ViewStart;
        // Full recording fit stays full; zoomed views follow the Trace cursor.
        if (!followViewport || span >= End - Start || span <= 0) return;
        double low = Math.Clamp(Cursor - span / 2, Start, End - span);
        Minimum = low; Maximum = low + span;
    }
    public void Fit() { Minimum = Maximum = null; }
}
