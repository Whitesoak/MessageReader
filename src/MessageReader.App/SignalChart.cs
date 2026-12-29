using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using MessageReader.Core;

namespace MessageReader.App;

public readonly record struct ChartBounds(double XMin, double XMax, double YMin, double YMax);
internal enum ChartChange { TimePan, TimeZoom, ValueAxis }

public sealed partial class SignalChart : FrameworkElement
{
    private static Brush Theme(string key) => (Brush)Application.Current.FindResource(key);
    private static readonly Brush Surface = Theme("Bg");
    private static readonly Brush Muted = Theme("Muted");
    private static readonly Brush Blue = Theme("FirstCursor");
    private static readonly Brush Orange = Theme("SecondCursor");
    private static readonly Brush MajorGrid = Theme("GridLine");
    private static readonly Brush MinorGrid = Theme("LowGrid");
    internal bool CompactHeader { get; set; }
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
    internal event Action<ChartBounds, ChartChange>? ViewChanged;
    public event Action? FitRequested;
    internal void RequestView(ChartBounds range, ChartChange change) => ViewChanged?.Invoke(range, change);
    private Rect plot;
    private ChartBounds bounds;
    private Point? pressed;
    private ChartBounds dragBounds;
    private bool moved;
    private readonly System.Windows.Controls.ToolTip tip = new() { Placement = System.Windows.Controls.Primitives.PlacementMode.Mouse, StaysOpen = true };

    public SignalChart()
    {
        Focusable = true;
        Unloaded += (_, _) => ClearPlots();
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
        if (YMin is double manualLow && YMax is double manualHigh)
            return new(x0, x1, manualLow, manualHigh);
        double low = double.PositiveInfinity, high = double.NegativeInfinity;
        foreach (var signal in Signals.Where(s => s.Selected && s.IncludedByFilter))
        {
            var samples = signal.Series.Samples;
            double from = x0 - signal.OffsetX, to = x1 - signal.OffsetX;
            if (samples.Count == 0 || samples[^1].Time < from || samples[0].Time > to) continue;
            var range = signal.Series.ValueRange(from, to);
            low = Math.Min(low, range.Low + signal.OffsetY);
            high = Math.Max(high, range.High + signal.OffsetY);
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
        if (samples.Count == 0 || samples[^1].Time < from || samples[0].Time > to)
        {
            if (plots.Remove(signal.Series, out var obsolete)) obsolete.Pending?.Cancel();
            return;
        }
        double scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        var points = PlotPoints(signal.Series, from, to, plot.Width * scale);
        if (points.Count == 0) return;
        Point At(int index) => Map(Math.Max(bounds.XMin, points[index].Time + signal.OffsetX), points[index].Value + signal.OffsetY);
        Point previous = At(0);
        var geometry = new StreamGeometry();
        using (var path = geometry.Open())
        {
            path.BeginFigure(previous, false, false);
            for (int index = 1; index < points.Count; index++)
            {
                var point = At(index);
                if (point.X != previous.X) path.LineTo(new Point(point.X, previous.Y), true, false);
                if (point.Y != previous.Y) path.LineTo(point, true, false);
                previous = point;
            }
            if (to < samples[^1].Time && previous.X < plot.Right)
                path.LineTo(new Point(plot.Right, previous.Y), true, false);
        }
        geometry.Freeze();
        dc.DrawGeometry(null, new Pen(signal.Color, 1.75) { LineJoin = PenLineJoin.Bevel }, geometry);
        // Never imply extra time coverage to make an isolated sample visible.
        if (points.Count == 1 && to >= samples[^1].Time)
            dc.DrawEllipse(signal.Color, null, previous, 2.4, 2.4);
        else if (ShowSamples)
        {
            double priorX = double.NegativeInfinity;
            for (int i = 0; i < points.Count; i++)
            {
                if (points[i].Time < from) continue;
                var point = At(i);
                if (point.X - priorX < 4 && i != points.Count - 1) continue;
                dc.DrawEllipse(signal.Color, null, point, 2, 2);
                priorX = point.X;
            }
        }
    }
}
