using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;

namespace MessageReader.App;

public partial class MainWindow
{
    private bool linkedUiVerified;
    public async Task VerifyLinkedUiAsync()
    {
        void Check(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
        async Task Render() { UpdateLayout(); await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ContextIdle); }
        DragEventArgs DropEvent(IDataObject data, UIElement target, RoutedEvent routedEvent)
        {
            var drop = (DragEventArgs)Activator.CreateInstance(typeof(DragEventArgs), BindingFlags.Instance | BindingFlags.NonPublic, null,
                [data, DragDropKeyStates.None, DragDropEffects.Copy, target, new Point()], null)!;
            drop.RoutedEvent = routedEvent; return drop;
        }
        async Task FileDrop(string[] files)
        {
            // Raise the real tunnelling WPF event from a TextBox to verify that
            // its built-in text drop handler cannot consume DBC / log file drops.
            var drop = DropEvent(new DataObject(DataFormats.FileDrop, files), TraceSearch, DragDrop.PreviewDropEvent);
            TraceSearch.RaiseEvent(drop); Check(drop.Handled, "Window did not intercept the file drop.");
            var timer = System.Diagnostics.Stopwatch.StartNew();
            while (loading != null && timer.Elapsed.TotalSeconds < 15) await Task.Delay(10);
            Check(loading == null, "File drop did not finish loading.");
        }
        Fit(); SelectDemoSignals();
        Check(Width <= 1160 && Height <= 760, "Compact initial window failed.");
        OnChartViewChanged(new ChartBounds(10, 20, -100, 100), ChartChange.TimePan);
        Check(Timeline.Value == 15 && Chart.GetBounds().XMin == 10, "Graphic to Trace linkage failed.");
        Timeline.Value = 40;
        Check(Chart.GetBounds().XMin == 35 && Chart.GetBounds().XMax == 45 && Chart.CursorTime == 40, "Trace to Graphic linkage failed.");

        LayoutPicker.SelectedIndex = 1; await Render();
        Check(Chart.IndividualChartCount == 3 && Chart.FloatingWindowCount == 0, "Stacked chart creation failed.");
        var charts = Chart.IndividualCharts;
        Check(charts.All(c => c.GetBounds().XMin == 35 && c.GetBounds().XMax == 45), "Stacked time ranges differ.");
        Check(charts.Select(c => c.GetBounds().YMax).Distinct().Count() == 3, "Stacked signal auto Y ranges are shared.");
        await VerifyLayerResizeAsync();
        string key = charts[0].Signals[0].Series.Key;
        Chart.SetSignalY(key, -100, 100);
        Check(charts[0].GetBounds().YMin == -100 && charts[1].YMin == null, "Per-signal Y adjustment leaked to another chart.");
        charts[1].RequestView(charts[1].GetBounds() with { XMin = 20, XMax = 30 }, ChartChange.TimePan);
        Check(Timeline.Value == 25 && charts.All(c => c.GetBounds().XMin == 20 && c.GetBounds().XMax == 30), "Layer pan did not synchronize all charts.");
        await Render(); SaveScreenshot(Path.Combine(AppContext.BaseDirectory, "smoke-stacked.png"));
        SaveVisual(Chart.CreateExportVisual(), Path.Combine(AppContext.BaseDirectory, "smoke-stacked-export.png"));

        LayoutPicker.SelectedIndex = 2; await Render();
        Check(Chart.FloatingWindowCount == 3 && Chart.IndividualChartCount == 3, "Independent signal windows missing.");
        var floating = Chart.IndividualCharts;
        floating[1].RequestView(floating[1].GetBounds() with { XMin = 2, XMax = 8 }, ChartChange.TimePan);
        Check(Timeline.Value == 5 && floating.All(c => c.GetBounds().XMin == 2 && c.GetBounds().XMax == 8), "Floating window X linkage failed.");
        floating[0].RequestView(floating[0].GetBounds() with { YMin = -25, YMax = 25 }, ChartChange.ValueAxis);
        Check(floating[0].YMin == -25 && floating[1].YMin == null, "Floating window Y independence failed.");
        var survivor = Chart.FloatingWindows[1]; survivor.Width = 585; double survivorWidth = survivor.Width;
        Chart.FloatingWindows[0].Close();
        Check(signals.Count(s => s.Selected) == 2 && Chart.FloatingWindowCount == 2, "Closing a floating window did not uncheck its signal.");
        Check(Chart.FloatingWindows.Contains(survivor) && Math.Abs(survivor.Width - survivorWidth) < 2, $"Remaining floating windows were recreated or resized: retained={Chart.FloatingWindows.Contains(survivor)} width={survivor.Width} expected={survivorWidth}.");
        var removed = signals.First(s => s.Series.Key == key); removed.Selected = true; await Render();
        Check(Chart.FloatingWindowCount == 3, "Rechecking a signal did not reopen its window.");
        SaveVisual(Chart.FloatingWindows[0], Path.Combine(AppContext.BaseDirectory, "smoke-window.png"));
        SaveVisual(Chart.CreateExportVisual(), Path.Combine(AppContext.BaseDirectory, "smoke-floating-export.png"));

        LayoutPicker.SelectedIndex = 0; await Render();
        Check(Chart.FloatingWindowCount == 0 && signals.Count(s => s.Selected) == 3, "Returning from floating mode changed selection.");
        foreach (var signal in signals) signal.Selected = false;
        var row = (DecodedRow)DecodedGrid.Items[0];
        var payload = new DataObject(ChartWorkspace.SignalDragFormat, new[] { row.Key });
        var signalDrop = DropEvent(payload, Chart, DragDrop.DropEvent);
        Chart.RaiseEvent(signalDrop); Check(signalDrop.Handled, "Graphic did not handle the routed Trace signal drop.");
        Chart.RaiseEvent(DropEvent(payload, Chart, DragDrop.DropEvent));
        Check(signals.Count(s => s.Selected) == 1 && signals.Single(s => s.Selected).Series.Key == row.Key, "Trace signal drop is missing or duplicates selection.");
        var added = signals.Single(s => s.Selected);
        SignalSearch.Text = "Counter";
        var next = signals.First(s => !s.Selected && s.Series.Message == added.Series.Message);
        HandleSignalDrop(new DataObject(ChartWorkspace.SignalDragFormat, new[] { next.Series.Key }));
        Check(SignalSearch.Text == "" && next.Selected, "Dropped signal was left hidden by search.");
        double oldGraphicHeight = GraphicRowHeight.ActualHeight;
        TraceRowHeight.Height = new GridLength(.25, GridUnitType.Star); GraphicRowHeight.Height = new GridLength(1.95, GridUnitType.Star); await Render();
        Check(GraphicRowHeight.ActualHeight > oldGraphicHeight && PaneSplitter.ActualHeight >= 10, "Trace / Graphic panel proportions did not change.");
        TraceRowHeight.Height = new GridLength(.95, GridUnitType.Star); GraphicRowHeight.Height = new GridLength(1.25, GridUnitType.Star);

        string sample = Path.Combine(AppContext.BaseDirectory, "samples");
        await FileDrop([Path.Combine(sample, "demo.blf"), Path.Combine(sample, "demo.dbc")]);
        Check(logPath!.EndsWith(".blf") && recording!.Log.Frames.Count == 2402 && signals.Count == 11, "BLF + DBC file drop failed.");
        await FileDrop([Path.Combine(sample, "demo.asc")]);
        Check(logPath!.EndsWith(".asc") && recording!.Log.Frames.Count == 2402 && signals.Count == 11, "ASC file drop failed.");
        var retainedLog = recording!.Log;
        await FileDrop([Path.Combine(sample, "demo.dbc")]);
        Check(ReferenceEquals(recording!.Log, retainedLog) && signals.Count == 11, "DBC-only drop did not retain the log.");
        foreach (var signal in signals) signal.Selected = false;
        SelectDemoSignals(); Fit(); SetCursor(25.2); await Render();
        linkedUiVerified = true;
    }

