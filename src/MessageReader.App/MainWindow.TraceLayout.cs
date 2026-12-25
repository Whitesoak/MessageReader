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
    private readonly Dictionary<string, Brush> signalColors = [];
    private IReadOnlyList<DecodedRow> DecodeRows(CanFrame? frame, IReadOnlyList<DecodedRow>? existing = null)
    {
        if (frame == null || recording == null) return [];
        var values = recording.Database.Decode(frame);
        string prefix = frame.Key + ":";
        // Keep selection, row containers and scroll offsets when just the values change.
        // A multiplexor may switch the set of signals even with an unchanged row count.
        if (existing != null && existing.Count == values.Count &&
            (existing.Count == 0 || existing[0].Key.StartsWith(prefix, StringComparison.Ordinal)) &&
            existing.Select(r => r.Name).SequenceEqual(values.Select(v => v.Signal.Name)))
        {
            for (int i = 0; i < values.Count; i++)
            {
                var v = values[i];
                existing[i].Update(v.Signal.Format(v.Value, v.Raw));
            }
            return existing;
        }
        return values.Select(value =>
        {
            string key = prefix + value.Signal.Name;
            Brush color = signalColors.GetValueOrDefault(key, Brushes.LightSteelBlue);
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
        UpdateDecoded();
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
