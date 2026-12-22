using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace MessageReader.Core;

public sealed partial class DbcDatabase
{
    private readonly Dictionary<(uint, bool), DbcMessage> messages = [];
    public IReadOnlyCollection<DbcMessage> Messages => messages.Values;
    public List<string> Warnings { get; } = [];
    public DbcMessage? Find(CanFrame frame) => messages.GetValueOrDefault((frame.Id, frame.Extended));
    internal static string ReadText(string path)
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        try { return File.ReadAllText(path, new UTF8Encoding(false, true)); }
        catch (DecoderFallbackException) { return File.ReadAllText(path, Encoding.GetEncoding("GB18030")); }
    }
    private static double Number(string s) => double.Parse(s.Trim(), CultureInfo.InvariantCulture);
    private static (uint, bool) IdKey(string s)
    {
        uint id = uint.Parse(s, CultureInfo.InvariantCulture);
        return (id & 0x1FFFFFFF, (id & 0x80000000) != 0 || id > 0x7FF);
    }
    public static DbcDatabase LoadMany(IEnumerable<string> paths)
    {
        var merged = new DbcDatabase();
        foreach (string path in paths)
        {
            var db = Load(path);
            foreach (var pair in db.messages)
                if (!merged.messages.TryAdd(pair.Key, pair.Value)) throw new InvalidDataException($"多个 DBC 中存在重复 ID 0x{pair.Key.Item1:X}；请为该日志选择无冲突的 DBC。");
            merged.Warnings.AddRange(db.Warnings);
        }
        return merged;
    }
    public static DbcDatabase Load(string path)
    {
        var db = new DbcDatabase();
        string[] lines = ReadText(path).Split('\n');
        DbcMessage? current = null;
        for (int i = 0; i < lines.Length; i++)
        {
            string line = lines[i].Trim();
            var m = MessageRegex().Match(line);
            if (m.Success)
            {
                var key = IdKey(m.Groups[1].Value);
                current = new DbcMessage { Id = key.Item1, Extended = key.Item2, Name = m.Groups[2].Value, Length = int.Parse(m.Groups[3].Value) };
                if (db.messages.ContainsKey(key)) throw new InvalidDataException($"DBC 第 {i + 1} 行：重复报文 ID。");
                db.messages[key] = current; continue;
            }
            if (line.StartsWith("BO_ ")) throw new InvalidDataException($"DBC 第 {i + 1} 行：无法识别报文定义。");
            if (!line.StartsWith("SG_ ")) continue;
            m = SignalRegex().Match(line);
            if (current == null || !m.Success) throw new InvalidDataException($"DBC 第 {i + 1} 行：无法识别信号定义。");
            string mux = m.Groups[2].Value;
            long? muxValue = null;
            if (mux.StartsWith('m')) muxValue = long.Parse(mux[1..].TrimEnd('M'), CultureInfo.InvariantCulture);
            var signal = new DbcSignal
            {
                Name = m.Groups[1].Value, StartBit = int.Parse(m.Groups[3].Value), Length = int.Parse(m.Groups[4].Value),
                LittleEndian = m.Groups[5].Value == "1", Signed = m.Groups[6].Value == "-",
                Factor = Number(m.Groups[7].Value), Offset = Number(m.Groups[8].Value), Unit = m.Groups[9].Value,
                Multiplexer = mux.EndsWith('M'), MuxValue = muxValue
            };
            if (signal.Length is < 1 or > 64) throw new InvalidDataException($"DBC 第 {i + 1} 行：仅支持 1–64 bit 数值信号。");
            if (!double.IsFinite(signal.Factor) || !double.IsFinite(signal.Offset)) throw new InvalidDataException("DBC 缩放参数无效。");
            if (current.Signals.Any(s => s.Name == signal.Name)) throw new InvalidDataException($"DBC 第 {i + 1} 行：重复信号名。");
            current.Signals.Add(signal);
        }
        foreach (string line in lines)
        {
            var m = ValueTypeRegex().Match(line.Trim());
            if (m.Success && db.messages.TryGetValue(IdKey(m.Groups[1].Value), out var msg))
            {
                var signal = msg.Signals.Find(s => s.Name == m.Groups[2].Value);
                if (signal != null)
                {
                    signal.ValueType = int.Parse(m.Groups[3].Value);
                    if (signal.ValueType == 1 && signal.Length != 32 || signal.ValueType == 2 && signal.Length != 64 || signal.ValueType > 2)
                        throw new InvalidDataException($"DBC 浮点信号 {signal.Name} 的类型或位宽无效。");
                }
            }
            m = ChoicesRegex().Match(line.Trim());
            if (m.Success && db.messages.TryGetValue(IdKey(m.Groups[1].Value), out msg))
            {
                var signal = msg.Signals.Find(s => s.Name == m.Groups[2].Value);
                if (signal != null)
                    foreach (Match choice in ChoiceRegex().Matches(m.Groups[3].Value)) signal.Choices[long.Parse(choice.Groups[1].Value, CultureInfo.InvariantCulture)] = choice.Groups[2].Value;
            }
            m = ExtendedMuxRegex().Match(line.Trim());
            if (m.Success && db.messages.TryGetValue(IdKey(m.Groups[1].Value), out msg))
            {
                var signal = msg.Signals.Find(s => s.Name == m.Groups[2].Value);
                if (signal == null) continue;
                signal.MuxSignal = m.Groups[3].Value;
                foreach (string range in m.Groups[4].Value.Split(','))
                {
                    var pair = range.Trim().Split('-');
                    long min = long.Parse(pair[0], CultureInfo.InvariantCulture), max = pair.Length == 1 ? min : long.Parse(pair[1], CultureInfo.InvariantCulture);
                    if (min > max) throw new InvalidDataException("DBC 多路复用范围无效。");
                    signal.MuxRanges.Add((min, max));
                }
            }
        }
        if (db.messages.Count == 0) throw new InvalidDataException("DBC 中没有 BO_ 报文定义。");
        foreach (var msg in db.Messages)
        {
            string? defaultMux = msg.Signals.FirstOrDefault(s => s.Multiplexer && s.MuxValue == null)?.Name;
            foreach (var s in msg.Signals.Where(s => s.MuxValue != null || s.MuxRanges.Count > 0))
            {
                s.MuxSignal ??= defaultMux;
                if (s.MuxSignal == null || !msg.Signals.Any(x => x.Name == s.MuxSignal)) throw new InvalidDataException($"信号 {s.Name} 缺少多路复用开关。");
            }
        }
        return db;
    }
    public List<DecodedValue> Decode(CanFrame frame)
    {
        var output = new List<DecodedValue>();
        var msg = Find(frame);
        if (msg == null || frame.Remote) return output;
        var raw = new Dictionary<string, ulong>();
        foreach (var s in msg.Signals) if (s.TryRaw(frame.Data, out ulong value)) raw[s.Name] = value;
        bool Active(DbcSignal s, HashSet<string> visiting)
        {
            if (!raw.ContainsKey(s.Name) || !visiting.Add(s.Name)) return false;
            if (s.MuxSignal == null) return true;
            var selector = msg.Signals.Find(x => x.Name == s.MuxSignal);
            if (selector == null || !Active(selector, visiting) || !raw.TryGetValue(selector.Name, out ulong mux)) return false;
            long value = unchecked((long)mux);
            return s.MuxRanges.Count > 0 ? s.MuxRanges.Any(r => value >= r.Min && value <= r.Max) : value == s.MuxValue;
        }
        foreach (var s in msg.Signals)
            if (Active(s, [])) output.Add(new DecodedValue(s, raw[s.Name], s.Physical(raw[s.Name])));
        return output;
    }
    [GeneratedRegex(@"^BO_\s+(\d+)\s+(\S+)\s*:\s*(\d+)\s+\S+")]
    private static partial Regex MessageRegex();
    [GeneratedRegex("^SG_\\s+(\\w+)\\s*(M|m\\d+M?)?\\s*:\\s*(\\d+)\\|(\\d+)@([01])([+-])\\s*\\(\\s*([^,]+),([^\\)]+)\\)\\s*\\[[^\\]]*\\]\\s*\"([^\"]*)\"")]
    private static partial Regex SignalRegex();
    [GeneratedRegex(@"^SIG_VALTYPE_\s+(\d+)\s+(\w+)\s*:\s*(\d+)\s*;")]
    private static partial Regex ValueTypeRegex();
    [GeneratedRegex(@"^VAL_\s+(\d+)\s+(\w+)\s+(.*);")]
    private static partial Regex ChoicesRegex();
    [GeneratedRegex("(-?\\d+)\\s+\"([^\"]*)\"")]
    private static partial Regex ChoiceRegex();
    [GeneratedRegex(@"^SG_MUL_VAL_\s+(\d+)\s+(\w+)\s+(\w+)\s+([^;]+);")]
    private static partial Regex ExtendedMuxRegex();
}
