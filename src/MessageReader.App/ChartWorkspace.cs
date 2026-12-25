using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace MessageReader.App;

public enum ChartLayout { Overlay, Stacked, Floating }

/// <summary>Owns the three presentations of a single selection and shared X viewport.</summary>
public sealed class ChartWorkspace : Grid, IDisposable
{
    private readonly SignalChart overlay = new();
    private readonly HashSet<Task> pendingReads = [];
    internal Task StopPlotReads()
    {
        overlay.ClearPlots();
        foreach (var chart in individual.Values) chart.ClearPlots();
        return Task.WhenAll(pendingReads);
    }
    private async void TrackRead(Task read)
    {
        pendingReads.Add(read);
        try { await read; }
        finally { pendingReads.Remove(read); }
    }
    private readonly Dictionary<string, SignalChart> individual = [];
    private readonly Dictionary<string, Window> windows = [];
    private readonly Dictionary<string, (double? Low, double? High)> yRanges = [];
    private readonly Dictionary<string, (TextBox Low, TextBox High)> yEditors = [];
    private readonly Dictionary<string, double> layerHeights = [];
    private List<SignalItem> rendered = [];
    private List<SignalItem> signals = [];
    private ChartLayout layout;
    private bool rebuilding, disposed;
    private double start, end = 1, cursor;
    private double? xMin, xMax, secondaryCursor;
    public const string SignalDragFormat = "MessageReader.SignalKeys";

    public ChartWorkspace()
    {
        Background = new SolidColorBrush(Color.FromRgb(20, 23, 29));
        Wire(overlay, null); Children.Add(overlay);
    }
    public List<SignalItem> Signals
    {
        get => signals;
        set
        {
            rebuilding = true;
            try { foreach (var window in windows.Values.ToArray()) window.Close(); }
            finally { rebuilding = false; }
            windows.Clear(); individual.Clear(); yEditors.Clear();
            signals = value; yRanges.Clear(); Rebuild();
        }
    }
    public ChartLayout Layout
    {
        get => layout;
        set { if (layout == value) return; layout = value; Rebuild(); }
    }
    public double RecordStart { get => start; set => start = value; }
    public double RecordEnd { get => end; set => end = value; }
    public double CursorTime { get => cursor; set { cursor = value; MeasurementChanged?.Invoke(); } }
    public double? SecondaryCursorTime
    {
        get => secondaryCursor;
        set { secondaryCursor = value; InvalidateVisual(); MeasurementChanged?.Invoke(); }
    }
    public double? XMin { get => xMin; set => xMin = value; }
    public double? XMax { get => xMax; set => xMax = value; }
    public double? YMin { get => overlay.YMin; set => overlay.YMin = value; }
    public double? YMax { get => overlay.YMax; set => overlay.YMax = value; }
    public event Action<double>? CursorChanged;
    internal event Action<ChartBounds, ChartChange>? ViewChanged;
    public event Action? FitRequested;
    public event Action? MeasurementChanged;
    internal SignalChart OverlayChart => overlay;
    internal IEnumerable<SignalChart> VisibleCharts => individual.Count == 0 ? [overlay] : individual.Values;
    internal SignalChart ChartFor(SignalItem item) => individual.GetValueOrDefault(item.Series.Key, overlay);
    internal bool ShowCursor { get; set; } = true;
    internal bool DragZoom { get; set; }
    internal bool ShowSamples { get; set; }
    private bool windowsVisible = true;
    internal void SetWindowsVisible(bool visible)
    {
        windowsVisible = visible;
        foreach (var window in windows.Values)
            if (visible) window.Show(); else window.Hide();
    }
    public int IndividualChartCount => individual.Count;
    public int FloatingWindowCount => windows.Count;
    public IReadOnlyList<SignalChart> IndividualCharts => individual.Values.ToList();
    public IReadOnlyList<Window> FloatingWindows => windows.Values.ToList();
    public ChartBounds GetBounds() { Sync(overlay); return overlay.GetBounds(); }

    public void Zoom(double factor)
    {
        if (!double.IsFinite(factor) || factor <= 0) return;
        if (factor > 1 && (xMin ?? start) <= start && (xMax ?? end) >= end) return;
        // Freeze and scale each visible Y range before changing the shared time view.
        var targets = layout == ChartLayout.Overlay || individual.Count == 0 ? new[] { overlay } : individual.Values.ToArray();
        foreach (var chart in targets) { Sync(chart); chart.Zoom(factor, true); }
        Sync(overlay); overlay.Zoom(factor, false);
    }

