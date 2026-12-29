using System.IO;
using System.Text.Json;
using System.Windows;

namespace MessageReader.App;

public partial class MainWindow
{
    private sealed record Session
    {
        public string? Log { get; init; }
        public string[] Databases { get; init; } = [];
        public string[] Selected { get; init; } = [];
        public double Cursor { get; init; }
        public double? SecondCursor { get; init; }
        public double? ViewStart { get; init; }
        public double? ViewEnd { get; init; }
        public bool OnlySelected { get; init; }
        public bool Merged { get; init; }
        public bool Chronological { get; init; }
        public bool RelativeTime { get; init; }
        public int View { get; init; }
        public int Layout { get; init; }
        public bool ReduceMotion { get; init; }
    }

    private readonly string sessionFile;
    private Session lastSession = new();
    private bool demo;

    private void ReadSession()
    {
        try
        {
            if (File.Exists(sessionFile))
                lastSession = JsonSerializer.Deserialize<Session>(File.ReadAllText(sessionFile)) ?? new();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            // A damaged or unavailable preference file must never block startup.
            lastSession = new();
        }
        ReduceMotion.IsChecked = lastSession.ReduceMotion;
        dbcPaths = (lastSession.Databases ?? []).Where(File.Exists).ToArray();
        if (dbcPaths.Length > 0)
        {
            FileLabel.Text = string.Join(", ", dbcPaths.Select(Path.GetFileName));
            FileLabel.ToolTip = string.Join("\n", dbcPaths);
        }
    }

    private void SaveSession(bool databasesChanged = false)
    {
        if (!databasesChanged && (demo || recording == null) && ReduceMotion.IsChecked == lastSession.ReduceMotion) return;
        // Launching the bundled example should leave the user's log and DBCs intact.
        if (!demo && recording != null && logPath != null)
            lastSession = new Session
            {
                Log = logPath, Databases = dbcPaths,
                Selected = signals.Where(s => s.Selected).Select(s => s.Series.Key).ToArray(),
                Cursor = Chart.CursorTime, SecondCursor = Chart.SecondaryCursorTime,
                ViewStart = navigation?.Minimum, ViewEnd = navigation?.Maximum,
                OnlySelected = OnlySelected.IsChecked == true, Merged = isTraceMerged,
                Chronological = Chronological, RelativeTime = RelativeTime,
                View = ViewPicker.SelectedIndex, Layout = LayoutPicker.SelectedIndex
            };
        else if (databasesChanged)
            lastSession = lastSession with { Databases = dbcPaths };
        lastSession = lastSession with { ReduceMotion = ReduceMotion.IsChecked };

        string temp = sessionFile + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(sessionFile)!);
            File.WriteAllText(temp, JsonSerializer.Serialize(lastSession));
            File.Move(temp, sessionFile, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            StatusLabel.Text = "无法保存上次日志记录，当前操作不受影响。";
            try { File.Delete(temp); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    private async void Resume_Click(object sender, RoutedEventArgs e) => await ResumeAsync();

    private async Task ResumeAsync()
    {
        if (lastSession.Log is not { } path || loading != null) return;
        if (!File.Exists(path))
        {
            StatusLabel.Text = $"找不到 {Path.GetFileName(path)}，请点「新日志」重新选择。";
            return;
        }
        await LoadFiles(path, resume: lastSession);
    }

    private void RestoreView(Session session)
    {
        var log = recording!.Log;
        OnlySelected.IsChecked = session.OnlySelected && signals.Any(s => s.Selected);
        signalView?.Refresh();
        ViewPicker.SelectedIndex = Math.Clamp(session.View, 0, ViewPicker.Items.Count - 1);
        LayoutPicker.SelectedIndex = Math.Clamp(session.Layout, 0, LayoutPicker.Items.Count - 1);
        TraceLayoutPicker.SelectedIndex = session.Merged ? 0 : 1;
        ChronoToggle.IsChecked = session.Chronological;
        DeltaToggle.IsChecked = session.RelativeTime;
        TraceMode_Click(this, new RoutedEventArgs());
        if (session.ViewStart is double start && session.ViewEnd is double end && start < end && start < log.End && end > log.Start)
        {
            navigation!.SetView(start, end);
            ApplySharedViewport();
        }
        SetCursor(Math.Clamp(session.Cursor, log.Start, log.End));
        if (session.SecondCursor is double second)
            Chart.SecondaryCursorTime = Math.Clamp(second, log.Start, log.End);
    }
}
