using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace MessageReader.App;

public partial class MainWindow
{
    internal bool Animate => SystemParameters.ClientAreaAnimation && ReduceMotion?.IsChecked == false;

    private static DoubleAnimation Ease(double from, double to, int ms) =>
        new(from, to, TimeSpan.FromMilliseconds(ms))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
            FillBehavior = FillBehavior.Stop
        };

    private void Reveal(FrameworkElement element, double offset = 4)
    {
        if (!Animate) return;
        // Only animate the composited surface, never the chart's measured size.
        var transform = new TranslateTransform();
        element.RenderTransform = transform;
        transform.BeginAnimation(TranslateTransform.YProperty, Ease(offset, 0, 165));
        element.BeginAnimation(OpacityProperty, Ease(.72, 1, 155));
    }

    private void UpdateViewMarker()
    {
        double start = ViewMarker.X;
        // Use the live animated position if the user redirects mid-transition.
        ViewMarker.BeginAnimation(TranslateTransform.XProperty, null);
        double segmentWidth = (ViewBar.Width - ViewBar.Padding.Left - ViewBar.Padding.Right) / ViewPicker.Items.Count;
        ViewMarker.X = ViewPicker.SelectedIndex * segmentWidth;
        if (Animate) ViewMarker.BeginAnimation(TranslateTransform.XProperty, Ease(start, ViewMarker.X, 175));
    }

    private void Motion_Click(object sender, RoutedEventArgs e)
    {
        if (!Animate)
        {
            ViewMarker.BeginAnimation(TranslateTransform.XProperty, null);
            StopScrolling();
        }
    }

    private void UpdatePresentation()
    {
        bool welcome = recording == null;
        bool entering = !welcome && Welcome.Visibility == Visibility.Visible;
        Welcome.Visibility = welcome ? Visibility.Visible : Visibility.Collapsed;
        PaneGrid.Visibility = Transport.Visibility = ViewBar.Visibility = welcome ? Visibility.Collapsed : Visibility.Visible;
        DemoButton.Visibility = welcome ? Visibility.Collapsed : Visibility.Visible;
        FilterButton.Visibility = welcome && messageFilters.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        ResumeButton.IsEnabled = !string.IsNullOrWhiteSpace(lastSession.Log);
        ResumeButton.ToolTip = ResumeButton.IsEnabled ? lastSession.Log : "打开日志后可从上次的位置继续";
        WelcomeDbc.Content = OpenDbcButton.Header = dbcPaths.Length == 0 ? "加载 DBC" : "更改 DBC";
        WelcomeDbc.ToolTip = dbcPaths.Length == 0 ? "选择一个或多个 DBC · Ctrl+D" : string.Join("\n", dbcPaths);
        if (entering) Reveal(PaneGrid, 7);
    }

    private void Popup_Opened(object sender, EventArgs e)
    {
        if (sender is Popup { Child: FrameworkElement content }) Reveal(content, -4);
    }

    private void Popup_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape || sender is not Popup popup) return;
        popup.IsOpen = false;
        e.Handled = true;
    }

    private void AxisButton_Click(object sender, RoutedEventArgs e)
    {
        StopPlayback();
        AxisPopup.IsOpen = !AxisPopup.IsOpen;
        if (AxisPopup.IsOpen) { XMinInput.Focus(); XMinInput.SelectAll(); }
    }

    private void MoveToggle_Click(object sender, RoutedEventArgs e)
    {
        bool show = MoveToggle.IsChecked == true;
        MotionTools.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        if (show) Reveal(MotionTools, -4);
    }

    private void OnlySelected_Click(object sender, RoutedEventArgs e)
    {
        signalView?.Refresh();
        ScrollToFirstFilteredSignal();
    }
}
