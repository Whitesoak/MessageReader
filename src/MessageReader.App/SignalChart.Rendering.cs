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
        .Select(s => new ChartCursorReading(s, s.ReadAt(CursorTime), SecondaryCursorTime.HasValue ? s.ReadAt(SecondaryCursorTime.Value) : null)).ToList();
    private void RefreshGeometry()
    {
        double top = CompactHeader ? 30 : 42;
        plot = new Rect(58, top, Math.Max(1, ActualWidth - 90), Math.Max(1, ActualHeight - top - 32));
        bounds = GetBounds();
    }
    // Subdivide the labelled intervals, including the partial ones at both edges.
    // Work in local coordinates to avoid rounding errors with large timestamps.
    private void DrawGrid(DrawingContext dc, bool vertical, double step, double anchor)
    {
        double low = vertical ? bounds.XMin : bounds.YMin;
        double high = vertical ? bounds.XMax : bounds.YMax;
        double length = vertical ? plot.Width : plot.Height;
        double spacing = length * (step / (high - low));
        if (!double.IsFinite(spacing) || spacing <= 0) return;
        int parts = spacing >= 170 ? 5 : spacing >= 68 ? 2 : 1;
        var dpi = VisualTreeHelper.GetDpi(this);
        double scale = vertical ? dpi.DpiScaleX : dpi.DpiScaleY;
        var major = new Pen(MajorGrid, 1 / scale);
        var minor = new Pen(MinorGrid, 1 / scale);
        double origin = (anchor - low) / (high - low) * length;
        double increment = spacing / parts;
        int first = (int)Math.Ceiling(-origin / increment - 1e-7);
        for (int i = first; i < first + 2048; i++)
        {
            double p = origin + i * increment;
            if (p > length + 1e-6) break;
            double coordinate = vertical ? plot.Left + p : plot.Bottom - p;
            coordinate = (Math.Floor(coordinate * scale) + .5) / scale;
            Pen pen = i % parts == 0 ? major : minor;
            if (vertical) dc.DrawLine(pen, new Point(coordinate, plot.Top), new Point(coordinate, plot.Bottom));
            else dc.DrawLine(pen, new Point(plot.Left, coordinate), new Point(plot.Right, coordinate));
        }
    }
    // Keep one immutable drawing per visible plot. Cursor positions and measurement
    // readouts are painted separately and never change the sampled data layer.
    private DrawingGroup? waveform;
    private (ChartBounds Bounds, Rect Plot, DpiScale Dpi, bool ShowPoints) layerKey;
    private (SignalItem Item, double X, double Y, int Count)[] drawnSignals = [];
    internal int LayerBuilds { get; private set; }

    private void DrawWaveform(DrawingContext target, List<SignalItem> selected)
    {
        var key = (bounds, plot, VisualTreeHelper.GetDpi(this), ShowSamples);
        static (SignalItem, double, double, int) Stamp(SignalItem s) =>
            (s, s.OffsetX, s.OffsetY, s.Series.Samples.Count);
        if (waveform == null || !layerKey.Equals(key) || !drawnSignals.SequenceEqual(selected.Select(Stamp)))
        {
            var next = new DrawingGroup();
            using (var dc = next.Open())
            {
                DrawAxes(dc);
                dc.PushClip(new RectangleGeometry(plot));
                foreach (var signal in selected) DrawSeries(dc, signal);
                dc.Pop();
            }
            if (next.CanFreeze) next.Freeze();
            waveform = next;
            layerKey = key;
            drawnSignals = selected.Select(Stamp).ToArray();
            LayerBuilds++;
        }
        target.DrawDrawing(waveform);
    }

    private void DrawAxes(DrawingContext dc)
    {
        var axis = TimeAxis.Create(bounds.XMin, bounds.XMax, plot.Width);
        var values = ValueAxis.Create(bounds.YMin, bounds.YMax, plot.Height);
        DrawGrid(dc, true, axis.StepSeconds, axis.Ticks.Count > 0 ? axis.Ticks[0].Time : bounds.XMin);
        DrawGrid(dc, false, values.Step, values.Ticks.Count > 0 ? values.Ticks[0].Value : bounds.YMin);
        foreach (var tick in axis.Ticks)
        {
            double x = Map(tick.Time, bounds.YMin).X;
            Text(dc, tick.Label, x - tick.Label.Length * 2.8, plot.Bottom + 3, Muted);
        }
        foreach (var tick in values.Ticks)
        {
            double y = Map(bounds.XMin, tick.Value).Y;
            Text(dc, tick.Label, plot.Left - 10, y - 6, Muted, right: true);
        }
        Text(dc, axis.Title, plot.Right, ActualHeight - 14, Muted, 9, true);
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        dc.DrawRectangle(Surface, null, new Rect(RenderSize));
        RefreshGeometry();
        if (ActualWidth < 130 || ActualHeight < 80) return;
        var selected = Signals.Where(s => s.Selected && s.IncludedByFilter).ToList();
        DrawWaveform(dc, selected);
        dc.PushClip(new RectangleGeometry(plot));
        if (SecondaryCursorTime is double secondTime)
        {
            double left = Math.Max(plot.Left, Map(Math.Min(CursorTime, secondTime), bounds.YMin).X);
            double right = Math.Min(plot.Right, Map(Math.Max(CursorTime, secondTime), bounds.YMin).X);
            if (right > left) dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(15, 255, 180, 91)), null, new Rect(left, plot.Top, right - left, plot.Height));
        }
        if (ShowCursor) DrawTimeCursor(dc, CursorTime, Blue, "Y1", selected, false);
        if (SecondaryCursorTime is double y2) DrawTimeCursor(dc, y2, Orange, "Y2", selected, true);
        if (zoomRect is Rect zoom) dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(42, 88, 166, 255)), new Pen(Blue, 1), zoom);
        dc.Pop();
        if (PreviewVisible) Text(dc, "峰谷预览", 9, ActualHeight - 15, Muted, 10);
        if (selected.Count == 0) Text(dc, Signals.Any(s => !s.IncludedByFilter) ? "无匹配的已勾选信号，请调整过滤条件" : "在左侧勾选信号，开始查看曲线", plot.Left + Math.Max(10, (plot.Width - 280) / 2), plot.Top + plot.Height / 2 - 7, Muted, 13);

        string Outside(double time) => time < bounds.XMin ? " ◀" : time > bounds.XMax ? " ▶" : "";
        if (CompactHeader)
        {
            if (!ShowCursor) return;
            // The sidebar already lists every physical value. Leave only the
            // timestamps here, including when a marker is outside the viewport.
            double width = Math.Min(118, (ActualWidth - 12) / 2);
            double Center(double time) => Math.Clamp(Map(time, bounds.YMin).X, width / 2 + 3, ActualWidth - width / 2 - 3);
            double first = Center(CursorTime);
            double second = Center(SecondaryCursorTime ?? CursorTime);
            if (SecondaryCursorTime.HasValue && Math.Abs(first - second) < width + 4)
            {
                double mid = Math.Clamp((first + second) / 2, width + 5, ActualWidth - width - 5);
                double shift = (CursorTime <= SecondaryCursorTime.Value ? 1 : -1) * (width / 2 + 2);
                first = mid - shift; second = mid + shift;
            }
            void Tag(double center, string name, double time, Brush color)
            {
                double left = center - width / 2;
                dc.DrawRoundedRectangle(color, null, new Rect(left, 4, width, 20), 6, 6);
                string label = width < 108 ? name : $"{name} {time:F6} s";
                label += Outside(time);
                Text(dc, label, center - label.Length * 3.02, 7, Surface, 11);
            }
            Tag(first, "Y1", CursorTime, Blue);
            if (SecondaryCursorTime is double t2) Tag(second, "Y2", t2, Orange);
            return;
        }
        if (ShowCursor) Text(dc, $"Y1 {CursorTime:F6} s" + Outside(CursorTime), 10, 3, Blue, 10);
        if (SecondaryCursorTime is double measure)
        {
            Text(dc, $"Y2 {measure:F6} s" + Outside(measure), Math.Max(145, ActualWidth * .35), 3, Orange, 10);
            Text(dc, "Δt " + TimeAxis.FormatDelta(CursorTime, measure), Math.Max(280, ActualWidth * .7), 3, Orange, 10);
        }
        else if (ShowCursor) Text(dc, "双游标可测量 Δt 和 ΔY", 180, 3, Muted, 10);
        // Full readouts remain in the signal sidebar; this row also labels the
        // curve directly in stacked/floating charts and in exported images.
        double legendX = 10;
        dc.PushClip(new RectangleGeometry(new Rect(8, 20, Math.Max(1, ActualWidth - 16), 22)));
        foreach (var reading in CursorReadings)
        {
            if (legendX > ActualWidth - 20) break;
            string name = reading.Signal.Name.Length > 22 ? reading.Signal.Name[..19] + "…" : reading.Signal.Name;
            legendX += Text(dc, name + "  ", legendX, 22, reading.Signal.Color, 10);
            if (ShowCursor) legendX += Text(dc, "Y1=" + reading.Y1, legendX, 22, Blue, 10);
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
        // Leave a full blue pixel beside Y2 even when both fall between pixels.
        double thickness = !secondary && overlap ? 5.5 : 2;
        if (!secondary || !overlap) dc.DrawLine(new Pen(Surface, thickness + 2), new Point(x, plot.Top), new Point(x, plot.Bottom));
        dc.DrawLine(new Pen(brush, thickness), new Point(x, plot.Top), new Point(x, plot.Bottom));
        var handle = new StreamGeometry();
        using (var c = handle.Open())
        {
            double top = plot.Top + (secondary ? 14 : 0);
            c.BeginFigure(new Point(x - 6, top), true, true);
            c.LineTo(new Point(x + 6, top), true, false); c.LineTo(new Point(x, top + 8), true, false);
        }
        dc.DrawGeometry(brush, null, handle);
        double labelX = Math.Clamp(x + 5, plot.Left + 3, Math.Max(plot.Left + 3, plot.Right - 22));
        if (!CompactHeader) Text(dc, name, labelX, plot.Top + (secondary ? 25 : 5), brush, 10);
        foreach (var signal in selected)
        {
            double sampleTime = time - signal.OffsetX;
            int i = signal.Series.IndexAt(sampleTime);
            if (i >= 0 && sampleTime <= signal.Series.Samples[^1].Time)
                dc.DrawEllipse(signal.Color, new Pen(Surface, 1.2), Map(time, signal.Series.Samples[i].Value + signal.OffsetY), 3.8, 3.8);
        }
    }
}
