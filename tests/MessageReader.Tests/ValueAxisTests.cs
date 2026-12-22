using System.Globalization;
using MessageReader.Core;

internal static class ValueAxisTests
{
    public static int Run()
    {
        int checks = 0;
        void Check(bool condition, string message) { checks++; if (!condition) throw new Exception("Value axis: " + message); }
        var normal = ValueAxis.Create(-39.47, 98.47, 240);
        Check(normal.Step == 20, "normal range should have integer 20-unit steps");
        Check(normal.Ticks.Select(t => t.Label).SequenceEqual(new[] { "-20", "0", "20", "40", "60", "80" }), "integer labels should be aligned to whole multiples");
        var voltage = ValueAxis.Create(46.81, 47.29, 250);
        Check(Math.Abs(voltage.Step - .1) < 1e-12 && voltage.Ticks.All(t => t.Label.Length <= 4), "narrow voltage range should use one decimal");
        var small = ValueAxis.Create(.121, .179, 250);
        Check(Math.Abs(small.Step - .01) < 1e-12 && small.Ticks.First().Label == "0.13", "hundredths only when needed");
        foreach (double low in new[] { -103.47, -1.05, 0, .125, 47.13, 20000.875 })
        foreach (double span in new[] { 200d, 10, 1, .5, .05, .0001, 1e-8 })
        foreach (double height in new[] { 80d, 200, 600 })
        {
            var axis = ValueAxis.Create(low, low + span, height);
            Check(double.IsFinite(axis.Step) && axis.Step > 0 && axis.Ticks.Count is >= 1 and <= 16, "bounded readable ticks");
            Check(axis.Ticks.Select(t => t.Label).Distinct().Count() == axis.Ticks.Count, "labels must be unique");
            Check(axis.Ticks.All(t => t.Value >= low - axis.Step * 1e-7 && t.Value <= low + span + axis.Step * 1e-7), "ticks stay inside manual range");
            Check(!axis.Ticks.Any(t => t.Label == "-0"), "negative zero should not appear");
            for (int i = 0; i < axis.Ticks.Count; i++)
            {
                var tick = axis.Ticks[i];
                Check(Math.Abs(double.Parse(tick.Label, CultureInfo.InvariantCulture) - tick.Value) < Math.Max(axis.Step * 1e-4, 1e-10), "label retains numeric value");
                if (i > 0) Check(tick.Value > axis.Ticks[i - 1].Value, "ticks are ordered");
                if (axis.Step >= 1) Check(Math.Abs(tick.Value - Math.Round(tick.Value)) < 1e-8, "use integer labels when spacing permits");
            }
        }
        return checks;
    }
}
