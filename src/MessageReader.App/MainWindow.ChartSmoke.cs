using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using MessageReader.Core;

namespace MessageReader.App;

public partial class MainWindow
{
    private bool chartGesturesVerified;
    public async Task VerifyChartGesturesAsync()
    {
        void Check(bool pass, string message) { if (!pass) throw new InvalidOperationException(message); }
        bool Near(double a, double b) => Math.Abs(a - b) < 1e-7;
        async Task Render() { UpdateLayout(); await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ContextIdle); }
        LayoutPicker.SelectedIndex = 0; Fit();
        XMinInput.Text = "10"; XMaxInput.Text = "20"; YMinInput.Text = "-50"; YMaxInput.Text = "100"; ApplyAxis(); await Render();
        var chart = Chart.OverlayChart;
        Check(chart.CurrentValueAxis.Ticks.All(t => !t.Label.Contains('.')), "Wide Y range should render integer tick labels.");
        Rect plot = chart.PlotArea;
        var xAxis = new Point(plot.Left + plot.Width * .7, plot.Bottom + 12);
        var yAxis = new Point(plot.Left - 25, plot.Top + plot.Height * .5);
        SetCursor(12);
        void CheckAnchor()
        {
            var range = Chart.GetBounds();
            Check(Chart.CursorTime == 12 && Timeline.Value == 12 && Near((12 - range.XMin) / (range.XMax - range.XMin), .2),
                "Zoom moved off-center Y1 or the Trace time.");
        }
        chart.WheelAt(xAxis, 120, ModifierKeys.None); CheckAnchor();
        chart.WheelAt(xAxis, -120, ModifierKeys.None); CheckAnchor();
        Chart.Zoom(.8); CheckAnchor(); Chart.Zoom(1.25); CheckAnchor();
        SetCursor(25);
        Check(chart.WheelAt(xAxis, 120, ModifierKeys.None), "X ruler wheel not handled.");
        Check(Near(Chart.GetBounds().XMin, 11.4) && Near(Chart.GetBounds().XMax, 19.4) && Chart.CursorTime == 25, "Offscreen Y1 must keep its time while zoom follows the pointer.");
        Check(Near(Chart.GetBounds().YMin, -50) && Near(Chart.GetBounds().YMax, 100), "X wheel changed Y.");
        chart.WheelAt(yAxis, 120, ModifierKeys.None);
        Check(Near(Chart.GetBounds().YMin, -35) && Near(Chart.GetBounds().YMax, 85), "Y ruler wheel should zoom only Y without Ctrl.");
        Check(Near(Chart.GetBounds().XMin, 11.4), "Y wheel changed X.");
        chart.WheelAt(xAxis, 120, ModifierKeys.Control);
        Check(Near(Chart.GetBounds().XMax - Chart.GetBounds().XMin, 6.4), "Ctrl should not switch X wheel back to panning.");
        double xBefore = Chart.GetBounds().XMin;
        chart.WheelAt(yAxis, 120, ModifierKeys.Control);
        Check(Near(Chart.GetBounds().YMax - Chart.GetBounds().YMin, 96) && Near(Chart.GetBounds().XMin, xBefore), "Ctrl+Y ruler zoom changed another axis.");
        chart.WheelAt(xAxis, -120, ModifierKeys.None); chart.WheelAt(yAxis, -120, ModifierKeys.None);
        Check(Near(Chart.GetBounds().XMax - Chart.GetBounds().XMin, 8) && Near(Chart.GetBounds().YMax - Chart.GetBounds().YMin, 120), "Reverse wheel should zoom out.");

        await Render(); plot = chart.PlotArea;
        var before = chart.GetBounds();
        var down = new Point(plot.Left + plot.Width * .72, plot.Bottom + 13);
        Check(chart.BeginDrag(down), "X ruler drag did not begin.");
        chart.ContinueDrag(new Point(down.X + plot.Width * .1, down.Y), ModifierKeys.None); chart.EndDrag();
        Check(Near(Chart.GetBounds().XMin, before.XMin - (before.XMax - before.XMin) * .1), "Dragging X ruler did not pan.");
        Check(Near(Chart.GetBounds().XMax - Chart.GetBounds().XMin, before.XMax - before.XMin), "X ruler drag changed zoom.");
        var yDown = new Point(plot.Left - 25, plot.Top + plot.Height * .5); before = chart.GetBounds();
        chart.BeginDrag(yDown); chart.ContinueDrag(new Point(yDown.X, yDown.Y + plot.Height * .1), ModifierKeys.None); chart.EndDrag();
        Check(Near(Chart.GetBounds().YMin, before.YMin + (before.YMax - before.YMin) * .1), "Dragging Y ruler did not pan.");
        Check(Near(Chart.GetBounds().YMax - Chart.GetBounds().YMin, before.YMax - before.YMin), "Y ruler drag changed zoom.");

