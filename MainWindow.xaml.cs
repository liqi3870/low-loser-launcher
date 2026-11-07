using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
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
        private readonly ResourceCenterView _resourceView;
        private readonly ToolView _toolView;
        private readonly FortuneView _fortuneView;
        private readonly StatsView _statsView;
        private readonly SettingsView _settingsView;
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
            _resourceView = new ResourceCenterView(_ctx);
            _toolView = new ToolView(_ctx);
            _fortuneView = new FortuneView();
            _statsView = new StatsView(_ctx);
            _settingsView = new SettingsView(_ctx);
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
            NavResource.Checked += Nav_Checked;
            NavTool.Checked += Nav_Checked;
            NavFortune.Checked += Nav_Checked;
            NavStats.Checked += Nav_Checked;
            NavSettings.Checked += Nav_Checked;
            NavAbout.Checked += Nav_Checked;

            // 订阅背景变化 + 初始加载
            _ctx.BackgroundChanged += UpdateBackground;
            UpdateBackground();

            // 默认显示启动页
            SwitchToLaunch();

            // 扫描系统 Java（异步探测版本，不阻塞 UI），扫描完广播给各页面刷新下拉框
            _ = InitializeJavaAsync();

            // 关闭窗口时保存配置
            this.Closing += (s, e) => _launchView.SaveSettings();

            // ==========================================
            // 动画控制逻辑（读取配置）
            // ==========================================
            this.Visibility = Visibility.Hidden;

            // 从 settings 读取用户配置（如果为空，用默认值兜底）
            string splashTitle = string.IsNullOrEmpty(_ctx.Settings.SplashText) ? "LLL 启动器" : _ctx.Settings.SplashText;
            string splashSub = string.IsNullOrEmpty(_ctx.Settings.SplashSubText) ? "正在准备您的游戏环境..." : _ctx.Settings.SplashSubText;
            string splashColor = string.IsNullOrEmpty(_ctx.Settings.SplashColor) ? "#3B82F6" : _ctx.Settings.SplashColor;
            double splashDuration = _ctx.Settings.SplashDuration;
            if (splashDuration < 0) splashDuration = 2.5; // 兜底

            // 如果用户选了 0 秒，干脆就不显示启动动画了
            if (splashDuration > 0)
            {
                var splash = new SplashWindow(splashTitle, splashSub, splashColor);
                splash.Show();

                var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(splashDuration) };
                timer.Tick += (s, e) =>
                {
                    timer.Stop();
                    splash.Close();
                    this.Visibility = Visibility.Visible;
                    var fadeIn = new System.Windows.Media.Animation.DoubleAnimation(0, 1, TimeSpan.FromSeconds(0.4));
                    this.BeginAnimation(UIElement.OpacityProperty, fadeIn);
                };
                timer.Start();
            }
            else
            {
                // 用户选了 0 秒，直接显示主界面
                this.Visibility = Visibility.Visible;
            }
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
                case "Resource":
                    ContentArea.Content = _resourceView;
                    break;
                case "Tool":
                    ContentArea.Content = _toolView;
                    break;
                case "Fortune":
                    ContentArea.Content = _fortuneView;
                    break;
                case "Stats":
                    ContentArea.Content = _statsView;
                    break;
                case "Settings":
                    ContentArea.Content = _settingsView;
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
        private void SwitchToResource() => ContentArea.Content = _resourceView;
        private void SwitchToTool() => ContentArea.Content = _toolView;
        private void SwitchToStats() => ContentArea.Content = _statsView;
        private void SwitchToSettings() => ContentArea.Content = _settingsView;
        private void SwitchToAbout() => ContentArea.Content = _aboutView;

        private void UpdateBackground()
        {
            try
            {
                string path = _ctx.Settings.BackgroundImagePath;
                if (!string.IsNullOrEmpty(path) && System.IO.File.Exists(path))
                {
                    BgBrush.ImageSource = new System.Windows.Media.Imaging.BitmapImage(new Uri(path, UriKind.Absolute));
                }
                else
                {
                    BgBrush.ImageSource = null;
                }
            }
            catch { /* 图片损坏也不影响启动器 */ }
        }

        #endregion
    }
}
