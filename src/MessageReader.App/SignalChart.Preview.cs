using System.Windows;
using MessageReader.Core;

namespace MessageReader.App;

public sealed partial class SignalChart
{
    // Bound concurrent reads across overlay, stacked and detached windows.
    private static readonly SemaphoreSlim readers = new(2);
    private readonly Dictionary<SignalSeries, PlotEntry> plots = [];
    private readonly record struct PlotKey(double From, double To, double Pixels, int Count);
    private sealed class PlotEntry(PlotKey key, IReadOnlyList<Sample> points)
    {
        public PlotKey Key { get; } = key;
        public IReadOnlyList<Sample> Points { get; set; } = points;
        public CancellationTokenSource? Pending { get; set; }
    }

    internal Action<Task>? TrackRead { get; set; }
    internal bool PreviewVisible => plots.Values.Any(entry => entry.Pending != null);

    internal void ClearPlots()
    {
        waveform = null;
        drawnSignals = [];
        foreach (var entry in plots.Values) entry.Pending?.Cancel();
        plots.Clear();
    }

    private IReadOnlyList<Sample> PlotPoints(SignalSeries series, double from, double to, double pixels)
    {
        // Standalone charts used for exporting always render the exact envelope.
        if (TrackRead == null) return series.Plot(from, to, pixels);
        var key = new PlotKey(from, to, pixels, series.Samples.Count);
        if (plots.TryGetValue(series, out var old))
        {
            if (old.Key == key) return old.Points;
            old.Pending?.Cancel();
        }
        bool preview = series.NeedsPreview(from, to);
        var entry = new PlotEntry(key, series.Plot(from, to, pixels, preview));
        plots[series] = entry;
        if (preview)
        {
            entry.Pending = new();
            TrackRead(RefinePlot(series, entry, entry.Pending));
        }
        return entry.Points;
    }

    private async Task RefinePlot(SignalSeries series, PlotEntry entry, CancellationTokenSource pending)
    {
        var token = pending.Token;
        var key = entry.Key;
        try
        {
            await Task.Delay(110, token);
            await readers.WaitAsync(token);
            IReadOnlyList<Sample> exact;
            try
            {
                exact = await Task.Run(() => series.Plot(key.From, key.To, key.Pixels, token: token), token);
            }
            finally { readers.Release(); }
            if (token.IsCancellationRequested || plots.GetValueOrDefault(series) != entry) return;
            entry.Points = exact;
            waveform = null;
            InvalidateVisual();
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (System.IO.IOException ex)
        {
            if (!token.IsCancellationRequested)
                MessageBox.Show($"读取精细曲线失败，当前保留预览。\n{ex.Message}", "MessageReader");
        }
        finally
        {
            entry.Pending = null;
            pending.Dispose();
        }
    }
}
