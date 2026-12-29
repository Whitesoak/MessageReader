using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using MessageReader.Core;

namespace MessageReader.App;

public partial class MainWindow
{
    private readonly HashSet<string> excludedMessages = new(StringComparer.Ordinal);
    private readonly List<MessageFilterItem> messageFilters = [];
    private ICollectionView? messageFilterView;
    private bool refreshingSignalFilter, changingMessageChecks;
    private int includedMessages;
    private bool HasMessageFilter => includedMessages != messageFilters.Count;
    private string MessageRatio => $"{includedMessages}/{messageFilters.Count}";
    // Filter a message across all channels, keeping standard and extended IDs distinct.
    private static string MessageIdentity(string frameKey) => frameKey[(frameKey.IndexOf(':') + 1)..];
    private bool IsMessageIncluded(string frameKey) => !excludedMessages.Contains(MessageIdentity(frameKey));
    private bool MatchesSignalList(object value) => value is SignalItem item && item.IncludedByFilter &&
        (OnlySelected.IsChecked != true || item.Selected) &&
        (item.Name + " " + item.Subtitle).Contains(SignalSearch.Text, StringComparison.OrdinalIgnoreCase);

    private sealed class MessageFilterItem(string key, string name, string details, bool included, Action changed) : INotifyPropertyChanged
    {
        private bool isIncluded = included;
        public string Key { get; } = key;
        public string Name { get; } = name;
        public string Details { get; } = details;
        public bool Included
        {
            get => isIncluded;
            set { if (isIncluded == value) return; isIncluded = value; PropertyChanged?.Invoke(this, new(nameof(Included))); changed(); }
        }
        public event PropertyChangedEventHandler? PropertyChanged;
    }
    private void RebuildMessageFilters(DbcDatabase database)
    {
        messageFilters.Clear();
        var groups = (recording?.MessageFrames ?? []).GroupBy(g => MessageIdentity(g[0].Key)).ToDictionary(g => g.Key, g => g.ToList());
        var definitions = database.Messages.ToDictionary(m => $"{m.Id:X}:{m.Extended}");
        var keys = groups.Keys.Union(definitions.Keys).OrderBy(k => Convert.ToUInt32(k.Split(':')[0], 16)).ThenBy(k => k).ToList();
        foreach (var key in keys)
        {
            groups.TryGetValue(key, out var frames); definitions.TryGetValue(key, out var definition);
            string id = frames?.First()[0].IdText ?? $"0x{definition!.Id:X}{(definition.Extended ? "x" : "")}";
            string name = definition?.Name ?? "未匹配 DBC";
            string channels = frames == null ? "尚无日志帧" : "CH " + string.Join(", ", frames.Select(g => g[0].Channel).Distinct().Order());
            int count = frames?.Sum(g => g.Count) ?? 0;
            messageFilters.Add(new(key, name, $"{id}  ·  {channels}  ·  {count:N0} 帧", !excludedMessages.Contains(key), MessageChecksChanged));
        }
        FilterMessageList.ItemsSource = messageFilters;
        messageFilterView = CollectionViewSource.GetDefaultView(messageFilters);
        messageFilterView.Filter = value => value is MessageFilterItem item && (item.Name + " " + item.Details).Contains(FilterMessageSearch.Text, StringComparison.OrdinalIgnoreCase);
        messageFilterView.Refresh(); UpdateFilterPreview();
    }
    private void UpdateFilterMenu()
    {
        // Keep the same checklist reachable when the Trace toolbar is unavailable.
        bool show = messageFilters.Count > 0 && (recording == null || TracePanel.Visibility == Visibility.Collapsed);
        MessageFilterMenu.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        MoreButton.ToolTip = show ? "更多 · 报文过滤、设置与关于" : "更多 · 设置与关于";
    }
    private void FilterButton_Click(object sender, RoutedEventArgs e)
    {
        FilterPopup.PlacementTarget = sender == MessageFilterMenu ? MoreButton : FilterButton;
        FilterPopup.IsOpen = !FilterPopup.IsOpen;
        if (FilterPopup.IsOpen) { FilterMessageSearch.Text = ""; UpdateFilterPreview(); FilterMessageSearch.Focus(); }
    }
    private void FilterMessageSearch_Changed(object sender, TextChangedEventArgs e) => messageFilterView?.Refresh();
    private void MessageChecksChanged()
    {
        if (changingMessageChecks) return;
        chronologicalRows = null;
        foreach (var message in messageFilters)
            if (message.Included) excludedMessages.Remove(message.Key); else excludedMessages.Add(message.Key);
        RefreshSignalFilter(); ScrollToFirstFilteredSignal();
        StatusLabel.Text = HasMessageFilter ? $"报文过滤已更新 · 显示 {MessageRatio} 个报文" : "已显示全部报文";
    }
    private void UpdateFilterPreview()
    {
        if (FilterPreviewLabel == null) return;
        includedMessages = messageFilters.Count(m => m.Included);
        MessageFilterCount.Text = HasMessageFilter ? MessageRatio : "全部";
        FilterButton.Background = (Brush)FindResource(HasMessageFilter ? "Tint" : "Raised");
        FilterPreviewLabel.Text = $"显示 {includedMessages} / {messageFilters.Count} 个报文 · {signals.Count(s => s.IncludedByFilter)} / {signals.Count} 个信号";
        FilterEmptyLabel.Visibility = messageFilters.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }
    private void ResetSignalFilter_Click(object sender, RoutedEventArgs e) => ClearSignalFilter();
    private void ExcludeAllMessages_Click(object sender, RoutedEventArgs e) => SetAllMessageChecks(false);
    private void SetAllMessageChecks(bool included)
    {
        changingMessageChecks = true;
        try { foreach (var message in messageFilters) message.Included = included; }
        finally { changingMessageChecks = false; }
        if (included) excludedMessages.Clear();
        MessageChecksChanged();
    }
    private void CloseSignalFilter_Click(object sender, RoutedEventArgs e) => FilterPopup.IsOpen = false;
    private void ClearSignalFilter() => SetAllMessageChecks(true);
    private void ScrollToFirstFilteredSignal()
    {
        if (signalView?.Cast<SignalItem>().FirstOrDefault() is SignalItem first) SignalList.ScrollIntoView(first);
    }
    private void RefreshSignalFilter()
    {
        if (refreshingSignalFilter || Chart == null || FilterButton == null) return;
        refreshingSignalFilter = true;
        try
        {
            foreach (var item in signals) item.IncludedByFilter = IsMessageIncluded(item.Series.Key[..item.Series.Key.LastIndexOf(':')]);
            signalView?.Refresh();
            int visible = signals.Count(s => s.IncludedByFilter);
            SignalCountLabel.Text = $"信号 {visible}  ·  已选 {signals.Count(s => s.Selected && s.IncludedByFilter)}";
            SignalCountLabel.ToolTip = $"过滤后 {visible} / 全部 {signals.Count}";
            Chart.InvalidateVisual(); UpdateFilterPreview(); RefreshTrace();
        }
        finally { refreshingSignalFilter = false; }
    }
}