    public new void InvalidateVisual()
    {
        if (disposed) return;
        var selected = signals.Where(s => s.Selected && s.IncludedByFilter).ToList();
        if (!rendered.SequenceEqual(selected)) Rebuild();
        Sync(overlay);
        foreach (var chart in individual.Values) Sync(chart);
        base.InvalidateVisual();
    }
    private void Sync(SignalChart chart)
    {
        chart.RecordStart = start; chart.RecordEnd = Math.Max(end, start + 1e-6); chart.CursorTime = cursor;
        chart.SecondaryCursorTime = secondaryCursor;
        chart.ShowCursor = ShowCursor;
        chart.DragZoom = DragZoom;
        chart.ShowSamples = ShowSamples;
        chart.XMin = xMin; chart.XMax = xMax; chart.InvalidateVisual();
    }
    private void Wire(SignalChart chart, SignalItem? item)
    {
        chart.TrackRead = TrackRead;
        chart.CursorChanged += time => CursorChanged?.Invoke(time);
        chart.SecondaryCursorChanged += time => SecondaryCursorTime = Math.Clamp(time, start, end);
        chart.FitRequested += () => FitRequested?.Invoke();
        chart.ViewChanged += (bounds, change) =>
        {
            if (change == ChartChange.ValueAxis && item != null) SetSignalY(item.Series.Key, bounds.YMin, bounds.YMax);
            else ViewChanged?.Invoke(bounds, change);
        };
    }
    public void SetSignalY(string key, double? low, double? high)
    {
        yRanges[key] = (low, high);
        if (individual.TryGetValue(key, out var chart)) { chart.YMin = low; chart.YMax = high; chart.InvalidateVisual(); }
        if (yEditors.TryGetValue(key, out var editor))
        {
            editor.Low.Text = low?.ToString("G12", CultureInfo.InvariantCulture) ?? "";
            editor.High.Text = high?.ToString("G12", CultureInfo.InvariantCulture) ?? "";
        }
    }
    public void FitY()
    {
        overlay.YMin = overlay.YMax = null;
        foreach (var key in yRanges.Keys.ToArray()) SetSignalY(key, null, null);
        InvalidateVisual();
    }
    private void Rebuild()
    {
        if (disposed || rebuilding) return;
        overlay.ClearPlots();
        rebuilding = true;
        try
        {
            rendered = signals.Where(s => s.Selected && s.IncludedByFilter).ToList();
            if (layout == ChartLayout.Floating && rendered.Count > 0)
            {
                var keep = rendered.Select(s => s.Series.Key).ToHashSet();
                foreach (var key in windows.Keys.Where(k => !keep.Contains(k)).ToArray())
                {
                    windows[key].Close(); windows.Remove(key); individual.Remove(key); yEditors.Remove(key);
                }
            }
            else
            {
                foreach (var window in windows.Values.ToArray()) window.Close();
                windows.Clear(); individual.Clear(); yEditors.Clear();
            }
            if (layout != ChartLayout.Floating) { individual.Clear(); yEditors.Clear(); }
            Children.Clear();
            overlay.Signals = signals;
            if (layout == ChartLayout.Overlay || rendered.Count == 0)
            {
                Children.Add(overlay); Sync(overlay); return;
            }
            var content = new StackPanel();
            var scroll = new ScrollViewer { Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
            Children.Add(scroll);
            var layers = new List<(string Key, Border Frame)>();
            int index = 0;
            foreach (var item in rendered)
            {
                if (layout == ChartLayout.Floating && windows.TryGetValue(item.Series.Key, out var existing))
                {
                    Sync(individual[item.Series.Key]); content.Children.Add(ActivateButton(item, existing)); index++; continue;
                }
                var chart = new SignalChart { Signals = [item] }; Wire(chart, item); individual[item.Series.Key] = chart;
                var range = yRanges.GetValueOrDefault(item.Series.Key); chart.YMin = range.Low; chart.YMax = range.High; Sync(chart);
                var panel = BuildSignalPanel(item, chart);
                if (layout == ChartLayout.Stacked)
                {
                    var border = new Border { Child = panel, CornerRadius = new CornerRadius(7), BorderBrush = new SolidColorBrush(Color.FromRgb(50, 56, 69)), BorderThickness = new Thickness(1), Margin = new Thickness(0, 0, 3, 3), Height = layerHeights.GetValueOrDefault(item.Series.Key, 205), MinHeight = 140 };
                    layers.Add((item.Series.Key, border));
                    content.Children.Add(border);
                    content.Children.Add(CreateLayerGrip(scroll, layers, layers.Count - 1));
                }
                else
                {
                    var owner = Application.Current.MainWindow;
                    var window = new SignalWindow($"{item.Name} · CH {item.Series.Channel} · {item.Series.Message}", panel)
                    {
                        Width = 560, Height = 350, MinWidth = 390, MinHeight = 240,
                        Background = Background, Foreground = Brushes.White, Owner = owner,
                        ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.Manual,
                        Left = Math.Clamp((owner?.Left ?? 80) + 70 + index % 4 * 45, SystemParameters.VirtualScreenLeft, Math.Max(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth - 560)),
                        Top = Math.Clamp((owner?.Top ?? 80) + 100 + index % 4 * 38, SystemParameters.VirtualScreenTop, Math.Max(SystemParameters.VirtualScreenTop, SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight - 350))
                    };
                    window.Closed += (_, _) => { if (!rebuilding && !disposed) item.Selected = false; };
                    window.PreviewKeyDown += (_, e) => { if (e.Key == Key.Home && Keyboard.FocusedElement is not TextBox) { FitRequested?.Invoke(); e.Handled = true; } };
                    windows[item.Series.Key] = window;
                    if (windowsVisible) window.Show();
                    content.Children.Add(ActivateButton(item, window)); index++;
                }
            }
            if (layout == ChartLayout.Floating)
                content.Children.Insert(0, new TextBlock { Text = "每个勾选信号已打开独立小窗；任一小窗的 X 轴变化会同步。\n关闭小窗即取消该信号；点击下方按钮可找回小窗。", Foreground = Brushes.LightSteelBlue, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(14) });
        }
        finally { rebuilding = false; }
    }
    private Thumb CreateLayerGrip(ScrollViewer scroll, List<(string Key, Border Frame)> layers, int index)
    {
        var grip = new Thumb
        {
            Height = 9, Cursor = Cursors.SizeNS,
            ToolTip = "拖动调整上方图层高度 · Ctrl 联动所有图层 · Ctrl+Shift 先等高再联动",
            Style = (Style)FindResource("LayerGrip")
        };
        double[] initial = [];
        double initialY = 0, initialScroll = 0;
        bool linked = false, equal = false;

        void Apply(double delta, bool restore = false)
        {
            double offset = initialScroll;
            for (int i = linked ? 0 : index; i < (linked ? layers.Count : index + 1); i++)
            {
                var (key, frame) = layers[i];
                double basis = equal && !restore ? initial[index] : initial[i];
                double height = Math.Max(frame.MinHeight, basis + delta);
                frame.Height = layerHeights[key] = height;
                if (i < index) offset += height - initial[i];
            }
            // Keep the top of the grabbed layer steady as earlier layers grow.
            if (linked && index > 0) scroll.ScrollToVerticalOffset(Math.Max(0, offset));
        }

        grip.DragStarted += (_, _) =>
        {
            var modifiers = Keyboard.Modifiers;
            linked = modifiers.HasFlag(ModifierKeys.Control);
            equal = linked && modifiers.HasFlag(ModifierKeys.Shift);
            initial = layers.Select(layer => layer.Frame.Height).ToArray();
            initialY = grip.TranslatePoint(new Point(), scroll).Y;
            initialScroll = scroll.VerticalOffset;
            if (equal) Apply(0);
        };
        grip.DragDelta += (_, e) =>
        {
            if (initial.Length == 0) return;
            // Thumb reports displacement in its own moving coordinate system.
            // Convert back to the stationary viewport before applying it once.
            Apply(e.VerticalChange + grip.TranslatePoint(new Point(), scroll).Y - initialY);
        };
        grip.DragCompleted += (_, e) =>
        {
            if (e.Canceled && initial.Length > 0) Apply(0, restore: true);
            initial = [];
        };
        return grip;
    }
    private static Button ActivateButton(SignalItem item, Window window)
    {
        var button = new Button { Content = $"↗ {item.Name}  ·  CH {item.Series.Channel} / {item.Series.Unit}", HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left, Margin = new Thickness(12, 5, 12, 5), Padding = new Thickness(12, 8, 12, 8) };
        button.Click += (_, _) => { if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal; window.Activate(); }; return button;
    }
    private Grid BuildSignalPanel(SignalItem item, SignalChart chart)
    {
        var panel = new Grid { Background = Background };
        panel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); panel.RowDefinitions.Add(new RowDefinition());
        var header = new WrapPanel { Margin = new Thickness(8, 5, 6, 3) };
        header.Children.Add(new TextBlock { Text = $"{item.Name} [{item.Series.Unit}]", Foreground = item.Color, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0), MaxWidth = 220, TextTrimming = TextTrimming.CharacterEllipsis });
        header.Children.Add(new TextBlock { Text = "Y", Foreground = Brushes.LightSteelBlue, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 5, 0) });
        var low = new TextBox { Width = 65, ToolTip = "此信号 Y 最小值，空白自动", FontSize = 10 };
        var high = new TextBox { Width = 65, ToolTip = "此信号 Y 最大值，空白自动", FontSize = 10, Margin = new Thickness(5, 0, 5, 0) };
        header.Children.Add(low); header.Children.Add(high); yEditors[item.Series.Key] = (low, high);
        var range = yRanges.GetValueOrDefault(item.Series.Key); low.Text = range.Low?.ToString("G12", CultureInfo.InvariantCulture) ?? ""; high.Text = range.High?.ToString("G12", CultureInfo.InvariantCulture) ?? "";
        void Apply()
        {
            try
            {
                double? Parse(string text) => string.IsNullOrWhiteSpace(text) ? null : double.Parse(text, CultureInfo.InvariantCulture);
                double? a = Parse(low.Text), b = Parse(high.Text);
                if (a.HasValue && !double.IsFinite(a.Value) || b.HasValue && !double.IsFinite(b.Value) || a.HasValue && b.HasValue && (!double.IsFinite(b.Value - a.Value) || b.Value - a.Value < 1e-12)) throw new FormatException();
                SetSignalY(item.Series.Key, a, b);
            }
            catch (Exception ex) when (ex is FormatException or OverflowException) { MessageBox.Show(Window.GetWindow(this), "请输入有效的 Y 轴范围，最小值必须小于最大值；空白自动。", "Y 轴范围"); }
        }
        var apply = new Button { Content = "应用", Padding = new Thickness(6, 3, 6, 3), FontSize = 10 }; apply.Click += (_, _) => Apply(); header.Children.Add(apply);
        var fit = new Button { Content = "Y Fit", Padding = new Thickness(6, 3, 6, 3), FontSize = 10 }; fit.Click += (_, _) => SetSignalY(item.Series.Key, null, null); header.Children.Add(fit);
        low.KeyDown += (_, e) => { if (e.Key == Key.Enter) { Apply(); e.Handled = true; } }; high.KeyDown += (_, e) => { if (e.Key == Key.Enter) { Apply(); e.Handled = true; } };
        panel.Children.Add(header); Grid.SetRow(chart, 1); panel.Children.Add(chart); return panel;
    }
    public FrameworkElement CreateExportVisual()
    {
        if (layout == ChartLayout.Overlay)
        {
            var chart = new SignalChart { Width = Math.Max(1, ActualWidth), Height = Math.Max(1, ActualHeight),
                Signals = rendered, YMin = YMin, YMax = YMax };
            Sync(chart);
            chart.Measure(new Size(chart.Width, chart.Height));
            chart.Arrange(new Rect(chart.DesiredSize));
            chart.UpdateLayout();
            return chart;
        }
        var panel = new StackPanel { Width = 1000, Background = Background };
        foreach (var item in rendered)
        {
            var chart = new SignalChart { Width = 1000, Height = 235, Signals = [item] };
            var y = yRanges.GetValueOrDefault(item.Series.Key); chart.YMin = y.Low; chart.YMax = y.High; Sync(chart); panel.Children.Add(chart);
        }
        if (rendered.Count == 0) return this;
        panel.Measure(new Size(1000, double.PositiveInfinity)); panel.Arrange(new Rect(panel.DesiredSize)); panel.UpdateLayout(); return panel;
    }
    public void Dispose()
    {
        disposed = true;
        _ = StopPlotReads();
        foreach (var window in windows.Values.ToArray()) window.Close();
        windows.Clear(); individual.Clear();
    }
}
