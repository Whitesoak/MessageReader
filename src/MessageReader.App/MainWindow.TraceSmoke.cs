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
        Check(row.IsExpanded && container.DetailsVisibility == Visibility.Visible && container.ActualHeight > 29 && inline.ActualHeight > 50 && inline.Items.Count == row.Decoded.Count && inline.Items.Count > 0, $"Expanded Trace row has no visible decoded signals: row={container.ActualHeight}, grid={inline.ActualHeight}, items={inline.Items.Count}.");
        Check(inline.Columns.All(column => column.ActualWidth > 80), $"Inline Trace columns are too narrow: {string.Join(", ", inline.Columns.Select(column => column.ActualWidth))}.");
        Check(row.Decoded.All(signal => signal.Color != null), "Inline Trace signal colors are missing.");
        double oldHeight = Height;
        Height = 760; TraceRowHeight.Height = new GridLength(1.8, GridUnitType.Star); GraphicRowHeight.Height = new GridLength(.5, GridUnitType.Star); await Render();
        SaveScreenshot(Path.Combine(AppContext.BaseDirectory, "smoke-trace-merged.png"));
        var normalDecoded = row.Decoded;
        row.Decoded = Enumerable.Range(0, 30).Select(index => new DecodedRow($"test:{index}", $"LongSignal{index}", index.ToString(), Brushes.LightSteelBlue)).ToList();
        await Render();
        var scroller = Find<ScrollViewer>(inline) ?? throw new InvalidOperationException("Inline signal scroll viewer is missing.");
        Check(inline.ActualHeight <= 220.5 && scroller.ScrollableHeight > 0 && scroller.ComputedVerticalScrollBarVisibility == Visibility.Visible, "Long inline signal list did not get its own vertical scrollbar.");
        var inlineWheel = new MouseWheelEventArgs(Mouse.PrimaryDevice, Environment.TickCount, -120) { RoutedEvent = Mouse.PreviewMouseWheelEvent };
        inline.RaiseEvent(inlineWheel); await Render();
        Check(inlineWheel.Handled && Math.Abs(scroller.VerticalOffset - WheelPixelsPerNotch) < .5, $"Inline wheel did not scroll by {WheelPixelsPerNotch} pixels: {scroller.VerticalOffset}.");
        Check(inline.ToolTip == null && DecodedGrid.ToolTip == null, "Signal selection help bubble is still shown.");
        row.Decoded = normalDecoded; await Render();
        Height = oldHeight; TraceRowHeight.Height = new GridLength(.95, GridUnitType.Star); GraphicRowHeight.Height = new GridLength(1.25, GridUnitType.Star); await Render();
        string before = row.Decoded[0].Value;
        TraceExpandAll_Click(this, new RoutedEventArgs());
        Check(traceRows.All(item => item.IsExpanded), "Expand All did not open every visible message.");
        SetCursor(40); await Render();
        Check(traceRows.All(item => item.IsExpanded) && traceRows[0].Decoded[0].Value != before, "Expanded signal values did not refresh with Trace time.");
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
}
