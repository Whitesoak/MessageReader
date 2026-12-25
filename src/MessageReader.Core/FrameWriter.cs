namespace MessageReader.Core;

// Most loggers write in order, with occasional small inversions between channels.
// Keep the end of each batch for these. For longer inversions merge sorted runs
// on disk instead of sorting an entire recording in managed memory.
internal sealed class FrameWriter(FrameStore store, CancellationToken token, bool external) : IDisposable
{
    private const int Batch = 131072;
    private readonly (CanFrame Frame, int Index)[] pending = new (CanFrame, int)[Batch];
    private readonly List<(long Offset, int Count)> runs = [];
    private readonly FileStream? scratch = external ? FrameStore.OpenTemporary() : null;
    private double previous = double.NegativeInfinity;
    private int count;
    private bool unsorted;

    internal sealed class NeedMerge : Exception { }
    public void Dispose() => scratch?.Dispose();

    public void Add(CanFrame frame)
    {
        if (count > 0 && frame.Time < pending[count - 1].Frame.Time) unsorted = true;
        pending[count] = (frame, count);
        if (++count == Batch) Flush(external ? 0 : 4096);
    }

    private void Flush(int retain)
    {
        if (count == 0) return;
        token.ThrowIfCancellationRequested();
        if (unsorted)
            Array.Sort(pending, 0, count, Comparer<(CanFrame Frame, int Index)>.Create((a, b) =>
            {
                int order = a.Frame.Time.CompareTo(b.Frame.Time);
                return order != 0 ? order : a.Index.CompareTo(b.Index);
            }));
        int n = count - retain;
        if (scratch != null)
        {
            runs.Add((scratch.Position, n));
            using var writer = new BinaryWriter(scratch, System.Text.Encoding.UTF8, true);
            for (int i = 0; i < n; i++)
            {
                var f = pending[i].Frame;
                writer.Write(f.Time); writer.Write(f.Channel); writer.Write(f.Id);
                writer.Write(f.Extended); writer.Write(f.Fd); writer.Write(f.Remote); writer.Write(f.Direction == "Tx");
                writer.Write((byte)f.Dlc); writer.Write((byte)f.Data.Length); writer.Write(f.Data);
            }
        }
        else
        {
            if (pending[0].Frame.Time < previous) throw new NeedMerge();
            for (int i = 0; i < n; i++) store.Add(pending[i].Frame);
            previous = pending[n - 1].Frame.Time;
        }
        for (int i = 0; i < retain; i++) pending[i] = (pending[n + i].Frame, i);
        count = retain;
        unsorted = false;
    }

    private sealed class Run(FileStream file, long offset, int length, int index)
    {
        private readonly byte[] buffer = new byte[8192];
        private int start, end;
        public CanFrame Current { get; private set; } = null!;
        public (double, int) Priority => (Current.Time, index);
        public bool Next()
        {
            if (length-- == 0) return false;
            if (end - start < 86)
            {
                buffer.AsSpan(start, end - start).CopyTo(buffer);
                end -= start; start = 0;
                while (end < 86)
                {
                    int n = RandomAccess.Read(file.SafeFileHandle, buffer.AsSpan(end), offset);
                    if (n == 0) break;
                    offset += n; end += n;
                }
            }
            var data = buffer.AsSpan(start, end - start);
            int size = data[21];
            Current = new CanFrame(BitConverter.ToDouble(data), BitConverter.ToInt32(data[8..]),
                BitConverter.ToUInt32(data[12..]), data[16] != 0, data[17] != 0, data[18] != 0,
                data[19] != 0 ? "Tx" : "Rx", data.Slice(22, size).ToArray(), data[20]);
            start += 22 + size;
            return true;
        }
    }

    public void Finish()
    {
        Flush(0);
        if (scratch != null)
        {
            scratch.Flush();
            var queue = new PriorityQueue<Run, (double, int)>();
            for (int i = 0; i < runs.Count; i++)
            {
                var run = new Run(scratch, runs[i].Offset, runs[i].Count, i);
                if (run.Next()) queue.Enqueue(run, run.Priority);
            }
            while (queue.TryDequeue(out var run, out _))
            {
                token.ThrowIfCancellationRequested();
                store.Add(run.Current);
                if (run.Next()) queue.Enqueue(run, run.Priority);
            }
        }
        store.Finish();
    }
}
