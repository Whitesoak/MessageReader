using System.Globalization;

namespace MessageReader.Core;

public readonly record struct ValueTick(double Value, string Label);

/// <summary>Physical-value ticks at multiples of 1, 2 or 5 times a power of ten.</summary>
public sealed record ValueAxis(double Step, IReadOnlyList<ValueTick> Ticks)
{
    public static ValueAxis Create(double minimum, double maximum, double height)
    {
        double span = maximum - minimum;
        if (!double.IsFinite(minimum) || !double.IsFinite(maximum) || !double.IsFinite(span) || span <= 0)
            throw new ArgumentException("Invalid value axis range.");
        int intervals = double.IsFinite(height) ? (int)Math.Clamp(height / 42, 2, 8) : 5;
        double raw = span / intervals;
        double magnitude = Math.Pow(10, Math.Floor(Math.Log10(raw)));
        double fraction = raw / magnitude;
        double step = (fraction <= 1.5 ? 1 : fraction <= 3 ? 2 : fraction <= 7 ? 5 : 10) * magnitude;
        step = Math.Max(step, Math.Max(Math.Abs(Math.BitIncrement(minimum) - minimum), Math.Abs(Math.BitDecrement(maximum) - maximum)));
        int digits = Math.Clamp((int)-Math.Floor(Math.Log10(step) + 1e-10), 0, 15);
        string format = "0" + (digits > 0 ? "." + new string('#', digits) : "");
        double first = Math.Ceiling(minimum / step - 1e-9);
        var ticks = new List<ValueTick>();
        for (int i = 0; i < 32; i++)
        {
            double value = (first + i) * step;
            if (value > maximum + step * 1e-8) break;
            if (value < minimum - step * 1e-8) continue;
            if (Math.Abs(value) < step * 1e-8) value = 0;
            string label = Math.Abs(value) >= 1e9 || step < 1e-6
                ? value.ToString("G15", CultureInfo.InvariantCulture)
                : value.ToString(format, CultureInfo.InvariantCulture);
            if (ticks.Count == 0 || value > ticks[^1].Value && label != ticks[^1].Label) ticks.Add(new(value, label));
        }
        return new(step, ticks);
    }
}
