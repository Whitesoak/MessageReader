using System.Windows;
using System.Windows.Input;
using MessageReader.Core;

namespace MessageReader.App;

public sealed partial class SignalChart
{
    private enum Region { None, Plot, TimeAxis, ValueAxis }
    private enum DragAction { None, Plot, TimeAxis, ValueAxis, FirstCursor, SecondCursor, Zoom }
    private Rect? zoomRect;
    private DragAction dragAction;
    private bool keyboardSecondaryCursor;
    private Region RegionAt(Point point)
    {
        if (point.X < 0 || point.Y < 0 || point.X > ActualWidth || point.Y > ActualHeight) return Region.None;
        if (plot.Contains(point)) return Region.Plot;
        if (point.X >= plot.Left && point.X <= plot.Right) return Region.TimeAxis;
        if (point.Y >= plot.Top && point.Y <= plot.Bottom) return Region.ValueAxis;
        return Region.None;
    }
    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        base.OnMouseWheel(e);
        if (WheelAt(e.GetPosition(this), e.Delta, Keyboard.Modifiers)) e.Handled = true;
    }
    internal bool WheelAt(Point point, int delta, ModifierKeys modifiers)
    {
        RefreshGeometry(); var region = RegionAt(point);
        if (region == Region.None || delta == 0) return false;
        bool yAxis = region == Region.ValueAxis || region == Region.Plot && modifiers.HasFlag(ModifierKeys.Shift);
        double ticks = Math.Clamp(delta / 120.0, -8, 8);
        ZoomAt(point, Math.Pow(.8, ticks), yAxis);
        return true;
    }
    internal void Zoom(double factor, bool yAxis)
    {
        if (!double.IsFinite(factor) || factor <= 0) return;
        RefreshGeometry();
        ZoomAt(new Point(plot.Left + plot.Width / 2, plot.Top + plot.Height / 2), factor, yAxis);
    }
    private void ZoomAt(Point point, double factor, bool yAxis)
    {
        if (yAxis)
        {
            double fraction = Math.Clamp((plot.Bottom - point.Y) / plot.Height, 0, 1);
            double pivot = bounds.YMin + fraction * (bounds.YMax - bounds.YMin);
            Emit(bounds with { YMin = pivot + (bounds.YMin - pivot) * factor, YMax = pivot + (bounds.YMax - pivot) * factor }, true);
        }
        else
        {
            double fraction = Math.Clamp((point.X - plot.Left) / plot.Width, 0, 1);
            double pivot = bounds.XMin + fraction * (bounds.XMax - bounds.XMin);
            if (ShowCursor && CursorTime >= bounds.XMin && CursorTime <= bounds.XMax)
            {
                pivot = CursorTime;
                fraction = (pivot - bounds.XMin) / (bounds.XMax - bounds.XMin);
            }
            double span = Math.Max(TimeAxis.MinimumStepSeconds, (bounds.XMax - bounds.XMin) * factor);
            if (span >= (RecordEnd - RecordStart) * (1 - 1e-12))
            {
                if (bounds.XMin != RecordStart || bounds.XMax != RecordEnd)
                    RequestView(bounds with { XMin = RecordStart, XMax = RecordEnd }, ChartChange.TimeZoom);
                return;
            }
            Emit(bounds with { XMin = pivot - fraction * span, XMax = pivot + (1 - fraction) * span }, false, zoom: true);
        }
    }
    private void Emit(ChartBounds next, bool y, bool zoom = false)
    {
        double low = y ? next.YMin : next.XMin, high = y ? next.YMax : next.XMax;
        if (!double.IsFinite(low) || !double.IsFinite(high) || !double.IsFinite(high - low) || high - low <= 1e-12) return;
        if (!y)
        {
            double span = high - low;
            if (span > RecordEnd - RecordStart + 1e-12) return;
            if (span >= RecordEnd - RecordStart) next = next with { XMin = RecordStart, XMax = RecordEnd };
            else
            {
                low = Math.Clamp(low, RecordStart, RecordEnd - span);
                next = next with { XMin = low, XMax = low + span };
            }
        }
        RequestView(next, y ? ChartChange.ValueAxis : zoom ? ChartChange.TimeZoom : ChartChange.TimePan);
    }
    private double CursorAt(Point point) => Math.Clamp(TimeAt(point.X), RecordStart, Math.Max(RecordStart, RecordEnd));
    internal bool MoveCursorByPixel(int direction)
    {
        if (!ShowCursor || direction is not (-1 or 1)) return false;
        RefreshGeometry();
        double pixelWidth = 1 / System.Windows.Media.VisualTreeHelper.GetDpi(this).DpiScaleX;
        double step = (bounds.XMax - bounds.XMin) * pixelWidth / plot.Width;
        bool secondary = keyboardSecondaryCursor && SecondaryCursorTime.HasValue;
        double current = secondary ? SecondaryCursorTime!.Value : CursorTime;
        double next = Math.Clamp(current + direction * step, RecordStart, RecordEnd);
        if (next == current) return true;
        if (secondary) SecondaryCursorChanged?.Invoke(next);
        else CursorChanged?.Invoke(next);
        return true;
    }
    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (Keyboard.Modifiers == ModifierKeys.None && e.Key is Key.Left or Key.Right && MoveCursorByPixel(e.Key == Key.Left ? -1 : 1))
            e.Handled = true;
        if (!e.Handled) base.OnKeyDown(e);
    }
    private DragAction CursorHit(Point point)
    {
        if (!ShowCursor) return DragAction.None;
        if (point.Y < plot.Top - 8 || point.Y > plot.Bottom + 3) return DragAction.None;
        double first = Math.Abs(point.X - Map(CursorTime, bounds.YMin).X);
        double second = SecondaryCursorTime.HasValue ? Math.Abs(point.X - Map(SecondaryCursorTime.Value, bounds.YMin).X) : double.PositiveInfinity;
        bool firstVisible = CursorTime >= bounds.XMin && CursorTime <= bounds.XMax;
        bool secondVisible = SecondaryCursorTime >= bounds.XMin && SecondaryCursorTime <= bounds.XMax;
        if (secondVisible && second <= 7 && firstVisible && first <= 7 && point.Y >= plot.Top + 14 && point.Y <= plot.Top + 23) return DragAction.SecondCursor;
        if (secondVisible && second <= 7 && (!firstVisible || second < first || Keyboard.Modifiers.HasFlag(ModifierKeys.Alt))) return DragAction.SecondCursor;
        return firstVisible && first <= 7 ? DragAction.FirstCursor : DragAction.None;
    }
    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e); Focus();
        if (e.ClickCount == 2) { EndDrag(); FitRequested?.Invoke(); e.Handled = true; return; }
        if (BeginDrag(e.GetPosition(this))) { CaptureMouse(); e.Handled = true; }
    }
    internal bool BeginDrag(Point point)
    {
        RefreshGeometry();
        var region = RegionAt(point); if (region == Region.None) return false;
        dragAction = DragZoom && region == Region.Plot ? DragAction.Zoom : CursorHit(point);
        if (!DragZoom && region == Region.Plot && SecondaryCursorTime.HasValue && Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
            dragAction = DragAction.SecondCursor;
        if (dragAction == DragAction.None) dragAction = region switch { Region.ValueAxis => DragAction.ValueAxis, Region.TimeAxis => DragAction.TimeAxis, _ => DragAction.Plot };
        if (dragAction == DragAction.SecondCursor) keyboardSecondaryCursor = true;
        else if (dragAction is DragAction.FirstCursor or DragAction.Plot) keyboardSecondaryCursor = false;
        pressed = point; dragBounds = bounds; moved = false; tip.IsOpen = false; return true;
    }
    internal void ContinueDrag(Point point, ModifierKeys modifiers)
    {
        if (pressed is not Point start) return;
        if (Math.Abs(point.X - start.X) > 3 || Math.Abs(point.Y - start.Y) > 3) moved = true;
        if (!moved) return;
        if (dragAction == DragAction.Zoom)
        {
            zoomRect = Rect.Intersect(plot, new Rect(start, point));
            InvalidateVisual();
            return;
        }
        if (dragAction == DragAction.FirstCursor) { CursorChanged?.Invoke(CursorAt(point)); return; }
        if (dragAction == DragAction.SecondCursor) { SecondaryCursorChanged?.Invoke(CursorAt(point)); return; }
        var current = GetBounds();
        if (dragAction is DragAction.ValueAxis or DragAction.Plot)
        {
            double dy = (point.Y - start.Y) / plot.Height * (dragBounds.YMax - dragBounds.YMin);
            double low = dragBounds.YMin + dy, high = dragBounds.YMax + dy;
            // Hold the original Y span even for horizontal plot drags, so automatic
            // fitting cannot move the curve vertically as the time range changes.
            if (low != current.YMin || high != current.YMax || dragAction == DragAction.Plot && (!YMin.HasValue || !YMax.HasValue))
                Emit(dragBounds with { YMin = low, YMax = high }, true);
        }
        if (dragAction is DragAction.TimeAxis or DragAction.Plot)
        {
            // No horizontal travel is possible at full extent. Subtracting dx from
            // both ends can otherwise shorten the span by one floating-point step.
            if (dragBounds.XMin == RecordStart && dragBounds.XMax == RecordEnd) return;
            double dx = (point.X - start.X) / plot.Width * (dragBounds.XMax - dragBounds.XMin);
            double low = dragBounds.XMin - dx, high = dragBounds.XMax - dx;
            // A purely vertical pan must not recenter the Trace time cursor.
            if (low != current.XMin || high != current.XMax) Emit(dragBounds with { XMin = low, XMax = high }, false);
        }
    }
    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e); var point = e.GetPosition(this);
        if (pressed != null && e.LeftButton == MouseButtonState.Pressed) { ContinueDrag(point, Keyboard.Modifiers); return; }
        RefreshGeometry(); var region = RegionAt(point);
        Cursor = DragZoom && region == Region.Plot ? Cursors.Cross : CursorHit(point) != DragAction.None || region == Region.TimeAxis ? Cursors.SizeWE : region == Region.ValueAxis ? Cursors.SizeNS : region == Region.Plot ? Cursors.SizeAll : Cursors.Arrow;
        if (region != Region.Plot) { tip.IsOpen = false; return; }
        double time = TimeAt(point.X);
        var values = Signals.Where(s => s.Selected && s.IncludedByFilter).Select(s =>
        {
            return $"{s.Name}: {s.ReadAt(time)}";
        }).Take(15);
        tip.Content = $"t = {time:F6} s\n" + (SecondaryCursorTime.HasValue ? $"Δt = {TimeAxis.FormatDelta(CursorTime, SecondaryCursorTime.Value)}\n" : "") + string.Join("\n", values);
        tip.PlacementTarget = this; tip.IsOpen = Signals.Any(s => s.Selected);
    }
    internal void EndDrag(Point? releasePoint = null)
    {
        if (DragZoom && dragAction == DragAction.Zoom && zoomRect is { Width: >= 4, Height: >= 4 } box)
        {
            double ValueAt(double y) => dragBounds.YMin + (plot.Bottom - y) / plot.Height * (dragBounds.YMax - dragBounds.YMin);
            double left = TimeAt(box.Left), right = TimeAt(box.Right);
            var range = new ChartBounds(left, right, ValueAt(box.Bottom), ValueAt(box.Top));
            Emit(range, true);
            if (right - left >= TimeAxis.MinimumStepSeconds) Emit(range, false, zoom: true);
        }
        if (zoomRect != null) { zoomRect = null; InvalidateVisual(); }
        if (pressed != null && releasePoint is Point point && !moved)
        {
            if (dragAction == DragAction.SecondCursor) SecondaryCursorChanged?.Invoke(CursorAt(point));
            else if (dragAction is DragAction.FirstCursor or DragAction.Plot) CursorChanged?.Invoke(CursorAt(point));
        }
        pressed = null; dragAction = DragAction.None; ReleaseMouseCapture();
    }
    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e); if (pressed != null) { EndDrag(e.GetPosition(this)); e.Handled = true; }
    }
    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e); pressed = null; dragAction = DragAction.None;
        if (zoomRect != null) { zoomRect = null; InvalidateVisual(); }
    }
}
