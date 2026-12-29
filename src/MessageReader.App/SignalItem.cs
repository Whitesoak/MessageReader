using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Media;
using MessageReader.Core;

namespace MessageReader.App;

public sealed class SignalItem : INotifyPropertyChanged
{
    public required SignalSeries Series { get; init; }
    public required Brush Color { get; init; }
    public string Name => Series.Name;
    public string SourceLabel => $"CH {Series.Channel} · {Series.Message}";
    public string Description => $"{Name} · {Subtitle}";
    public string Subtitle => SourceLabel +
        (string.IsNullOrWhiteSpace(Series.Unit) ? "" : $"  [{Series.Unit}]");
    private double offsetX, offsetY;
    public double OffsetX { get => offsetX; set { offsetX = value; Notify(nameof(OffsetLabel)); } }
    public double OffsetY { get => offsetY; set { offsetY = value; Notify(nameof(OffsetLabel)); } }
    public string OffsetLabel => offsetX == 0 && offsetY == 0 ? "" : $"偏移 X {offsetX:G5} s  Y {offsetY:G5}";
    public void ResetOffsets() { OffsetX = OffsetY = 0; }
    public string ReadAt(double time) => CursorReadout.At(Series, time - OffsetX);
    private bool showReadout = true;
    public bool ShowReadout { get => showReadout; set { if (showReadout == value) return; showReadout = value; Notify(); } }
    // Virtualized list entries decode only when a binding or a reader asks for a value.
    private double primary;
    private double? secondary;
    private string? current, secondaryCurrent, difference;
    public string Current => current ??= CursorReadout.At(Series, primary);
    public string SecondaryCurrent => secondaryCurrent ??= secondary.HasValue ? CursorReadout.At(Series, secondary.Value) : "—";
    public string Difference => difference ??= secondary.HasValue ? CursorReadout.Delta(Series, primary, secondary.Value) : "—";
    public bool HasSecondaryCursor => secondary.HasValue;
    internal void SetMeasurement(double first, double? second)
    {
        first -= offsetX;
        second -= offsetX;
        bool moved = primary != first, movedSecond = secondary != second;
        if (!moved && !movedSecond) return;
        bool toggled = secondary.HasValue != second.HasValue;
        primary = first;
        secondary = second;
        if (moved) current = null;
        if (movedSecond) secondaryCurrent = null;
        difference = null;
        if (moved) Notify(nameof(Current));
        if (movedSecond) Notify(nameof(SecondaryCurrent));
        if (toggled || second.HasValue) Notify(nameof(Difference));
        if (toggled) Notify(nameof(HasSecondaryCursor));
    }
    private bool selected;
    public bool Selected { get => selected; set { if (selected == value) return; selected = value; Notify(); SelectionChanged?.Invoke(); } }
    public bool IncludedByFilter { get; set; } = true;
    public event Action? SelectionChanged;
    public event PropertyChangedEventHandler? PropertyChanged;
    private void Notify([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
