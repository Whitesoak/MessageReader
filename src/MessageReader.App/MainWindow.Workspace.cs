using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using MessageReader.Core;

namespace MessageReader.App;

// Version 2.0.0 saved these numbers in session.json. They are independent of tab order.
public enum WorkspaceView { Combined = 0, Trace = 1, Graphic = 2 }

public partial class MainWindow
{
    private GridLength traceSize, graphicSize;
    private bool combinedView = true;
    private WorkspaceView ActiveView
    {
        get => ViewPicker.SelectedValue is WorkspaceView view ? view : WorkspaceView.Combined;
        set => ViewPicker.SelectedValue = value;
    }

    private void ViewPicker_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (GraphicPanel == null || ViewPicker.SelectedIndex < 0) return;
        bool showTrace = ActiveView != WorkspaceView.Graphic;
        bool showGraphic = ActiveView != WorkspaceView.Trace;
        UpdateViewMarker();
        AxisPopup.IsOpen = false;
        if (combinedView) { traceSize = TraceRowHeight.Height; graphicSize = GraphicRowHeight.Height; }
        combinedView = showTrace && showGraphic;
        TracePanel.Visibility = showTrace ? Visibility.Visible : Visibility.Collapsed;
        UpdateFilterMenu();
        GraphicPanel.Visibility = showGraphic ? Visibility.Visible : Visibility.Collapsed;
        PaneSplitter.Visibility = combinedView ? Visibility.Visible : Visibility.Collapsed;
        DividerRow.Height = new GridLength(combinedView ? 13 : 0);
        TraceRowHeight.MinHeight = showTrace ? 190 : 0;
        GraphicRowHeight.MinHeight = showGraphic ? 200 : 0;
        var full = new GridLength(1, GridUnitType.Star);
        TraceRowHeight.Height = combinedView ? traceSize : showTrace ? full : new GridLength(0);
        GraphicRowHeight.Height = combinedView ? graphicSize : showGraphic ? full : new GridLength(0);
        Chart.SetWindowsVisible(showGraphic);
        if (showTrace) Reveal(TracePanel);
        if (showGraphic) Reveal(GraphicPanel);
    }

    private void SignalCheck_Click(object sender, RoutedEventArgs e)
    {
        if (sender is CheckBox { DataContext: SignalItem item }) SignalList.SelectedItem = item;
    }

    private List<SignalItem> MarkedSignals()
    {
        var marked = SignalList.SelectedItems.OfType<SignalItem>().Where(s => s.Selected && s.IncludedByFilter).ToList();
        if (marked.Count == 0) StatusLabel.Text = "请先勾选信号，再单击信号名称选中曲线。可用 Ctrl 多选。";
        return marked;
    }

    private void ShowToolMenu_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { ContextMenu: { } menu } button) return;
        menu.PlacementTarget = button;
        menu.Placement = PlacementMode.Bottom;
        menu.IsOpen = true;
    }

    private void BoxZoom_Click(object sender, RoutedEventArgs e)
    {
        Chart.DragZoom = BoxZoom.IsChecked == true;
        Chart.InvalidateVisual();
        ChartHint.Text = Chart.DragZoom ? "框选放大  ·  拖出矩形选择范围  ·  Esc 退出" : "拖动平移  ·  滚轮缩放 X  ·  Shift + 滚轮缩放 Y";
    }

    private void SampleToggle_Click(object sender, RoutedEventArgs e)
    {
        Chart.ShowSamples = SampleToggle.IsChecked == true;
        Chart.InvalidateVisual();
    }

    private void MoveSignal_Click(object sender, RoutedEventArgs e)
    {
        var marked = MarkedSignals();
        if (marked.Count == 0 || navigation == null) return;
        var direction = ((FrameworkElement)sender).Tag as string;
        foreach (var item in marked)
        {
            var range = Chart.ChartFor(item).GetBounds();
            double dx = (range.XMax - range.XMin) * .05, dy = (range.YMax - range.YMin) * .05;
            // Lock the viewport before shifting a curve so that auto-fit cannot cancel the shift.
            if (direction is "Up" or "Down" or "Left" or "Right")
                Chart.ChartFor(item).RequestView(range, ChartChange.ValueAxis);
            switch (direction)
            {
                case "Down": item.OffsetY -= dy; break;
                case "Up": item.OffsetY += dy; break;
                case "Left": item.OffsetX -= dx; break;
                case "Right": item.OffsetX += dx; break;
                default: item.ResetOffsets(); break;
            }
        }
        Chart.InvalidateVisual();
        UpdateMeasurement();
        StatusLabel.Text = $"已调整 {marked.Count} 条曲线的显示位置 · 读数保留原始物理值 · Home 复位";
    }

    private void ScrollChart_Click(object sender, RoutedEventArgs e)
    {
        if (navigation == null) return;
        string? action = ((FrameworkElement)sender).Tag as string;
        if (action is "Up" or "Down")
        {
            foreach (var chart in Chart.VisibleCharts)
            {
                var bounds = chart.GetBounds();
                double delta = (bounds.YMax - bounds.YMin) * (action == "Up" ? .1 : -.1);
                chart.RequestView(bounds with { YMin = bounds.YMin + delta, YMax = bounds.YMax + delta }, ChartChange.ValueAxis);
            }
            return;
        }
        double span = navigation.ViewEnd - navigation.ViewStart;
        double low = action switch
        {
            "Start" => navigation.Start, "End" => navigation.End - span,
            "Left" => navigation.ViewStart - span * .1, _ => navigation.ViewStart + span * .1
        };
        StopPlayback();
        navigation.SetView(low, low + span);
        ApplySharedViewport();
    }

    private void FitRange_Click(object sender, RoutedEventArgs e)
    {
        if (navigation == null) return;
        string? action = ((FrameworkElement)sender).Tag as string;
        if (action == "Layers") { LayoutPicker.SelectedIndex = 1; Fit(); return; }
        if (action == "X") { navigation.Fit(); ApplySharedViewport(); return; }
        if (action == "Samples")
        {
            var chart = Chart.VisibleCharts.First();
            double width = chart.PlotArea.Width * System.Windows.Media.VisualTreeHelper.GetDpi(chart).DpiScaleX;
            double center = Chart.CursorTime;
            double radius = (navigation.ViewEnd - navigation.ViewStart) / 2;
            foreach (var item in signals.Where(s => s.Selected && s.IncludedByFilter && s.Series.Samples.Count > 0))
            {
                int index = Math.Max(0, item.Series.IndexAt(center - item.OffsetX));
                int neighbors = Math.Max(1, (int)(width / 6));
                var samples = item.Series.Samples;
                if (index >= neighbors) radius = Math.Min(radius, center - item.OffsetX - samples[index - neighbors].Time);
                if (index + neighbors < samples.Count) radius = Math.Min(radius, samples[index + neighbors].Time + item.OffsetX - center);
            }
            radius = Math.Max(TimeAxis.MinimumStepSeconds / 2, radius);
            navigation.SetView(center - radius, center + radius);
            SampleToggle.IsChecked = true; Chart.ShowSamples = true; ApplySharedViewport();
            return;
        }
        if (action == "Y") { Chart.FitY(); YMinInput.Clear(); YMaxInput.Clear(); return; }
        var marked = MarkedSignals().Where(s => s.Series.Samples.Count > 0).ToList();
        if (marked.Count == 0) return;
        if (action == "MarkedXY")
        {
            double first = marked.Min(s => s.Series.Samples[0].Time + s.OffsetX);
            double last = marked.Max(s => s.Series.Samples[^1].Time + s.OffsetX);
            navigation.SetView(first, Math.Max(first + TimeAxis.MinimumStepSeconds, last)); ApplySharedViewport();
        }
        if (Chart.Layout == ChartLayout.Overlay)
        {
            var fit = new SignalChart { Signals = marked, RecordStart = Chart.RecordStart, RecordEnd = Chart.RecordEnd, XMin = Chart.XMin, XMax = Chart.XMax };
            OnChartViewChanged(fit.GetBounds(), ChartChange.ValueAxis);
        }
        else foreach (var item in marked) Chart.SetSignalY(item.Series.Key, null, null);
    }
}
