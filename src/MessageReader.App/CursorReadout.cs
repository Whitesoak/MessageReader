using System.Globalization;
using MessageReader.Core;

namespace MessageReader.App;

internal static class CursorReadout
{
    public static string Delta(SignalSeries series, double first, double second)
    {
        int a = series.IndexAt(first), b = series.IndexAt(second);
        if (a < 0 || b < 0 || Math.Max(first, second) > series.Samples[^1].Time) return "—";
        return ((series.Samples[b].Value - series.Samples[a].Value).ToString("G9", CultureInfo.InvariantCulture) + " " + series.Unit).TrimEnd();
    }
    public static string At(SignalSeries series, double time)
    {
        int index = series.IndexAt(time);
        if (index < 0 || time > series.Samples[^1].Time) return "—";
        return (series.Samples[index].Value.ToString("G9", CultureInfo.InvariantCulture) + " " + series.Unit).TrimEnd();
    }
}

internal sealed record ChartCursorReading(SignalItem Signal, string Y1, string? Y2);