        before = chart.GetBounds();
        var plotDown = new Point(plot.Left + plot.Width * .8, plot.Top + plot.Height * .4);
        chart.BeginDrag(plotDown); chart.ContinueDrag(new Point(plotDown.X - plot.Width * .1, plotDown.Y), ModifierKeys.None); chart.EndDrag();
        Check(Near(Chart.GetBounds().XMin, before.XMin + (before.XMax - before.XMin) * .1), "Dragging plot left should pan time right.");
        Check(Near(Chart.GetBounds().YMin, before.YMin) && Near(Chart.GetBounds().XMax - Chart.GetBounds().XMin, before.XMax - before.XMin), "Plot drag should retain scale and Y range.");
        // Plot dragging must pan in every direction without any modifier key.
        foreach (var offset in new[] { new Vector(0, -.15), new Vector(0, .12), new Vector(.08, -.1), new Vector(-.07, .1) })
        {
            before = chart.GetBounds(); double cursorBefore = Chart.CursorTime;
            plotDown = new Point(plot.Left + plot.Width * .8, plot.Top + plot.Height * .4);
            chart.BeginDrag(plotDown);
            chart.ContinueDrag(plotDown + new Vector(plot.Width * offset.X, plot.Height * offset.Y), ModifierKeys.None);
            chart.EndDrag(); var actual = chart.GetBounds();
            Check(Near(actual.XMin, before.XMin - (before.XMax - before.XMin) * offset.X)
                && Near(actual.YMin, before.YMin + (before.YMax - before.YMin) * offset.Y), "Free plot pan did not follow both pointer directions.");
            Check(Near(actual.XMax - actual.XMin, before.XMax - before.XMin) && Near(actual.YMax - actual.YMin, before.YMax - before.YMin), "Free pan changed zoom.");
            if (offset.X == 0) Check(Near(Chart.CursorTime, cursorBefore), "Vertical plot pan moved the Trace cursor.");
        }
        before = chart.GetBounds();
        chart.BeginDrag(plotDown);
        chart.ContinueDrag(plotDown + new Vector(plot.Width * .1, plot.Height * .1), ModifierKeys.None);
        chart.ContinueDrag(plotDown, ModifierKeys.None); chart.EndDrag();
        Check(chart.GetBounds() == before, "Returning a free drag to its starting point did not restore both ranges.");
        chart.WheelAt(plotDown, 120, ModifierKeys.None);
        Check(Near(Chart.GetBounds().XMax - Chart.GetBounds().XMin, (before.XMax - before.XMin) * .8), "Plot wheel did not zoom X.");
        xBefore = Chart.GetBounds().XMin;
        chart.WheelAt(plotDown, 120, ModifierKeys.Shift);
        Check(Near(Chart.GetBounds().YMax - Chart.GetBounds().YMin, (before.YMax - before.YMin) * .8) && Near(Chart.GetBounds().XMin, xBefore), "Shift+plot wheel should zoom only Y.");

        Check(ZoomInButton.Content is System.Windows.Shapes.Path && ZoomOutButton.Content is System.Windows.Shapes.Path, "Zoom buttons must show vector icons, not text.");
        before = Chart.GetBounds();
        ZoomInButton.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
        Check(Near(Chart.GetBounds().XMax - Chart.GetBounds().XMin, (before.XMax - before.XMin) * .8)
            && Near(Chart.GetBounds().YMax - Chart.GetBounds().YMin, (before.YMax - before.YMin) * .8), "Zoom-in icon did not scale both axes.");
        ZoomOutButton.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
        Check(Near(Chart.GetBounds().XMin, before.XMin) && Near(Chart.GetBounds().XMax, before.XMax)
            && Near(Chart.GetBounds().YMin, before.YMin) && Near(Chart.GetBounds().YMax, before.YMax), "Zoom-out icon did not restore both axes.");
        for (int i = 0; i < 80; i++) chart.Zoom(.8, false);
        Check(Near(Chart.GetBounds().XMax - Chart.GetBounds().XMin, TimeAxis.MinimumStepSeconds), "Time zoom went below the 0.1 ms minimum span.");

