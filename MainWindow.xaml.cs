using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using WpfJavaLauncher.Views;

namespace WpfJavaLauncher
{
    /// <summary>
    /// 主窗口：只负责导航 + ContentControl，页面逻辑全部在各 UserControl 里。
    /// </summary>
    public partial class MainWindow : Window
    {
        private readonly LauncherContext _ctx;
        private readonly LaunchView _launchView;
        private readonly VersionView _versionView;
        private readonly JavaView _javaView;
        private readonly DownloadView _downloadView;
        private readonly ToolView _toolView;
        private readonly FortuneView _fortuneView;
        private readonly AboutView _aboutView;

        public MainWindow()
        {
            InitializeComponent();

            // 创建共享上下文与页面
            _ctx = new LauncherContext();
            _launchView = new LaunchView(_ctx);
            _versionView = new VersionView(_ctx);
            _javaView = new JavaView(_ctx);
            _downloadView = new DownloadView(_ctx);
            _toolView = new ToolView(_ctx);
            _fortuneView = new FortuneView();
            _aboutView = new AboutView();

            // UI 回调路由：日志 → 启动页日志框；下载进度/状态 → 下载页控件
            _ctx.LogCallback = _launchView.AppendLog;
            _ctx.ProgressCallback = _downloadView.SetDownloadProgress;
            _ctx.StatusCallback = _downloadView.SetDownloadStatus;

            // 绑定导航切换
            NavLaunch.Checked += Nav_Checked;
            NavVersion.Checked += Nav_Checked;
            NavJava.Checked += Nav_Checked;
            NavDownload.Checked += Nav_Checked;
            NavTool.Checked += Nav_Checked;
            NavFortune.Checked += Nav_Checked;
            NavAbout.Checked += Nav_Checked;

            // 默认显示启动页
            SwitchToLaunch();

            // 扫描系统 Java（异步探测版本，不阻塞 UI），扫描完广播给各页面刷新下拉框
            _ = InitializeJavaAsync();

            // 关闭窗口时保存配置
            this.Closing += (s, e) => _launchView.SaveSettings();

            // 窗口内容渲染完成后，应用亚克力效果
            // 用 ContentRendered 而非 Loaded：确保窗口句柄已完全就绪，避免 API 调用失败
            this.ContentRendered += (s, e) =>
            {
                try
                {
                    // 0xCCFFFFFF 是偏白的半透明（约 80% 不透明度），背景桌面会透过来
                    AcrylicHelper.EnableAcrylic(this, 0xCCFFFFFF);
                }
                catch
                {
                    // 亚克力失败不影响主功能，窗口照常显示
                }
            };
        }

        private async Task InitializeJavaAsync()
        {
            await _ctx.JavaScanner.ScanJavaPathsAsync();
            _ctx.NotifyJavaPathsChanged();
        }

        #region 导航切换

        private void Nav_Checked(object sender, RoutedEventArgs e)
        {
            var radio = sender as RadioButton;
            if (radio == null) return;

            // 完全依靠 XAML 里的 GroupName 互斥，这里只管切换页面
            switch (radio.Tag?.ToString())
            {
                case "Launch":
                    ContentArea.Content = _launchView;
                    break;
                case "Version":
                    ContentArea.Content = _versionView;
                    break;
                case "Java":
                    ContentArea.Content = _javaView;
                    break;
                case "Download":
                    ContentArea.Content = _downloadView;
                    break;
                case "Tool":
                    ContentArea.Content = _toolView;
                    break;
                case "Fortune":
                    ContentArea.Content = _fortuneView;
                    break;
                case "About":
                    ContentArea.Content = _aboutView;
                    break;
            }
        }

        private void SwitchToLaunch() => ContentArea.Content = _launchView;
        private void SwitchToVersion() => ContentArea.Content = _versionView;
        private void SwitchToJava() => ContentArea.Content = _javaView;
        private void SwitchToDownload() => ContentArea.Content = _downloadView;
        private void SwitchToTool() => ContentArea.Content = _toolView;
        private void SwitchToAbout() => ContentArea.Content = _aboutView;

        #endregion
    }
}
