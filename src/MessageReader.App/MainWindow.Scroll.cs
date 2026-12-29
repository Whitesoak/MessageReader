using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Diagnostics;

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

    private ScrollViewer? scrolling;
    private double originOffset, targetOffset;
    private readonly Stopwatch scrollClock = new();

    private void StopScrolling()
    {
        if (scrolling == null) return;
        CompositionTarget.Rendering -= ScrollFrame;
        scrolling = null;
        scrollClock.Reset();
    }

    private void ScrollFrame(object? sender, EventArgs e)
    {
        if (scrolling is not { IsVisible: true } view || view.IsMouseCaptureWithin)
        {
            StopScrolling();
            return;
        }
        var remaining = Math.Max(0, 1 - scrollClock.Elapsed.TotalMilliseconds / 105);
        view.ScrollToVerticalOffset(targetOffset + (originOffset - targetOffset) * remaining * remaining * remaining);
        if (remaining == 0) StopScrolling();
    }

    private bool ScrollByPixels(DependencyObject control, int delta)
    {
        var viewer = ScrollViewerInside(control);
        if (viewer == null || viewer.ScrollableHeight <= 0) return false;
        double step = -delta / 120.0 * WheelPixelsPerNotch;
        double start = viewer == scrolling && (targetOffset - viewer.VerticalOffset) * step >= 0
            ? targetOffset : viewer.VerticalOffset;
        double next = Math.Clamp(start + step, 0, viewer.ScrollableHeight);
        StopScrolling();
        if (next == viewer.VerticalOffset) return false;
        if (!Animate || Math.Abs(step) < 6)
        {
            viewer.ScrollToVerticalOffset(next);
            return true;
        }
        scrolling = viewer;
        originOffset = viewer.VerticalOffset;
        targetOffset = next;
        scrollClock.Restart();
        CompositionTarget.Rendering += ScrollFrame;
        return true;
    }

    private void SmoothScroll_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (sender is not DependencyObject control || e.Delta == 0) return;
        // Expanded signals share the outer grid's pixel scroll position.
        if (ScrollByPixels(control == TraceScroll ? TraceGrid : control, e.Delta)) e.Handled = true;
    }
}