    private async Task VerifyLayerResizeAsync()
    {
        static void Check(bool pass, string message) { if (!pass) throw new InvalidOperationException(message); }
        async Task Render() { UpdateLayout(); await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ContextIdle); }
        var scroll = (ScrollViewer)Chart.Children[0];
        var stack = (StackPanel)scroll.Content;
        var panels = stack.Children.OfType<Border>().ToArray();
        var grips = stack.Children.OfType<Thumb>().ToArray();
        var charts = Chart.IndividualCharts;
        var ranges = charts.Select(c => c.GetBounds()).ToArray();
        double time = Chart.CursorTime;
        Check(grips.Length == 3 && panels.Length == 3, "Stacked layers have no resize grips.");
        void CheckHeights(params double[] expected)
        {
            Check(panels.Select((panel, i) => Math.Abs(panel.ActualHeight - expected[i]) < 1).All(ok => ok),
                $"Wrong stacked heights: {string.Join(", ", panels.Select(p => p.ActualHeight))}, expected {string.Join(", ", expected)}.");
        }
        double Begin(Thumb grip, bool ctrl = false, bool shift = false)
        {
            var saved = new byte[256];
            Check(GetKeyboardState(saved), "Cannot read keyboard state.");
            var keys = (byte[])saved.Clone();
            keys[0x10] = keys[0xA0] = (byte)(shift ? 128 : 0);
            keys[0x11] = keys[0xA2] = (byte)(ctrl ? 128 : 0);
            keys[0xA1] = keys[0xA3] = 0;
            try
            {
                Check(SetKeyboardState(keys), "Cannot set keyboard state.");
                var y = grip.TranslatePoint(new Point(), scroll).Y;
                grip.RaiseEvent(new DragStartedEventArgs(0, 2) { RoutedEvent = Thumb.DragStartedEvent });
                return y;
            }
            finally { SetKeyboardState(saved); }
        }
        async Task Drag(Thumb grip, double targetY)
        {
            var dy = targetY - grip.TranslatePoint(new Point(), scroll).Y;
            grip.RaiseEvent(new DragDeltaEventArgs(0, dy) { RoutedEvent = Thumb.DragDeltaEvent });
            await Render();
        }
        static void Finish(Thumb grip, bool canceled = false) =>
            grip.RaiseEvent(new DragCompletedEventArgs(0, 0, canceled) { RoutedEvent = Thumb.DragCompletedEvent });

