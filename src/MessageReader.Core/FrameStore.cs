using System.Buffers.Binary;
using System.Collections;
using Microsoft.Win32.SafeHandles;

namespace MessageReader.Core;

internal abstract class FrameList : IReadOnlyList<CanFrame>
{
    public abstract int Count { get; }
    public abstract CanFrame this[int index] { get; }
    public abstract int IndexAt(double time);
    public IEnumerator<CanFrame> GetEnumerator()
    {
        for (int i = 0; i < Count; i++) yield return this[i];
    }
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    // First index for which the predicate is false. Works with equal timestamps.
    internal static int Partition(int count, Func<int, bool> before)
    {
        int lo = 0, hi = count;
        while (lo < hi)
        {
            int mid = lo + (hi - lo) / 2;
            if (before(mid)) lo = mid + 1; else hi = mid;
        }
        return lo;
    }
}

// A single anonymous temporary file, addressed with 64-bit byte offsets. Blocks are
// grouped by CAN identity to keep a cursor lookup local even in a day-long capture.
internal sealed class FrameStore : IDisposable
{
    internal const int BlockSize = 2048;
    private const int WindowSize = 65536;
    private readonly FileStream file = OpenTemporary();
    private readonly Dictionary<(int, uint, bool), FrameGroup> groups = [];
    private readonly List<Window> windows = [];
    private readonly Dictionary<Variant, int> histogram = [];
    private int count;
    private double lastTime;
    public long Bytes => file.Length;
    public IEnumerable<FrameGroup> Groups => groups.Values;
    public void Dispose() => file.Dispose();

    internal static FileStream OpenTemporary() => new(
        Path.Combine(Path.GetTempPath(), $"MessageReader-{Guid.NewGuid():N}.tmp"),
        FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 65536, FileOptions.DeleteOnClose);

    private readonly record struct Variant(FrameGroup Group, byte Flags);
    private sealed record Window(double LastTime, KeyValuePair<Variant, int>[] Counts);

    public void Add(CanFrame f)
    {
        if (count == int.MaxValue) throw new InvalidDataException("CAN 帧数超过 2,147,483,647，请按时间拆分日志。");
        var key = (f.Channel, f.Id, f.Extended);
        if (!groups.TryGetValue(key, out var group))
            groups[key] = group = new FrameGroup(this, f.Channel, f.Id, f.Extended);
        byte flags = (byte)((f.Fd ? 1 : 0) | (f.Remote ? 2 : 0) | (f.Direction == "Tx" ? 4 : 0));
        var variant = new Variant(group, flags);
        System.Runtime.InteropServices.CollectionsMarshal.GetValueRefOrAddDefault(histogram, variant, out _)++;
        group.Add(f, count++, flags);
        lastTime = f.Time;
        if (count % WindowSize == 0) FinishWindow();
    }

    private void FinishWindow()
    {
        if (histogram.Count == 0) return;
        windows.Add(new(lastTime, histogram.ToArray()));
        histogram.Clear();
    }

    public void Finish()
    {
        FinishWindow();
        foreach (var group in Groups) group.Flush();
        file.Flush();
    }

    internal long Write(ReadOnlySpan<byte> bytes)
    {
        long offset = file.Position;
        file.Write(bytes);
        return offset;
    }

    // Keep raw data and offsets for recently accessed blocks only, never one
    // managed CanFrame and byte[] per event. RandomAccess leaves the writer alone.
    private readonly Dictionary<long, LinkedListNode<FrameBlock>> cache = [];
    private readonly LinkedList<FrameBlock> recent = [];
    private int cachedBytes;
    internal FrameBlock Read(BlockInfo info)
    {
        lock (recent)
        {
            if (cache.TryGetValue(info.Offset, out var node))
            {
                recent.Remove(node); recent.AddFirst(node);
                return node.Value;
            }
            var block = new FrameBlock(file.SafeFileHandle, info);
            cache[info.Offset] = recent.AddFirst(block);
            cachedBytes += block.Bytes;
            while (cachedBytes > 32 * 1024 * 1024)
            {
                var old = recent.Last!.Value;
                cachedBytes -= old.Bytes; cache.Remove(old.Offset); recent.RemoveLast();
            }
            return block;
        }
    }

    public IReadOnlyList<CanFrame> Chronological(Func<CanFrame, bool>? accept, double? after = null) =>
        new WindowList(this, accept, after);

