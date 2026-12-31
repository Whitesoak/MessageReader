using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using MessageReader.Core;
using Microsoft.Win32;

namespace MessageReader.App;

public partial class MainWindow : Window
{
    private Recording? recording;
    private readonly HashSet<Task> exports = [];
    private string? logPath;
    private string[] dbcPaths = [];
    private CancellationTokenSource? loading;
    private readonly ObservableCollection<SignalItem> signals = [];
    private readonly ObservableCollection<TraceRow> traceRows = [];
    private readonly HashSet<string> expandedTraceKeys = [];
    private bool isTraceMerged;
    private ICollectionView? signalView;
    private readonly DispatcherTimer playback = new() { Interval = TimeSpan.FromMilliseconds(40) };
    private readonly Stopwatch playbackClock = new();
    private double playbackStart;
    private bool updating;
    private static readonly string[] Palette = ["#86B8FF", "#58DDBD", "#FFA363", "#C7A0FF", "#FF8BA7", "#64D9EB", "#F6CA70", "#C8DF83"];
    public string SmokeStatus => $"OK v{ReleaseInfo.Current} frames={recording?.Log.Frames.Count} signals={signals.Count} selected={signals.Count(s => s.Selected)} trace={traceRows.Count} extended-ui={(linkedUiVerified ? "passed" : "not run")} axis-cursors={(chartGesturesVerified ? "passed" : "not run")} signal-filter={(signalFilterVerified ? "passed" : "not run")} range-select={(rangeSelectionVerified ? "passed" : "not run")} cursor-readout={(cursorReadoutVerified ? "passed" : "not run")}";
    public void VerifyUi()
    {
        if (recording == null || signals.Count != 11) throw new InvalidOperationException("UI data not bound.");
        XMinInput.Text = "10"; XMaxInput.Text = "20"; YMinInput.Text = "-50"; YMaxInput.Text = "100"; ApplyAxis();
        if (Chart.GetBounds() != new ChartBounds(10, 20, -50, 100)) throw new InvalidOperationException("Manual chart bounds failed.");
        XMinInput.Text = ""; XMaxInput.Text = ""; YMinInput.Text = ""; YMaxInput.Text = ""; ApplyAxis();
        var bounds = Chart.GetBounds();
        if (bounds.XMin != recording.Log.Start || bounds.XMax != recording.Log.End || bounds.YMin >= -30 || bounds.YMax <= 90) throw new InvalidOperationException("Auto fit failed.");
        SignalSearch.Text = "PackVoltage";
        if (signalView!.Cast<SignalItem>().Count() != 1) throw new InvalidOperationException("Signal search failed.");
        SignalSearch.Text = "";
        SetCursor(10.025);
        if (traceRows.Count != 2 || traceRows.Any(r => r.Frame == null || r.Frame.Time > 10.025)) throw new InvalidOperationException("Trace snapshot failed.");
        if (DecodedGrid.Items.Count != 6) throw new InvalidOperationException("Trace signals missing.");
        Fit(); SelectDemoSignals();
    }

