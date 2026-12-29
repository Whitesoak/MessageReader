using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace MessageReader.Installer;

public static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        if (args.Length == 3 && args[0] == "--update") return Update.Apply(args[1], args[2]);
        // Automated packaging verification is confined to the caller's explicit target.
        if (args.Length == 2 && args[0] == "--extract")
        {
            try { Extract(args[1]); return 0; }
            catch (Exception ex) { File.WriteAllText(args[1] + ".error.log", ex.ToString()); return 1; }
        }
        if (args.Length == 2 && args[0] == "--smoke")
        {
            try
            {
                var checkApp = new Application();
                var checkWindow = new SetupWindow();
                checkWindow.Loaded += async (_, _) =>
                {
                    await checkWindow.Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.ContextIdle);
                    File.WriteAllText(args[1], $"OK installer-ui icon={checkWindow.Icon.Width} window={checkWindow.ActualWidth}x{checkWindow.ActualHeight}");
                    checkWindow.Close();
                };
                return checkApp.Run(checkWindow);
            }
            catch (Exception ex) { File.WriteAllText(args[1], ex.ToString()); return 1; }
        }
        var app = new Application(); return app.Run(new SetupWindow());
    }
    public static List<string> Extract(string target)
    {
        string root = Path.GetFullPath(target).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        if (root == Path.GetPathRoot(root)) throw new InvalidOperationException("安装目录不能是磁盘根目录。");
        var assembly = Assembly.GetExecutingAssembly();
        using var resource = assembly.GetManifestResourceStream("payload.zip") ?? throw new InvalidDataException("安装数据丢失。");
        using var zip = new ZipArchive(resource, ZipArchiveMode.Read);
        var files = new List<string>();
        foreach (var entry in zip.Entries)
        {
            string path = Path.GetFullPath(Path.Combine(root, entry.FullName));
            if (!path.StartsWith(root, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("安装数据包含非法路径。");
            if (entry.Name.Length == 0) continue;
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            using (var input = entry.Open())
            using (var output = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None)) input.CopyTo(output);
            files.Add(entry.FullName);
        }
        // Verify the actual files written to disk against hashes created before packaging.
        var manifest = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(Path.Combine(root, "checksums.json"))) ?? throw new InvalidDataException("校验清单无效。");
        foreach (var pair in manifest)
        {
            string path = Path.GetFullPath(Path.Combine(root, pair.Key));
            if (!path.StartsWith(root, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("校验路径无效。");
            using var file = File.OpenRead(path);
            if (!Convert.ToHexString(SHA256.HashData(file)).Equals(pair.Value, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException($"文件校验失败：{pair.Key}");
        }
        return files;
    }
    public static void Install(string target, bool desktop)
    {
        target = Path.GetFullPath(target);
        string marker = Path.Combine(target, ".message-reader-install.json");
        if (Directory.Exists(target) && Directory.EnumerateFileSystemEntries(target).Any())
        {
            if (!File.Exists(marker)) throw new InvalidOperationException("目标文件夹不为空，请选择空文件夹或已有的 MessageReader 安装目录。");
            using var existing = JsonDocument.Parse(File.ReadAllText(marker));
            if (existing.RootElement.GetProperty("Product").GetString() != "MessageReader") throw new InvalidOperationException("目标目录不是 MessageReader 安装目录。");
        }
        if (Process.GetProcessesByName("MessageReader").Any()) throw new InvalidOperationException("请先关闭正在运行的 MessageReader，再安装。");
        // Record owned files before writing them so a failed or interrupted installation
        // can be retried or uninstalled without treating the user's directory as disposable.
        Directory.CreateDirectory(target);
        using (var payload = Assembly.GetExecutingAssembly().GetManifestResourceStream("payload.zip")!)
        using (var archive = new ZipArchive(payload, ZipArchiveMode.Read))
            File.WriteAllText(marker, JsonSerializer.Serialize(new { Product = "MessageReader", Files = archive.Entries.Where(e => e.Name.Length > 0).Select(e => e.FullName).Concat(["uninstall.ps1", ".message-reader-install.json"]).ToArray(), Shortcuts = Array.Empty<string>() }), new UTF8Encoding(true));
        var files = Extract(target);
        using (var resource = Assembly.GetExecutingAssembly().GetManifestResourceStream("uninstall.ps1")!)
        using (var file = File.Create(Path.Combine(target, "uninstall.ps1"))) resource.CopyTo(file);
        files.Add("uninstall.ps1"); files.Add(".message-reader-install.json");
        string startLink = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "MessageReader.lnk");
        string desktopLink = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "MessageReader.lnk");
        var shortcuts = new List<string>();
        Shortcut(startLink, Path.Combine(target, "MessageReader.exe")); shortcuts.Add(startLink);
        if (desktop) { Shortcut(desktopLink, Path.Combine(target, "MessageReader.exe")); shortcuts.Add(desktopLink); }
        File.WriteAllText(marker, JsonSerializer.Serialize(new { Product = "MessageReader", Files = files, Shortcuts = shortcuts }, new JsonSerializerOptions { WriteIndented = true }), new UTF8Encoding(true));
        using var key = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\MessageReader");
        key.SetValue("DisplayName", "MessageReader"); key.SetValue("DisplayVersion", Assembly.GetExecutingAssembly().GetName().Version!.ToString(3)); key.SetValue("Publisher", "MessageReader");
        key.SetValue("InstallLocation", target); key.SetValue("DisplayIcon", Path.Combine(target, "MessageReader.exe"));
        key.SetValue("UninstallString", $"powershell.exe -NoProfile -ExecutionPolicy Bypass -File \"{Path.Combine(target, "uninstall.ps1")}\"");
        key.SetValue("NoModify", 1, RegistryValueKind.DWord); key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
    }
    private static void Shortcut(string path, string executable)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        Type type = Type.GetTypeFromProgID("WScript.Shell") ?? throw new InvalidOperationException("Windows 快捷方式组件不可用。");
        dynamic shell = Activator.CreateInstance(type)!;
        dynamic link = shell.CreateShortcut(path);
        link.TargetPath = executable; link.WorkingDirectory = Path.GetDirectoryName(executable); link.Description = "ASC / BLF / DBC CAN Trace & Graphic"; link.Save();
        System.Runtime.InteropServices.Marshal.FinalReleaseComObject(link); System.Runtime.InteropServices.Marshal.FinalReleaseComObject(shell);
    }
}

