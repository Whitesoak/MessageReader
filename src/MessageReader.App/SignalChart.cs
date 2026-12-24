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
    private static readonly Brush MajorGrid = new SolidColorBrush(Color.FromRgb(50, 59, 73));
    private static readonly Brush MinorGrid = new SolidColorBrush(Color.FromRgb(32, 39, 50));
    internal bool ShowCursor { get; set; } = true;
    internal bool ShowSamples { get; set; }
    internal bool DragZoom { get; set; }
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
            double from = x0 - signal.OffsetX, to = x1 - signal.OffsetX;
            if (samples.Count == 0 || samples[^1].Time < from || samples[0].Time > to) continue;
            int index = Math.Max(0, signal.Series.IndexAt(from));
            for (; index < samples.Count && samples[index].Time <= to; index++)
            {
                double value = samples[index].Value + signal.OffsetY;
                low = Math.Min(low, value); high = Math.Max(high, value);
            }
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
        var samples = signal.Series.Samples;
        double from = bounds.XMin - signal.OffsetX, to = bounds.XMax - signal.OffsetX;
        if (samples.Count == 0 || samples[^1].Time < from || samples[0].Time > to) return;
        int first = Math.Max(0, signal.Series.IndexAt(from)), last = signal.Series.IndexAt(to);
        if (first > last) return;

        double scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        double pixels = plot.Width * scale;
        bool dense = last - first > pixels * 2;
        double xFactor = pixels / (bounds.XMax - bounds.XMin);
        Point At(int index) => Map(Math.Max(bounds.XMin, samples[index].Time + signal.OffsetX), samples[index].Value + signal.OffsetY);
        double Column(int index) => Math.Floor((samples[index].Time - from) * xFactor);
        Point previous = At(first);
        var geometry = new StreamGeometry();
        using (var path = geometry.Open())
        {
            path.BeginFigure(previous, false, false);
            void Append(int index)
            {
                var point = At(index);
                if (point.X != previous.X) path.LineTo(new Point(point.X, previous.Y), true, false);
                if (point.Y != previous.Y) path.LineTo(point, true, false);
                previous = point;
            }
            for (int i = first + 1; i <= last; i++)
            {
                Append(i);
                if (!dense) continue;
                // Preserve both extrema, in time order, plus the first/last value per device pixel.
                int start = i, min = i, max = i;
                double column = Column(i);
                while (i < last && Column(i + 1) == column)
                {
                    i++;
                    if (samples[i].Value < samples[min].Value) min = i;
                    if (samples[i].Value > samples[max].Value) max = i;
                }
                if (min > max) (min, max) = (max, min);
                if (min > start && min < i) Append(min);
                if (max > start && max < i && max != min) Append(max);
                if (i > start) Append(i);
            }
            if (last + 1 < samples.Count && previous.X < plot.Right)
                path.LineTo(new Point(plot.Right, previous.Y), true, false);
        }
        geometry.Freeze();
        dc.DrawGeometry(null, new Pen(signal.Color, 1.5) { LineJoin = PenLineJoin.Bevel }, geometry);
        // Never imply extra time coverage to make an isolated sample visible.
        if (first == last && last + 1 == samples.Count)
            dc.DrawEllipse(signal.Color, null, previous, 2.4, 2.4);
        else if (ShowSamples)
        {
            double priorX = double.NegativeInfinity;
            for (int i = first; i <= last; i++)
            {
                if (samples[i].Time < from) continue;
                var point = At(i);
                if (point.X - priorX < 4 && i != last) continue;
                dc.DrawEllipse(signal.Color, null, point, 2, 2);
                priorX = point.X;
            }
        }
    }
}
