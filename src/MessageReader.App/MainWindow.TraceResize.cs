using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace MessageReader.App;

public partial class MainWindow
{
    private const double DetailNameMinimum = 80, DetailValueMinimum = 90;
    private readonly Dictionary<string, double> detailWidths = [];
    private readonly HashSet<DataGrid> detailGrids = [];
    private double? defaultDetailWidth;
    private double resizeOrigin;
    private Action<double>? resizeTrace;

    private void InitializeTraceResize()
    {
        TracePanel.PreviewMouseLeftButtonDown += StartTraceResize;
        TracePanel.PreviewMouseMove += (_, e) =>
        {
            if (resizeTrace == null) return;
            if (e.LeftButton != MouseButtonState.Pressed) { TracePanel.ReleaseMouseCapture(); return; }
            resizeTrace(e.GetPosition(TracePanel).X - resizeOrigin);
            e.Handled = true;
        };
        TracePanel.PreviewMouseLeftButtonUp += (_, e) =>
        {
            if (resizeTrace == null) return;
            resizeTrace(e.GetPosition(TracePanel).X - resizeOrigin);
            TracePanel.ReleaseMouseCapture();
            e.Handled = true;
        };
        TracePanel.LostMouseCapture += (_, _) => resizeTrace = null;
    }

    private void DetailGrid_Loaded(object sender, RoutedEventArgs e)
    {
        var grid = (DataGrid)sender;
        if (!detailGrids.Add(grid)) return;
        grid.Unloaded += DetailGrid_Unloaded;
        grid.SizeChanged += DetailGrid_SizeChanged;
        ApplyDetailWidth(grid);
    }
    private void DetailGrid_Unloaded(object sender, RoutedEventArgs e)
    {
        var grid = (DataGrid)sender;
        detailGrids.Remove(grid);
        grid.Unloaded -= DetailGrid_Unloaded;
        grid.SizeChanged -= DetailGrid_SizeChanged;
    }
    private void DetailGrid_ContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (sender is DataGrid { IsLoaded: true } grid) ApplyDetailWidth(grid);
    }
    private void DetailGrid_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (e.WidthChanged) ApplyDetailWidth((DataGrid)sender);
    }
    private static double InitialDetailWidth(double width) => width / 2.4;
    private void ApplyDetailWidth(DataGrid grid)
    {
        if (grid.DataContext is not TraceRow row || grid.Columns.Count != 2) return;
        double width = detailWidths.TryGetValue(row.Key, out double saved) ? saved :
            defaultDetailWidth ?? InitialDetailWidth(grid.ActualWidth);
        grid.Columns[0].Width = new DataGridLength(Math.Clamp(width, DetailNameMinimum, Math.Max(DetailNameMinimum, grid.ActualWidth - DetailValueMinimum)));
    }

    private void StartTraceResize(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount != 1 || e.OriginalSource is not Visual source) return;
        while (source is not Thumb)
        {
            if (source == TracePanel || VisualTreeHelper.GetParent(source) is not Visual parent) return;
            source = parent;
        }
        if (source is not Thumb { TemplatedParent: DataGridColumnHeader { Column: { } header } } thumb ||
            thumb.Name is not ("PART_LeftHeaderGripper" or "PART_RightHeaderGripper") ||
            FindDataGrid(source) is not { } grid) return;
        int index = header.DisplayIndex - (thumb.Name == "PART_LeftHeaderGripper" ? 1 : 0);
        var column = grid.Columns.FirstOrDefault(c => c.DisplayIndex == index);
        if (column == null || !column.CanUserResize) return;
        var modifiers = Keyboard.Modifiers;
        bool linked = modifiers.HasFlag(ModifierKeys.Control);
        bool equal = linked && modifiers.HasFlag(ModifierKeys.Shift);
        Action<double> apply;
        if (grid == TraceGrid || grid == DecodedGrid)
        {
            if (!linked) return; // Keep native single-column sizing and double-click auto-size.
            apply = ResizeColumns(grid, column, equal);
        }
        else if (grid.DataContext is TraceRow row && column == grid.Columns[0])
            apply = ResizeDetails(grid, row.Key, linked, equal);
        else return;

        if (!TracePanel.CaptureMouse()) return;
        resizeOrigin = e.GetPosition(TracePanel).X;
        resizeTrace = apply;
        apply(0);
        e.Handled = true;
    }

    private static Action<double> ResizeColumns(DataGrid grid, DataGridColumn source, bool equal)
    {
        var columns = grid.Columns.Where(c => c.Visibility == Visibility.Visible && c.CanUserResize).ToArray();
        double minimum = columns.Max(c => c.MinWidth), maximum = columns.Min(c => c.MaxWidth);
        double common = Math.Clamp(source.ActualWidth, minimum, maximum);
        var start = columns.Select(c => equal ? common : c.ActualWidth).ToArray();
        return delta =>
        {
            for (int i = 0; i < columns.Length; i++)
            {
                var column = columns[i];
                double width = equal ? Math.Clamp(common + delta, minimum, maximum)
                    : Math.Clamp(start[i] + delta, column.MinWidth, column.MaxWidth);
                column.Width = new DataGridLength(width);
            }
        };
    }

    private Action<double> ResizeDetails(DataGrid grid, string key, bool linked, bool equal)
    {
        // Store widths by CAN identity, including rows outside the virtualized viewport.
        double width = grid.Columns[0].ActualWidth;
        double normal = defaultDetailWidth ?? InitialDetailWidth(grid.ActualWidth);
        var start = linked ? new Dictionary<string, double>(detailWidths) : null;
        double Clamp(double value) => Math.Clamp(value, DetailNameMinimum, Math.Max(DetailNameMinimum, grid.ActualWidth - DetailValueMinimum));
        return delta =>
        {
            if (linked)
            {
                defaultDetailWidth = Clamp((equal ? width : normal) + delta);
                if (equal) detailWidths.Clear();
                else foreach (var (id, original) in start!) detailWidths[id] = Clamp(original + delta);
            }
            else detailWidths[key] = Clamp(width + delta);
            foreach (var detail in detailGrids) ApplyDetailWidth(detail);
        };
    }
}