    // The histogram gives exact filtered page counts without copying millions of
    // frame references. Only one chronological window is reconstructed on demand.
    private sealed class WindowList : FrameList
    {
        private readonly FrameStore store;
        private readonly Dictionary<FrameGroup, int> masks = [];
        private readonly int[] prefix;
        private readonly int skip;
        private int active = -1;
        private readonly (FrameGroup? Group, int Index)[] slots;
        private readonly int[] visible;

        internal WindowList(FrameStore store, Func<CanFrame, bool>? accept, double? after)
        {
            this.store = store;
            slots = new (FrameGroup?, int)[Math.Min(WindowSize, store.count)];
            visible = new int[slots.Length];
            foreach (var group in store.Groups)
                masks[group] = group.MaskFor(accept);
            prefix = new int[store.windows.Count + 1];
            for (int i = 0; i < store.windows.Count; i++)
            {
                int n = 0;
                foreach (var (variant, items) in store.windows[i].Counts)
                    if ((masks[variant.Group] & (1 << variant.Flags)) != 0) n += items;
                prefix[i + 1] = prefix[i] + n;
            }
            if (after.HasValue) skip = IndexAt(after.Value) + 1;
        }

        private void Select(int window)
        {
            if (window == active) return;
            Array.Clear(slots);
            long first = (long)window * WindowSize;
            foreach (var (group, mask) in masks)
            {
                if (mask == 0) continue;
                int page = Partition(group.Blocks.Count, i => group.Blocks[i].LastOrder < first);
                for (; page < group.Blocks.Count && group.Blocks[page].FirstOrder < first + WindowSize; page++)
                {
                    var block = group.Read(page);
                    for (int i = 0; i < block.Count; i++)
                    {
                        long slot = block.Order(i) - first;
                        if ((ulong)slot < WindowSize && (mask & (1 << block.Flags(i))) != 0)
                            slots[slot] = (group, page * BlockSize + i);
                    }
                }
            }
            int n = 0;
            for (int i = 0; i < slots.Length; i++) if (slots[i].Group != null) visible[n++] = i;
            if (n != prefix[window + 1] - prefix[window]) throw new InvalidDataException("时间索引帧数不一致。");
            active = window;
        }

        public override int Count => prefix[^1] - skip;
        public override CanFrame this[int index]
        {
            get
            {
                ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)index, (uint)Count);
                index += skip;
                int window = Partition(store.windows.Count, i => prefix[i + 1] <= index);
                Select(window);
                var (group, position) = slots[visible[index - prefix[window]]];
                return group![position];
            }
        }
        public override int IndexAt(double time)
        {
            int window = Partition(store.windows.Count, i => store.windows[i].LastTime <= time);
            if (window == store.windows.Count) return Count - 1;
            int start = prefix[window];
            int n = prefix[window + 1] - start;
            if (n > 0)
            {
                Select(window);
                start += Partition(n, i =>
                {
                    var (group, position) = slots[visible[i]];
                    return group!.Time(position) <= time;
                });
            }
            return Math.Max(-1, start - skip - 1);
        }
    }
}

internal readonly record struct BlockInfo(long Offset, int Size, int Count, int FirstOrder, int LastOrder,
    double LastTime, int Mask, int[]? Counts);

internal sealed class FrameBlock
{
    private readonly byte[] bytes;
    private readonly int[] offsets;
    public long Offset { get; }
    public int Bytes => bytes.Length + offsets.Length * 4;
    public int Count => offsets.Length;
    internal FrameBlock(SafeFileHandle file, BlockInfo info)
    {
        Offset = info.Offset;
        bytes = new byte[info.Size];
        int read = 0;
        while (read < bytes.Length)
        {
            int n = RandomAccess.Read(file, bytes.AsSpan(read), info.Offset + read);
            if (n == 0) throw new EndOfStreamException("临时帧索引不完整。");
            read += n;
        }
        offsets = new int[info.Count];
        for (int i = 0, pos = 0; i < offsets.Length; i++)
        {
            offsets[i] = pos;
            pos += 14 + bytes[pos + 13];
        }
    }
    public double Time(int i) => BinaryPrimitives.ReadDoubleLittleEndian(bytes.AsSpan(offsets[i]));
    public int Order(int i) => BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(offsets[i] + 8));
    public byte Flags(int i) => (byte)(bytes[offsets[i] + 12] >> 4);
    public int Dlc(int i) => bytes[offsets[i] + 12] & 15;
    public ReadOnlySpan<byte> Data(int i) => bytes.AsSpan(offsets[i] + 14, bytes[offsets[i] + 13]);
}

