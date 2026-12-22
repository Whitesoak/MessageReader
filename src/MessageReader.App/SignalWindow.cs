using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shell;

namespace MessageReader.App;

public sealed class SignalWindow : Window
{
    public SignalWindow(string title, FrameworkElement chartPanel)
    {
        Title = title; WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.CanResize;
        Icon = Application.Current.MainWindow?.Icon;
        Foreground = Brushes.White; Background = new SolidColorBrush(Color.FromRgb(20, 23, 29));
        WindowChrome.SetWindowChrome(this, new WindowChrome { CaptionHeight = 32, ResizeBorderThickness = new Thickness(6), CornerRadius = new CornerRadius(8), GlassFrameThickness = new Thickness(0) });
        var grid = new Grid(); grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(32) }); grid.RowDefinitions.Add(new RowDefinition());
        var header = new Grid { Background = new SolidColorBrush(Color.FromRgb(29, 34, 43)) };
        header.ColumnDefinitions.Add(new ColumnDefinition()); header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.Children.Add(new TextBlock { Text = title, Foreground = Brushes.LightSteelBlue, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 8, 0), FontSize = 11 });
        var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        WindowChrome.SetIsHitTestVisibleInChrome(actions, true);
        var minimize = new Button { Content = "─", Padding = new Thickness(7, 2, 7, 2), Margin = new Thickness(0, 0, 4, 0) }; minimize.Click += (_, _) => WindowState = WindowState.Minimized;
        var maximize = new Button { Content = "□", Padding = new Thickness(7, 2, 7, 2), Margin = new Thickness(0, 0, 4, 0) }; maximize.Click += (_, _) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
        var close = new Button { Content = "✕", Padding = new Thickness(7, 2, 7, 2), Margin = new Thickness(0, 0, 5, 0), ToolTip = "关闭并取消勾选此信号" }; close.Click += (_, _) => Close();
        actions.Children.Add(minimize); actions.Children.Add(maximize); actions.Children.Add(close); Grid.SetColumn(actions, 1); header.Children.Add(actions);
        grid.Children.Add(header); Grid.SetRow(chartPanel, 1); grid.Children.Add(chartPanel);
        Content = new Border { Child = grid, BorderThickness = new Thickness(1), BorderBrush = new SolidColorBrush(Color.FromRgb(64, 79, 98)), CornerRadius = new CornerRadius(8), Background = Background, Padding = new Thickness(2) };
    }
}
