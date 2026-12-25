using MessageReader.Core;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace MessageReader.App;

public partial class MainWindow
{
    internal async Task VerifyWorkspaceAsync()
    {
        static void Check(bool pass, string message) { if (!pass) throw new InvalidOperationException(message); }
        static void Click(ButtonBase button) => button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        static void Toggle(ToggleButton button) { button.IsChecked = button.IsChecked != true; Click(button); }
        async Task Render() { UpdateLayout(); await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ContextIdle); }
        string Screenshot(string name) => Path.Combine(AppContext.BaseDirectory, $"smoke-{name}.png");

        var oldSize = new Size(Width, Height);
        Width = 1160; Height = 820;
        Fit(); SetCursor(20);
        Toggle(DeltaToggle);
        Check(traceRows.All(r => r.Time == "0.050000"), "Fixed rows must use the preceding frame for the same ID.");
        Toggle(ChronoToggle);
        Check(traceRows.Count == PageSize && chronologicalFrames?.Count == 2402, "Missing events in chronological Trace.");
        Check(traceRows[0].Time == "0.048000" && traceRows[1].Time == "0.002000", "Relative time across the page boundary was lost.");
        await Render();
        TraceGrid.SelectedItem = traceRows[1]; await Render();
        Check(Chart.CursorTime == traceRows[1].Frame!.Time, $"Chronological selection did not seek: selected={TraceGrid.SelectedIndex}, cursor={Chart.CursorTime}, expected={traceRows[1].Frame!.Time}, refreshing={refreshingTrace}.");
        Toggle(PresetToggle);
        Toggle(RxOption);
        Check(traceRows.Count == 0 && signals.Any(s => s.Selected && s.IncludedByFilter), "Trace preset leaked to Graphic.");
        Toggle(RxOption);
        Toggle(AnalysisToggle);
        Check(AnalysisPanel.IsVisible && !PresetPanel.IsVisible, "Trace Explorer did not switch panels.");
        Toggle(PassOption);
        Check(chronologicalFrames?.Count == 2402, "Enabling an empty Pass filter removed the drag source.");
        var stop = new Button { Tag = "Stop" };
        var pass = new Button { Tag = "Pass" };
        AddTraceRule(stop, traceRows.First(r => r.Name == "BatteryStatus"));
        Check(traceRows.All(r => r.Name == "MotorStatus") && chronologicalFrames?.Count == 1201, "Stop filter did not remove all matches.");
        AddTraceRule(pass, traceRows[0]);
        Toggle(FilterActive);
        Check(chronologicalFrames?.Count == 2402, "Analysis filter bypass did not restore hidden events.");
        Toggle(StopOption); Toggle(FilterActive);
        Check(chronologicalFrames?.Count == 1201 && traceRows.All(r => r.Name == "MotorStatus"), "Pass filter did not isolate the message.");
        Click(ClearTraceButton);
        Check(traceRows.Count == 0 && recording!.Log.Frames.Count == 2402, "Clear changed the recording.");
        Click(RestoreTraceButton);
        ResetTraceFilters_Click(this, new RoutedEventArgs());
        Toggle(DeltaToggle); TraceLayoutPicker.SelectedIndex = 0;
        SetCursor(20); await Render();
        Check(TraceGrid.SelectedIndex == 288 && TraceGrid.ItemContainerGenerator.ContainerFromIndex(288) is DataGridRow { IsVisible: true },
            $"Chronological Trace did not bring 20 s into view. Selected {TraceGrid.SelectedIndex}, offset {ScrollViewerInside(TraceGrid)?.VerticalOffset}, expected {traceRows[288].Time}, cursor {Chart.CursorTime}.");
        SaveScreenshot(Screenshot("explorer"));
        var originalFrames = chronologicalFrames;
        chronologicalFrames = Enumerable.Repeat(recording!.Log.Frames[0], PageSize * 2 + 1).ToList();
        tracePage = -1; SetCursor(0);
        TracePage_Click(new Button { Tag = "-1" }, new RoutedEventArgs());
        Check(tracePage == 1 && TraceGrid.SelectedIndex == 0, "Equal timestamps made an earlier Trace page unreachable.");
        chronologicalFrames = originalFrames;
        tracePage = -1; SetCursor(20);
        Toggle(AnalysisToggle);
        Toggle(ChronoToggle); TraceLayoutPicker.SelectedIndex = 1;
        Check(traceRows.Count == 2 && traceRows[0].Time == "20.000000", "Fixed absolute time was not restored.");

