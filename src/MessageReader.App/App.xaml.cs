using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace MessageReader.App;

public partial class App : Application
{
    private void ButtonHover(object sender, MouseEventArgs e)
    {
        if (sender is not Button button || button.Template?.FindName("Hover", button) is not Border hover) return;
        var value = button.IsMouseOver ? .095 : 0;
        var current = hover.Opacity;
        hover.BeginAnimation(UIElement.OpacityProperty, null);
        hover.Opacity = value;
        if (MainWindow is MainWindow { Animate: true })
            hover.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(current, value, TimeSpan.FromMilliseconds(95)) { FillBehavior = FillBehavior.Stop });
    }

    private void ButtonPress(object sender, MouseEventArgs e)
    {
        if (sender is not Button button || button.Template?.FindName("ButtonFace", button) is not Grid face) return;
        double end = button.IsMouseCaptured && MainWindow is MainWindow { Animate: true } ? .965 : 1;
        var scale = new ScaleTransform(end, end);
        if (MainWindow is MainWindow { Animate: true } && face.RenderTransform is ScaleTransform previous)
        {
            var animation = new DoubleAnimation(previous.ScaleX, end, TimeSpan.FromMilliseconds(80)) { FillBehavior = FillBehavior.Stop };
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, animation);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, animation);
        }
        face.RenderTransform = scale;
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e); _ = CleanupSetup();
        DispatcherUnhandledException += (_, a) => { MessageBox.Show(a.Exception.Message, "MessageReader", MessageBoxButton.OK, MessageBoxImage.Error); a.Handled = true; };
        string? testFile = e.Args.Contains("--smoke") ? Path.Combine(Path.GetTempPath(), $"MessageReader-{Guid.NewGuid():N}.json") : null;
        var main = new MainWindow(testFile); MainWindow = main;
        if (testFile != null) main.Closed += (_, _) => File.Delete(testFile);
        if (testFile != null) main.Loaded += async (_, _) =>
        {
            try
            {
                main.UpdateLayout();
                main.SaveScreenshot(Path.Combine(AppContext.BaseDirectory, "smoke-start.png"));
                await main.VerifyResumeAsync();
                await main.OpenPaths(Path.Combine(AppContext.BaseDirectory, "samples", "demo.asc"), Path.Combine(AppContext.BaseDirectory, "samples", "demo.dbc"));
                await main.VerifyIrisAsync();
                main.SelectDemoSignals(); main.VerifyUi(); main.UpdateLayout();
                await main.VerifyTraceLayoutAsync();
                await main.VerifyWorkspaceAsync();
                await main.VerifyLinkedUiAsync();
                await main.VerifyRangeSelectionAsync();
                await main.VerifyChartGesturesAsync();
                await main.VerifyCursorReadoutsAsync();
                await main.VerifySignalFilterAsync(); main.VerifyAbout();
                await main.Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.ContextIdle);
                main.SaveScreenshot(Path.Combine(AppContext.BaseDirectory, "smoke-ui.png"));
                File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "smoke-result.txt"), main.SmokeStatus);
                Shutdown(0);
            }
            catch (Exception ex) { File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "smoke-result.txt"), ex.ToString()); Shutdown(1); }
        };
        else if (e.Args.Length > 0)
            main.Loaded += async (_, _) => await main.OpenPaths(e.Args.FirstOrDefault(p => p.EndsWith(".asc", StringComparison.OrdinalIgnoreCase) || p.EndsWith(".blf", StringComparison.OrdinalIgnoreCase)), e.Args.FirstOrDefault(p => p.EndsWith(".dbc", StringComparison.OrdinalIgnoreCase)));
        main.Show();
        if (!e.Args.Contains("--smoke"))
            _ = Dispatcher.InvokeAsync(() => main.CheckRelease(), System.Windows.Threading.DispatcherPriority.ApplicationIdle);
    }
    private static async Task CleanupSetup()
    {
        var path = Environment.GetEnvironmentVariable("MESSAGEREADER_FINISHED_SETUP");
        Environment.SetEnvironmentVariable("MESSAGEREADER_FINISHED_SETUP", null);
        if (string.IsNullOrEmpty(path)) return;
        try
        {
            var info = new FileInfo(path);
            var dir = info.Directory;
            if (dir?.Parent == null || !dir.Name.StartsWith("MessageReader-", StringComparison.Ordinal)
                || !string.Equals(dir.Parent.FullName, Path.TrimEndingDirectorySeparator(Path.GetTempPath()), StringComparison.OrdinalIgnoreCase)
                || !System.Text.RegularExpressions.Regex.IsMatch(info.Name, @"\AMessageReader-\d+\.\d+\.\d+-Setup\.exe\z")) return;
            for (int i = 0; i < 30; i++)
            {
                await Task.Delay(1000);
                try { info.Delete(); dir.Delete(); return; }
                catch (IOException) {} catch (UnauthorizedAccessException) {}
            }
        }
        catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex.Message); }
    }
}
