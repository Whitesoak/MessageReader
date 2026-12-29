using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;

namespace MessageReader.App;

public partial class MainWindow
{
    internal async Task VerifyIrisAsync()
    {
        static void Check(bool ok, string message)
        {
            if (!ok) throw new InvalidOperationException(message);
        }
        static void Click(ButtonBase button) => button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        async Task Render()
        {
            UpdateLayout();
            await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ContextIdle);
        }
        string Shot(string name) => Path.Combine(AppContext.BaseDirectory, $"smoke-{name}.png");

        Check(Transport.IsVisible && !Welcome.IsVisible, "Welcome surface did not yield to the recording.");
        ShowDemo(firstOpen: true);
        await Task.Delay(220);
        await Render();
        Check(Chronological && isTraceMerged && SignalList.Items.Count == 3, "Demo did not focus the selected signals.");
        SaveScreenshot(Shot("iris"));
        var scroll = ScrollViewerInside(TraceGrid)!;
        scroll.ScrollToTop();
        await Render();
        Check(ScrollByPixels(TraceGrid, -120), "Trace wheel input was ignored.");
        if (Animate) await Task.Delay(240);
        await Render();
        Check(Math.Abs(scroll.VerticalOffset - WheelPixelsPerNotch) < 1 && scrolling == null,
            $"Animated Trace scroll did not settle at one notch: {scroll.VerticalOffset}.");

        var chart = Chart.OverlayChart;
        var layers = chart.LayerBuilds;
        for (int i = 0; i < 4; ++i)
        {
            SetCursor(20 + i);
            await Render();
        }
        Check(layers > 0 && chart.LayerBuilds == layers, "Cursor movement regenerated a static data layer.");
        SampleToggle.IsChecked = true; Click(SampleToggle); await Render();
        Check(chart.LayerBuilds > layers, "Sample points failed to invalidate the data layer.");
        SampleToggle.IsChecked = false; Click(SampleToggle);
        SetCursor(25.2);
        Click(Y2Button);
        Chart.SecondaryCursorTime = 40;
        await Render();
        double baseline = Transport.TranslatePoint(new Point(), this).Y;
        foreach (int mode in new[] { 3, 2, 0, 2, 3, 0 })
        {
            ViewPicker.SelectedIndex = mode;
            await Render();
            Check(Math.Abs(Transport.TranslatePoint(new Point(), this).Y - baseline) < .5 &&
                Transport.IsVisible && Chart.CursorTime == 25.2 && Chart.SecondaryCursorTime == 40 &&
                SignalList.Items.Count == 3, "Rapid view switches changed playback position or selection.");
        }
        await Task.Delay(220);
        Check(Math.Abs(ViewMarker.X) < .1, "View marker did not settle at the active view.");
        ReduceMotion.IsChecked = true;
        MoveToggle.IsChecked = true; Click(MoveToggle);
        await Render();
        Check(MotionTools.IsVisible && ZoomInButton.IsVisible && MoveUp.IsVisible, "Expanded tools unavailable.");
        var original = new Size(Width, Height);
        Width = MinWidth; Height = MinHeight;
        await Render();
        Check(Chart.OverlayChart.PlotArea.Height > 50 && AxisButton.ActualWidth >= 40 &&
            ExportButton.TranslatePoint(new Point(ExportButton.ActualWidth, 0), this).X <= ActualWidth &&
            FilterButton.TranslatePoint(new Point(), this).X >= ViewBar.TranslatePoint(new Point(ViewBar.ActualWidth, 0), this).X,
            "Compact workspace clipped its plot or toolbar.");
        SaveScreenshot(Shot("compact"));
        Width = original.Width; Height = original.Height;
        await Render();
        Click(AxisButton); await Render();
        Check(AxisPopup.IsOpen && XMinInput.IsVisible, "Missing axis inspector.");
        XMinInput.Text = "10"; XMaxInput.Text = "45"; Click(ApplyAxisButton);
        Check(!AxisPopup.IsOpen && Chart.GetBounds().XMin == 10 && Chart.GetBounds().XMax == 45, "Axis inspector failed to commit.");
        MoveToggle.IsChecked = false; Click(MoveToggle);
        Fit();
        ViewPicker.SelectedIndex = 3;
        LayoutPicker.SelectedIndex = 1;
        await Render();
        var previous = Chart.IndividualCharts.ToArray();
        Check(previous.Length == 3, "Missing demo layers.");
        var panel = (Grid)previous[0].Parent;
        var header = panel.Children.OfType<LayerHeader>().Single();
        Click(header.RangeButton); await Render();
        Check(header.Editor.IsOpen && header.Low.IsVisible, "Layer range editor unavailable.");
        header.Editor.IsOpen = false;
        LayoutPicker.SelectedIndex = 0;
        LayoutPicker.SelectedIndex = 1;
        await Render();
        Check(Chart.IndividualCharts.SequenceEqual(previous), "Unchanged stacked charts were not reused.");
        SaveScreenshot(Shot("iris-layers"));

        LayoutPicker.SelectedIndex = 0;
        ViewPicker.SelectedIndex = 0;
        Click(Y2Button);
        OnlySelected.IsChecked = false; Click(OnlySelected);
        ChronoToggle.IsChecked = false; Click(ChronoToggle);
        TraceLayoutPicker.SelectedIndex = 1;
        await Render();
        Check(!Chronological && !isTraceMerged && SignalList.Items.Count == 11, "Full signal list did not return.");
    }
}