    public MainWindow(string? settingsPath = null)
    {
        InitializeComponent();
        VersionLabel.Text = ReleaseInfo.Current.ToString();
        ActiveView = WorkspaceView.Combined;
        sessionFile = settingsPath ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MessageReader", "session.json");
        ReadSession();
        UpdatePresentation();
        Loaded += (_, _) => Reveal(WelcomeBody, 7);
        InitializeTraceResize();
        StopRules.ItemsSource = stopRules;
        PassRules.ItemsSource = passRules;
        ApplyTraceLayout();
        Width = Math.Max(MinWidth, Math.Min(1160, SystemParameters.WorkArea.Width * .82));
        Height = Math.Max(MinHeight, Math.Min(720, SystemParameters.WorkArea.Height * .92));
        TraceGrid.ItemsSource = traceRows;
        SignalList.ItemsSource = signals;
        signalView = CollectionViewSource.GetDefaultView(signals);
        signalView.Filter = MatchesSignalList;
        Chart.CursorChanged += time => { StopPlayback(); SetCursor(time); };
        Chart.FitRequested += Fit;
        Chart.ViewChanged += OnChartViewChanged;
        Chart.MeasurementChanged += UpdateMeasurement;
        playback.Tick += (_, _) =>
        {
            if (recording == null) { StopPlayback(); return; }
            double t = playbackStart + playbackClock.Elapsed.TotalSeconds;
            SetCursor(Math.Min(t, recording.Log.End), true);
            if (t >= recording.Log.End) StopPlayback();
        };
        Closing += (_, _) => { SaveSession(); loading?.Cancel(); StopScrolling(); StopPlayback(); Chart.Dispose(); };
        Closed += (_, _) => ReleaseLog(recording?.Log);
    }
    private async void ReleaseLog(LogData? log)
    {
        if (log == null) return;
        // Canceled plot workers and CSV exports can still be reading this file.
        try { await Task.WhenAll(exports.Append(Chart.StopPlotReads())).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing); }
        finally { log.Dispose(); }
    }
    private static string F(double value) => value.ToString("G12", CultureInfo.InvariantCulture);
    private void Minimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void Maximize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    private void Close_Click(object sender, RoutedEventArgs e) => Close();
    private async void OpenLog_Click(object sender, RoutedEventArgs e)
    {
        if (loading != null) return;
        var dialog = new OpenFileDialog { Filter = "CAN 日志 (*.asc;*.blf)|*.asc;*.blf", Title = "打开 CAN 日志" };
        if (dialog.ShowDialog(this) == true) await LoadFiles(dialog.FileName);
    }
    private async void OpenDbc_Click(object sender, RoutedEventArgs e)
    {
        if (loading != null) return;
        var dialog = new OpenFileDialog { Filter = "DBC 数据库 (*.dbc)|*.dbc", Multiselect = true, Title = "选择 DBC（可多选；替换当前数据库）" };
        if (dialog.ShowDialog(this) == true) await LoadFiles(logPath, dialog.FileNames, true);
    }
    public Task OpenPaths(string? log, string? dbc) => LoadFiles(log ?? logPath, dbc == null ? null : [dbc], log == null);
    private async Task LoadFiles(string? newLogPath, string[]? databases = null, bool keepLog = false, Session? resume = null, bool isDemo = false)
    {
        if (loading != null) return;
        using var cts = new CancellationTokenSource(); loading = cts;
        StopScrolling(); StopPlayback(); SetBusy(true); StatusLabel.Text = "正在读取文件…";
        LogData? pending = null;
        try
        {
            var existing = recording;
            if (newLogPath != null) newLogPath = Path.GetFullPath(newLogPath);
            var previous = lastSession.Databases ?? [];
            var newDbcPaths = databases?.Select(Path.GetFullPath).ToArray() ?? previous.Where(File.Exists).ToArray();
            int missing = databases == null ? previous.Length - newDbcPaths.Length : 0;
            bool reuseLog = keepLog && newLogPath != null && newLogPath == logPath && existing != null;
            double weight = reuseLog ? 0 : newDbcPaths.Length == 0 ? 1 : .7;
            void Report(string stage, double value)
            {
                if (loading != cts) return;
                LoadProgress.Value = Math.Clamp(value, 0, 1);
                StatusLabel.Text = $"{stage}  {LoadProgress.Value:P0} · {Path.GetFileName(newLogPath)}";
            }
            var progress = new Progress<double>(p => Report("读取报文并建立索引", p * weight));
            var decoding = new Progress<double>(p => Report("建立 DBC 信号索引", weight + p * (1 - weight)));
            var result = await Task.Run(() =>
            {
                var db = DbcDatabase.LoadMany(newDbcPaths); cts.Token.ThrowIfCancellationRequested();
                if (newLogPath == null) return (Recording: (Recording?)null, Database: db);
                var log = reuseLog ? existing!.Log : pending = LogReader.Load(newLogPath, progress, cts.Token);
                cts.Token.ThrowIfCancellationRequested();
                return (Recording: (Recording?)new Recording(log, db, cts.Token, decoding), Database: db);
            }, cts.Token);
            cts.Token.ThrowIfCancellationRequested();
            recording = result.Recording; logPath = newLogPath; dbcPaths = newDbcPaths;
            demo = isDemo || (reuseLog && demo);
            pending = null;
            if (existing?.Log != recording?.Log) ReleaseLog(existing?.Log);
            OnlySelected.IsChecked = false;
            Rebuild(resume); RebuildMessageFilters(result.Database); RefreshSignalFilter();
            UpdatePresentation();
            if (resume != null) RestoreView(resume);
            FileLabel.Text = (logPath == null ? "未打开日志" : Path.GetFileName(logPath)) + "   /   " + (dbcPaths.Length == 0 ? "未加载 DBC · 显示原始报文" : string.Join(", ", dbcPaths.Select(Path.GetFileName)));
            FileLabel.ToolTip = (logPath ?? "") + "\n" + string.Join("\n", dbcPaths);
            if (recording == null) StatusLabel.Text = $"● DBC 已加载 · {result.Database.Messages.Count} 个报文定义 · 请打开 ASC / BLF";
            else
            {
                var log = recording.Log;
                string duration = log.End - log.Start >= 3600 ? TimeNavigation.FormatElapsed(log.End - log.Start) : $"{log.End - log.Start:F3} s";
                StatusLabel.Text = $"● {log.Frames.Count:N0} 帧 · {recording.MessageFrames.Count} 个报文 · {signals.Count} 个信号 · 时长 {duration} · 跳过其他对象 {log.SkippedObjects:N0}";
                FileLabel.ToolTip += $"\n{log.Start:F6} — {log.End:F6} s · {log.Frames.Count:N0} 帧";
                if (log.IndexBytes > 0) FileLabel.ToolTip += $"\n临时索引 {log.IndexBytes / 1048576.0:N1} MiB · 关闭日志后释放";
                var warnings = recording.Log.Warnings.Concat(result.Database.Warnings).ToArray();
                StatusLabel.ToolTip = warnings.Length == 0 ? StatusLabel.Text : string.Join("\n", warnings);
                if (warnings.Length > 0) MessageBox.Show(this, string.Join("\n", warnings.Take(12)), "读取提示", MessageBoxButton.OK, MessageBoxImage.Information);
                if (dbcPaths.Length > 0 && signals.Count == 0) MessageBox.Show(this, "日志已打开，但 DBC 未解码出信号。请核对报文 ID、标准/扩展帧标志和数据长度。", "未匹配到信号", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            if (!demo) SaveSession(databasesChanged: true);
            if (missing > 0) StatusLabel.Text += $" · {missing} 个 DBC 不可用，请在「文件」中重新选择。";
        }
        catch (OperationCanceledException) { StatusLabel.Text = "已取消读取，保留原有数据。"; }
        catch (IOException ex) when ((ex.HResult & 0xffff) is 39 or 112)
        {
            StatusLabel.Text = "临时磁盘空间不足，保留原有数据。";
            MessageBox.Show(this, $"无法完成日志索引，请释放临时目录所在磁盘的空间后重试。\n{Path.GetTempPath()}", "无法打开文件", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        catch (Exception ex) { StatusLabel.Text = "读取失败，保留原有数据。"; MessageBox.Show(this, ex.Message, "无法打开文件", MessageBoxButton.OK, MessageBoxImage.Error); }
        finally { pending?.Dispose(); loading = null; SetBusy(false); }
    }
    private void SetBusy(bool busy)
    {
        WelcomeActions.IsEnabled = OpenLogButton.IsEnabled = OpenDbcButton.IsEnabled = DemoMenu.IsEnabled = DemoButton.IsEnabled = !busy;
        LoadProgress.Value = 0; LoadProgress.Visibility = CancelButton.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
    }
    private void Cancel_Click(object sender, RoutedEventArgs e) => loading?.Cancel();
    private void Rebuild(Session? resume)
    {
        ResetTraceSource();
        Chart.SecondaryCursorTime = null;
        var selected = resume?.Selected?.ToHashSet() ?? signals.Where(s => s.Selected).Select(s => s.Series.Key).ToHashSet();
        signals.Clear(); signalColors.Clear(); traceRows.Clear(); DecodedGrid.ItemsSource = null;
        if (recording != null)
        {
            navigation = new TimeNavigation(0, Math.Max(recording.Log.End, 1e-6));
            int i = 0;
            foreach (var series in recording.Series)
            {
                var brush = (SolidColorBrush)new BrushConverter().ConvertFromString(Palette[i++ % Palette.Length])!; brush.Freeze();
                var item = new SignalItem { Series = series, Color = brush, Selected = selected.Contains(series.Key) };
                signalColors[series.Key] = brush;
                item.SelectionChanged += SelectionChanged; signals.Add(item);
            }
            Chart.RecordStart = 0; Chart.RecordEnd = Math.Max(recording.Log.End, 1e-6);
            updating = true; Timeline.Minimum = recording.Log.Start; Timeline.Maximum = Math.Max(recording.Log.End, recording.Log.Start + .000001); Timeline.Value = recording.Log.Start; updating = false;
            StartLabel.Text = $"{recording.Log.Start:F6} s"; EndLabel.Text = $"{recording.Log.End:F6} s";
            EndLabel.ToolTip = $"结束时间 {TimeNavigation.FormatElapsed(recording.Log.End)} · 点击定位最后一帧";
        }
        else navigation = null;
        Chart.Signals = signals.ToList(); RefreshSignalFilter(); ScrollToFirstFilteredSignal(); Fit(); SetCursor(recording?.Log.Start ?? 0);
    }
    private void SelectionChanged()
    {
        if (Chart == null || refreshingSignalFilter) return;
        if (OnlySelected.IsChecked == true && !signals.Any(s => s.Selected)) OnlySelected.IsChecked = false;
        RefreshSignalFilter();
    }
    private void SignalSearch_Changed(object sender, TextChangedEventArgs e) { signalView?.Refresh(); ScrollToFirstFilteredSignal(); }
    private void TraceSearch_Changed(object sender, TextChangedEventArgs e) { chronologicalRows = null; if (TraceGrid != null) RefreshTrace(); }
    private void ClearSignals_Click(object sender, RoutedEventArgs e)
    {
        OnlySelected.IsChecked = false;
        SetSignalSelection(signals, false);
    }

    private void SetSignalSelection(IEnumerable<SignalItem> items, bool selected)
    {
        // One refresh for a whole drag selection, including in stacked mode.
        refreshingSignalFilter = true;
        try { foreach (var signal in items) signal.Selected = selected; }
        finally { refreshingSignalFilter = false; }
        RefreshSignalFilter();
    }
    private void Timeline_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (updating || Chart == null) return;
        if (playback.IsEnabled) { playbackStart = e.NewValue; playbackClock.Restart(); }
        SetCursor(e.NewValue, true);
    }
    private void SetCursor(double time, bool followViewport = false)
    {
        if (navigation != null)
        {
            navigation.Seek(time, followViewport); time = navigation.Cursor;
            if (followViewport) ApplySharedViewport();
        }
        updating = true; Timeline.Value = time; updating = false;
        UpdateCursor(time);
    }
    private void UpdateCursor(double time)
    {
        CursorInput.Text = time.ToString("F6", CultureInfo.InvariantCulture); Chart.CursorTime = time;
        RefreshTrace(cursorOnly: true); Chart.InvalidateVisual();
    }
    private void Trace_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (refreshingTrace || e.Source != TraceGrid) return;
        if (chronologicalRows != null && e.AddedItems.Count == 1 && e.AddedItems[0] is TraceRow { Frame: { } frame } selected)
        {
            chronologicalRows.Selected = selected;
            StopPlayback();
            refreshingTrace = true;
            try { SetCursor(frame.Time, true); }
            finally { refreshingTrace = false; }
        }
        UpdateDecoded();
    }
    private void UpdateDecoded()
    {
        if (DecodedGrid == null || isTraceMerged) return;
        if ((chronologicalRows?.Selected ?? TraceGrid.SelectedItem as TraceRow)?.Frame is not CanFrame frame || recording == null) { DecodedGrid.ItemsSource = null; return; }
        DecodedGrid.ItemsSource = DecodeRows(frame, DecodedGrid.ItemsSource as IReadOnlyList<DecodedRow>);
    }
    private void CursorInput_KeyDown(object sender, KeyEventArgs e) { if (e.Key == Key.Enter) { CommitCursor(); e.Handled = true; } }
    private void CursorInput_LostFocus(object sender, KeyboardFocusChangedEventArgs e) => CommitCursor();
    private void CommitCursor()
    {
        if (TimeNavigation.TryParseTime(CursorInput.Text, out double time)) { StopPlayback(); SetCursor(time, true); }
        else CursorInput.Text = Chart.CursorTime.ToString("F6", CultureInfo.InvariantCulture);
    }
    private void GoToEndpoint(object sender, MouseButtonEventArgs e)
    {
        if (recording == null) return;
        StopPlayback();
        SetCursor(sender == EndLabel ? recording.Log.End : recording.Log.Start, true);
    }
    private void Play_Click(object sender, RoutedEventArgs e)
    {
        if (playback.IsEnabled) { StopPlayback(); return; }
        if (recording == null) return;
        if (Timeline.Value >= recording.Log.End) SetCursor(recording.Log.Start);
        playbackStart = Timeline.Value; playbackClock.Restart(); playback.Start(); PlayButton.Content = "Ⅱ";
    }
    private void StopPlayback() { playback.Stop(); playbackClock.Stop(); if (PlayButton != null) PlayButton.Content = "▶"; }
    private void Fit_Click(object sender, RoutedEventArgs e) { Fit(); AxisPopup.IsOpen = false; }
    private void Fit()
    {
        foreach (var signal in signals.Where(s => s.OffsetX != 0 || s.OffsetY != 0)) signal.ResetOffsets();
        UpdateMeasurement();
        Chart.XMin = Chart.XMax = Chart.YMin = Chart.YMax = null;
        navigation?.Fit(); Chart.FitY();
        XMinInput.Text = XMaxInput.Text = YMinInput.Text = YMaxInput.Text = ""; ApplySharedViewport(); Chart.InvalidateVisual();
    }
    private static double? Axis(TextBox input)
    {
        if (string.IsNullOrWhiteSpace(input.Text)) return null;
        if (!double.TryParse(input.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out double n) || !double.IsFinite(n)) throw new FormatException("轴范围请输入有限数字，小数点使用英文 .；留空表示自动。");
        return n;
    }
    private void ApplyAxis_Click(object sender, RoutedEventArgs e) => ApplyAxis();
    private void Axis_KeyDown(object sender, KeyEventArgs e) { if (e.Key == Key.Enter) { ApplyAxis(); e.Handled = true; } }
    private void ApplyAxis()
    {
        try
        {
            double? x0 = Axis(XMinInput), x1 = Axis(XMaxInput), y0 = Axis(YMinInput), y1 = Axis(YMaxInput);
            if (navigation != null && (x0 < navigation.Start || x0 > navigation.End || x1 < navigation.Start || x1 > navigation.End))
                throw new FormatException($"X 轴范围必须在 0 到 {F(recording!.Log.End)} s 之间。");
            if (x0 != null && x1 != null && x0 >= x1 || y0 != null && y1 != null && y0 >= y1) throw new FormatException("最小值必须小于最大值。");
            if (x0.HasValue && x1.HasValue && (!double.IsFinite(x1.Value - x0.Value) || x1.Value - x0.Value < 1e-12) || y0.HasValue && y1.HasValue && (!double.IsFinite(y1.Value - y0.Value) || y1.Value - y0.Value < 1e-12)) throw new FormatException("轴跨度过大或过小，请调整范围。");
            navigation?.SetView(x0, x1);
            Chart.XMin = navigation?.Minimum ?? x0; Chart.XMax = navigation?.Maximum ?? x1;
            if (Chart.Layout == ChartLayout.Overlay) { Chart.YMin = y0; Chart.YMax = y1; }
            ApplySharedViewport();
            Chart.InvalidateVisual();
            AxisPopup.IsOpen = false;
        }
        catch (FormatException ex) { MessageBox.Show(this, ex.Message, "轴范围无效", MessageBoxButton.OK, MessageBoxImage.Information); }
    }
    private async void Demo_Click(object sender, RoutedEventArgs e)
    {
        if (loading != null) return;
        string directory = Path.Combine(AppContext.BaseDirectory, "samples");
        var previous = recording;
        if (!demo && recording != null) SaveSession();
        await LoadFiles(Path.Combine(directory, "demo.asc"), [Path.Combine(directory, "demo.dbc")], isDemo: true);
        if (recording != null && recording != previous) ShowDemo(previous == null);
    }
    private void ShowDemo(bool firstOpen)
    {
        if (firstOpen)
        {
            TraceLayoutPicker.SelectedIndex = 0;
            ChronoToggle.IsChecked = true;
            TraceMode_Click(ChronoToggle, new RoutedEventArgs());
        }
        SignalSearch.Clear();
        SelectDemoSignals();
        OnlySelected.IsChecked = true;
        OnlySelected_Click(OnlySelected, new RoutedEventArgs());
    }
    public void SelectDemoSignals()
    {
        SetSignalSelection(signals.Where(s => s.Name is "PackVoltage" or "PackCurrent" or "SOC"), true);
        if (recording != null) SetCursor(recording.Log.Start + (recording.Log.End - recording.Log.Start) * .42);
    }
    private async void Window_Drop(object sender, DragEventArgs e)
    {
        if (loading != null || !e.Data.GetDataPresent(DataFormats.FileDrop)) return;
        e.Handled = true;
        await OpenDroppedFiles((string[])e.Data.GetData(DataFormats.FileDrop));
    }
    private void Window_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && Chart.DragZoom) { BoxZoom.IsChecked = false; BoxZoom_Click(sender, e); e.Handled = true; }
        if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.O) { OpenLog_Click(sender, e); e.Handled = true; }
        if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.D) { OpenDbc_Click(sender, e); e.Handled = true; }
        if (e.Key == Key.Home && Keyboard.FocusedElement is not TextBox) { Fit(); e.Handled = true; }
    }
    private async void ExportCsv_Click(object sender, RoutedEventArgs e)
    {
        var chosen = signals.Where(s => s.Selected && s.IncludedByFilter).ToArray();
        if (chosen.Length == 0) { MessageBox.Show(this, "请先在信号栏勾选需要导出的信号。", "导出 CSV"); return; }
        var dialog = new SaveFileDialog { Filter = "CSV (*.csv)|*.csv", FileName = "signals.csv" };
        if (dialog.ShowDialog(this) != true) return;
        Task? export = null;
        try
        {
            export = Task.Run(() =>
            {
                using var writer = new StreamWriter(dialog.FileName, false, new UTF8Encoding(true));
                writer.WriteLine("Time_s,Channel,Message,Signal,Value,Unit");
                static string Escape(string s) => "\"" + s.Replace("\"", "\"\"") + "\"";
                foreach (var item in chosen)
                    foreach (var sample in item.Series.Samples) writer.WriteLine($"{sample.Time.ToString("G17", CultureInfo.InvariantCulture)},{item.Series.Channel},{Escape(item.Series.Message)},{Escape(item.Name)},{sample.Value.ToString("G17", CultureInfo.InvariantCulture)},{Escape(item.Series.Unit)}");
            });
            exports.Add(export);
            await export;
            StatusLabel.Text = $"已导出 {chosen.Length} 个信号（全部时间点）：{dialog.FileName}";
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "导出失败", MessageBoxButton.OK, MessageBoxImage.Error); }
        finally { if (export != null) exports.Remove(export); }
    }
    private void ExportImage_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog { Filter = "PNG 图像 (*.png)|*.png", FileName = "graphic.png" };
        if (dialog.ShowDialog(this) != true) return;
        try { SaveVisual(Chart.CreateExportVisual(), dialog.FileName); StatusLabel.Text = $"图像已保存：{dialog.FileName}"; }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "保存失败", MessageBoxButton.OK, MessageBoxImage.Error); }
    }
    private static void SaveVisual(FrameworkElement element, string path)
    {
        element.UpdateLayout();
        var bitmap = new RenderTargetBitmap(Math.Max(1, (int)element.ActualWidth), Math.Max(1, (int)element.ActualHeight), 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(element); var png = new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(bitmap));
        using var file = File.Create(path); png.Save(file);
    }
    public void SaveScreenshot(string path) => SaveVisual(this, path);
    internal void VerifyAbout()
    {
        if (UpdateDot.IsVisible) throw new InvalidOperationException("Unexpected update indicator");
        static string Sample(string version) => System.Text.Json.JsonSerializer.Serialize(new {
            tag_name = "v" + version, draft = false, prerelease = false,
            assets = new[] { new { name = $"MessageReader-{version}-Setup.exe", state = "uploaded", size = 10, digest = "sha256:" + new string('a', 64) } }
        });
        var next = ReleaseInfo.Parse(Sample("99.0.0"));
        if (next == null || ReleaseInfo.Parse(Sample(ReleaseInfo.Current.ToString())) != null ||
            ReleaseInfo.Parse(Sample("1.0.0")) != null || ReleaseInfo.Parse(Sample("99.0.0").Replace("sha256:", "bad:")) != null)
            throw new InvalidOperationException("Release detection failed");
        var dialog = new AboutWindow(null) { Owner = this };
        dialog.Show();
        dialog.UpdateLayout();
        if (dialog.UpdateCard.IsVisible || !dialog.CheckButton.IsVisible) throw new InvalidOperationException("Unexpected update action");
        SaveVisual(dialog, Path.Combine(AppContext.BaseDirectory, "smoke-about-normal.png"));
        dialog.SetRelease(next);
        dialog.UpdateButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        dialog.UpdateLayout();
        if (dialog.CheckButton.IsVisible || !dialog.Later.IsVisible || dialog.Guide.ActualHeight > 258) throw new InvalidOperationException("About layout failed");
        SaveVisual(dialog, Path.Combine(AppContext.BaseDirectory, "smoke-about.png"));
        dialog.Close();
    }

    private void Help_Click(object sender, RoutedEventArgs e) {
        about = new AboutWindow(release) { Owner = this };
        about.ShowDialog();
        about = null;
    }

    private AboutWindow? about;
    private ReleaseInfo? release;
    private Task<ReleaseInfo?>? pendingRelease;
    internal async Task<bool> CheckRelease()
    {
        try
        {
            release = await (pendingRelease ??= ReleaseInfo.Latest());
            if (!IsVisible) return false;
            UpdateDot.Visibility = release == null ? Visibility.Collapsed : Visibility.Visible;
            about?.SetRelease(release);
            return true;
        }
        catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex.Message); return false; }
        finally { pendingRelease = null; }
    }
    // DataGrid tracks row identity in a hash table. Expansion, decoded details and
    // binding subscriptions must not change a selected row's equality/hash code.
    private sealed class TraceRow(string key, int channel, string id, string name) : INotifyPropertyChanged
    {
        public string Key { get; } = key;
        public int Channel { get; } = channel;
        public string Id { get; } = id;
        public string Name { get; } = name;
        public string Time { get; private set; } = "—";
        public string Direction => Frame?.Direction ?? "—";
        public string Kind { get; private set; } = "";
        public string Length => Frame?.Data.Length.ToString(CultureInfo.InvariantCulture) ?? "—";
        public string Data => Frame?.DataText ?? "尚未出现";
        public CanFrame? Frame { get; private set; }
        public int FrameIndex { get; private set; } = -2;
        public void Update(CanFrame identity, CanFrame? frame, int index, double? time)
        {
            var visible = frame ?? identity;
            Frame = frame;
            FrameIndex = index;
            Kind = visible.Remote ? "RTR" : visible.Fd ? "CAN FD" : "CAN";
            Time = time?.ToString("F6", CultureInfo.InvariantCulture) ?? "—";
            if (PropertyChanged == null) return;
            PropertyChanged(this, new(nameof(Time)));
            PropertyChanged(this, new(nameof(Direction)));
            PropertyChanged(this, new(nameof(Kind)));
            PropertyChanged(this, new(nameof(Length)));
            PropertyChanged(this, new(nameof(Data)));
        }
        private bool isExpanded;
        private IReadOnlyList<DecodedRow> decoded = [];
        public bool IsExpanded { get => isExpanded; set { if (isExpanded == value) return; isExpanded = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsExpanded))); } }
        public IReadOnlyList<DecodedRow> Decoded { get => decoded; set { if (ReferenceEquals(decoded, value)) return; decoded = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Decoded))); PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(HasNoDecoded))); } }
        public bool HasNoDecoded => decoded.Count == 0;
        public event PropertyChangedEventHandler? PropertyChanged;
    }
}
