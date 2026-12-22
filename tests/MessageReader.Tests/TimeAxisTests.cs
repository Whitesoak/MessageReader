using System.Globalization;
using MessageReader.Core;

internal static class TimeAxisTests
{
    public static int Run()
    {
        int count = 0;
        void Check(bool pass, string text) { count++; if (!pass) throw new Exception("Time axis: " + text); }
        var seconds = TimeAxis.Create(0, 60.002, 700);
        Check(seconds.Unit == "s" && seconds.StepSeconds == 10, "full log prefers integer 10 s spacing");
        Check(seconds.Ticks.Select(t => t.Label).SequenceEqual(new[] { "0", "10", "20", "30", "40", "50", "60" }), "integer tick labels");
        var decimalSeconds = TimeAxis.Create(1.1, 1.7, 540);
        Check(decimalSeconds.Unit == "s" && Math.Abs(decimalSeconds.StepSeconds - .1) < 1e-10, "one decimal stays in seconds");
        var ms = TimeAxis.Create(25.121, 25.179, 600);
        Check(ms.Unit == "ms" && ms.OriginSeconds == 25 && ms.Title.Contains("t0=25 s"), "whole-second millisecond origin");
        Check(ms.Ticks.Select(t => t.Label).SequenceEqual(new[] { "130", "140", "150", "160", "170" }), "relative integer milliseconds");
        var fine = TimeAxis.Create(12.0001, 12.0006, 600);
        Check(Math.Abs(fine.StepSeconds - .0001) < 1e-12 && fine.Unit == "ms", "0.1 ms resolution");
        Check(fine.Ticks.First().Label == "0.1" && fine.Ticks.Last().Label == "0.6", "tenths of a millisecond labels");
        var crossing = TimeAxis.Create(99.9998, 100.0004, 600);
        Check(crossing.OriginSeconds == 99 && crossing.Ticks.Any(t => t.Label == "1000"), "continuous ticks across whole second");
        Check(TimeAxis.FormatDelta(10, 10.0012) == "1.2 ms", "delta milliseconds");
        Check(TimeAxis.FormatDelta(10.0012, 10) == "1.2 ms", "delta absolute difference");
        Check(TimeAxis.FormatDelta(10, 12.5) == "2.5 s", "delta seconds");
        Check(TimeAxis.FormatDelta(10, 10) == "0 ms", "zero delta");
        Check(TimeAxis.FormatDelta(10, 10.00001) == "<0.1 ms", "sub-resolution delta does not misleadingly round to zero");
        foreach (double min in new[] { -1d, 0, 25.125, 999.99997, 20000.875 })
        foreach (double span in new[] { 60.002, 10, .8, .2, .05, .005, .001, .0001 })
        foreach (double width in new[] { 320d, 600, 1200 })
        {
            var axis = TimeAxis.Create(min, min + span, width);
            Check(axis.StepSeconds >= TimeAxis.MinimumStepSeconds && axis.Ticks.Count is > 0 and <= 20, "bounded readable tick count");
            Check(axis.Ticks.Select(t => t.Label).Distinct().Count() == axis.Ticks.Count, "unique labels");
            Check(axis.Ticks.All(t => t.Time >= min - 1e-8 && t.Time <= min + span + 1e-8), "ticks lie inside view");
            for (int i = 0; i < axis.Ticks.Count; i++)
            {
                var tick = axis.Ticks[i];
                double label = double.Parse(tick.Label, CultureInfo.InvariantCulture);
                double absolute = axis.Unit == "ms" ? axis.OriginSeconds + label / 1000 : label;
                Check(Math.Abs(absolute - tick.Time) < 1e-8, "label recovers original absolute time");
                Check(!tick.Label.Contains('.') || tick.Label.Length - tick.Label.IndexOf('.') - 1 <= 1, "at most one decimal per displayed unit");
                if (i > 0) Check(tick.Time > axis.Ticks[i - 1].Time, "strictly ordered ticks");
            }
        }
        return count;
    }
}
