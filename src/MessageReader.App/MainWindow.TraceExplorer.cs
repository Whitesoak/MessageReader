using MessageReader.Core;
using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace MessageReader.App;

public partial class MainWindow
{
    private const string MessageDragFormat = "MessageReader.TraceMessage";
    private sealed record TraceRule(string Key, string Label);
    private readonly ObservableCollection<TraceRule> stopRules = [], passRules = [];
    private readonly HashSet<int> hiddenChannels = [];
    private ChronologicalRows? chronologicalRows;
    private List<IReadOnlyList<CanFrame>>? presetGroups;
    private readonly List<(IReadOnlyList<CanFrame> Group, CanFrame Identity, TraceRow Row)> fixedRows = [];
    private double? clearedThrough;
    private bool refreshingTrace;
    private bool Chronological => ChronoToggle.IsChecked == true;
    private bool RelativeTime => DeltaToggle.IsChecked == true;

    private void ResetTraceSource()
    {
        fixedRows.Clear();
        detailWidths.Clear();
        defaultDetailWidth = null;
        presetGroups = null;
        chronologicalRows = null;
        clearedThrough = null;
        RestoreTraceButton.Visibility = Visibility.Collapsed;
        expandedTraceKeys.Clear();
        stopRules.Clear(); passRules.Clear();
        ChannelOptions.Items.Clear(); hiddenChannels.Clear();
        if (recording == null) return;
        foreach (int channel in recording.MessageFrames.Select(group => group[0].Channel).Distinct())
        {
            var option = new CheckBox { Content = $"CAN {channel}", Tag = channel, IsChecked = true, Margin = new Thickness(0, 1, 0, 3) };
            option.Click += TraceFilters_Changed;
            ChannelOptions.Items.Add(option);
        }
    }

    private void TracePanel_Click(object sender, RoutedEventArgs e)
    {
        bool presets = sender == PresetToggle;
        var other = presets ? AnalysisToggle : PresetToggle;
        other.IsChecked = false;
        TraceExplorer.Visibility = PresetToggle.IsChecked == true || AnalysisToggle.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        FilterButton.Visibility = PresetPanel.Visibility = presets ? Visibility.Visible : Visibility.Collapsed;
        AnalysisPanel.Visibility = presets ? Visibility.Collapsed : Visibility.Visible;
        ExplorerLabel.Text = presets ? "预定义过滤" : "分析过滤";
        if (TraceExplorer.IsVisible)
        {
            TraceFilterScroll.ScrollToTop();
            Reveal(TraceExplorer);
        }
    }

    private void TraceMode_Click(object sender, RoutedEventArgs e)
    {
        StopScrolling();
        TraceGrid.CanUserSortColumns = !Chronological;
        if (Chronological && TraceGrid.Items.SortDescriptions.Count > 0)
        {
            TraceGrid.Items.SortDescriptions.Clear();
            foreach (var col in TraceGrid.Columns) col.SortDirection = null;
        }
        TimeColumn.Header = RelativeTime ? "Δt / s" : "时间 / s";
        chronologicalRows = null;
        RefreshTrace();
    }

    private void TraceFilters_Changed(object sender, RoutedEventArgs e)
    {
        presetGroups = null;
        hiddenChannels.Clear();
        foreach (var option in ChannelOptions.Items.OfType<CheckBox>())
            if (option.IsChecked != true) hiddenChannels.Add((int)option.Tag);
        chronologicalRows = null;
        RefreshTrace();
    }

    private void ResetTraceFilters_Click(object sender, RoutedEventArgs e)
    {
        if (PresetToggle.IsChecked == true)
        {
            foreach (var option in ChannelOptions.Items.OfType<CheckBox>()) option.IsChecked = true;
            RxOption.IsChecked = TxOption.IsChecked = CanOption.IsChecked = FdOption.IsChecked = RtrOption.IsChecked = true;
        }
        else
        {
            stopRules.Clear(); passRules.Clear();
            StopOption.IsChecked = FilterActive.IsChecked = true; PassOption.IsChecked = false;
        }
        TraceFilters_Changed(sender, e);
    }

