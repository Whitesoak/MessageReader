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
