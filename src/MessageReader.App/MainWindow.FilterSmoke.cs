using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using MessageReader.Core;

namespace MessageReader.App;

public partial class MainWindow
{
    private bool signalFilterVerified;
    public async Task VerifySignalFilterAsync()
    {
        void Check(bool pass, string message) { if (!pass) throw new InvalidOperationException(message); }
        void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        async Task Render() { UpdateLayout(); await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ContextIdle); }
        int Listed() => signalView!.Cast<SignalItem>().Count();
        Check(Icon != null && AppLogo.Source != null, "Application icon was not loaded.");
        LayoutPicker.SelectedIndex = 0; ClearSignalFilter(); SignalSearch.Text = ""; await Render();
        void TogglePresets()
        {
            PresetToggle.IsChecked = !PresetToggle.IsChecked;
            PresetToggle.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        }
        Check(!FilterButton.IsVisible && MessageFilterMenu.Visibility == Visibility.Collapsed, "Message filter leaked outside the Trace controls.");
        TogglePresets(); await Render();
        Check(TraceExplorer.IsAncestorOf(FilterButton) && FilterButton.IsVisible && MessageFilterCount.Text == "全部",
            "First Trace funnel did not expose the message checklist.");
        int selected = signals.Count(s => s.Selected); double time = Chart.CursorTime;
        Click(FilterButton); await Render();
        Check(FilterPopup.IsOpen && FilterPopup.PlacementTarget == FilterButton && messageFilters.Count == 2 && messageFilters.All(m => m.Included), "All messages should initially be listed and checked.");
        Check(FilterPreviewLabel.Text.Contains("2 / 2"), "Message count is incorrect.");
        var battery = messageFilters.Single(m => m.Name == "BatteryStatus");
        var motor = messageFilters.Single(m => m.Name == "MotorStatus");
        // Exercise the actual checkbox and its two-way WPF binding.
        CheckBox? FindCheck(DependencyObject parent)
        {
            if (parent is CheckBox box) return box;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
                if (FindCheck(VisualTreeHelper.GetChild(parent, i)) is { } found) return found;
            return null;
        }
        FilterMessageList.ScrollIntoView(battery); await Render();
        var container = (ListBoxItem)FilterMessageList.ItemContainerGenerator.ContainerFromItem(battery);
        var checkbox = FindCheck(container) ?? throw new InvalidOperationException("Message checkbox was not rendered.");
        checkbox.SetCurrentValue(ToggleButton.IsCheckedProperty, false); await Render();
        Check(!battery.Included && HasMessageFilter && Listed() == 5, "Unchecking a message did not immediately hide all six of its signals.");
        Check(MessageFilterCount.Text == "1/2" && TraceModeLabel.Text.Contains("报文 1/2"), "Message count was missing from the current Trace mode.");
        Check(traceRows.Count == 1 && traceRows[0].Name == "MotorStatus" && DecodedGrid.Items.Count == 4, "Trace did not follow message exclusion.");
        Check(signals.Count(s => s.Selected) == selected && signals.All(s => !s.IncludedByFilter || s.Series.Message == "MotorStatus"), "Message exclusion lost selection or leaked signals.");
        Check(Chart.CursorTime == time && Chart.GetBounds().YMin < 0 && Chart.GetBounds().YMax < 2, "Filtering changed the cursor or auto fit retained hidden curves.");
        FilterMessageSearch.Text = "0x100"; await Render();
        Check(messageFilterView!.Cast<MessageFilterItem>().Single() == battery && Listed() == 5, "Message search should only narrow the checkbox list.");
        Click(ResetSignalFilterButton); Check(Listed() == 11 && messageFilters.All(m => m.Included), "Select all should include messages outside the search results.");
        Click(ExcludeAllMessagesButton); await Render();
        Check(Listed() == 0 && traceRows.Count == 0 && DecodedGrid.Items.Count == 0 && signals.Count(s => s.Selected) == selected, "Exclude all left stale Trace data or lost selected signals.");
        Click(ResetSignalFilterButton); FilterMessageSearch.Text = ""; motor.Included = false; await Render();
        Check(Listed() == 6 && traceRows.Count == 1 && traceRows[0].Name == "BatteryStatus" && DecodedGrid.Items.Count == 6, "Motor exclusion did not keep all Battery signals.");
        Check(FilterPopup.IsOpen, "Checkbox edits unexpectedly closed the popup.");
        Click(CloseFilterButton); Click(FilterButton); await Render();
        Check(!motor.Included && battery.Included, "Closing and reopening the popup lost exclusions.");
        Click(CloseFilterButton); TogglePresets(); await Render();
        Check(!FilterButton.IsVisible && TraceModeLabel.Text.Contains("报文 1/2"), "Closing the funnel hid the active filter status.");
        ActiveView = WorkspaceView.Graphic; await Render();
        Check(MessageFilterMenu.Visibility == Visibility.Visible, "No checklist access in Graphic-only view.");
        MessageFilterMenu.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent)); await Render();
        Check(FilterPopup.IsOpen && FilterPopup.PlacementTarget == MoreButton && !motor.Included, "Graphic did not reuse the global checklist.");
        Click(CloseFilterButton);
        ActiveView = WorkspaceView.Combined; await Render();

        ClearSignalFilter(); LayoutPicker.SelectedIndex = 2; await Render();
        var keptWindow = Chart.FloatingWindows.Single(w => w.Title.StartsWith("PackVoltage ·", StringComparison.Ordinal));
        messageFilters.Single(m => m.Name == "BatteryStatus").Included = false; await Render();
        Check(Chart.FloatingWindowCount == 0 && signals.Count(s => s.Selected) == selected, "Message filtering did not hide its floating windows while preserving selection.");
        ClearSignalFilter(); await Render();
        keptWindow = Chart.FloatingWindows.Single(w => w.Title.StartsWith("PackVoltage ·", StringComparison.Ordinal));
        messageFilters.Single(m => m.Name == "MotorStatus").Included = false; await Render();
        Check(Chart.FloatingWindowCount == selected && Chart.FloatingWindows.Contains(keptWindow), "Excluding another message recreated unrelated windows.");
        LayoutPicker.SelectedIndex = 0;
        messageFilters.Single(m => m.Name == "BatteryStatus").Included = false;
        AddSignals([signals.First(s => s.Name == "PackCurrent").Series.Key]);
        Check(!HasMessageFilter && Listed() == 11, "Dragging an excluded signal did not restore it.");
        messageFilters.Single(m => m.Name == "MotorStatus").Included = false;
        await OpenPaths(logPath, dbcPaths.Single());
        Check(HasMessageFilter && Listed() == 6 && !messageFilters.Single(m => m.Name == "MotorStatus").Included, "Reloading DBC lost excluded messages.");
        SetCursor(25.2); TogglePresets(); await Render();
        SaveScreenshot(Path.Combine(AppContext.BaseDirectory, "smoke-filter-applied.png"));
        Click(FilterButton); await Render();
        SaveVisual((FrameworkElement)FilterPopup.Child, Path.Combine(AppContext.BaseDirectory, "smoke-filter-panel.png"));
        ClearSignalFilter(); FilterPopup.IsOpen = false; TogglePresets();

        // Raw frames without DBC must also be listed; one ID spans CH 1 and CH 3.
        string sample = Path.Combine(AppContext.BaseDirectory, "samples");
        await LoadFiles(Path.Combine(sample, "formats.asc"), []);
        Check(messageFilters.Count == 3 && traceRows.Count == 4 && signals.Count == 0, "Undecoded log messages were omitted from the filter.");
        var fd = messageFilters.Single(m => m.Key == "123:False");
        Check(fd.Details.Contains("CH 1, 3"), "Merged message did not list all channels.");
        fd.Included = false;
        Check(traceRows.Count == 2 && traceRows.All(r => !r.Key.Contains(":123:")), "Message exclusion did not apply to every channel without DBC.");
        Check(MessageIdentity("1:123:True") != MessageIdentity("1:123:False"), "Standard and extended identities collided.");
        ClearSignalFilter(); await LoadFiles(null, [Path.Combine(sample, "demo.dbc")]);
        Check(MessageFilterMenu.Visibility == Visibility.Visible, "No checklist access for a standalone DBC.");
        Check(messageFilters.Count == 2 && messageFilters.All(m => m.Details.Contains("尚无日志帧")), "DBC-only message definitions were not listed.");
        messageFilters.Single(m => m.Name == "MotorStatus").Included = false;
        await OpenPaths(Path.Combine(sample, "demo.asc"), Path.Combine(sample, "demo.dbc"));
        Check(Listed() == 6 && traceRows.Count == 1, "DBC-only exclusions were not retained after opening a log.");
        ClearSignalFilter(); SelectDemoSignals(); SetCursor(25.2); await Render();
        Check(Listed() == 11 && traceRows.Count == 2, "Final filter reset failed.");
        signalFilterVerified = true;
    }
}