internal sealed class FrameGroup(FrameStore store, int channel, uint id, bool extended) : FrameList
{
    internal readonly List<BlockInfo> Blocks = [];
    private readonly int[] variants = new int[8];
    private int count, mask, blockMask, used, firstOrder, lastOrder;
    private double lastTime;
    private byte[] buffer = [];
    public override int Count => count;
    public void Add(CanFrame frame, int order, byte flags)
    {
        if (used == 0) firstOrder = order;
        lastTime = frame.Time; lastOrder = order;
        variants[flags]++; mask |= 1 << flags; blockMask |= 1 << flags;
        int size = 14 + frame.Data.Length;
        if (buffer.Length < used + size) Array.Resize(ref buffer, Math.Max(256, buffer.Length * 2));
        var target = buffer.AsSpan(used, size);
        BinaryPrimitives.WriteDoubleLittleEndian(target, frame.Time);
        BinaryPrimitives.WriteInt32LittleEndian(target[8..], order);
        target[12] = (byte)(frame.Dlc | (flags << 4));
        target[13] = (byte)frame.Data.Length;
        frame.Data.CopyTo(target[14..]);
        used += size;
        if (++count % FrameStore.BlockSize == 0) FlushBlock();
    }

    private void FlushBlock()
    {
        if (used == 0) return;
        int n = (count - 1) % FrameStore.BlockSize + 1;
        Blocks.Add(new(store.Write(buffer.AsSpan(0, used)), used, n, firstOrder, lastOrder, lastTime,
            blockMask, (blockMask & (blockMask - 1)) == 0 ? null : variants.ToArray()));
        used = blockMask = 0;
        Array.Clear(variants);
    }
    public void Flush() { FlushBlock(); buffer = []; }
    internal FrameBlock Read(int page) => store.Read(Blocks[page]);
    internal double Time(int index) => Read(index / FrameStore.BlockSize).Time(index % FrameStore.BlockSize);
    private CanFrame Frame(double time, byte flags, byte[] data, int dlc = 0) =>
        new(time, channel, id, extended, (flags & 1) != 0, (flags & 2) != 0, (flags & 4) == 0 ? "Rx" : "Tx", data, dlc);

    public override CanFrame this[int index]
    {
        get
        {
            var block = Read(index / FrameStore.BlockSize);
            int i = index % FrameStore.BlockSize;
            return Frame(block.Time(i), block.Flags(i), block.Data(i).ToArray(), block.Dlc(i));
        }
    }
    public override int IndexAt(double time)
    {
        int page = Partition(Blocks.Count, i => Blocks[i].LastTime <= time);
        if (page == Blocks.Count) return Count - 1;
        var block = Read(page);
        return page * FrameStore.BlockSize + Partition(block.Count, i => block.Time(i) <= time) - 1;
    }

    internal int MaskFor(Func<CanFrame, bool>? accept)
    {
        if (accept == null) return mask;
        int result = 0;
        for (byte f = 0; f < 8; f++)
            if ((mask & (1 << f)) != 0 && accept(Frame(0, f, []))) result |= 1 << f;
        return result;
    }
    internal IReadOnlyList<CanFrame> Filter(Func<CanFrame, bool> accept)
    {
        int accepted = MaskFor(accept);
        return accepted == mask ? this : accepted == 0 ? Array.Empty<CanFrame>() : new FilteredGroup(this, accepted);
    }

    private sealed class FilteredGroup : FrameList
    {
        private readonly FrameGroup group;
        private readonly int mask;
        private readonly int[] prefix;
        internal FilteredGroup(FrameGroup group, int mask)
        {
            this.group = group; this.mask = mask;
            prefix = new int[group.Blocks.Count + 1];
            for (int i = 0; i < group.Blocks.Count; i++)
            {
                var block = group.Blocks[i];
                int n = 0;
                if ((block.Mask & mask) == block.Mask) n = block.Count;
                else if (block.Counts != null)
                    for (int f = 0; f < 8; f++) if ((mask & (1 << f)) != 0) n += block.Counts[f];
                prefix[i + 1] = prefix[i] + n;
            }
        }
        public override int Count => prefix[^1];
        public override CanFrame this[int index]
        {
            get
            {
                int page = Partition(group.Blocks.Count, i => prefix[i + 1] <= index);
                var block = group.Read(page);
                int n = index - prefix[page];
                for (int i = 0; i < block.Count; i++)
                    if ((mask & (1 << block.Flags(i))) != 0 && n-- == 0) return group[page * FrameStore.BlockSize + i];
                throw new ArgumentOutOfRangeException(nameof(index));
            }
        }
        public override int IndexAt(double time) => Partition(Count, i => this[i].Time <= time) - 1;
    }
}