        var middle = grips[1];
        scroll.ScrollToVerticalOffset(320); await Render();
        double y = Begin(middle);
        await Drag(middle, y + 30); Finish(middle);
        CheckHeights(205, 235, 205);
        y = Begin(middle, ctrl: true);
        await Drag(middle, y + 10);
        CheckHeights(215, 245, 215);
        await Drag(middle, y + 25); Finish(middle);
        CheckHeights(230, 260, 230);
        Check(Math.Abs(middle.TranslatePoint(new Point(), scroll).Y - y - 25) < 1.5, "The linked resize grip drifted from the mouse.");
        y = Begin(middle, ctrl: true, shift: true); await Render();
        CheckHeights(260, 260, 260);
        await Drag(middle, y - 30); Finish(middle);
        CheckHeights(230, 230, 230);
        var last = grips[2];
        scroll.ScrollToBottom(); await Render();
        y = Begin(last, ctrl: true);
        await Drag(last, y - 150);
        CheckHeights(140, 140, 140);
        await Drag(last, y - 10);
        CheckHeights(220, 220, 220);
        Finish(last, canceled: true); await Render();
        CheckHeights(230, 230, 230);
        Check(charts.Select(c => c.GetBounds()).SequenceEqual(ranges) && Chart.CursorTime == time,
            "Layer resizing moved the measurement time or changed chart axes.");
        scroll.ScrollToTop(); await Render();
        y = Begin(grips[0], ctrl: true);
        await Drag(grips[0], y - 25); Finish(grips[0]);
        CheckHeights(205, 205, 205);

        var oldSize = new Size(Width, Height);
        Width = 1240; Height = 870; ActiveView = WorkspaceView.Graphic;
        Fit(); SetCursor(21.389); await Render();
        y = Begin(grips[0], ctrl: true, shift: true);
        await Drag(grips[0], y - 20); Finish(grips[0]);
        CheckHeights(185, 185, 185);
        SaveScreenshot(Path.Combine(AppContext.BaseDirectory, "smoke-layer-heights.png"));
        ActiveView = WorkspaceView.Combined; Width = oldSize.Width; Height = oldSize.Height;
        OnChartViewChanged(ranges[0], ChartChange.TimeZoom); SetCursor(time);
        await Render();
        y = Begin(grips[0], ctrl: true);
        await Drag(grips[0], y + 20); Finish(grips[0]);
        CheckHeights(205, 205, 205);
    }
}
