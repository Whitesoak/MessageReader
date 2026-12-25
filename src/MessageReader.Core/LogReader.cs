using System.Buffers.Binary;
using System.Globalization;
using System.IO.Compression;
using System.Text;

namespace MessageReader.Core;

public static class LogReader
{
    private static readonly int[] DlcLengths = [0, 1, 2, 3, 4, 5, 6, 7, 8, 12, 16, 20, 24, 32, 48, 64];
    public static LogData Load(string path, IProgress<double>? progress = null, CancellationToken token = default)
    {
        var result = Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".asc" => ReadAsc(path, progress, token),
            ".blf" => ReadBlf(path, progress, token),
            _ => throw new InvalidDataException("请选择 .asc 或 .blf 文件。")
        };
        try
        {
            result.Finish(); progress?.Report(1); return result;
        }
        catch { result.Dispose(); throw; }
    }
    private static LogData ReadAsc(string path, IProgress<double>? progress, CancellationToken token)
    {
        var log = new LogData();
        using var stream = File.OpenRead(path);
        using var reader = new StreamReader(stream, Encoding.UTF8, true);
        bool hex = true, relative = false;
        double accumulated = 0;
        int lineNumber = 0;
        string? line;
        while ((line = reader.ReadLine()) != null)
        {
            lineNumber++;
            if ((lineNumber & 4095) == 0) { token.ThrowIfCancellationRequested(); progress?.Report((double)stream.Position / Math.Max(1, stream.Length)); }
            line = line.Trim();
            if (line.StartsWith("base ", StringComparison.OrdinalIgnoreCase))
            {
                hex = !line.Contains("base dec", StringComparison.OrdinalIgnoreCase);
                relative = line.Contains("timestamps relative", StringComparison.OrdinalIgnoreCase); continue;
            }
            if (line.StartsWith("Begin Triggerblock", StringComparison.OrdinalIgnoreCase)) { accumulated = 0; continue; }
            var t = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (t.Length < 2 || !double.TryParse(t[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double time)) continue;
            if (!double.IsFinite(time)) throw new InvalidDataException($"ASC 第 {lineNumber} 行：时间无效。");
            if (relative) { accumulated += time; time = accumulated; }
            bool fd = t[1].Equals("CANFD", StringComparison.OrdinalIgnoreCase);
            if (!fd && !int.TryParse(t[1], out _)) { log.SkippedObjects++; continue; }
            try
            {
                int channel, idIndex, dataIndex, length, dlc;
                string direction;
                bool remote;
                if (fd)
                {
                    channel = int.Parse(t[2], CultureInfo.InvariantCulture); direction = t[3]; idIndex = 4;
                    if (t[idIndex].Equals("ErrorFrame", StringComparison.OrdinalIgnoreCase)) { log.SkippedObjects++; continue; }
                    int brsIndex = 5;
                    if (t[brsIndex] is not ("0" or "1")) brsIndex++;
                    dlc = Convert.ToInt32(t[brsIndex + 2], hex ? 16 : 10);
                    length = int.Parse(t[brsIndex + 3], CultureInfo.InvariantCulture);
                    dataIndex = brsIndex + 4; remote = false;
                    if (dlc is < 0 or > 15 || length is < 0 or > 64) throw new FormatException("CAN FD DLC / 长度超范围");
                    if (length != DlcLengths[dlc]) log.Warn($"第 {lineNumber} 行：CAN FD DLC 与数据长度不同，使用实际长度。");
                }
                else
                {
                    channel = int.Parse(t[1], CultureInfo.InvariantCulture); idIndex = 2;
                    if (t[2].Equals("ErrorFrame", StringComparison.OrdinalIgnoreCase)) { log.SkippedObjects++; continue; }
                    direction = t[3]; remote = t[4].Equals("r", StringComparison.OrdinalIgnoreCase);
                    if (!remote && !t[4].Equals("d", StringComparison.OrdinalIgnoreCase)) { log.SkippedObjects++; continue; }
                    dlc = int.Parse(t[5], CultureInfo.InvariantCulture); length = remote ? 0 : dlc; dataIndex = 6;
                    if (dlc is < 0 or > 8) throw new FormatException("经典 CAN DLC 超范围");
                }
                string idString = t[idIndex]; bool extended = idString.EndsWith('x') || idString.EndsWith('X');
                uint id = Convert.ToUInt32(extended ? idString[..^1] : idString, hex ? 16 : 10);
                if (id > 0x1FFFFFFF || (!extended && id > 0x7FF) || channel < 1) throw new FormatException("CAN ID / 通道超范围");
                if (direction is not ("Rx" or "Tx" or "RX" or "TX")) throw new FormatException("报文方向无效");
                byte[] data = new byte[length];
                for (int j = 0; j < length; j++) data[j] = Convert.ToByte(t[dataIndex + j], hex ? 16 : 10);
                log.MemoryFrames.Add(new CanFrame(time, channel, id, extended, fd, remote, direction, data, dlc));
            }
            catch (Exception ex) when (ex is FormatException or IndexOutOfRangeException or OverflowException)
            {
                // Reject damaged CAN rows rather than silently displaying incomplete recordings.
                throw new InvalidDataException($"ASC 第 {lineNumber} 行解析失败：{ex.Message}", ex);
            }
        }
        token.ThrowIfCancellationRequested(); return log;
    }
    private static ushort U16(ReadOnlySpan<byte> b, int p) => BinaryPrimitives.ReadUInt16LittleEndian(b[p..]);
    private static uint U32(ReadOnlySpan<byte> b, int p) => BinaryPrimitives.ReadUInt32LittleEndian(b[p..]);
    private static ulong U64(ReadOnlySpan<byte> b, int p) => BinaryPrimitives.ReadUInt64LittleEndian(b[p..]);
    private static bool Signature(ReadOnlySpan<byte> b, int p) => b.Length - p >= 4 && b[p..(p + 4)].SequenceEqual("LOBJ"u8);
    private static LogData ReadBlf(string path, IProgress<double>? progress, CancellationToken token)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 131072, FileOptions.SequentialScan);
        token.ThrowIfCancellationRequested();
        for (int pass = 0; ; pass++)
        {
            var store = new FrameStore();
            var log = new LogData { Store = store };
            try
            {
                using var writer = new FrameWriter(store, token, pass != 0);
                ReadContainers(stream, log, writer, progress, token);
                writer.Finish();
                return log;
            }
            catch (FrameWriter.NeedMerge) when (pass == 0) { log.Dispose(); stream.Position = 0; }
            catch { log.Dispose(); throw; }
        }
    }
    private static void ReadContainers(FileStream stream, LogData log, FrameWriter writer, IProgress<double>? progress, CancellationToken token)
    {
        byte[] header = new byte[16]; stream.ReadExactly(header);
        if (!header.AsSpan(0, 4).SequenceEqual("LOGG"u8)) throw new InvalidDataException("不是有效的 BLF 文件（缺少 LOGG 文件头）。");
        uint fileHeaderSize = U32(header, 4);
        if (fileHeaderSize < 72 || fileHeaderSize > stream.Length) throw new InvalidDataException("BLF 文件头长度无效。");
        stream.ReadExactly(header.AsSpan(0, 8));
        ulong declaredLength = U64(header, 0);
        if (declaredLength > (ulong)stream.Length)
            throw new InvalidDataException($"BLF 可能被截断。文件头声明 {declaredLength:N0} 字节，实际只有 {stream.Length:N0} 字节。");
        stream.Position = fileHeaderSize;
        byte[] body = [], joined = [];
        int tail = 0, lastProgress = -1;
        while (stream.Position < stream.Length)
        {
            token.ThrowIfCancellationRequested();
            if (stream.Length - stream.Position < 16) throw new InvalidDataException("BLF 文件尾部被截断。");
            stream.ReadExactly(header);
            if (!Signature(header, 0)) throw new InvalidDataException($"BLF 对象头无效，文件偏移 {stream.Position - 16}。");
            int size = checked((int)U32(header, 8)); uint type = U32(header, 12);
            if (size < 16 || size > 256 * 1024 * 1024 || size - 16 > stream.Length - stream.Position) throw new InvalidDataException("BLF 对象长度无效或文件被截断。");
            if (body.Length < size - 16) body = new byte[Math.Max(size - 16, 131072)];
            stream.ReadExactly(body.AsSpan(0, size - 16));
            int padding = size % 4;
            if (padding > stream.Length - stream.Position) throw new InvalidDataException("BLF 对象填充被截断。");
            stream.Position += padding;
            if (type != 10) { log.SkippedObjects++; continue; }
            if (size < 32) throw new InvalidDataException("BLF 日志容器头无效。");
            int expected = checked((int)U32(body, 8));
            if (expected < 0 || expected > 256 * 1024 * 1024) throw new InvalidDataException("BLF 容器解压长度超出范围。");
            if (joined.Length < tail + expected) Array.Resize(ref joined, Math.Max(tail + expected, 262144));
            var payload = joined.AsSpan(tail, expected);
            ushort method = U16(body, 0);
            if (method == 0)
            {
                if (size - 32 != expected) throw new InvalidDataException("BLF 日志容器长度不符。");
                body.AsSpan(16, expected).CopyTo(payload);
            }
            else if (method == 2)
            {
                using var compressed = new MemoryStream(body, 16, size - 32, false);
                using var zlib = new ZLibStream(compressed, CompressionMode.Decompress);
                zlib.ReadExactly(payload);
                if (zlib.ReadByte() != -1) throw new InvalidDataException("BLF 容器解压长度与声明不符。");
            }
            else throw new InvalidDataException($"不支持 BLF 压缩方式 {method}，仅支持原始 / zlib。");
            var bytes = joined.AsSpan(0, tail + expected);
            int consumed = ParseObjects(bytes, log, writer, token);
            bytes[consumed..].CopyTo(joined);
            tail = bytes.Length - consumed;
            int percent = (int)(stream.Position * 1000.0 / stream.Length);
            if (percent != lastProgress) { progress?.Report(percent / 1000.0); lastProgress = percent; }
        }
        if (joined.AsSpan(0, tail).ContainsAnyExcept((byte)0)) throw new InvalidDataException("BLF 最后一个报文被截断。");
    }
    private static int ParseObjects(ReadOnlySpan<byte> b, LogData log, FrameWriter writer, CancellationToken token)
    {
        int p = 0, count = 0;
        while (p < b.Length)
        {
            if ((count++ & 4095) == 0) token.ThrowIfCancellationRequested();
            int begin = p;
            while (!Signature(b, p) && p < b.Length && p - begin < 8) p++;
            if (b.Length - p < 16) return begin;
            if (!Signature(b, p)) throw new InvalidDataException("BLF 容器内部对象头无效。");
            int headerSize = U16(b, p + 4), version = U16(b, p + 6), size = checked((int)U32(b, p + 8)); uint type = U32(b, p + 12);
            if (size < 16 || size > 256 * 1024 * 1024 || headerSize < 16 || headerSize > size) throw new InvalidDataException("BLF 内部对象大小无效。");
            if (size > b.Length - p) return p;
            if (version is not (1 or 2)) { log.SkippedObjects++; p += size; continue; }
            if (headerSize < (version == 1 ? 32 : 40)) throw new InvalidDataException("BLF 时间戳头无效。");
            uint timeFlags = U32(b, p + 16);
            double time = U64(b, p + 24) * ((timeFlags & 1) != 0 ? 1e-5 : 1e-9);
            var data = b.Slice(p + headerSize, size - headerSize);
            int channel, dlc, length, offset; uint id; bool fd, remote; string direction;
            if (type is 1 or 86)
            {
                if (data.Length < 16) throw new InvalidDataException("BLF CAN 报文被截断。");
                channel = U16(data, 0); dlc = data[3]; id = U32(data, 4); fd = false; remote = (data[2] & 0x80) != 0;
                direction = (data[2] & 1) == 0 ? "Rx" : "Tx"; length = remote ? 0 : dlc; offset = 8;
                if (dlc > 8) throw new InvalidDataException("BLF 经典 CAN DLC 超出范围。");
            }
            else if (type == 100)
            {
                if (data.Length < 84) throw new InvalidDataException("BLF CAN FD 报文被截断。");
                channel = U16(data, 0); dlc = data[3]; id = U32(data, 4); fd = (data[13] & 1) != 0;
                remote = (data[2] & 0x80) != 0; direction = (data[2] & 1) == 0 ? "Rx" : "Tx";
                length = remote ? 0 : data[14]; offset = 20;
            }
            else if (type == 101)
            {
                if (data.Length < 40) throw new InvalidDataException("BLF CAN FD 64 报文被截断。");
                channel = data[0]; dlc = data[1]; length = data[2]; id = U32(data, 4); uint flags = U32(data, 12);
                fd = (flags & 0x1000) != 0; remote = (flags & 0x10) != 0; direction = data[34] == 0 ? "Rx" : "Tx"; offset = 40;
                int end = data[35] == 0 ? data.Length : data[35] - headerSize;
                if (end < offset || end > data.Length) throw new InvalidDataException("BLF CAN FD 扩展数据偏移无效。");
                byte[] padded = new byte[length];
                if (length > 64 || dlc > 15) throw new InvalidDataException("BLF CAN FD 长度超范围。");
                data.Slice(offset, Math.Min(length, end - offset)).CopyTo(padded);
                writer.Add(new CanFrame(time, channel, id & 0x1FFFFFFF, (id & 0x80000000) != 0, fd, remote, direction, remote ? [] : padded, dlc));
                p += size; continue;
            }
            else { log.SkippedObjects++; p += size; continue; }
            if (length > 64 || dlc > 15 || offset + length > data.Length) throw new InvalidDataException("BLF 报文长度无效。");
            writer.Add(new CanFrame(time, channel, id & 0x1FFFFFFF, (id & 0x80000000) != 0, fd, remote, direction, data.Slice(offset, length).ToArray(), dlc));
            p += size;
        }
        return p;
    }
}
