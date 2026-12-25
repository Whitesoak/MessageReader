using System.Globalization;
using System.Text.Json;
using MessageReader.Core;

if (args is ["--inspect", var path, ..])
{
    LongLogTests.Inspect(path, args.ElementAtOrDefault(2));
    return;
}
if (args is ["--generate-long", var output])
{
    LongLogTests.Generate(output, 112_000_000);
    return;
}

string root = args.Length > 0 ? Path.GetFullPath(args[0]) : Directory.GetCurrentDirectory();
string sample = Path.Combine(root, "samples");
int checks = 0;
void Check(bool condition, string description) { checks++; if (!condition) throw new Exception("FAILED: " + description); }
void Near(double expected, double actual, string description, double tolerance = 1e-7) => Check(Math.Abs(expected - actual) < tolerance, $"{description}: expected {expected}, got {actual}");
void Throws(Action action, string description) { bool thrown = false; try { action(); } catch (Exception ex) when (ex is InvalidDataException or EndOfStreamException or OperationCanceledException) { thrown = true; } Check(thrown, description); }
var db = DbcDatabase.Load(Path.Combine(sample, "demo.dbc"));
Check(db.Messages.Count == 2, "DBC message count");
var asc = LogReader.Load(Path.Combine(sample, "demo.asc"));
using var blf = LogReader.Load(Path.Combine(sample, "demo.blf"));
Check(asc.Frames.Count == 2402 && blf.Frames.Count == 2402, "independent ASC/BLF frame count");
using var oracle = JsonDocument.Parse(File.ReadAllText(Path.Combine(sample, "oracle.json")));
int index = 0;
foreach (var expected in oracle.RootElement.EnumerateArray())
{
    foreach (var log in new[] { asc, blf })
    {
        var frame = log.Frames[index]; Near(expected.GetProperty("time").GetDouble(), frame.Time, "timestamp", 2e-6);
        Check(frame.Id == expected.GetProperty("id").GetUInt32(), "CAN ID");
        var decoded = db.Decode(frame).ToDictionary(v => v.Signal.Name);
        foreach (var value in expected.GetProperty("values").EnumerateObject()) Near(value.Value.GetDouble(), decoded[value.Name].Value, value.Name);
        Check(decoded.Count == expected.GetProperty("values").EnumerateObject().Count(), "inactive multiplexed signals excluded");
    }
    index++;
}
for (int i = 0; i < asc.Frames.Count; i++) Check(asc.Frames[i].Data.SequenceEqual(blf.Frames[i].Data), "ASC/BLF payload parity");
var rec = new Recording(asc, db);
Check(rec.Series.Count == 11 && rec.MessageFrames.Count == 2, "indexed series and messages");
Check(Recording.FrameIndexAt(rec.MessageFrames[0], -.01) == -1, "snapshot before first frame");
Check(Recording.FrameIndexAt(rec.MessageFrames[0], .075) == 1, "snapshot between frames");
Check(Recording.FrameIndexAt(rec.MessageFrames[0], 600) == 1200, "snapshot after last frame");
var series = rec.Series.First(s => s.Name == "PackVoltage");
Check(series.IndexAt(.075) == 1 && series.IndexAt(-1) == -1, "signal binary search");
foreach (string file in new[] { "formats.asc", "formats.blf", "uncompressed.blf" })
{
    using var fixture = LogReader.Load(Path.Combine(sample, file));
    var frames = fixture.Frames;
    Check(frames.Count == 4, "format fixture " + file);
    Check(frames[0].Extended && frames[0].Id == 0x18FF0101 && frames[0].Channel == 2, "extended ID / channel " + file);
    Check(frames[1].Fd && frames[1].Data.Length == 64 && frames[1].Data[63] == 63, "64-byte CAN FD " + file);
    Check(frames[2].Remote && frames[2].Data.Length == 0 && frames[2].Dlc == 8, "RTR " + file);
    Check(frames[3].Fd && frames[3].Channel == 3 && frames[3].Data.Length == 12, "FD non-linear DLC " + file);
}
var relative = LogReader.Load(Path.Combine(sample, "relative.asc"));
using var advanced = LogReader.Load(Path.Combine(sample, "advanced.blf"));
Check(advanced.Frames.Count == 2 && advanced.SkippedObjects == 1, "cross-container objects and unknown object count");
Near(.125, advanced.Frames[0].Time, "10 microsecond timestamp");
Check(advanced.Frames[0].Id == 0x1234 && advanced.Frames[0].Extended && advanced.Frames[0].Direction == "Tx", "CAN_MESSAGE2");
Near(.25, advanced.Frames[1].Time, "V2 nanosecond timestamp");
Check(advanced.Frames[1].Fd && advanced.Frames[1].Channel == 3 && advanced.Frames[1].Data.SequenceEqual(Enumerable.Range(0,12).Select(x => (byte)x)), "CAN_FD_MESSAGE_64");
for (int i = 0; i < relative.Frames.Count; i++) Near(asc.Frames[i].Time, relative.Frames[i].Time, "relative ASC", 2e-6);
var signed = new DbcSignal { Name = "signed64", StartBit = 0, Length = 64, LittleEndian = true, Signed = true, Factor = 1 };
Check(signed.TryRaw(new byte[] { 255, 255, 255, 255, 255, 255, 255, 255 }, out var raw), "64-bit extraction"); Near(-1, signed.Physical(raw), "signed64");
Check(!signed.TryRaw(new byte[7], out _), "short payload rejected");
var motorola = new DbcSignal { Name = "be", StartBit = 3, Length = 12, LittleEndian = false, Factor = .5, Offset = -10 };
Check(motorola.TryRaw(new byte[] { 0x0A, 0xBC }, out raw) && raw == 0xABC, "Motorola sawtooth bit numbering");
var fp = new DbcSignal { Name = "float", StartBit = 0, Length = 32, LittleEndian = true, Factor = 2, Offset = 1, ValueType = 1 };
fp.TryRaw(BitConverter.GetBytes(1.25f), out raw); Near(3.5, fp.Physical(raw), "IEEE float scaling");
using var cts = new CancellationTokenSource(); cts.Cancel();
Throws(() => LogReader.Load(Path.Combine(sample, "demo.blf"), token: cts.Token), "cancellation");
string temp = Path.Combine(root, "artifacts", "test-temp"); Directory.CreateDirectory(temp);
LongLogTests.Run(temp, db, asc, blf);
Console.WriteLine("PASS paged BLF, stable merge, filtered Trace, full-resolution signal samples and day-long time input.");
File.WriteAllText(Path.Combine(temp, "invalid.asc"), "base hex timestamps absolute\n0.1 1 100 Rx d 8 01 02\n");
Throws(() => LogReader.Load(Path.Combine(temp, "invalid.asc")), "malformed ASC rejected");
File.WriteAllBytes(Path.Combine(temp, "truncated.blf"), File.ReadAllBytes(Path.Combine(sample, "demo.blf"))[..200]);
Throws(() => LogReader.Load(Path.Combine(temp, "truncated.blf")), "truncated BLF rejected");
Throws(() => DbcDatabase.LoadMany(new[] { Path.Combine(sample, "demo.dbc"), Path.Combine(sample, "demo.dbc") }), "duplicate DBC ID rejected");
Console.WriteLine($"PASS {checks:N0} assertions; {index:N0} frames checked against independent cantools oracle, both ASC and BLF.");
var navigation = new TimeNavigation(0, 60);
Check(navigation.ViewStart == 0 && navigation.ViewEnd == 60, "time navigation initial fit");
navigation.SetView(10, 20, true); Near(15, navigation.Cursor, "graphic range updates trace cursor");
navigation.Seek(40, true); Near(35, navigation.ViewStart, "trace drag pans graphic start"); Near(45, navigation.ViewEnd, "trace drag preserves graphic zoom");
navigation.Seek(-5, true); Near(0, navigation.Cursor, "trace lower clamp"); Near(0, navigation.ViewStart, "follow left recording edge"); Near(10, navigation.ViewEnd, "follow span at left edge");
navigation.Seek(65, true); Near(60, navigation.Cursor, "trace upper clamp"); Near(50, navigation.ViewStart, "follow right edge"); Near(60, navigation.ViewEnd, "follow span at right edge");
navigation.Seek(53, false); Near(50, navigation.ViewStart, "graphic click retains viewport");
navigation.Fit(); navigation.Seek(10, true); Check(navigation.Minimum == null && navigation.Maximum == null, "full auto fit remains full during trace playback");
navigation.SetView(null, 30); Near(0, navigation.ViewStart, "partial automatic minimum");
navigation.SetView(30, null); Near(60, navigation.ViewEnd, "partial automatic maximum");
navigation.SetView(-5, 15); Near(0, navigation.ViewStart, "time view stops at zero"); Near(20, navigation.ViewEnd, "clamped view preserves span");
navigation.SetView(50, 70); Near(40, navigation.ViewStart, "time view shifts inside recording end"); Near(60, navigation.ViewEnd, "time view stops at recording end");
navigation.SetView(-10, 100); Near(0, navigation.ViewStart, "oversized view starts at zero"); Near(60, navigation.ViewEnd, "oversized view stops at recording end");
var oneFrame = new TimeNavigation(2, 2); Check(oneFrame.ViewEnd > oneFrame.ViewStart, "single-frame time extent");
bool invalidView = false; try { navigation.SetView(10, 10); } catch (ArgumentException) { invalidView = true; } Check(invalidView, "degenerate time viewport rejected");
Console.WriteLine($"PASS total {checks:N0} assertions, including linked Trace / Graphic navigation.");
checks += TimeAxisTests.Run();
Console.WriteLine($"PASS total {checks:N0} assertions, including integer / millisecond time ticks and delta t.");
checks += SignalFilterTests.Run();
Console.WriteLine($"PASS total {checks:N0} assertions, including signal filter combinations and wildcards.");
checks += ValueAxisTests.Run();
Console.WriteLine($"PASS total {checks:N0} assertions, including integer / decimal Y axis ticks.");
await UpdateTests.Run();
Console.WriteLine("PASS update retry, HTTP range, cancellation and installer verification.");
