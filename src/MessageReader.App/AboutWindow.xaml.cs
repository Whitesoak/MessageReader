using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace MessageReader.App;

public partial class AboutWindow : Window
{
    private bool confirming, downloading;
    private CancellationTokenSource? transfer;
    private ReleaseInfo? release;

    internal AboutWindow(ReleaseInfo? update)
    {
        InitializeComponent();
        VersionLabel.Text = $"v{ReleaseInfo.Current}   ·   Windows x64";
        SetRelease(update);
        Closing += (_, e) => e.Cancel = downloading;
        AddTip("打开文件", "拖入 ASC 或 BLF 日志及 DBC，或点击「演示数据」。");
        AddTip("查看报文", "顶部可切换 Trace、Graphic 和合并视图。Trace 点下箭头图标可逐帧滚动，拖入 Stop / Pass 过滤报文。");
        AddTip("添加曲线", "双击信号，或按 Ctrl / Shift 多选后拖入 Graphic。");
        AddTip("缩放与测量", "拖动平移，滚轮缩放时间，Shift + 滚轮缩放数值。框选可局部放大，双游标显示 Δt 和 ΔY。");
    }

    private void AddTip(string title, string detail)
    {
        Guide.Children.Add(new TextBlock { Text = title, Foreground = (System.Windows.Media.Brush)FindResource("Accent"), FontWeight = FontWeights.SemiBold });
        Guide.Children.Add(new TextBlock { Text = detail, TextWrapping = TextWrapping.Wrap, LineHeight = 19, Margin = new Thickness(0, 4, 0, 13) });
    }

    internal void SetRelease(ReleaseInfo? update)
    {
        if (downloading || update == release && update != null) return;
        release = update;
        CheckPanel.Visibility = update == null ? Visibility.Visible : Visibility.Collapsed;
        UpdateCard.Visibility = update == null ? Visibility.Collapsed : Visibility.Visible;
        if (update == null) return;
        Cancel_Click(this, new RoutedEventArgs());
    }

    private async void Check_Click(object sender, RoutedEventArgs e)
    {
        if (Owner is not MainWindow main) return;
        CheckButton.IsEnabled = false;
        CheckStatus.Text = "正在连接 GitHub…";
        bool success = await main.CheckRelease();
        CheckStatus.Text = success ? "当前已是最新正式版。" : "无法检查更新，请确认网络连接后重试。";
        CheckButton.IsEnabled = true;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        if (downloading)
        {
            transfer?.Cancel();
            Later.IsEnabled = false;
            return;
        }
        confirming = false;
        UpdateLabel.Text = $"发现新版本 v{release?.Version}";
        UpdateButton.Content = "立即更新";
        Later.Visibility = Visibility.Collapsed;
    }

    private async void Update_Click(object sender, RoutedEventArgs e)
    {
        if (release == null || downloading) return;
        if (!confirming)
        {
            confirming = true;
            UpdateLabel.Text = "是否关闭并更新？下载校验后将自动重启，当前分析视图不会保留。";
            UpdateButton.Content = "确认更新";
            Later.Visibility = Visibility.Visible;
            return;
        }
        downloading = true;
        using var cancellation = new CancellationTokenSource();
        transfer = cancellation;
        UpdateButton.IsEnabled = false;
        Later.Content = "取消下载";
        UpdateLabel.ToolTip = null;
        try
        {
            var progress = new Progress<string>(text => { if (transfer == cancellation) UpdateLabel.Text = text; });
            await release.DownloadAndStart(progress, cancellation.Token);
            downloading = false;
            Application.Current.Shutdown();
        }
        catch (Exception ex)
        {
            downloading = false;
            UpdateButton.IsEnabled = true;
            Cancel_Click(sender, e);
            UpdateLabel.Text = cancellation.IsCancellationRequested ? "已取消下载，当前版本未更改。" : "更新失败，当前版本未更改。请重试或前往 GitHub 下载。";
            if (!cancellation.IsCancellationRequested) UpdateLabel.ToolTip = ex.Message;
        }
        finally
        {
            transfer = null;
            Later.IsEnabled = true;
            Later.Content = "取消";
        }
    }

    private void DragHeader(object sender, MouseButtonEventArgs e) => DragMove();
    private void OpenGitHub(object sender, RoutedEventArgs e)
    {
        try { Process.Start(new ProcessStartInfo(ReleaseInfo.Home) { UseShellExecute = true }); }
        catch { MessageBox.Show(this, ReleaseInfo.Home, "GitHub"); }
    }
}
