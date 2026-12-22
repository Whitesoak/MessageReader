using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace MessageReader.App;

public partial class MainWindow
{
    private bool rangeSelectionVerified;
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetKeyboardState(byte[] state);
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetKeyboardState(byte[] state);

    public async Task VerifyRangeSelectionAsync()
    {
        void Check(bool pass, string message) { if (!pass) throw new InvalidOperationException(message); }
        async Task Render() { UpdateLayout(); await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ContextIdle); }
        T? Find<T>(DependencyObject parent) where T : DependencyObject
        {
            if (parent is T match) return match;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
                if (Find<T>(VisualTreeHelper.GetChild(parent, i)) is { } found) return found;
            return null;
        }
        void ClickRow(DecodedRow row, bool shift = false, bool control = false, bool releaseMouse = true)
        {
            DecodedGrid.ScrollIntoView(row, DecodedGrid.Columns[0]); UpdateLayout();
            var container = (DataGridRow)DecodedGrid.ItemContainerGenerator.ContainerFromItem(row);
            var cell = Find<DataGridCell>(container) ?? throw new InvalidOperationException("Decoded cell was not rendered.");
            var previous = new byte[256]; Check(GetKeyboardState(previous), "Cannot read thread keyboard state.");
            var state = (byte[])previous.Clone();
            state[0x10] = state[0xA0] = state[0xA1] = 0;
            state[0x11] = state[0xA2] = state[0xA3] = 0;
            if (shift) state[0x10] = state[0xA0] = 0x80;
            if (control) state[0x11] = state[0xA2] = 0x80;
            try
            {
                // Only changes this UI thread's key state; never injects desktop input.
                Check(SetKeyboardState(state), "Cannot set thread keyboard state.");
                Check(Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) == shift, "Shift state was not read by WPF.");
                var routes = releaseMouse
                    ? new[] { Mouse.PreviewMouseDownEvent, Mouse.MouseDownEvent, Mouse.PreviewMouseUpEvent, Mouse.MouseUpEvent }
                    : new[] { Mouse.PreviewMouseDownEvent, Mouse.MouseDownEvent };
                foreach (var route in routes)
                {
                    var click = new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left) { RoutedEvent = route };
                    typeof(MouseButtonEventArgs).GetProperty(nameof(MouseButtonEventArgs.ClickCount))!.GetSetMethod(true)!.Invoke(click, [1]);
                    cell.RaiseEvent(click);
                }
            }
            finally { SetKeyboardState(previous); }
        }
        LayoutPicker.SelectedIndex = 0; ClearSignalFilter(); Fit(); SetCursor(25.2); await Render();
        TraceGrid.SelectedItem = traceRows.First(r => r.Name == "BatteryStatus"); await Render();
        Check(DecodedGrid.SelectionMode == DataGridSelectionMode.Extended && DecodedGrid.SelectionUnit == DataGridSelectionUnit.FullRow, "Decoded grid does not permit extended full-row selection.");
        var rows = DecodedGrid.Items.Cast<DecodedRow>().ToArray();
        Check(rows.Length == 6, "Decoded selection fixture has incorrect row count.");
        ClickRow(rows[1]);
        Check(DecodedGrid.SelectedItems.Count == 1 && DecodedGrid.SelectedItems.Contains(rows[1]), "Plain click should establish one selection anchor.");
        ClickRow(rows[4], shift: true);
        Check(DecodedGrid.SelectedItems.Count == 4 && rows.Skip(1).Take(4).All(DecodedGrid.SelectedItems.Contains), "Shift+click should select the inclusive anchor-to-end range.");
        ClickRow(rows[2], shift: true);
        Check(DecodedGrid.SelectedItems.Count == 2 && rows.Skip(1).Take(2).All(DecodedGrid.SelectedItems.Contains), "Shift range should shrink relative to the original anchor.");
        ClickRow(rows[4]); ClickRow(rows[1], shift: true);
        Check(DecodedGrid.SelectedItems.Count == 4 && rows.Skip(1).Take(4).All(DecodedGrid.SelectedItems.Contains), "Reverse Shift selection should include both endpoints.");
        ClickRow(rows[5], control: true);
        Check(DecodedGrid.SelectedItems.Count == 5 && DecodedGrid.SelectedItems.Contains(rows[5]), "Ctrl+click should add a single row.");
        ClickRow(rows[5], control: true);
        Check(DecodedGrid.SelectedItems.Count == 4 && !DecodedGrid.SelectedItems.Contains(rows[5]), "Ctrl+click should toggle one row off.");
        var expected = rows.Skip(1).Take(4).Select(r => r.Key).ToArray();
        Check(GetTraceDragKeys(DecodedGrid, rows[2]).SequenceEqual(expected), "Dragging a selected row should include the complete group in display order.");
        Check(GetTraceDragKeys(DecodedGrid, rows[0]).SequenceEqual(new[] { rows[0].Key }), "Dragging an unselected row should not include an old group.");
        double originalHeight = Height;
        Height = 760; TraceRowHeight.Height = new GridLength(2, GridUnitType.Star); GraphicRowHeight.Height = new GridLength(.5, GridUnitType.Star);
        DecodedGrid.ScrollIntoView(rows[0]); await Render();
        Check(DecodedGrid.SelectedItems.Count == 4 && rows.Skip(1).Take(4).All(DecodedGrid.SelectedItems.Contains), "Selected range was lost after rendering.");
        SaveScreenshot(Path.Combine(AppContext.BaseDirectory, "smoke-range-selection.png"));
        ClickRow(rows[2], releaseMouse: false);
        Check(dragSignalKeys.SequenceEqual(expected), "Mouse-down collapsed the group before its drag payload was captured.");
        var keys = dragSignalKeys.ToArray();
        Mouse.Capture(null);
        foreach (var signal in signals) signal.Selected = false;
        HandleSignalDrop(new DataObject(ChartWorkspace.SignalDragFormat, keys));
        Check(signals.Where(s => s.Selected).Select(s => s.Series.Key).ToHashSet().SetEquals(expected), "Dropping a selected range did not add exactly those signals.");
        HandleSignalDrop(new DataObject(ChartWorkspace.SignalDragFormat, keys));
        Check(signals.Count(s => s.Selected) == expected.Length, "Dropping a range twice duplicated signals.");
        dragItem = null; dragSignalKeys = [];
        foreach (var signal in signals) signal.Selected = false;
        Height = originalHeight; TraceRowHeight.Height = new GridLength(.95, GridUnitType.Star); GraphicRowHeight.Height = new GridLength(1.25, GridUnitType.Star);
        SelectDemoSignals(); Fit(); SetCursor(25.2); await Render(); rangeSelectionVerified = true;
    }
}
