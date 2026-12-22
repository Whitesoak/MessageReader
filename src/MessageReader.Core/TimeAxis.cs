using System.Globalization;

namespace MessageReader.Core;

public readonly record struct TimeTick(double Time, string Label);

/// <summary>Nice absolute-second ticks, or millisecond offsets from a whole second.</summary>
public sealed record TimeAxis(double StepSeconds, double OriginSeconds, string Unit, IReadOnlyList<TimeTick> Ticks)
{
    public const double MinimumStepSeconds = .0001; // 0.1 ms
    public string Title => Unit == "ms" ? $"TIME / ms · t0={OriginSeconds.ToString("0", CultureInfo.InvariantCulture)} s" : "TIME / s";

    public static TimeAxis Create(double minimum, double maximum, double width)
    {
        double span = maximum - minimum;
        if (!double.IsFinite(minimum) || !double.IsFinite(maximum) || !double.IsFinite(span) || span <= 0) throw new ArgumentException("Invalid time axis range.");
        int intervals = double.IsFinite(width) ? Math.Clamp((int)Math.Clamp(width / 90, 2, 10), 2, 10) : 5;
        double raw = Math.Max(MinimumStepSeconds, span / intervals);
        double magnitude = Math.Pow(10, Math.Floor(Math.Log10(raw)));
        double fraction = raw / magnitude;
        double step = Math.Max(MinimumStepSeconds, (fraction <= 1.5 ? 1 : fraction <= 3 ? 2 : fraction <= 7 ? 5 : 10) * magnitude);
        bool milliseconds = step < .1 - 1e-12;
        double origin = milliseconds ? Math.Floor(minimum) : 0;
        double scale = milliseconds ? 1000 : 1;
        double scaledStep = step * scale;
        int digits = scaledStep >= 1 - 1e-9 ? 0 : 1;
        string format = digits == 0 ? "0" : "0.#";
        var ticks = new List<TimeTick>();
        double first = Math.Ceiling((minimum - origin) / step - 1e-8);
        for (int i = 0; i < 64; i++)
        {
            double relative = (first + i) * step;
            double time = origin + relative;
            if (time > maximum + step * 1e-7) break;
            if (time < minimum - step * 1e-7) continue;
            double value = milliseconds ? relative * scale : time;
            if (Math.Abs(value) < scaledStep * 1e-7) value = 0;
            ticks.Add(new TimeTick(time, value.ToString(format, CultureInfo.InvariantCulture)));
        }
        return new TimeAxis(step, origin, milliseconds ? "ms" : "s", ticks);
    }
    public static string FormatDelta(double first, double second)
    {
        double value = Math.Abs(second - first);
        if (value == 0) return "0 ms";
        if (value < MinimumStepSeconds - 1e-12) return "<0.1 ms";
        return value >= 1
            ? value.ToString("0.###", CultureInfo.InvariantCulture) + " s"
            : (value * 1000).ToString("0.#", CultureInfo.InvariantCulture) + " ms";
    }
}
