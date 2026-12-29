using MessageReader.Core;
using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace MessageReader.App;

public partial class MainWindow
{
    private const string MessageDragFormat = "MessageReader.TraceMessage";
    private const int PageSize = 512;
    private sealed record TraceRule(string Key, string Label);
    private readonly ObservableCollection<TraceRule> stopRules = [], passRules = [];
    private readonly HashSet<int> hiddenChannels = [];
    private IReadOnlyList<CanFrame>? chronologicalFrames;
    private List<IReadOnlyList<CanFrame>>? presetGroups;
    private readonly List<(IReadOnlyList<CanFrame> Group, CanFrame Identity, TraceRow Row)> fixedRows = [];
    private int? requestedIndex;
    private int tracePage = -1;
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
        chronologicalFrames = null;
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
        PresetPanel.Visibility = presets ? Visibility.Visible : Visibility.Collapsed;
        AnalysisPanel.Visibility = presets ? Visibility.Collapsed : Visibility.Visible;
        ExplorerLabel.Text = presets ? "预定义过滤" : "分析过滤";
        if (TraceExplorer.IsVisible) Reveal(TraceExplorer);
    }

    private void TraceMode_Click(object sender, RoutedEventArgs e)
    {
        TracePages.Visibility = Chronological ? Visibility.Visible : Visibility.Collapsed;
        TraceGrid.CanUserSortColumns = !Chronological;
        if (Chronological)
        {
            TraceGrid.Items.SortDescriptions.Clear();
            foreach (var col in TraceGrid.Columns) col.SortDirection = null;
        }
        TimeColumn.Header = RelativeTime ? "Δt / s" : "时间 / s";
        chronologicalFrames = null;
        RefreshTrace();
    }

    private void TraceFilters_Changed(object sender, RoutedEventArgs e)
    {
        presetGroups = null;
        hiddenChannels.Clear();
        foreach (var option in ChannelOptions.Items.OfType<CheckBox>())
            if (option.IsChecked != true) hiddenChannels.Add((int)option.Tag);
        chronologicalFrames = null;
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
        if (e.Data.GetData(MessageDragFormat) is not string key) return;
        if (traceRows.FirstOrDefault(r => r.Key == key) is { } row) AddTraceRule((FrameworkElement)sender, row);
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

    private TraceRow CreateTraceRow(CanFrame identity, int index = -1)
    {
        var row = new TraceRow(identity.Key, identity.Channel, identity.IdText,
            recording!.Database.Find(identity)?.Name ?? "未匹配 DBC", index);
        row.IsExpanded = isTraceMerged && expandedTraceKeys.Contains(row.ExpansionKey);
        return row;
    }

    private void RefreshFixedRows(bool cursorOnly)
    {
        // Identity filters and the first block of each ID are independent of time.
        if (!cursorOnly)
        {
            fixedRows.Clear();
            foreach (var group in PresetGroups())
            {
                var identity = group[0];
                if (AcceptIdentity(identity)) fixedRows.Add((group, identity, CreateTraceRow(identity)));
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

    private void RefreshTrace(bool cursorOnly = false)
    {
        if (refreshingTrace) return;
        refreshingTrace = true;
        try
        {
            if (!cursorOnly) TraceModeLabel.Text = (Chronological ? "逐帧" : "固定行") + (RelativeTime ? " · 相对时间" : " · 绝对时间");
            if (recording == null) { traceRows.Clear(); PageLabel.Text = "0 / 0"; UpdateDecoded(); return; }
            if (Chronological) RefreshChronological();
            else RefreshFixedRows(cursorOnly);
            UpdateDecoded();
        }
        finally { refreshingTrace = false; }
    }

    private void RefreshChronological()
    {
        // Index the filtered recording once. Decode and format only the active page.
        if (chronologicalFrames == null)
        {
            var keys = recording!.MessageFrames.Select(g => g[0]).Where(AcceptIdentity)
                .Select(f => (f.Channel, f.Id, f.Extended)).ToHashSet();
            var include = FramePredicate();
            bool all = keys.Count == recording.MessageFrames.Count;
            chronologicalFrames = all && include == null && !clearedThrough.HasValue ? recording.Log.Frames :
                recording.TraceFrames(f => (all || keys.Contains((f.Channel, f.Id, f.Extended))) && (include == null || include(f)), clearedThrough);
            expandedTraceKeys.RemoveWhere(key => key.Contains('#'));
            tracePage = -1;
        }
        int index = requestedIndex ?? Recording.FrameIndexAt(chronologicalFrames, Chart.CursorTime);
        int page = Math.Max(0, index) / PageSize;
        if (page != tracePage)
        {
            traceRows.Clear();
            for (int i = page * PageSize; i < Math.Min((page + 1L) * PageSize, chronologicalFrames.Count); i++)
            {
                var frame = chronologicalFrames[i];
                var row = CreateTraceRow(frame, i);
                row.Update(frame, frame, i, RelativeTime ? i == 0 ? null : frame.Time - chronologicalFrames[i - 1].Time : frame.Time);
                if (row.IsExpanded) row.Decoded = DecodeRows(frame);
                traceRows.Add(row);
            }
            tracePage = page;
            PageLabel.Text = chronologicalFrames.Count == 0 ? "0 / 0" : $"{page + 1} / {(chronologicalFrames.Count - 1) / PageSize + 1}";
        }
        TraceGrid.SelectedIndex = index < 0 ? -1 : index % PageSize;
        if (index >= 0) TraceGrid.ScrollIntoView(traceRows[index % PageSize]);
    }

    private void TracePage_Click(object sender, RoutedEventArgs e)
    {
        if (chronologicalFrames is not { Count: > 0 }) return;
        int page = tracePage + (((FrameworkElement)sender).Tag as string == "-1" ? -1 : 1);
        int index = page * PageSize;
        if (index < 0 || index >= chronologicalFrames.Count) return;
        StopPlayback();
        // A timestamp alone cannot distinguish a burst of frames crossing a page boundary.
        requestedIndex = index;
        try { SetCursor(chronologicalFrames[index].Time, true); }
        finally { requestedIndex = null; }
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