        Toggle(MeasureButton);
        Check(!Chart.OverlayChart.ShowCursor && signals.All(s => !s.ShowReadout), "Measurement cursor was not hidden.");
        Click(Y2Button); Chart.SecondaryCursorTime = 40;
        var voltage = signals.Single(s => s.Name == "PackVoltage");
        Check(Chart.ShowCursor && voltage.Difference == "-1.64 V", "Difference cursors did not display the signed voltage delta.");
        ViewPicker.SelectedIndex = 1; await Render();
        Check(graphicsWindow?.IsVisible == true && Window.GetWindow(Chart) == graphicsWindow && TracePanel.IsVisible, "Separate Graphic window missing.");
        Timeline.Value = 21; await Render();
        Check(Chart.CursorTime == 21 && Chart.SecondaryCursorTime == 40, "Detached view lost its cursors.");
        SaveVisual(graphicsWindow!, Screenshot("detached"));
        graphicsWindow!.Close(); await Render();
        Check(ViewPicker.SelectedIndex == 0 && Window.GetWindow(Chart) == this && PaneSplitter.IsVisible, "Closing the Graphic window did not redock it.");
        ViewPicker.SelectedIndex = 2; await Render();
        Check(TracePanel.IsVisible && !GraphicPanel.IsVisible && GraphicRowHeight.ActualHeight == 0, "Trace-only mode left an empty pane.");
        ViewPicker.SelectedIndex = 3; await Render();
        Check(!TracePanel.IsVisible && GraphicPanel.IsVisible && TraceRowHeight.ActualHeight == 0, "Graphic-only mode left an empty pane.");
        SignalList.SelectedItem = voltage;
        double original = voltage.Series.Samples[0].Value;
        Click(MoveDown);
        Check(voltage.OffsetY < 0 && signals.Where(s => s != voltage).All(s => s.OffsetY == 0), "Curve move affected the wrong signal.");
        Check(voltage.Series.Samples[0].Value == original, "Curve move modified the source data.");
        Click(FitAllButton);
        Check(voltage.OffsetY == 0, "Fit did not reset display offsets.");
        var chart = Chart.OverlayChart;
        Toggle(BoxZoom);
        var area = chart.PlotArea;
        var start = new Point(area.Left + area.Width * .2, area.Top + area.Height * .2);
        var end = new Point(area.Left + area.Width * .6, area.Top + area.Height * .8);
        chart.BeginDrag(start); chart.ContinueDrag(end, ModifierKeys.None); chart.EndDrag(end);
        var zoom = chart.GetBounds();
        Check(Math.Abs(zoom.XMin - 12.0004) < 1e-6 && Math.Abs(zoom.XMax - 36.0012) < 1e-6, "Drag zoom did not map the selected time interval.");
        Toggle(BoxZoom); Click(ScrollRight);
        Check(chart.GetBounds().XMin > zoom.XMin && Chart.CursorTime == 21 && Chart.SecondaryCursorTime == 40, "Scrolling moved the measurement cursors.");
        ScrollChart_Click(new MenuItem { Tag = "End" }, new RoutedEventArgs());
        Check(Math.Abs(chart.GetBounds().XMax - recording!.Log.End) < 1e-6, "Scroll-to-end exceeded the recording.");
        Click(FitAllButton); Toggle(SampleToggle); await Render();
        SaveScreenshot(Screenshot("dense-grid"));
        Toggle(SampleToggle); Click(Y2Button);
        ViewPicker.SelectedIndex = 0;
        Width = oldSize.Width; Height = oldSize.Height; Fit(); SetCursor(25.2); await Render();
        VerifyPlotPixels();
    }

    private static void VerifyPlotPixels()
    {
        var samples = new List<Sample>();
        var series = new SignalSeries { Key = "test", Channel = 1, Name = "test", Message = "test", Unit = "", Samples = samples };
        var signal = new SignalItem { Series = series, Selected = true, Color = Brushes.Lime };
        var chart = new SignalChart { Signals = [signal], ShowCursor = false, RecordEnd = 10, YMin = -1, YMax = 1 };
        var size = new Size(640, 320);
        chart.Measure(size); chart.Arrange(new Rect(size)); chart.UpdateLayout();
        var plot = chart.PlotArea;
        bool HasSample(double time, double value)
        {
            chart.InvalidateVisual(); chart.UpdateLayout();
            var bitmap = new RenderTargetBitmap(640, 320, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(chart);
            var pixels = new byte[7 * 7 * 4];
            bitmap.CopyPixels(new Int32Rect((int)(plot.Left + plot.Width * time / 10) - 3, (int)(plot.Bottom - plot.Height * (value + 1) / 2) - 3, 7, 7), pixels, 28, 0);
            return Enumerable.Range(0, 49).Any(i => pixels[i * 4 + 1] > 120);
        }
        samples.Add(new Sample(3, .5));
        if (!HasSample(3, .5) || HasSample(4, .5)) throw new InvalidOperationException("Isolated sample was lost or extended past its end.");
        samples.Clear();
        for (int i = 0; i < 10000; i++)
            samples.Add(new Sample(i * .001, i == 5001 ? .85 : i == 5002 ? -.75 : 0));
        if (!HasSample(5, .85) || !HasSample(5, -.75)) throw new InvalidOperationException("Subpixel spikes were lost.");
    }
}
