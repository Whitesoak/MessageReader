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
    private sealed class RepeatedFrames(CanFrame frame, int count) : IReadOnlyList<CanFrame>
    {
        public int Reads { get; private set; }
        public int Count => count;
        public CanFrame this[int index]
        {
            get
            {
                if ((uint)index >= Count) throw new ArgumentOutOfRangeException(nameof(index));
                if (++Reads > 10000) throw new InvalidOperationException("Trace enumerated the recording.");
                return frame;
            }
        }
        public IEnumerator<CanFrame> GetEnumerator() => Enumerable.Repeat(frame, Count).GetEnumerator();
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }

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
        Check(TraceModeLabel.IsVisible && TraceModeLabel.Text == "固定行 · 绝对时间", "Fixed mode status is missing.");
        Toggle(DeltaToggle);
        Check(TraceModeLabel.Text == "固定行 · 相对时间", "Relative time status was not updated.");
        Check(traceRows.All(r => r.Time == "0.050000"), "Fixed rows must use the preceding frame for the same ID.");
        Toggle(ChronoToggle);
        Check(TraceModeLabel.Text == "逐帧 · 相对时间", "Chronological mode status was not updated.");
        void DragTo(double index) => TraceScroll_Scroll(TraceScroll, new ScrollEventArgs(ScrollEventType.ThumbTrack, index));
        TraceRow Event(int index) => chronologicalRows!.At(index) ?? throw new InvalidOperationException($"Frame {index} is not in buffer {chronologicalRows!.Start}.");
        bool Realized(int index) => TraceGrid.ItemContainerGenerator.ContainerFromItem(Event(index)) is DataGridRow { IsVisible: true };
        await Render();
        Check(chronologicalRows?.Count == 2402 && TraceScroll.IsVisible, "Missing events in chronological Trace.");
        DragTo(511); await Render();
        Check(Event(512).Time == "0.048000" && Event(513).Time == "0.002000", "Relative time was lost.");
        Check(Realized(512), $"Continuous scroll skipped a frame at {TraceScroll.Value}.");
        TraceGrid.SelectedItem = Event(513); await Render();
        Check(Chart.CursorTime == Event(513).Frame!.Time, "Chronological selection did not seek.");
        Toggle(PresetToggle);
        Toggle(RxOption);
        Check(TraceModeLabel.Text.EndsWith("仅 Tx"), "Trace direction restriction not reflected in the toolbar.");
        Check(TraceGrid.Items.Count == 0 && signals.Any(s => s.Selected && s.IncludedByFilter), "Trace preset leaked to Graphic.");
        Toggle(RxOption);
        Toggle(AnalysisToggle);
        Check(AnalysisPanel.IsVisible && !PresetPanel.IsVisible, "Trace Explorer did not switch panels.");
        Toggle(PassOption);
        Check(chronologicalRows?.Count == 2402, "Enabling an empty Pass filter removed the drag source.");
        var stop = new Button { Tag = "Stop" };
        var pass = new Button { Tag = "Pass" };
        AddTraceRule(stop, chronologicalRows!.Rows.First(r => r.Name == "BatteryStatus"));
        Check(chronologicalRows?.Count == 1201 && chronologicalRows!.Rows[0].Name == "MotorStatus" && chronologicalRows.Rows[^1].Name == "MotorStatus", "Stop filter did not remove all matches.");
        AddTraceRule(pass, chronologicalRows!.Rows[0]);
        Check(TraceModeLabel.Text.EndsWith("Stop 1 · Pass 1"), "Active analysis rules are missing.");
        Toggle(FilterActive);
        Check(TraceModeLabel.Text == "逐帧 · 相对时间 · 分析过滤已旁路", "Inactive rules should not appear as live filters.");
        Check(chronologicalRows?.Count == 2402, "Analysis filter bypass did not restore hidden events.");
        Toggle(StopOption); Toggle(FilterActive);
        Check(chronologicalRows?.Count == 1201 && chronologicalRows!.Rows[0].Name == "MotorStatus", "Pass filter did not isolate the message.");
        Click(ClearTraceButton);
        Check(TraceGrid.Items.Count == 0 && recording!.Log.Frames.Count == 2402, "Clear changed the recording.");
        Click(RestoreTraceButton);
        ResetTraceFilters_Click(this, new RoutedEventArgs());
        Toggle(DeltaToggle); TraceLayoutPicker.SelectedIndex = 0;
        Check(TraceModeLabel.Text == "逐帧 · 绝对时间", "Filter reset left stale status text.");
        SetCursor(20); await Render();
        Check(TraceGrid.SelectedItem == Event(800) && Realized(800),
            $"Chronological Trace did not bring 20 s into view. Selected {TraceGrid.SelectedIndex}, cursor {Chart.CursorTime}.");
        SaveScreenshot(Screenshot("explorer"));
        var repeated = new RepeatedFrames(recording!.Log.Frames[0], 1_000_000);
        chronologicalRows = new ChronologicalRows(this, repeated, false);
        SetCursor(0); await Render();
        Check(TraceGrid.SelectedItem == Event(repeated.Count - 1) && Realized(repeated.Count - 1),
            "Trace could not seek to the last row of a long recording.");
        DragTo(123455); await Render();
        TraceGrid.SelectedItem = Event(123456); await Render();
        Check(TraceGrid.SelectedItem == Event(123456) && Chart.CursorTime == 0 && Realized(123456) && repeated.Reads < 1000,
            $"Equal timestamps or excessive frame reads ({repeated.Reads}) during scrolling.");
        var viewer = ScrollViewerInside(TraceGrid)!;
        var oldStart = chronologicalRows.Start;
        viewer.ScrollToVerticalOffset(viewer.ScrollableHeight * .9); await Render(); await Render();
        Check(chronologicalRows.Start > oldStart && TraceScroll.Value > oldStart + 210 && TraceScroll.Value < oldStart + 240,
            $"Downward scroll jumped at the buffer edge: {oldStart} to {chronologicalRows.Start}, position {TraceScroll.Value}.");
        oldStart = chronologicalRows.Start;
        viewer.ScrollToVerticalOffset(viewer.ScrollableHeight * .1); await Render(); await Render();
        Check(chronologicalRows.Start < oldStart && TraceScroll.Value > oldStart + 15 && TraceScroll.Value < oldStart + 35,
            $"Upward scroll jumped at the buffer edge: {oldStart} to {chronologicalRows.Start}, position {TraceScroll.Value}.");
        TraceExpandAll_Click(this, new RoutedEventArgs());
        DragTo(999);
        Check(Event(999).IsExpanded && Event(999).Decoded.Count > 0, "Unseen rows did not inherit Expand All.");
        TraceCollapseAll_Click(this, new RoutedEventArgs());
        Check(!Event(999).IsExpanded, "Virtual rows were not collapsed.");
        chronologicalRows = null; SetCursor(20);
        Toggle(AnalysisToggle);
        Toggle(ChronoToggle); TraceLayoutPicker.SelectedIndex = 1;
        Check(traceRows.Count == 2 && traceRows[0].Time == "20.000000", "Fixed absolute time was not restored.");

        Toggle(MeasureButton);
        Check(!Chart.OverlayChart.ShowCursor && signals.All(s => !s.ShowReadout), "Measurement cursor was not hidden.");
        Click(Y2Button); Chart.SecondaryCursorTime = 40;
        var voltage = signals.Single(s => s.Name == "PackVoltage");
        Check(Chart.ShowCursor && voltage.Difference == "-1.64 V", "Difference cursors did not display the signed voltage delta.");
        ViewPicker.SelectedIndex = 0; await Render();
        Check(ViewPicker.Items.Count == 3, "Unexpected workspace view.");
        Timeline.Value = 21; await Render();
        Check(Chart.CursorTime == 21 && Chart.SecondaryCursorTime == 40, "Trace-only view lost its cursors.");
        Check(TracePanel.IsVisible && !GraphicPanel.IsVisible && GraphicRowHeight.ActualHeight == 0, "Trace-only mode left an empty pane.");
        AddSignals([voltage.Series.Key]); await Render();
        Check(ActiveView == WorkspaceView.Combined && ViewPicker.SelectedIndex == 2 && TracePanel.IsVisible && GraphicPanel.IsVisible,
            "Adding a signal in Trace did not open the combined view.");
        ViewPicker.SelectedIndex = 1; await Render();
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
        ActiveView = WorkspaceView.Combined;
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
