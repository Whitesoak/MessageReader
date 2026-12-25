using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using MessageReader.Core;

namespace MessageReader.App;

public partial class MainWindow
{
    private bool cursorReadoutVerified;
    public async Task VerifyCursorReadoutsAsync()
    {
        void Check(bool pass, string message) { if (!pass) throw new InvalidOperationException(message); }
        bool Near(double a, double b) => Math.Abs(a - b) < 1e-7;
        async Task Render() { UpdateLayout(); await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ContextIdle); }
        void CheckLines(SignalChart chart)
        {
            var area = chart.PlotArea; var range = chart.GetBounds();
            int width = (int)Math.Ceiling(chart.ActualWidth), height = (int)Math.Ceiling(chart.ActualHeight);
            // Arranged children retain their Grid row offset when captured; use
            // that offset as the brush viewbox origin to sample local plot pixels.
            var visual = new DrawingVisual();
            var origin = VisualTreeHelper.GetOffset(chart);
            using (var drawing = visual.RenderOpen())
                drawing.DrawRectangle(new VisualBrush(chart) { ViewboxUnits = BrushMappingMode.Absolute, Viewbox = new Rect(origin.X, origin.Y, width, height), Stretch = Stretch.Fill }, null, new Rect(0, 0, width, height));
            var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32); bitmap.Render(visual);
            var pixels = new byte[width * height * 4]; bitmap.CopyPixels(pixels, width * 4, 0);
            void Count(double time, bool orange)
            {
                int x = (int)Math.Round(area.Left + (time - range.XMin) / (range.XMax - range.XMin) * area.Width);
                int found = 0, total = 0;
                for (int y = (int)area.Top + 2; y < (int)area.Bottom - 2; y++)
                {
                    total++; bool hit = false;
                    for (int col = Math.Max(0, x - 4); col <= Math.Min(width - 1, x + 4); col++)
                    {
                        int i = (y * width + col) * 4; int b = pixels[i], g = pixels[i + 1], r = pixels[i + 2];
                        hit |= orange ? r > 170 && r > b + 70 && g > 95 : b > 150 && b > r + 60 && b > g + 30;
                    }
                    if (hit) found++;
                }
                if (total <= 10 || found < total * .75)
                {
                    var png = new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(bitmap));
                    using var file = File.Create(Path.Combine(AppContext.BaseDirectory, "smoke-cursor-line-debug.png")); png.Save(file);
                }
                Check(total > 10 && found >= total * .75, $"{(orange ? "Y2" : "Y1")} solid vertical line was not visibly rendered ({found}/{total}) in {Chart.Layout}: {chart.Signals.FirstOrDefault()?.Name}, area={area}, size={width}x{height}, offset={VisualTreeHelper.GetOffset(chart)}, bounds={range}.");
            }
            Count(chart.CursorTime, false); Count(chart.SecondaryCursorTime!.Value, true);
        }
        IEnumerable<TextBlock> Texts(DependencyObject parent)
        {
            if (parent is TextBlock text) yield return text;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
                foreach (var item in Texts(VisualTreeHelper.GetChild(parent, i))) yield return item;
        }

        double oldHeight = Height;
        Height = 760; TraceRowHeight.Height = new GridLength(.5, GridUnitType.Star); GraphicRowHeight.Height = new GridLength(2, GridUnitType.Star);
        LayoutPicker.SelectedIndex = 0; ClearSignalFilter(); Fit(); SetCursor(20);
        ToggleY2_Click(this, new RoutedEventArgs()); Chart.SecondaryCursorTime = 40; await Render();
        var voltage = signals.Single(s => s.Name == "PackVoltage");
        // Values below come from the independent cantools fixture at t=20 and t=40.
        Check(voltage.Current == "48.56 V" && voltage.SecondaryCurrent == "46.92 V" && voltage.HasSecondaryCursor, "Y1/Y2 values do not match independent voltage data.");
        Check(signals.Single(s => s.Name == "PackCurrent").Current == "3.4 A" && signals.Single(s => s.Name == "PackCurrent").SecondaryCurrent == "11.3 A", "Current readouts are not sample-held physical values.");
        Check(CursorReadout.At(voltage.Series, -1) == "—", "Before-first-sample readout must not show a future value.");
        Check(CursorReadout.At(voltage.Series, voltage.Series.Samples[^1].Time + .001) == "—", "Readout must end at the signal's last sample.");
        SignalList.ScrollIntoView(voltage); await Render();
        var container = (ListBoxItem)SignalList.ItemContainerGenerator.ContainerFromItem(voltage);
        Check(Texts(container).Any(t => t.Text.StartsWith("Y1") && t.Text.Contains("48.56 V")), "Primary signal readout is not visibly bound.");
        Check(Texts(container).Any(t => t.Text.StartsWith("Y2") && t.Text.Contains("46.92 V") && t.Visibility == Visibility.Visible), "Secondary signal readout is not visibly bound: " + string.Join("; ", Texts(container).Select(t => t.Text + " [" + t.Visibility + "]")));
        var overlay = Chart.OverlayChart; CheckLines(overlay);
        var reading = overlay.CursorReadings.Single(r => r.Signal == voltage);
        Check(reading.Y1 == "48.56 V" && reading.Y2 == "46.92 V", "Chart readout differs from signal sidebar.");
        SaveScreenshot(Path.Combine(AppContext.BaseDirectory, "smoke-cursor-readouts.png"));

        var plot = overlay.PlotArea; var bounds = overlay.GetBounds();
        double ToX(double time) => plot.Left + (time - bounds.XMin) / (bounds.XMax - bounds.XMin) * plot.Width;
        double y = plot.Top + plot.Height * .5;
        overlay.BeginDrag(new Point(ToX(40), y)); overlay.ContinueDrag(new Point(ToX(30.025), y), ModifierKeys.None); overlay.EndDrag();
        Check(voltage.SecondaryCurrent == "46.18 V" && voltage.Current == "48.56 V" && Near(Chart.CursorTime, 20), "Dragging Y2 did not update just the secondary value.");
        overlay.BeginDrag(new Point(ToX(20), y)); overlay.ContinueDrag(new Point(ToX(10.025), y), ModifierKeys.None); overlay.EndDrag();
        Check(voltage.Current == "49.98 V" && Near(Timeline.Value, 10.025) && voltage.SecondaryCurrent == "46.18 V", "Dragging Y1 did not update primary values and Trace.");
        SetCursor(20); Chart.SecondaryCursorTime = 40;
        OnChartViewChanged(new ChartBounds(1, 5, -50, 100), ChartChange.TimePan); await Render();
        LocateCursorsButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); await Render();
        Check(Chart.GetBounds().XMin < 20 && Chart.GetBounds().XMax > 40 && Chart.CursorTime == 20 && Chart.SecondaryCursorTime == 40 && MeasurementLabel.Text.Contains("20 s"), "Locate cursors moved measurement times or left a cursor outside view.");
        CheckLines(overlay);

        foreach (int mode in new[] { 1, 2 })
        {
            LayoutPicker.SelectedIndex = mode; await Render();
            foreach (var chart in Chart.IndividualCharts)
            {
                chart.BringIntoView(); await Render();
                CheckLines(chart);
                var row = chart.CursorReadings.Single();
                Check(row.Y1 == row.Signal.Current && row.Y2 == row.Signal.SecondaryCurrent, "Stacked/floating chart does not share cursor values.");
            }
            if (mode == 2) SaveVisual(Chart.FloatingWindows.Single(w => w.Title.StartsWith("PackVoltage ·")), Path.Combine(AppContext.BaseDirectory, "smoke-cursor-window.png"));
        }
        SaveVisual(Chart.CreateExportVisual(), Path.Combine(AppContext.BaseDirectory, "smoke-cursor-export.png"));
        LayoutPicker.SelectedIndex = 0;
        Chart.SecondaryCursorTime = 20; await Render(); CheckLines(overlay);
        SaveScreenshot(Path.Combine(AppContext.BaseDirectory, "smoke-cursor-overlap.png"));
        ToggleY2_Click(this, new RoutedEventArgs()); await Render();
        Check(signals.All(s => !s.HasSecondaryCursor && s.SecondaryCurrent == "—") && overlay.CursorReadings.All(r => r.Y2 == null), "Closing Y2 left stale values.");
        Height = oldHeight; TraceRowHeight.Height = new GridLength(.95, GridUnitType.Star); GraphicRowHeight.Height = new GridLength(1.25, GridUnitType.Star);
        Fit(); SetCursor(25.2); await Render(); cursorReadoutVerified = true;
    }
}