    private void Rule_DragOver(object sender, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(MessageDragFormat)) return;
        e.Effects = DragDropEffects.Copy; e.Handled = true;
    }

    private void Rule_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(MessageDragFormat) is not TraceRow row) return;
        AddTraceRule((FrameworkElement)sender, row);
        e.Handled = true;
    }

    private void AddRule_Click(object sender, RoutedEventArgs e)
    {
        if (TraceGrid.SelectedItem is TraceRow row) AddTraceRule((FrameworkElement)sender, row);
        else StatusLabel.Text = "请先选中一条报文。";
    }

    private void AddTraceRule(FrameworkElement target, TraceRow row)
    {
        bool stop = (string)target.Tag == "Stop";
        var rules = stop ? stopRules : passRules;
        if (!rules.Any(r => r.Key == row.Key)) rules.Add(new(row.Key, $"CH{row.Channel}  {row.Id}  {row.Name}"));
        FilterActive.IsChecked = true;
        (stop ? StopOption : PassOption).IsChecked = true;
        TraceFilters_Changed(this, new RoutedEventArgs());
    }

    private void RemoveRule_CanExecute(object sender, CanExecuteRoutedEventArgs e) => e.CanExecute = e.Parameter is TraceRule;
    private void RemoveRule_Executed(object sender, ExecutedRoutedEventArgs e)
    {
        if (e.Parameter is not TraceRule rule) return;
        var rules = stopRules.Any(r => ReferenceEquals(r, rule)) ? stopRules : passRules;
        rules.Remove(rule);
        if (rules.Count == 0 && rules == passRules) PassOption.IsChecked = false;
        TraceFilters_Changed(sender, e);
    }

    private bool AcceptIdentity(CanFrame identity)
    {
        string key = identity.Key;
        if (hiddenChannels.Contains(identity.Channel) || !IsMessageIncluded(key)) return false;
        if (FilterActive.IsChecked == true)
        {
            if (StopOption.IsChecked == true && stopRules.Any(r => r.Key == key)) return false;
            if (PassOption.IsChecked == true && passRules.Count > 0 && !passRules.Any(r => r.Key == key)) return false;
        }
        string name = recording!.Database.Find(identity)?.Name ?? "未匹配 DBC";
        return $"{identity.IdText} {name} CH{identity.Channel}".Contains(TraceSearch.Text.Trim(), StringComparison.OrdinalIgnoreCase);
    }

    private Func<CanFrame, bool>? FramePredicate()
    {
        bool rx = RxOption.IsChecked == true, tx = TxOption.IsChecked == true;
        bool can = CanOption.IsChecked == true, fd = FdOption.IsChecked == true, rtr = RtrOption.IsChecked == true;
        if (rx && tx && can && fd && rtr) return null;
        return frame => (frame.Direction.Equals("Tx", StringComparison.OrdinalIgnoreCase) ? tx : rx)
            && (frame.Remote ? rtr : frame.Fd ? fd : can);
    }

    private List<IReadOnlyList<CanFrame>> PresetGroups()
    {
        if (presetGroups != null) return presetGroups;
        var include = FramePredicate();
        // A disabled direction can exclude millions of frames. Do not scan them again on every playback tick.
        presetGroups = include == null ? recording!.MessageFrames :
            recording!.MessageFrames.Select(g => Recording.FilterGroup(g, include)).Where(g => g.Count != 0).ToList();
        return presetGroups;
    }

    private TraceRow CreateTraceRow(CanFrame identity) =>
        new(identity.Key, identity.Channel, identity.IdText, recording!.Database.Find(identity)?.Name ?? "未匹配 DBC");

    private void RefreshFixedRows(bool cursorOnly)
    {
        // Identity filters and the first block of each ID are independent of time.
        if (!cursorOnly)
        {
            fixedRows.Clear();
            foreach (var group in PresetGroups())
            {
                var identity = group[0];
                if (!AcceptIdentity(identity)) continue;
                var row = CreateTraceRow(identity);
                row.IsExpanded = isTraceMerged && expandedTraceKeys.Contains(row.Key);
                fixedRows.Add((group, identity, row));
            }
        }
        bool relative = RelativeTime;
        int position = 0;
        string? selected = (TraceGrid.SelectedItem as TraceRow)?.Key;
        foreach (var (group, identity, row) in fixedRows)
        {
            int i = Recording.FrameIndexAt(group, Chart.CursorTime);
            if (row.FrameIndex != i)
            {
                var frame = i >= 0 ? group[i] : null;
                var previous = relative && i > 0 ? group[i - 1] : null;
                if (previous?.Time <= clearedThrough) previous = null;
                row.Update(identity, frame, i, relative ? frame?.Time - previous?.Time : frame?.Time);
                if (row.IsExpanded) row.Decoded = DecodeRows(frame, row.Decoded);
            }
            if (clearedThrough is double cutoff && (row.Frame == null || row.Frame.Time <= cutoff)) continue;
            // For normal cursor motion this is always the same object. Clear/restore
            // can change membership, so reconcile only affected rows in that case.
            if (position == traceRows.Count) traceRows.Add(row);
            else if (traceRows[position] != row)
            {
                if (!cursorOnly) traceRows[position] = row;
                else if (!traceRows.Contains(row)) traceRows.Insert(position, row);
                else while (traceRows[position] != row) traceRows.RemoveAt(position);
            }
            position++;
        }
        while (traceRows.Count > position) traceRows.RemoveAt(traceRows.Count - 1);
        if (!cursorOnly || TraceGrid.SelectedItem == null)
            TraceGrid.SelectedItem = traceRows.FirstOrDefault(r => r.Key == selected) ?? traceRows.FirstOrDefault();
    }

    private void UpdateTraceStatus()
    {
        ChronoToggle.ToolTip = Chronological ? "逐帧已开启，点击按报文 ID 固定行" : "当前按报文 ID 固定行，点击逐帧显示";
        DeltaToggle.ToolTip = RelativeTime
            ? $"相对时间 · {(Chronological ? "与上一帧的时间差" : "同一 ID 的周期")}，点击切换为绝对时间"
            : "绝对时间 · 日志时间戳，点击切换为相对时间";
        FilterActive.ToolTip = FilterActive.IsChecked == true ? "分析过滤已开启，点击旁路规则" : "分析过滤已旁路，点击启用规则";

        List<string> status = [Chronological ? "逐帧" : "固定行", RelativeTime ? "相对时间" : "绝对时间"];
        if (HasMessageFilter) status.Add($"报文 {MessageRatio}");
        if (hiddenChannels.Count > 0)
        {
            var channels = ChannelOptions.Items.OfType<CheckBox>().Where(c => c.IsChecked == true).Select(c => c.Tag);
            status.Add(hiddenChannels.Count == ChannelOptions.Items.Count ? "未选通道" : "CH " + string.Join(", ", channels));
        }
        if (RxOption.IsChecked != true || TxOption.IsChecked != true)
            status.Add(RxOption.IsChecked == true ? "仅 Rx" : TxOption.IsChecked == true ? "仅 Tx" : "未选方向");
        if (CanOption.IsChecked != true || FdOption.IsChecked != true || RtrOption.IsChecked != true)
        {
            var types = new[] { CanOption, FdOption, RtrOption }.Where(c => c.IsChecked == true).Select(c => c.Content);
            string names = string.Join(" / ", types);
            status.Add(names.Length > 0 ? names : "未选帧类型");
        }
        if (FilterActive.IsChecked == true)
        {
            if (StopOption.IsChecked == true && stopRules.Count > 0) status.Add($"Stop {stopRules.Count}");
            if (PassOption.IsChecked == true && passRules.Count > 0) status.Add($"Pass {passRules.Count}");
        }
        else if (stopRules.Count + passRules.Count > 0) status.Add("分析过滤已旁路");
        TraceModeLabel.Text = string.Join(" · ", status);
    }

    private void RefreshTrace(bool cursorOnly = false)
    {
        if (refreshingTrace) return;
        refreshingTrace = true;
        try
        {
            if (!cursorOnly) UpdateTraceStatus();
            if (recording == null || !Chronological)
            {
                if (TraceGrid.ItemsSource != traceRows) BindTraceRows(null);
                if (recording == null) traceRows.Clear();
                else RefreshFixedRows(cursorOnly);
            }
            else RefreshChronological();
            UpdateDecoded();
        }
        finally { refreshingTrace = false; }
    }

    private void RefreshChronological()
    {
        if (chronologicalRows == null)
        {
            var keys = recording!.MessageFrames.Select(g => g[0]).Where(AcceptIdentity)
                .Select(f => (f.Channel, f.Id, f.Extended)).ToHashSet();
            var include = FramePredicate();
            bool all = keys.Count == recording.MessageFrames.Count;
            var frames = all && include == null && !clearedThrough.HasValue ? recording.Log.Frames :
                recording.TraceFrames(f => (all || keys.Contains((f.Channel, f.Id, f.Extended))) && (include == null || include(f)), clearedThrough);
            chronologicalRows = new ChronologicalRows(this, frames, RelativeTime);
        }
        int index = chronologicalRows.IndexAt(Chart.CursorTime);
        if (chronologicalRows.MoveNear(Math.Max(index, 0)) || TraceGrid.ItemsSource != chronologicalRows.Rows)
        {
            StopScrolling();
            BindTraceRows(chronologicalRows);
        }
        TraceGrid.SelectedItem = chronologicalRows.Selected = chronologicalRows.At(index);
        if (chronologicalRows.Selected != null) TraceGrid.ScrollIntoView(chronologicalRows.Selected);
        if (ScrollViewerInside(TraceGrid) is { } viewer) SyncTraceScroll(chronologicalRows, viewer);
    }

    private void ClearTrace_Click(object sender, RoutedEventArgs e)
    {
        if (recording == null) return;
        clearedThrough = Chronological ? recording.Log.End : Chart.CursorTime;
        RestoreTraceButton.Visibility = Visibility.Visible;
        TraceFilters_Changed(sender, e);
    }

    private void RestoreTrace_Click(object sender, RoutedEventArgs e)
    {
        clearedThrough = null;
        RestoreTraceButton.Visibility = Visibility.Collapsed;
        TraceFilters_Changed(sender, e);
    }
}
