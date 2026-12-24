using System.Globalization;
using System.Windows;
using System.Windows.Media;
using MessageReader.Core;

namespace MessageReader.App;

public partial class MainWindow
{
    private void Measure_Click(object sender, RoutedEventArgs e)
    {
        Chart.ShowCursor = MeasureButton.IsChecked == true;
        if (!Chart.ShowCursor) Chart.SecondaryCursorTime = null;
        UpdateMeasurement();
        Chart.InvalidateVisual();
    }
    private void ToggleY2_Click(object sender, RoutedEventArgs e)
    {
        if (Chart.SecondaryCursorTime.HasValue) { Chart.SecondaryCursorTime = null; return; }
        if (recording == null) { StatusLabel.Text = "请先打开 ASC / BLF 日志，再启用 Y2 测量游标。"; return; }
        Chart.ShowCursor = true;
        MeasureButton.IsChecked = true;
        var range = Chart.GetBounds();
        if (Chart.CursorTime < range.XMin || Chart.CursorTime > range.XMax)
        {
            LocateCursors_Click(sender, e); range = Chart.GetBounds();
        }
        double offset = Math.Min(range.XMax - range.XMin, recording.Log.End - recording.Log.Start) * .2;
        double time = Chart.CursorTime + offset;
        if (time > Math.Min(range.XMax, recording.Log.End)) time = Chart.CursorTime - offset;
        Chart.SecondaryCursorTime = Math.Clamp(time, recording.Log.Start, recording.Log.End);
        if (signals.FirstOrDefault(s => s.Selected && s.IncludedByFilter) is { } selected) SignalList.ScrollIntoView(selected);
    }
    private void LocateCursors_Click(object sender, RoutedEventArgs e)
    {
        if (recording == null || navigation == null) return;
        var range = Chart.GetBounds();
        double first = Chart.CursorTime, second = Chart.SecondaryCursorTime ?? first;
        double span = Math.Max(Math.Max(range.XMax - range.XMin, Math.Abs(second - first) * 1.25), TimeAxis.MinimumStepSeconds);
        double center = first + (second - first) / 2;
        StopPlayback(); navigation.SetView(center - span / 2, center + span / 2);
        ApplySharedViewport();
        StatusLabel.Text = "已定位 Y1/Y2 竖线 · 游标时间和测量值保持不变";
    }
    private void UpdateMeasurement()
    {
        bool enabled = Chart.SecondaryCursorTime.HasValue;
        foreach (var signal in signals)
        {
            signal.ShowReadout = Chart.ShowCursor;
            signal.Current = signal.ReadAt(Chart.CursorTime);
            signal.SecondaryCurrent = enabled ? signal.ReadAt(Chart.SecondaryCursorTime!.Value) : "—";
            signal.Difference = enabled ? CursorReadout.Delta(signal.Series, Chart.CursorTime - signal.OffsetX, Chart.SecondaryCursorTime!.Value - signal.OffsetX) : "—";
            signal.HasSecondaryCursor = enabled;
        }
        Y2Button.Background = enabled ? new SolidColorBrush(Color.FromRgb(83, 55, 31)) : Brushes.Transparent;
        ChartHint.Visibility = enabled ? Visibility.Collapsed : Visibility.Visible;
        MeasurementLabel.Text = enabled ? $"Y1 {Chart.CursorTime:F6} s  |  Y2 {Chart.SecondaryCursorTime!.Value:F6} s  |  Δt {TimeAxis.FormatDelta(Chart.CursorTime, Chart.SecondaryCursorTime.Value)}" : "";
        MeasurementLabel.ToolTip = enabled
            ? $"拖动蓝色 Y1 / 橙色 Y2 实线测量；信号栏显示各信号的 Y1/Y2 值。\nY1 = {Chart.CursorTime.ToString("F9", CultureInfo.InvariantCulture)} s\nY2 = {Chart.SecondaryCursorTime!.Value.ToString("F9", CultureInfo.InvariantCulture)} s\nΔt = |Y2 − Y1| = {TimeAxis.FormatDelta(Chart.CursorTime, Chart.SecondaryCursorTime.Value)}\n游标重合时按住 Alt 可优先拖动 Y2。竖线在视图外时点击十字定位图标。"
            : "点击橙色双游标图标添加 Y2。";
    }
}