public sealed class SetupWindow : Window
{
    private readonly TextBox path;
    private readonly CheckBox desktop;
    private readonly Button install;
    private readonly TextBlock status;
    private readonly ProgressBar progress;
    private bool busy;
    public SetupWindow()
    {
        Title = "安装 MessageReader"; Width = 620; Height = 420; ResizeMode = ResizeMode.NoResize; WindowStartupLocation = WindowStartupLocation.CenterScreen;
        using (var icon = typeof(SetupWindow).Assembly.GetManifestResourceStream("analysis.png") ?? throw new InvalidDataException("图标资源丢失。"))
            Icon = BitmapFrame.Create(icon, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        Background = new SolidColorBrush(Color.FromRgb(27, 25, 37)); Foreground = Brushes.White; FontFamily = new FontFamily("Segoe UI, Microsoft YaHei UI");
        var panel = new StackPanel { Margin = new Thickness(30) }; Content = panel;
        var heading = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 12) };
        heading.Children.Add(new Image { Source = Icon, Width = 36, Height = 36, Margin = new Thickness(0, 0, 12, 0) });
        heading.Children.Add(new TextBlock { Text = "MessageReader", FontSize = 27, Foreground = new SolidColorBrush(Color.FromRgb(198, 165, 255)), VerticalAlignment = VerticalAlignment.Center });
        panel.Children.Add(heading);
        panel.Children.Add(new TextBlock { Text = "ASC / BLF · DBC 解码 · Trace + Graphic", FontSize = 14, Margin = new Thickness(0, 0, 0, 13) });
        panel.Children.Add(new TextBlock { Text = "安装到当前用户目录，无需管理员权限。\n已包含 .NET 桌面运行时，可离线使用，无需另外安装环境。", Foreground = Brushes.LightGray, Margin = new Thickness(0, 0, 0, 20) });
        path = new TextBox { Text = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "MessageReader"), Padding = new Thickness(8), Margin = new Thickness(0, 0, 0, 12) }; panel.Children.Add(path);
        desktop = new CheckBox { Content = "创建桌面快捷方式", Foreground = Brushes.White, IsChecked = true, Margin = new Thickness(0, 0, 0, 17) }; panel.Children.Add(desktop);
        install = new Button { Content = "安装 MessageReader", Padding = new Thickness(14, 8, 14, 8), HorizontalAlignment = HorizontalAlignment.Left }; panel.Children.Add(install);
        progress = new ProgressBar { Height = 5, Margin = new Thickness(0, 14, 0, 8), Visibility = Visibility.Collapsed, IsIndeterminate = true }; panel.Children.Add(progress);
        status = new TextBlock { Foreground = Brushes.LightGray, TextWrapping = TextWrapping.Wrap }; panel.Children.Add(status);
        install.Click += async (_, _) =>
        {
            if (install.Tag is string exe) { Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true }); Close(); return; }
            string target = path.Text; bool shortcut = desktop.IsChecked == true;
            busy = true; install.IsEnabled = path.IsEnabled = desktop.IsEnabled = false; progress.Visibility = Visibility.Visible; status.Text = "正在解压并校验文件…";
            try
            {
                await System.Threading.Tasks.Task.Run(() => Program.Install(target, shortcut));
                status.Text = "安装完成。可在 Windows「已安装的应用」中卸载。"; install.Content = "启动 MessageReader"; install.Tag = Path.Combine(target, "MessageReader.exe");
            }
            catch (Exception ex) { status.Text = "安装失败：" + ex.Message; path.IsEnabled = desktop.IsEnabled = true; }
            finally { busy = false; install.IsEnabled = true; progress.Visibility = Visibility.Collapsed; }
        };
        Closing += (_, e) => { if (busy) e.Cancel = true; };
    }
}
