using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace MessageReader.App;

public partial class MainWindow
{
    private const double WheelPixelsPerNotch = 24;

    private static ScrollViewer? ScrollViewerInside(DependencyObject root)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is ScrollViewer viewer) return viewer;
            if (ScrollViewerInside(child) is { } nested) return nested;
        }
        return null;
    }

    private static bool ScrollByPixels(DependencyObject control, int delta)
    {
        var viewer = ScrollViewerInside(control);
        if (viewer == null || viewer.ScrollableHeight <= 0) return false;
        double next = Math.Clamp(viewer.VerticalOffset - delta / 120.0 * WheelPixelsPerNotch, 0, viewer.ScrollableHeight);
        if (next == viewer.VerticalOffset) return false;
        viewer.ScrollToVerticalOffset(next);
        return true;
    }

    private void SmoothScroll_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (sender is not DependencyObject control || e.Delta == 0) return;
        // The outer Trace grid receives preview events before an expanded signal grid.
        // Let the signal grid scroll first; at its edge the message list takes over.
        if (sender is DataGrid outer && e.OriginalSource is DependencyObject origin &&
            FindDataGrid(origin) is { } inner && inner != outer && ScrollByPixels(inner, e.Delta))
        {
            e.Handled = true;
            return;
        }
        if (ScrollByPixels(control, e.Delta)) e.Handled = true;
    }
}
