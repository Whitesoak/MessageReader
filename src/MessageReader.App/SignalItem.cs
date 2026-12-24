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
    public string Subtitle => $"CH {Series.Channel} · {Series.Message}  [{Series.Unit}]";
    private double offsetX, offsetY;
    public double OffsetX { get => offsetX; set { offsetX = value; Notify(nameof(OffsetLabel)); } }
    public double OffsetY { get => offsetY; set { offsetY = value; Notify(nameof(OffsetLabel)); } }
    public string OffsetLabel => offsetX == 0 && offsetY == 0 ? "" : $"偏移 X {offsetX:G5} s  Y {offsetY:G5}";
    public void ResetOffsets() { OffsetX = OffsetY = 0; }
    public string ReadAt(double time) => CursorReadout.At(Series, time - OffsetX);
    private bool showReadout = true;
    public bool ShowReadout { get => showReadout; set { if (showReadout == value) return; showReadout = value; Notify(); } }
    private string difference = "—";
    public string Difference { get => difference; set { if (difference == value) return; difference = value; Notify(); } }
    private bool selected;
    public bool Selected { get => selected; set { if (selected == value) return; selected = value; Notify(); SelectionChanged?.Invoke(); } }
    public bool IncludedByFilter { get; set; } = true;
    private string current = "—";
    public string Current { get => current; set { if (current == value) return; current = value; Notify(); } }
    private string secondaryCurrent = "—";
    public string SecondaryCurrent { get => secondaryCurrent; set { if (secondaryCurrent == value) return; secondaryCurrent = value; Notify(); } }
    private bool hasSecondaryCursor;
    public bool HasSecondaryCursor { get => hasSecondaryCursor; set { if (hasSecondaryCursor == value) return; hasSecondaryCursor = value; Notify(); } }
    public event Action? SelectionChanged;
    public event PropertyChangedEventHandler? PropertyChanged;
    private void Notify([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
