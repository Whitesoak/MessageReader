using System.Globalization;
using MessageReader.Core;

namespace MessageReader.App;

internal static class CursorReadout
{
    public static string At(SignalSeries series, double time)
    {
        int index = series.IndexAt(time);
        if (index < 0 || time > series.Samples[^1].Time) return "—";
        return (series.Samples[index].Value.ToString("G9", CultureInfo.InvariantCulture) + " " + series.Unit).TrimEnd();
    }
}

internal sealed record ChartCursorReading(SignalItem Signal, string Y1, string? Y2);
