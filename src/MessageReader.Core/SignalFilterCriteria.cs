using System.IO.Enumeration;

namespace MessageReader.Core;

public sealed record SignalFilterCriteria(string Name = "", string Message = "", int? Channel = null, string Unit = "", bool SelectedOnly = false)
{
    public static SignalFilterCriteria Empty { get; } = new();
    public bool IsActive => !string.IsNullOrWhiteSpace(Name) || !string.IsNullOrWhiteSpace(Message) || Channel.HasValue || !string.IsNullOrWhiteSpace(Unit) || SelectedOnly;
    public bool Matches(SignalSeries signal, bool selected) =>
        (!SelectedOnly || selected) && (!Channel.HasValue || Channel.Value == signal.Channel) &&
        MatchField(signal.Name, Name) && MatchField(signal.Message, Message) && MatchField(signal.Unit, Unit);

    private static bool MatchField(string value, string filter)
    {
        if (string.IsNullOrWhiteSpace(filter)) return true;
        // Fields are combined with AND; comma-separated alternatives within one field use OR.
        return filter.Split([',', ';', '，', '；'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Any(term => term.IndexOfAny(['*', '?']) >= 0
                ? FileSystemName.MatchesSimpleExpression(term, value, true)
                : value.Contains(term, StringComparison.OrdinalIgnoreCase));
    }
}