        OnChartViewChanged(new ChartBounds(25.12, 25.18, -50, 100), ChartChange.TimePan); await Render();
        Check(chart.CurrentTimeAxis.Unit == "ms" && chart.CurrentTimeAxis.OriginSeconds == 25, "WPF chart did not switch to millisecond axis.");
        SetCursor(25.14); ToggleY2_Click(this, new RoutedEventArgs()); await Render();
        Check(Chart.SecondaryCursorTime.HasValue && MeasurementLabel.Text.Contains("Δt"), "Y2 button / delta label missing.");
        Chart.SecondaryCursorTime = 25.16; await Render();
        Check(MeasurementLabel.Text.Contains("20 ms"), "Delta t calculation is incorrect.");
        plot = chart.PlotArea; var bounds = chart.GetBounds();
        double ToX(double time) => plot.Left + (time - bounds.XMin) / (bounds.XMax - bounds.XMin) * plot.Width;
        double y = plot.Top + plot.Height * .5;
        double first = Chart.CursorTime;
        chart.BeginDrag(new Point(ToX(25.16), y)); chart.ContinueDrag(new Point(ToX(25.17), y), ModifierKeys.None); chart.EndDrag();
        Check(Near(Chart.SecondaryCursorTime!.Value, 25.17) && Near(Chart.CursorTime, first), "Y2 drag moved Y1 or failed.");
        chart.BeginDrag(new Point(ToX(25.14), y)); chart.ContinueDrag(new Point(ToX(25.145), y), ModifierKeys.None); chart.EndDrag();
        Check(Near(Chart.CursorTime, 25.145) && Near(Timeline.Value, 25.145), "Dragging Y1 did not update Trace.");
        Check(MeasurementLabel.Text.Contains("25 ms"), "Delta did not update after Y1 drag.");
        await Render(); SaveScreenshot(Path.Combine(AppContext.BaseDirectory, "smoke-measurement.png"));
        OnChartViewChanged(new ChartBounds(25.145, 25.1456, -50, 100), ChartChange.TimePan);
        SetCursor(25.1451); Chart.SecondaryCursorTime = 25.1454; await Render();
        Check(chart.CurrentTimeAxis.Unit == "ms" && Near(chart.CurrentTimeAxis.StepSeconds, .0001), "Minimum 0.1 ms ticks were not rendered.");
        Check(MeasurementLabel.Text.Contains("0.3 ms"), "Fine cursor measurement is not 0.1 ms readable.");
        SaveScreenshot(Path.Combine(AppContext.BaseDirectory, "smoke-fine-time.png"));
        OnChartViewChanged(new ChartBounds(25.12, 25.18, -50, 100), ChartChange.TimePan); SetCursor(25.145); Chart.SecondaryCursorTime = 25.17; await Render();

