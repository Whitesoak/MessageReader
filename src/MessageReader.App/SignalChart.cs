using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using MessageReader.Core;

namespace MessageReader.App;

public readonly record struct ChartBounds(double XMin, double XMax, double YMin, double YMax);

public sealed partial class SignalChart : FrameworkElement
{
    private static readonly Brush Muted = new SolidColorBrush(Color.FromRgb(143, 155, 173));
    private static readonly Brush Blue = new SolidColorBrush(Color.FromRgb(88, 166, 255));
    private static readonly Brush Orange = new SolidColorBrush(Color.FromRgb(255, 180, 91));
    private static readonly Pen GridPen = new(new SolidColorBrush(Color.FromRgb(43, 49, 61)), 1);
    public List<SignalItem> Signals { get; set; } = [];
    public double RecordStart { get; set; }
    public double RecordEnd { get; set; } = 1;
    public double CursorTime { get; set; }
    public double? SecondaryCursorTime { get; set; }
    public double? XMin { get; set; }
    public double? XMax { get; set; }
    public double? YMin { get; set; }
    public double? YMax { get; set; }
    public event Action<double>? CursorChanged;
    public event Action<double>? SecondaryCursorChanged;
    public event Action<ChartBounds, bool>? ViewChanged;
    public event Action? FitRequested;
    internal void RequestView(ChartBounds range, bool yAxis) => ViewChanged?.Invoke(range, yAxis);
    private Rect plot;
    private ChartBounds bounds;
    private Point? pressed;
    private ChartBounds dragBounds;
    private bool moved;
    private readonly System.Windows.Controls.ToolTip tip = new() { Placement = System.Windows.Controls.Primitives.PlacementMode.Mouse, StaysOpen = true };

    public SignalChart()
    {
        Focusable = true;
        SizeChanged += (_, _) => InvalidateVisual();
        MouseLeave += (_, _) => tip.IsOpen = false;
    }
    public ChartBounds GetBounds()
    {
        double x0 = XMin ?? RecordStart, x1 = XMax ?? RecordEnd;
        if (x1 <= x0) { if (XMax == null) x1 = x0 + 1; else if (XMin == null) x0 = x1 - 1; }
        if (RecordEnd > RecordStart)
        {
            double span = x1 - x0;
            if (span >= RecordEnd - RecordStart) { x0 = RecordStart; x1 = RecordEnd; }
            else { x0 = Math.Clamp(x0, RecordStart, RecordEnd - span); x1 = x0 + span; }
        }
        double low = double.PositiveInfinity, high = double.NegativeInfinity;
        foreach (var signal in Signals.Where(s => s.Selected && s.IncludedByFilter))
        {
            var samples = signal.Series.Samples;
            if (samples.Count == 0 || samples[^1].Time < x0 || samples[0].Time > x1) continue;
            int index = Math.Max(0, signal.Series.IndexAt(x0));
            if (index >= samples.Count || samples[index].Time > x1) continue;
            for (; index < samples.Count && samples[index].Time <= x1; index++) { low = Math.Min(low, samples[index].Value); high = Math.Max(high, samples[index].Value); }
        }
        if (!double.IsFinite(low)) { low = 0; high = 1; }
        double padding = low == high ? Math.Max(Math.Abs(low) * 0.05, 1) : (high - low) * 0.07;
        double y0 = YMin ?? low - padding, y1 = YMax ?? high + padding;
        if (y1 <= y0) { if (YMax == null) y1 = y0 + Math.Max(1, Math.Abs(y0) * .1); else if (YMin == null) y0 = y1 - Math.Max(1, Math.Abs(y1) * .1); }
        return new(x0, x1, y0, y1);
    }
    private Point Map(double x, double y) => new(plot.Left + (x - bounds.XMin) / (bounds.XMax - bounds.XMin) * plot.Width, plot.Bottom - (y - bounds.YMin) / (bounds.YMax - bounds.YMin) * plot.Height);
    private double TimeAt(double x) => bounds.XMin + (x - plot.Left) / plot.Width * (bounds.XMax - bounds.XMin);
    private double Text(DrawingContext dc, string text, double x, double y, Brush brush, double size = 10, bool right = false)
    {
        var formatted = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface("Consolas, Microsoft YaHei UI"), size, brush, VisualTreeHelper.GetDpi(this).PixelsPerDip);
        dc.DrawText(formatted, new Point(right ? x - formatted.Width : x, y));
        return formatted.WidthIncludingTrailingWhitespace;
    }
    private void DrawSeries(DrawingContext dc, SignalItem signal)
    {
        var s = signal.Series.Samples;
        if (s.Count == 0) return;
        if (s[^1].Time < bounds.XMin || s[0].Time > bounds.XMax) return;
        int first = Math.Max(0, signal.Series.IndexAt(bounds.XMin)), last = signal.Series.IndexAt(bounds.XMax);
        if (first > last || last < 0) return;
        // Keep temporal order, first/last and both extrema in each horizontal pixel bucket.
        // Narrow spikes remain visible even for recordings with millions of samples.
        var geometry = new StreamGeometry();
        using (var ctx = geometry.Open())
        {
            Point previous = Map(Math.Max(bounds.XMin, s[first].Time), s[first].Value);
            ctx.BeginFigure(previous, false, false);
            int index = first;
            while (index <= last)
            {
                int start = index, min = index, max = index;
                int pixel = (int)Map(s[index].Time, 0).X;
                while (index + 1 <= last && (int)Map(s[index + 1].Time, 0).X == pixel)
                {
                    index++;
                    if (s[index].Value < s[min].Value) min = index;
                    if (s[index].Value > s[max].Value) max = index;
                }
                foreach (int i in new[] { start, min, max, index }.Distinct().Order())
                {
                    var point = Map(Math.Max(bounds.XMin, s[i].Time), s[i].Value);
                    ctx.LineTo(new Point(point.X, previous.Y), true, false);
                    ctx.LineTo(point, true, false); previous = point;
                }
                index++;
            }
            double endX = last == s.Count - 1 ? Map(s[^1].Time, 0).X : plot.Right;
            if (endX > previous.X) ctx.LineTo(new Point(endX, previous.Y), true, false);
        }
        geometry.Freeze(); dc.DrawGeometry(null, new Pen(signal.Color, 1.6), geometry);
    }
}
