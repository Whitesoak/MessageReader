using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace MessageReader.App;

public partial class MainWindow
{
    public async Task VerifyTraceLayoutAsync()
    {
        void Check(bool pass, string message) { if (!pass) throw new InvalidOperationException(message); }
        async Task Render() { UpdateLayout(); await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ContextIdle); }
        T? Find<T>(DependencyObject parent) where T : DependencyObject
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
            {
                var child = VisualTreeHelper.GetChild(parent, i);
                if (child is T found) return found;
                var nested = Find<T>(child); if (nested != null) return nested;
            }
            return null;
        }

        TraceLayoutPicker.SelectedIndex = 0;
        SetCursor(20); await Render();
        Check(isTraceMerged && Grid.GetColumnSpan(TraceGrid) == 3 && DecodedGrid.Visibility == Visibility.Collapsed && TraceSplitter.Visibility == Visibility.Collapsed, "Merged Trace did not occupy the full pane.");
        Check(TraceGrid.ContextMenu?.Items.OfType<MenuItem>().Select(item => item.Header?.ToString()).SequenceEqual(["Expand All", "Collapse All"]) == true, "Trace context menu is missing expand/collapse commands.");
        var row = traceRows[0];
        var container = (DataGridRow)TraceGrid.ItemContainerGenerator.ContainerFromItem(row);
        var toggle = Find<ToggleButton>(container) ?? throw new InvalidOperationException("Trace expand triangle was not rendered.");
        Check(toggle.ActualWidth > toggle.FontSize, "Trace expand target is too narrow.");
        toggle.IsChecked = true; toggle.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); await Render();
        container = (DataGridRow)TraceGrid.ItemContainerGenerator.ContainerFromItem(row);
        var inline = Find<DataGrid>(container) ?? throw new InvalidOperationException($"Expanded Trace signals were not rendered below the message: expanded={row.IsExpanded}, details={container.DetailsVisibility}, height={container.ActualHeight}, count={row.Decoded.Count}.");
        Check(row.IsExpanded && container.DetailsVisibility == Visibility.Visible && container.ActualHeight > 29 && inline.ActualHeight > 50 && inline.Items.Count == row.Decoded.Count && inline.Items.Count > 0,
            $"Expanded Trace row has no visible decoded signals: row={container.ActualHeight}, grid={inline.ActualHeight}, items={inline.Items.Count}, source={row.Decoded.Count}, frame={row.Time}, row={row.Key}, expanded={row.IsExpanded}, context={inline.DataContext == row}, toggle={toggle.DataContext == row}, time={Chart.CursorTime}.");
        Check(inline.Columns.All(column => column.ActualWidth > 80), $"Inline Trace columns are too narrow: {string.Join(", ", inline.Columns.Select(column => column.ActualWidth))}.");
        Check(row.Decoded.All(signal => signal.Color != null), "Inline Trace signal colors are missing.");
        double oldHeight = Height;
        Height = 760; TraceRowHeight.Height = new GridLength(1.8, GridUnitType.Star); GraphicRowHeight.Height = new GridLength(.5, GridUnitType.Star); await Render();
        SaveScreenshot(Path.Combine(AppContext.BaseDirectory, "smoke-trace-merged.png"));
        var normalDecoded = row.Decoded;
        row.Decoded = Enumerable.Range(0, 30).Select(index => new DecodedRow($"test:{index}", $"LongSignal{index}", index.ToString(), Brushes.LightSteelBlue)).ToList();
        await Render();
        var scroller = Find<ScrollViewer>(inline) ?? throw new InvalidOperationException("Inline signal scroll viewer is missing.");
        var outer = Find<ScrollViewer>(TraceGrid)!;
        Check(inline.ActualHeight >= 30 * 26 && scroller.ScrollableHeight == 0 && scroller.ComputedVerticalScrollBarVisibility != Visibility.Visible, "Long signal list is clipped or has its own scrollbar.");
        SaveScreenshot(Path.Combine(AppContext.BaseDirectory, "smoke-trace-long.png"));
        outer.ScrollToTop(); await Render();
        var inlineWheel = new MouseWheelEventArgs(Mouse.PrimaryDevice, Environment.TickCount, -120) { RoutedEvent = Mouse.PreviewMouseWheelEvent };
        inline.RaiseEvent(inlineWheel); await Render();
        Check(inlineWheel.Handled && Math.Abs(outer.VerticalOffset - WheelPixelsPerNotch) < .5 && scroller.VerticalOffset == 0, $"Wheel over signals must scroll the whole Trace: {outer.VerticalOffset}.");
        outer.ScrollToBottom(); await Render();
        Check(inline.ItemContainerGenerator.ContainerFromIndex(29) is DataGridRow last &&
            last.TranslatePoint(new Point(), TraceGrid).Y < TraceGrid.ActualHeight, "Last signal is not reachable through the outer scrollbar.");
        outer.ScrollToTop(); await Render();
        Check(inline.ToolTip == null && DecodedGrid.ToolTip == null, "Signal selection help bubble is still shown.");
        row.Decoded = normalDecoded; await Render();
        Height = oldHeight; TraceRowHeight.Height = new GridLength(.95, GridUnitType.Star); GraphicRowHeight.Height = new GridLength(1.25, GridUnitType.Star); await Render();
        string before = row.Decoded[0].Value;
        TraceExpandAll_Click(this, new RoutedEventArgs()); await Render();
        Check(traceRows.All(item => item.IsExpanded), "Expand All did not open every visible message.");
        var originalWidths = TraceGrid.Columns.Select(c => c.Width).ToArray();
        await VerifyTraceWidthsAsync(inline);
        outer.ScrollToVerticalOffset(65); outer.ScrollToHorizontalOffset(77); await Render();
        double vertical = outer.VerticalOffset, horizontal = outer.HorizontalOffset;
        Check(vertical > 20 && horizontal > 20, $"Trace did not reach the test offsets: {vertical}, {horizontal}");
        var selected = TraceGrid.SelectedItem;
        var detail = row.Decoded[0];
        SetCursor(40); await Render();
        Check(traceRows.All(item => item.IsExpanded) && traceRows[0].Decoded[0].Value != before, "Expanded signal values did not refresh with Trace time.");
        Check(outer.VerticalOffset == vertical && outer.HorizontalOffset == horizontal && traceRows[0] == row &&
            TraceGrid.SelectedItem == selected && traceRows[0].Decoded[0] == detail, "Y1 reset Trace scroll, selection or row identity.");
        Timeline.Value = 10; await Render();
        Check(outer.VerticalOffset == vertical && outer.HorizontalOffset == horizontal && row.Frame?.Time == 10, "Timeline reset merged Trace scroll.");
        outer.ScrollToTop(); outer.ScrollToLeftEnd();
        outer.ScrollToBottom(); await Render();
        var nextRow = (DataGridRow)TraceGrid.ItemContainerGenerator.ContainerFromItem(traceRows[1]);
        Check(Find<DataGrid>(nextRow) is { } nextGrid && Math.Abs(nextGrid.Columns[0].ActualWidth - defaultDetailWidth!.Value) < 1.5,
            "A signal divider out of view did not inherit the shared width.");
        outer.ScrollToTop();
        for (int i = 0; i < TraceGrid.Columns.Count; i++) TraceGrid.Columns[i].Width = originalWidths[i];
        defaultDetailWidth = null; detailWidths.Clear();
        foreach (var grid in detailGrids) ApplyDetailWidth(grid);
        await Render();
        TraceCollapseAll_Click(this, new RoutedEventArgs()); await Render();
        Check(traceRows.All(item => !item.IsExpanded), "Collapse All left a message open.");
        TraceLayoutPicker.SelectedIndex = 1; await Render();
        Check(!isTraceMerged && Grid.GetColumnSpan(TraceGrid) == 1 && DecodedGrid.Visibility == Visibility.Visible && DecodedGrid.Items.Count > 0, "Split Trace did not restore the right hand signal pane.");
        var signalScroller = Find<ScrollViewer>(SignalList) ?? throw new InvalidOperationException("Signal sidebar scroll viewer is missing.");
        signalScroller.ScrollToTop(); await Render();
        var signalWheel = new MouseWheelEventArgs(Mouse.PrimaryDevice, Environment.TickCount, -120) { RoutedEvent = Mouse.PreviewMouseWheelEvent };
        SignalList.RaiseEvent(signalWheel); await Render();
        Check(signalWheel.Handled && Math.Abs(signalScroller.VerticalOffset - WheelPixelsPerNotch) < .5, $"Mouse wheel did not scroll the signal sidebar by {WheelPixelsPerNotch} pixels: {signalScroller.VerticalOffset}.");
        SetCursor(25.2);
    }

    private async Task VerifyTraceWidthsAsync(DataGrid inline)
    {
        async Task Render() { UpdateLayout(); await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ContextIdle); }
        static void Check(bool pass, string message) { if (!pass) throw new InvalidOperationException(message); }
        static bool Near(double a, double b) => Math.Abs(a - b) < 1.5;
        static Thumb? Grip(DependencyObject node, DataGridColumn column)
        {
            if (node is Thumb { Name: "PART_RightHeaderGripper", TemplatedParent: DataGridColumnHeader h } thumb && h.Column == column) return thumb;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
                if (Grip(VisualTreeHelper.GetChild(node, i), column) is Thumb child) return child;
            return null;
        }
        void Resize(DataGrid grid, DataGridColumn column, bool ctrl, bool shift, double delta)
        {
            var thumb = Grip(grid, column) ?? throw new InvalidOperationException("Trace header gripper not found.");
            var saved = new byte[256];
            Check(GetKeyboardState(saved), "Cannot read keyboard state.");
            var keys = (byte[])saved.Clone();
            keys[0x10] = keys[0xA0] = (byte)(shift ? 128 : 0);
            keys[0x11] = keys[0xA2] = (byte)(ctrl ? 128 : 0);
            try
            {
                Check(SetKeyboardState(keys), "Cannot set key state.");
                var click = new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left) { RoutedEvent = Mouse.PreviewMouseDownEvent };
                thumb.RaiseEvent(click);
                Check(click.Handled && resizeTrace != null, $"Trace resize was not captured: {grid.Name} {ctrl} {shift} {click.ClickCount}");
                resizeTrace!(delta);
            }
            finally { TracePanel.ReleaseMouseCapture(); SetKeyboardState(saved); }
        }
        var source = TraceGrid.Columns[2];
        var start = TraceGrid.Columns.Select(c => c.ActualWidth).ToArray();
        Resize(TraceGrid, source, true, false, 22); await Render();
        Check(TraceGrid.Columns.Select((c, i) => Near(c.ActualWidth, start[i] + (i == 0 ? 0 : 22))).All(ok => ok), "Ctrl failed to preserve Trace column differences.");
        Resize(TraceGrid, source, true, true, 74); await Render();
        Check(TraceGrid.Columns.Skip(1).All(c => Near(c.ActualWidth, start[2] + 96)), "Ctrl+Shift did not equalize Trace columns.");
        double original = inline.Columns[0].ActualWidth;
        Resize(inline, inline.Columns[0], false, false, 40); await Render();
        Check(Near(inline.Columns[0].ActualWidth, original + 40), "Single signal divider did not move.");
        Resize(inline, inline.Columns[0], true, false, 15); await Render();
        Check(Near(inline.Columns[0].ActualWidth, original + 55) && Near(defaultDetailWidth ?? 0, original + 15), "Ctrl did not move all signal dividers.");
        Resize(inline, inline.Columns[0], true, true, -20); await Render();
        Check(detailWidths.Count == 0 && Near(defaultDetailWidth ?? 0, original + 35) &&
            detailGrids.All(g => Near(g.Columns[0].ActualWidth, original + 35)), "Ctrl+Shift did not align signal dividers.");
    }
}
