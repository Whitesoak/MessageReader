using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using MessageReader.Core;

namespace MessageReader.App;

public partial class MainWindow
{
    private TimeNavigation? navigation;
    private Point dragStart;
    private object? dragItem;
    private string[] dragSignalKeys = [];
    private sealed class DecodedRow(string key, string name, string value, Brush color) : System.ComponentModel.INotifyPropertyChanged
    {
        public string Key { get; } = key;
        public string Name { get; } = name;
        public Brush Color { get; } = color;
        public string Value { get; private set; } = value;
        public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;
        public void Update(string next)
        {
            if (Value == next) return;
            Value = next;
            PropertyChanged?.Invoke(this, new(nameof(Value)));
        }
    }


    private void ApplySharedViewport()
    {
        if (navigation == null) { ViewRangeLabel.Text = ""; return; }
        Chart.XMin = navigation.Minimum; Chart.XMax = navigation.Maximum;
        XMinInput.Text = navigation.Minimum.HasValue ? F(navigation.Minimum.Value) : "";
        XMaxInput.Text = navigation.Maximum.HasValue ? F(navigation.Maximum.Value) : "";
        string timeFormat = navigation.ViewEnd - navigation.ViewStart < .1 ? "F6" : "F3";
        ViewRangeLabel.Text = $"↔ X  {navigation.ViewStart.ToString(timeFormat, System.Globalization.CultureInfo.InvariantCulture)} — {navigation.ViewEnd.ToString(timeFormat, System.Globalization.CultureInfo.InvariantCulture)} s";
        Timeline.ToolTip = $"Trace / Graphic 同步 · 当前可见范围 {navigation.ViewStart:F6} — {navigation.ViewEnd:F6} s";
        Chart.InvalidateVisual();
    }
    private void OnChartViewChanged(ChartBounds range, ChartChange change)
    {
        if (change == ChartChange.ValueAxis)
        {
            Chart.YMin = range.YMin; Chart.YMax = range.YMax;
            YMinInput.Text = F(range.YMin); YMaxInput.Text = F(range.YMax); Chart.InvalidateVisual();
        }
        else
        {
            if (navigation == null) return;
            StopPlayback();
            bool follow = change == ChartChange.TimePan && !Chart.SecondaryCursorTime.HasValue;
            navigation.SetView(range.XMin, range.XMax, follow);
            ApplySharedViewport();
            if (follow && navigation.Cursor != Chart.CursorTime) SetCursor(navigation.Cursor);
        }
    }
    private void ZoomIn_Click(object sender, RoutedEventArgs e) => Chart.Zoom(.8);
    private void ZoomOut_Click(object sender, RoutedEventArgs e) => Chart.Zoom(1.25);
    private void LayoutPicker_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (Chart == null || LayoutPicker == null) return;
        Chart.Layout = (ChartLayout)Math.Max(0, LayoutPicker.SelectedIndex);
        Reveal(Chart);
        bool combined = Chart.Layout == ChartLayout.Overlay;
        AxisHelp.Text = combined ? "数值轴  /  Y" : "数值轴  /  在各图框单独调整";
        YMinInput.IsEnabled = YMaxInput.IsEnabled = combined;
        string hint = combined ? "Y 轴范围，留空自动" : "每个信号的 Y 轴在各自图框顶部调整";
        YMinInput.ToolTip = YMaxInput.ToolTip = hint;
        Chart.InvalidateVisual();
    }
    private void TraceDrag_MouseDown(object sender, MouseButtonEventArgs e)
    {
        dragStart = e.GetPosition(this);
        if (sender is DataGrid parent && e.OriginalSource is DependencyObject origin && FindDataGrid(origin) != parent) return;
        dragItem = sender is DataGrid grid && e.OriginalSource is DependencyObject source
            ? (ItemsControl.ContainerFromElement(grid, source) as DataGridRow)?.Item : null;
        // Snapshot the group before DataGrid processes a plain click on a selected
        // row. Some cells collapse the selection on mouse-down, before drag starts.
        dragSignalKeys = sender is DataGrid sourceGrid ? GetTraceDragKeys(sourceGrid, dragItem) : [];
    }
    private string[] GetTraceDragKeys(DataGrid grid, object? item) => item switch
    {
        DecodedRow row => grid.SelectedItems.Contains(row)
            ? grid.Items.OfType<DecodedRow>().Where(r => grid.SelectedItems.Contains(r)).Select(r => r.Key).ToArray()
            : [row.Key],
        TraceRow row => signals.Where(s => s.Series.Key.StartsWith(row.Key + ":", StringComparison.Ordinal)).Select(s => s.Series.Key).ToArray(),
        _ => []
    };
    private void TraceDrag_MouseUp(object sender, MouseButtonEventArgs e) { dragItem = null; dragSignalKeys = []; }
    private void TraceDrag_MouseMove(object sender, MouseEventArgs e)
    {
        if (sender is DataGrid parent && e.OriginalSource is DependencyObject origin && FindDataGrid(origin) != parent) return;
        if (e.LeftButton != MouseButtonState.Pressed || dragItem == null) return;
        // Leave Shift / Ctrl gestures to the grid's native range/toggle selection.
        if (sender == DecodedGrid && Keyboard.Modifiers != ModifierKeys.None) return;
        var p = e.GetPosition(this);
        if (Math.Abs(p.X - dragStart.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(p.Y - dragStart.Y) < SystemParameters.MinimumVerticalDragDistance) return;
        string[] keys = dragSignalKeys;
        if (sender == DecodedGrid && keys.Length > 1)
            foreach (var row in DecodedGrid.Items.OfType<DecodedRow>().Where(r => keys.Contains(r.Key)))
                if (!DecodedGrid.SelectedItems.Contains(row)) DecodedGrid.SelectedItems.Add(row);
        var data = new DataObject();
        if (dragItem is TraceRow message) data.SetData(MessageDragFormat, message);
        if (keys.Length > 0) data.SetData(ChartWorkspace.SignalDragFormat, keys);
        dragItem = null; dragSignalKeys = [];
        if (data.GetFormats().Length > 0) DragDrop.DoDragDrop((DependencyObject)sender, data, DragDropEffects.Copy);
    }
    private static DataGrid? FindDataGrid(DependencyObject source)
    {
        for (DependencyObject? node = source; node != null; node = VisualTreeHelper.GetParent(node))
            if (node is DataGrid grid) return grid;
        return null;
    }
    private void Graphic_DragOver(object sender, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(ChartWorkspace.SignalDragFormat)) return;
        e.Effects = DragDropEffects.Copy; e.Handled = true;
    }
    private void Graphic_Drop(object sender, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(ChartWorkspace.SignalDragFormat)) return;
        HandleSignalDrop(e.Data); e.Effects = DragDropEffects.Copy; e.Handled = true;
    }
    private void HandleSignalDrop(IDataObject data)
    {
        if (data.GetDataPresent(ChartWorkspace.SignalDragFormat) && data.GetData(ChartWorkspace.SignalDragFormat) is string[] keys) AddSignals(keys);
    }
    private void AddSignals(IEnumerable<string> keys)
    {
        var chosen = keys.ToHashSet(StringComparer.Ordinal);
        SetSignalSelection(signals.Where(signal => chosen.Contains(signal.Series.Key)), true);
        var added = signals.FirstOrDefault(s => chosen.Contains(s.Series.Key));
        if (added == null) return;
        if (signals.Any(s => chosen.Contains(s.Series.Key) && !s.IncludedByFilter)) ClearSignalFilter();
        // Clear an existing search so the newly added signal is immediately visible.
        SignalSearch.Text = ""; SignalList.SelectedItem = added; SignalList.ScrollIntoView(added);
        if (ActiveView == WorkspaceView.Trace) ActiveView = WorkspaceView.Combined;
        StatusLabel.Text = $"已添加 {chosen.Count} 个信号到 Graphic · 三种布局共用 X 轴";
    }
    private void Decoded_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is DataGrid grid && grid.SelectedItem is DecodedRow row) AddSignals([row.Key]);
    }
    private void Window_DragOver(object sender, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
        var files = (string[])e.Data.GetData(DataFormats.FileDrop);
        e.Effects = loading == null && files.Any(IsSupportedFile) ? DragDropEffects.Copy : DragDropEffects.None; e.Handled = true;
    }
    private static bool IsSupportedFile(string path) => Path.GetExtension(path).ToLowerInvariant() is ".dbc" or ".blf" or ".asc";
    private async Task OpenDroppedFiles(string[] files)
    {
        string? log = files.FirstOrDefault(p => Path.GetExtension(p).ToLowerInvariant() is ".asc" or ".blf");
        string[] dbcs = files.Where(p => Path.GetExtension(p).Equals(".dbc", StringComparison.OrdinalIgnoreCase)).ToArray();
        if (log != null || dbcs.Length > 0) await LoadFiles(log ?? logPath, dbcs.Length > 0 ? dbcs : null, log == null);
    }
}
