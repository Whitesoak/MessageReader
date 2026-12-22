using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Windows;
using Microsoft.Win32;

namespace MessageReader.Installer;

internal static class Update
{
    private const string Marker = ".message-reader-install.json";
    private static readonly Version Version = typeof(Update).Assembly.GetName().Version!;

    public static int Apply(string folder, string pid)
    {
        string root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        string exe = Path.Combine(root, "MessageReader.exe");
        bool restart = false;
        try
        {
            if (!int.TryParse(pid, out int id) || id <= 0 || !File.Exists(exe) ||
                !File.Exists(Path.Combine(root, "checksums.json"))) throw new IOException("未找到原程序。");
            Process? parent;
            try { parent = Process.GetProcessById(id); } catch (ArgumentException) { parent = null; }
            using (parent)
                if (parent != null && !parent.WaitForExit(30000)) throw new IOException("请关闭 MessageReader 后重试。");
            if (Process.GetProcessesByName("MessageReader").Any(p => string.Equals(p.MainModule?.FileName, exe, StringComparison.OrdinalIgnoreCase)))
                throw new IOException("仍有其他窗口正在运行，请关闭后重试。");
            restart = true;
            ReplaceFiles(root);
            restart = false;
            Start(exe, root);
            return 0;
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "MessageReader 更新失败", MessageBoxButton.OK, MessageBoxImage.Warning);
            if (restart && File.Exists(exe)) Start(exe, root);
            return 1;
        }
    }

    private static void Start(string exe, string root)
    {
        var info = new ProcessStartInfo(exe) { WorkingDirectory = root, UseShellExecute = false };
        info.Environment["MESSAGEREADER_FINISHED_SETUP"] = Environment.ProcessPath;
        Process.Start(info);
    }

    internal static void ReplaceFiles(string root)
    {
        string current = Path.Combine(root, "MessageReader.dll");
        if (AssemblyName.GetAssemblyName(current).Version >= Version) throw new IOException("当前版本无需更新。");
        string staging = Directory.CreateDirectory(Path.Combine(root, ".update-" + Guid.NewGuid().ToString("N"))).FullName;
        string backup = Path.Combine(staging, "backup");
        var applied = new Stack<(string Path, string? Backup)>();
        bool keep = false;
        try
        {
            var files = Program.Extract(staging);
            if (AssemblyName.GetAssemblyName(Path.Combine(staging, "MessageReader.dll")).Version != Version)
                throw new InvalidDataException("安装包版本不匹配。");
            string marker = Path.Combine(root, Marker);
            bool installed = File.Exists(marker);
            if (installed)
            {
                using var old = JsonDocument.Parse(File.ReadAllText(marker));
                var shortcuts = old.RootElement.GetProperty("Shortcuts").Deserialize<string[]>();
                using (var stream = typeof(Update).Assembly.GetManifestResourceStream("uninstall.ps1")!)
                using (var script = File.Create(Path.Combine(staging, "uninstall.ps1"))) stream.CopyTo(script);
                files.Add("uninstall.ps1");
                files.Add(Marker);
                File.WriteAllText(Path.Combine(staging, Marker), JsonSerializer.Serialize(new { Product = "MessageReader", Files = files, Shortcuts = shortcuts }));
            }
            foreach (string relative in files)
            {
                string source = Path.Combine(staging, relative);
                string dest = Path.Combine(root, relative);
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                if (File.Exists(dest))
                {
                    string copy = Path.Combine(backup, relative);
                    Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
                    File.Replace(source, dest, copy);
                    applied.Push((dest, copy));
                }
                else
                {
                    File.Move(source, dest);
                    applied.Push((dest, null));
                }
            }
            if (installed)
            {
                using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\MessageReader", true);
                if (string.Equals(key?.GetValue("InstallLocation") as string, root, StringComparison.OrdinalIgnoreCase))
                    key!.SetValue("DisplayVersion", Version.ToString(3));
            }
        }
        catch
        {
            while (applied.TryPop(out var item))
            {
                try
                {
                    if (item.Backup == null) File.Delete(item.Path);
                    else File.Move(item.Backup, item.Path, true);
                }
                catch { keep = true; }
            }
            if (keep) throw new IOException("部分文件无法还原，备份保留在 " + backup);
            throw;
        }
        finally
        {
            if (!keep) try { Directory.Delete(staging, true); } catch (IOException) {} catch (UnauthorizedAccessException) {}
        }
    }
}
