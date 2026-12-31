using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;

namespace MessageReader.App;

public partial class MainWindow
{
    internal async Task VerifyResumeAsync()
    {
        if (ResumeButton.IsEnabled || !Equals(WelcomeDbc.Content, "加载 DBC"))
            throw new InvalidOperationException("Welcome surface has unexpected initial history.");
        string folder = Path.Combine(AppContext.BaseDirectory, "samples");
        string log = Path.Combine(folder, "demo.asc"), dbc = Path.Combine(folder, "demo.dbc");
        File.WriteAllText(sessionFile, "{");
        var previous = new MainWindow(sessionFile);
        try
        {
            await previous.OpenPaths(null, dbc);
            if (previous.ResumeButton.IsEnabled || !Equals(previous.WelcomeDbc.Content, "更改 DBC"))
                throw new InvalidOperationException("Loading just a DBC created a log entry or failed to update the button.");
            await previous.OpenPaths(log, null);
            previous.ShowDemo(firstOpen: true);
            previous.navigation!.SetView(10, 45);
            previous.ApplySharedViewport();
            previous.SetCursor(23.45);
            previous.Chart.SecondaryCursorTime = 36;
            previous.ActiveView = WorkspaceView.Trace;
        }
        finally { previous.Close(); }
        var restored = new MainWindow(sessionFile);
        try
        {
            if (!restored.ResumeButton.IsEnabled || !Equals(restored.WelcomeDbc.Content, "更改 DBC") ||
                !Equals(restored.OpenDbcButton.Header, "更改 DBC") || restored.Welcome.Visibility != Visibility.Visible)
                throw new InvalidOperationException("Saved DBC and log were not recognized at startup.");
            var saved = restored.lastSession;
            if ((int)saved.View != 1)
                throw new InvalidOperationException("Trace must retain its 2.0.0 session ID.");
            restored.lastSession = saved with { Log = sessionFile + ".missing" };
            await restored.ResumeAsync();
            if (restored.recording != null || !restored.StatusLabel.Text.Contains("找不到"))
                throw new InvalidOperationException("Missing log did not leave a usable welcome surface.");
            restored.lastSession = saved;
            await restored.ResumeAsync();
            if (restored.ViewPicker.SelectedIndex != 0 || restored.ActiveView != WorkspaceView.Trace ||
                restored.logPath != log || !restored.dbcPaths.SequenceEqual([dbc]) || restored.SignalList.Items.Count != 3 ||
                !restored.Chronological || !restored.isTraceMerged || restored.Chart.CursorTime != 23.45 ||
                restored.Chart.SecondaryCursorTime != 36 || restored.navigation?.Minimum != 10 || restored.navigation.Maximum != 45)
                throw new InvalidOperationException("Resuming a log lost the workspace, DBC, selection or measurement.");
        }
        finally { restored.Close(); }
        ReadSession(); UpdatePresentation(); UpdateLayout();
        SaveScreenshot(Path.Combine(AppContext.BaseDirectory, "smoke-resume.png"));
    }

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

        Check(ViewPicker.Items.Cast<ListBoxItem>().Select(i => i.Content.ToString()).SequenceEqual(["Trace", "Graphic", "合并"]),
            "Unexpected order of workspace views.");
        Check(Transport.IsVisible && !Welcome.IsVisible && ActiveView == WorkspaceView.Combined && ViewPicker.SelectedIndex == 2,
            "Welcome surface did not yield to the combined view.");
        ShowDemo(firstOpen: true);
        await Task.Delay(220);
        await Render();
        Check(Chronological && isTraceMerged && SignalList.Items.Count == 3, "Demo did not focus the selected signals.");
        SaveScreenshot(Shot("iris"));
        var scroll = ScrollViewerInside(TraceGrid)!;
        TraceScroll_Scroll(TraceScroll, new ScrollEventArgs(ScrollEventType.ThumbTrack, 0));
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
        foreach (int mode in new[] { 1, 0, 2, 0, 1, 2 })
        {
            ViewPicker.SelectedIndex = mode;
            await Render();
            Check(Math.Abs(Transport.TranslatePoint(new Point(), this).Y - baseline) < .5 &&
                Transport.IsVisible && Chart.CursorTime == 25.2 && Chart.SecondaryCursorTime == 40 &&
                SignalList.Items.Count == 3, "Rapid view switches changed playback position or selection.");
        }
        await Task.Delay(220);
        var activeTab = (ListBoxItem)ViewPicker.SelectedItem;
        Check(Math.Abs(ViewMarker.X - activeTab.TranslatePoint(new Point(), ViewPicker).X) < 1,
            "View marker did not settle at the active view.");
        ReduceMotion.IsChecked = true;
        MoveToggle.IsChecked = true; Click(MoveToggle);
        await Render();
        Check(MotionTools.IsVisible && ZoomInButton.IsVisible && MoveUp.IsVisible, "Expanded tools unavailable.");
        var original = new Size(Width, Height);
        Width = MinWidth; Height = MinHeight;
        await Render();
        Check(Chart.OverlayChart.PlotArea.Height > 50 && AxisButton.ActualWidth >= 40 &&
            ExportButton.TranslatePoint(new Point(ExportButton.ActualWidth, 0), this).X <= ActualWidth &&
            DemoButton.TranslatePoint(new Point(), this).X >= ViewBar.TranslatePoint(new Point(ViewBar.ActualWidth, 0), this).X &&
            TraceModeLabel.IsVisible && TraceModeLabel.ActualWidth > 120 &&
            TraceModeLabel.TranslatePoint(new Point(TraceModeLabel.ActualWidth, 0), this).X <= TraceSearch.TranslatePoint(new Point(), this).X,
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
        ActiveView = WorkspaceView.Graphic;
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
        ActiveView = WorkspaceView.Combined;
        Click(Y2Button);
        OnlySelected.IsChecked = false; Click(OnlySelected);
        ChronoToggle.IsChecked = false; Click(ChronoToggle);
        TraceLayoutPicker.SelectedIndex = 1;
        await Render();
        Check(!Chronological && !isTraceMerged && SignalList.Items.Count == 11, "Full signal list did not return.");
    }
}
