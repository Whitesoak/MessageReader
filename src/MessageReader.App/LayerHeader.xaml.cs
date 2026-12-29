using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace MessageReader.App;

public partial class LayerHeader : UserControl
{
    private readonly Action<double?, double?> setRange;

    internal LayerHeader(SignalItem item, Action<double?, double?> setRange)
    {
        InitializeComponent();
        DataContext = item;
        this.setRange = setRange;
        Unloaded += (_, _) => Editor.IsOpen = false;
    }

    private void Open_Click(object sender, RoutedEventArgs e)
    {
        Editor.IsOpen = !Editor.IsOpen;
        if (Editor.IsOpen) { Low.Focus(); Low.SelectAll(); }
    }

    private void Editor_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) Editor.IsOpen = false;
        else if (e.Key == Key.Enter) Apply_Click(sender, e);
        else return;
        e.Handled = true;
    }

    private void Fit_Click(object sender, RoutedEventArgs e)
    {
        setRange(null, null);
        Editor.IsOpen = false;
    }

    private void Apply_Click(object sender, RoutedEventArgs e)
    {
        static double? Parse(string text) => string.IsNullOrWhiteSpace(text)
            ? null : double.Parse(text, NumberStyles.Float, CultureInfo.InvariantCulture);
        try
        {
            double? a = Parse(Low.Text), b = Parse(High.Text);
            if (a.HasValue && !double.IsFinite(a.Value) || b.HasValue && !double.IsFinite(b.Value) ||
                a.HasValue && b.HasValue && (!double.IsFinite(b.Value - a.Value) || b.Value - a.Value < 1e-12))
                throw new FormatException();
            setRange(a, b);
            Editor.IsOpen = false;
        }
        catch (FormatException)
        {
            MessageBox.Show(Window.GetWindow(this), "请输入有效的 Y 轴范围，最小值必须小于最大值，留空自动适配。", "Y 轴范围");
        }
    }
}
