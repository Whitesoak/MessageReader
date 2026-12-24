using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media;
using MessageReader.Core;

namespace MessageReader.App;

public sealed class TraceDetailWidthConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is double width ? Math.Max(160, width - 55) : 160d;
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}

public partial class MainWindow
{
    private IReadOnlyList<DecodedRow> DecodeRows(CanFrame? frame)
    {
        if (frame == null || recording == null) return [];
        return recording.Database.Decode(frame).Select(value =>
        {
            string key = frame.Key + ":" + value.Signal.Name;
            Brush color = signals.FirstOrDefault(signal => signal.Series.Key == key)?.Color ?? Brushes.LightSteelBlue;
            return new DecodedRow(key, value.Signal.Name, value.Signal.Format(value.Value, value.Raw), color);
        }).ToList();
    }

    private void TraceLayoutPicker_Changed(object sender, SelectionChangedEventArgs e)
        => ApplyTraceLayout();

    private void ApplyTraceLayout()
    {
        if (TraceGrid == null || TraceExpandColumn == null || DecodedGrid == null || TraceSplitter == null) return;
        isTraceMerged = TraceLayoutPicker.SelectedIndex == 0;
        TraceExpandColumn.Visibility = isTraceMerged ? Visibility.Visible : Visibility.Collapsed;
        TraceGrid.FrozenColumnCount = isTraceMerged ? 2 : 3;
        Grid.SetColumnSpan(TraceGrid, isTraceMerged ? 3 : 1);
        TraceSplitter.Visibility = DecodedGrid.Visibility = isTraceMerged ? Visibility.Collapsed : Visibility.Visible;
        foreach (var row in traceRows)
        {
            row.IsExpanded = isTraceMerged && expandedTraceKeys.Contains(row.ExpansionKey);
            if (row.IsExpanded) row.Decoded = DecodeRows(row.Frame);
        }
    }

    private void TraceToggle_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not ToggleButton { DataContext: TraceRow row } toggle) return;
        row.IsExpanded = toggle.IsChecked == true;
        if (row.IsExpanded)
        {
            expandedTraceKeys.Add(row.ExpansionKey);
            row.Decoded = DecodeRows(row.Frame);
        }
        else expandedTraceKeys.Remove(row.ExpansionKey);
        e.Handled = true;
    }

    private void TraceExpandAll_Click(object sender, RoutedEventArgs e)
    {
        if (!isTraceMerged) TraceLayoutPicker.SelectedIndex = 0;
        foreach (var row in traceRows)
        {
            expandedTraceKeys.Add(row.ExpansionKey);
            row.Decoded = DecodeRows(row.Frame);
            row.IsExpanded = true;
        }
    }

    private void TraceCollapseAll_Click(object sender, RoutedEventArgs e)
    {
        expandedTraceKeys.Clear();
        foreach (var row in traceRows) row.IsExpanded = false;
    }
}