        foreach (int mode in new[] { 1, 2 })
        {
            LayoutPicker.SelectedIndex = mode; await Render();
            var charts = Chart.IndividualCharts;
            Check(charts.Count == 3 && charts.All(c => Near(c.SecondaryCursorTime ?? 0, 25.17)), "Y2 did not propagate across chart layouts.");
            var source = charts[1]; var area = source.PlotArea;
            double timeBefore = Chart.CursorTime;
            var originalPan = source.GetBounds();
            var panStart = new Point(area.Left + area.Width * .65, area.Top + area.Height * .4);
            source.BeginDrag(panStart);
            source.ContinueDrag(panStart + new Vector(0, area.Height * .1), ModifierKeys.None); source.EndDrag();
            Check(Near(source.GetBounds().XMin, originalPan.XMin)
                && Near(source.GetBounds().YMin, originalPan.YMin + (originalPan.YMax - originalPan.YMin) * .1)
                && Near(Chart.CursorTime, timeBefore), "Vertical pan from auto Y failed in a stacked/floating chart.");
            Check(charts[0].YMin == null, "Panning one chart fixed another chart's Y range.");
            originalPan = source.GetBounds();
            source.BeginDrag(panStart);
            source.ContinueDrag(panStart + new Vector(area.Width * .08, -area.Height * .1), ModifierKeys.None); source.EndDrag();
            Check(Near(source.GetBounds().YMin, originalPan.YMin - (originalPan.YMax - originalPan.YMin) * .1)
                && charts.All(c => Near(c.GetBounds().XMin, source.GetBounds().XMin)), "Diagonal pan did not preserve independent Y and shared X.");
            Check(Near(Chart.CursorTime, timeBefore) && Near(Chart.SecondaryCursorTime!.Value, 25.17), "Free plot pan changed measurement cursor times.");
            source.WheelAt(new Point(area.Left - 25, area.Top + area.Height * .5), 120, ModifierKeys.None);
            Check(source.YMin.HasValue && charts[0].YMin == null && Near(Chart.CursorTime, timeBefore), "Individual Y wheel leaked to other chart or Trace.");
            source.WheelAt(new Point(area.Left + area.Width * .75, area.Bottom + 13), 120, ModifierKeys.None);
            Check(charts.All(c => Near(c.GetBounds().XMin, source.GetBounds().XMin)), "X ruler wheel lost multi-chart synchronization.");
            Check(Near(Chart.CursorTime, timeBefore) && MeasurementLabel.Text.Contains("25 ms"), "Zooming a measurement view moved the measurement cursors.");
            var rangesBefore = charts.Select(c => c.GetBounds()).ToArray();
            ZoomInButton.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
            for (int i = 0; i < charts.Count; i++)
            {
                var actual = charts[i].GetBounds(); var original = rangesBefore[i];
                Check(Near(actual.XMax - actual.XMin, (original.XMax - original.XMin) * .8)
                    && Near(actual.YMax - actual.YMin, (original.YMax - original.YMin) * .8), "Zoom icon failed to scale a stacked/floating chart.");
                Check(Near(actual.XMin, charts[0].GetBounds().XMin), "Zoom icon broke shared X synchronization.");
            }
            ZoomOutButton.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
            Check(Near(Chart.CursorTime, timeBefore) && Near(Chart.SecondaryCursorTime!.Value, 25.17) && MeasurementLabel.Text.Contains("25 ms"), "Zoom icons changed measurement cursor times.");
            if (mode == 2) SaveVisual(Chart.FloatingWindows[1], Path.Combine(AppContext.BaseDirectory, "smoke-measurement-window.png"));
            foreach (var item in charts) Chart.SetSignalY(item.Signals[0].Series.Key, null, null);
        }
        LayoutPicker.SelectedIndex = 0; ToggleY2_Click(this, new RoutedEventArgs());
        Check(Chart.SecondaryCursorTime == null && MeasurementLabel.Text == "", "Y2 toggle did not clear measurement.");
        Fit(); SetCursor(25.2); await Render();
        var full = chart.GetBounds();
        Check(Near(full.XMin, 0) && Near(full.XMax, recording!.Log.End), "Full chart did not stop at zero and the last message.");
        ZoomOutButton.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
        Check(chart.GetBounds() == full, "Zoom-out button expanded the full recording range.");
        chart.WheelAt(new Point(chart.PlotArea.Left + chart.PlotArea.Width / 2, chart.PlotArea.Bottom + 12), -120, ModifierKeys.None);
        Check(chart.GetBounds() == full, "Wheel zoom expanded the full recording range.");
        chart.BeginDrag(new Point(chart.PlotArea.Left + chart.PlotArea.Width / 2, chart.PlotArea.Bottom + 12));
        chart.ContinueDrag(new Point(chart.PlotArea.Left + chart.PlotArea.Width * .8, chart.PlotArea.Bottom + 12), ModifierKeys.None); chart.EndDrag();
        Check(chart.GetBounds() == full, "Panning moved the full recording range outside its endpoints.");
        OnChartViewChanged(new ChartBounds(10, 20, full.YMin, full.YMax), ChartChange.TimePan);
        SetCursor(15); await Render();
        double pixel = (chart.GetBounds().XMax - chart.GetBounds().XMin) / (chart.PlotArea.Width * System.Windows.Media.VisualTreeHelper.GetDpi(chart).DpiScaleX);
        Check(chart.MoveCursorByPixel(1) && Near(Chart.CursorTime, 15 + pixel), "Right arrow step is not one physical pixel.");
        Check(chart.MoveCursorByPixel(-1) && Near(Chart.CursorTime, 15), "Left arrow did not return Y1 one pixel.");
        chart.Zoom(.8, false); SetCursor(15);
        pixel = (chart.GetBounds().XMax - chart.GetBounds().XMin) / (chart.PlotArea.Width * System.Windows.Media.VisualTreeHelper.GetDpi(chart).DpiScaleX);
        chart.MoveCursorByPixel(1);
        Check(Near(Chart.CursorTime, 15 + pixel), "Arrow step did not track the new zoom scale.");
        ToggleY2_Click(this, new RoutedEventArgs()); await Render();
        double secondBefore = Chart.SecondaryCursorTime!.Value, firstBefore = Chart.CursorTime;
        var secondX = chart.PlotArea.Left + (secondBefore - chart.GetBounds().XMin) / (chart.GetBounds().XMax - chart.GetBounds().XMin) * chart.PlotArea.Width;
        chart.BeginDrag(new Point(secondX, chart.PlotArea.Top + chart.PlotArea.Height / 2)); chart.EndDrag();
        chart.MoveCursorByPixel(-1);
        Check(Near(Chart.SecondaryCursorTime!.Value, secondBefore - pixel) && Near(Chart.CursorTime, firstBefore), "Arrow key did not move the selected Y2 cursor alone.");
        ToggleY2_Click(this, new RoutedEventArgs());
        Fit(); SetCursor(25.2); await Render(); chartGesturesVerified = true;
    }
}
