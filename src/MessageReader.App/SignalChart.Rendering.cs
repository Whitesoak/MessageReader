using System.Globalization;
using System.Windows;
using System.Windows.Media;
using MessageReader.Core;

namespace MessageReader.App;

public sealed partial class SignalChart
{
    internal Rect PlotArea { get { RefreshGeometry(); return plot; } }
    internal TimeAxis CurrentTimeAxis { get { RefreshGeometry(); return TimeAxis.Create(bounds.XMin, bounds.XMax, plot.Width); } }
    internal ValueAxis CurrentValueAxis { get { RefreshGeometry(); return ValueAxis.Create(bounds.YMin, bounds.YMax, plot.Height); } }
    internal IReadOnlyList<ChartCursorReading> CursorReadings => Signals.Where(s => s.Selected && s.IncludedByFilter)
        .Select(s => new ChartCursorReading(s, CursorReadout.At(s.Series, CursorTime), SecondaryCursorTime.HasValue ? CursorReadout.At(s.Series, SecondaryCursorTime.Value) : null)).ToList();
    private void RefreshGeometry()
    {
        double top = 46;
        plot = new Rect(78, top, Math.Max(1, ActualWidth - 118), Math.Max(1, ActualHeight - top - 42));
        bounds = GetBounds();
    }
    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(20, 23, 29)), null, new Rect(RenderSize));
        RefreshGeometry();
        if (ActualWidth < 130 || ActualHeight < 80) return;
        var axis = TimeAxis.Create(bounds.XMin, bounds.XMax, plot.Width);
        foreach (var tick in axis.Ticks)
        {
            double x = Map(tick.Time, bounds.YMin).X;
            dc.DrawLine(GridPen, new Point(x, plot.Top), new Point(x, plot.Bottom));
            Text(dc, tick.Label, x - tick.Label.Length * 2.8, plot.Bottom + 7, Muted);
        }
        foreach (var tick in ValueAxis.Create(bounds.YMin, bounds.YMax, plot.Height).Ticks)
        {
            double y = Map(bounds.XMin, tick.Value).Y;
            dc.DrawLine(GridPen, new Point(plot.Left, y), new Point(plot.Right, y));
            Text(dc, tick.Label, plot.Left - 10, y - 6, Muted, right: true);
        }
        Text(dc, axis.Title, plot.Right, ActualHeight - 14, Muted, 9, true);
        var selected = Signals.Where(s => s.Selected && s.IncludedByFilter).ToList();
        dc.PushClip(new RectangleGeometry(plot));
        if (SecondaryCursorTime is double second)
        {
            double left = Math.Max(plot.Left, Map(Math.Min(CursorTime, second), bounds.YMin).X);
            double right = Math.Min(plot.Right, Map(Math.Max(CursorTime, second), bounds.YMin).X);
            if (right > left) dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(15, 255, 180, 91)), null, new Rect(left, plot.Top, right - left, plot.Height));
        }
        foreach (var signal in selected) DrawSeries(dc, signal);
        DrawTimeCursor(dc, CursorTime, Blue, "Y1", selected, false);
        if (SecondaryCursorTime is double y2) DrawTimeCursor(dc, y2, Orange, "Y2", selected, true);
        dc.Pop();
        if (selected.Count == 0) Text(dc, Signals.Any(s => !s.IncludedByFilter) ? "无匹配的已勾选信号，请调整过滤条件" : "在左侧勾选信号，开始查看曲线", plot.Left + Math.Max(10, (plot.Width - 280) / 2), plot.Top + plot.Height / 2 - 7, Muted, 13);

        string Outside(double time) => time < bounds.XMin ? " ◀" : time > bounds.XMax ? " ▶" : "";
        Text(dc, $"Y1 {CursorTime:F6} s" + Outside(CursorTime), 10, 3, Blue, 10);
        if (SecondaryCursorTime is double measure)
        {
            Text(dc, $"Y2 {measure:F6} s" + Outside(measure), Math.Max(145, ActualWidth * .35), 3, Orange, 10);
            Text(dc, "Δt " + TimeAxis.FormatDelta(CursorTime, measure), Math.Max(280, ActualWidth * .7), 3, Orange, 10);
        }
        else Text(dc, "＋ Y2：显示第二条竖线及信号读数", 180, 3, Muted, 10);
        // Full readouts remain in the signal sidebar; this row also labels the
        // curve directly in stacked/floating charts and in exported images.
        double legendX = 10;
        dc.PushClip(new RectangleGeometry(new Rect(8, 20, Math.Max(1, ActualWidth - 16), 22)));
        foreach (var reading in CursorReadings)
        {
            if (legendX > ActualWidth - 20) break;
            string name = reading.Signal.Name.Length > 22 ? reading.Signal.Name[..19] + "…" : reading.Signal.Name;
            legendX += Text(dc, name + "  ", legendX, 22, reading.Signal.Color, 10);
            legendX += Text(dc, "Y1=" + reading.Y1, legendX, 22, Blue, 10);
            if (reading.Y2 != null) legendX += Text(dc, "  Y2=" + reading.Y2, legendX, 22, Orange, 10);
            legendX += 22;
        }
        dc.Pop();
    }
    private void DrawTimeCursor(DrawingContext dc, double time, Brush brush, string name, List<SignalItem> selected, bool secondary)
    {
        if (time < bounds.XMin || time > bounds.XMax)
        {
            Text(dc, time < bounds.XMin ? "◀ " + name : name + " ▶", time < bounds.XMin ? plot.Left + 4 : plot.Right - 32, plot.Top + (secondary ? 23 : 5), brush, 10);
            return;
        }
        double x = Map(time, bounds.YMin).X;
        bool overlap = SecondaryCursorTime.HasValue && Math.Abs(Map(SecondaryCursorTime.Value, bounds.YMin).X - Map(CursorTime, bounds.YMin).X) < 3;
        if (!secondary || !overlap) dc.DrawLine(new Pen(Brushes.Black, !secondary && overlap ? 6 : 4), new Point(x, plot.Top), new Point(x, plot.Bottom));
        dc.DrawLine(new Pen(brush, !secondary && overlap ? 4 : 2), new Point(x, plot.Top), new Point(x, plot.Bottom));
        var handle = new StreamGeometry();
        using (var c = handle.Open())
        {
            double top = plot.Top + (secondary ? 14 : 0);
            c.BeginFigure(new Point(x - 6, top), true, true);
            c.LineTo(new Point(x + 6, top), true, false); c.LineTo(new Point(x, top + 8), true, false);
        }
        dc.DrawGeometry(brush, null, handle);
        double labelX = Math.Clamp(x + 5, plot.Left + 3, Math.Max(plot.Left + 3, plot.Right - 22));
        Text(dc, name, labelX, plot.Top + (secondary ? 25 : 5), brush, 10);
        foreach (var signal in selected)
        {
            int i = signal.Series.IndexAt(time);
            if (i >= 0 && time <= signal.Series.Samples[^1].Time)
                dc.DrawEllipse(secondary ? brush : signal.Color, null, Map(time, signal.Series.Samples[i].Value), 3, 3);
        }
    }
}
