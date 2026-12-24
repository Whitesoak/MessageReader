using System.IO;
using System.Windows;

namespace MessageReader.App;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e); _ = CleanupSetup();
        DispatcherUnhandledException += (_, a) => { MessageBox.Show(a.Exception.Message, "MessageReader", MessageBoxButton.OK, MessageBoxImage.Error); a.Handled = true; };
        var main = new MainWindow(); MainWindow = main;
        if (e.Args.Contains("--smoke")) main.Loaded += async (_, _) =>
        {
            try
            {
                await main.OpenPaths(Path.Combine(AppContext.BaseDirectory, "samples", "demo.asc"), Path.Combine(AppContext.BaseDirectory, "samples", "demo.dbc"));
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
        if (!e.Args.Contains("--smoke")) _ = main.CheckRelease();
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
