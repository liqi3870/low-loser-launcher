using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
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

            // ==========================================
            // 【核心修复】劫持全局鼠标滚轮，防止内部控件抢走
            // ==========================================
            this.PreviewMouseWheel += MainWindow_PreviewMouseWheel;

            // 订阅背景变化 + 初始加载
            _ctx.BackgroundChanged += UpdateBackground;
            UpdateBackground();

            // 初始化背景音乐
            PlayBackgroundMusic(_ctx.Settings.MusicPath, _ctx.Settings.EnableMusic);

            // 音乐循环播放
            BgMusicPlayer.MediaEnded += (s, e) =>
            {
                BgMusicPlayer.Position = TimeSpan.Zero;
                BgMusicPlayer.Play();
            };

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

        #region 全局滚轮劫持

        /// <summary>
        /// 劫持全局鼠标滚轮：默认强制让外层 MainScrollViewer 滚动；
        /// 但当鼠标在下拉框（ComboBox）的弹出列表内时，放行给下拉框自己处理。
        /// </summary>
        private void MainWindow_PreviewMouseWheel(object sender, System.Windows.Input.MouseWheelEventArgs e)
        {
            if (e.Handled) return;

            // ==========================================
            // 【核心修复】判断鼠标当前是不是在下拉框（ComboBox）的弹出列表里
            // ==========================================
            var originalSource = e.OriginalSource as DependencyObject;
            if (originalSource != null)
            {
                // 向上遍历可视化树，看看它是不是属于 ComboBox
                var parent = originalSource;
                while (parent != null)
                {
                    // 如果是 ComboBox 的列表项或者内部元素
                    if (parent is ComboBoxItem || parent is ComboBox)
                    {
                        // 放行！让下拉框内部的滚动条自己去处理滚轮
                        return;
                    }
                    parent = VisualTreeHelper.GetParent(parent);
                }
            }

            // 让当前获得焦点的下拉框失去焦点（这样它就会自动收起）
            FocusManager.SetFocusedElement(FocusManager.GetFocusScope(this), null);

            // 如果不在下拉框里，就执行全局劫持，强制滚外层页面
            if (e.Delta > 0)
            {
                MainScrollViewer.ScrollToVerticalOffset(MainScrollViewer.VerticalOffset - 50);
            }
            else
            {
                MainScrollViewer.ScrollToVerticalOffset(MainScrollViewer.VerticalOffset + 50);
            }

            // 标记事件已处理，内部的输入框、列表再也不能抢走滚轮
            e.Handled = true;
        }

        #endregion

        #region 导航切换

        private void Nav_Checked(object sender, RoutedEventArgs e)
        {
            var radio = sender as RadioButton;
            if (radio == null) return;

            switch (radio.Tag?.ToString())
            {
                case "Launch":
                    SwitchPage(_launchView);
                    break;
                case "Version":
                    SwitchPage(_versionView);
                    break;
                case "Java":
                    SwitchPage(_javaView);
                    break;
                case "Download":
                    SwitchPage(_downloadView);
                    break;
                case "Resource":
                    SwitchPage(_resourceView);
                    break;
                case "Tool":
                    SwitchPage(_toolView);
                    break;
                case "Fortune":
                    SwitchPage(_fortuneView);
                    break;
                case "Stats":
                    SwitchPage(_statsView);
                    break;
                case "Settings":
                    SwitchPage(_settingsView);
                    break;
                case "About":
                    SwitchPage(_aboutView);
                    break;
            }
        }

        // ==========================================
        // 【新增】带有交错动画的页面切换逻辑
        // ==========================================
        private async void SwitchPage(UserControl newPage)
        {
            // 如果点的是当前页面，直接忽略
            if (ContentArea.Content == newPage) return;

            // 给 ContentControl 加上位移动画支持
            if (ContentArea.RenderTransform is not TranslateTransform)
            {
                ContentArea.RenderTransform = new TranslateTransform(0, 0);
            }

            // 1. 如果当前有页面，先让它滑出
            if (ContentArea.Content != null)
            {
                if (Resources["PageSlideOut"] is Storyboard slideOut)
                {
                    slideOut.Begin(ContentArea);
                }
                // 等待 150 毫秒让滑出动画播完
                await Task.Delay(150);
            }

            // 2. 替换内容
            ContentArea.Content = newPage;

            // 3. 把新页面瞬间定位到右侧（准备滑入）
            if (ContentArea.RenderTransform is TranslateTransform transform)
            {
                transform.X = 40;
            }

            // 4. 让新页面滑入
            if (Resources["PageSlideIn"] is Storyboard slideIn)
            {
                slideIn.Begin(ContentArea);
            }
        }

        private void SwitchToLaunch() => SwitchPage(_launchView);
        private void SwitchToVersion() => SwitchPage(_versionView);
        private void SwitchToJava() => SwitchPage(_javaView);
        private void SwitchToDownload() => SwitchPage(_downloadView);
        private void SwitchToResource() => SwitchPage(_resourceView);
        private void SwitchToTool() => SwitchPage(_toolView);
        private void SwitchToStats() => SwitchPage(_statsView);
        private void SwitchToSettings() => SwitchPage(_settingsView);
        private void SwitchToAbout() => SwitchPage(_aboutView);

        private void UpdateBackground()
        {
            try
            {
                string path = _ctx.Settings.BackgroundImagePath;

                // 1. 先把所有背景清空
                BgImage.Source = null;
                BgVideo.Stop();
                BgVideo.Visibility = Visibility.Collapsed;
                BgImage.Visibility = Visibility.Visible;

                // 【核心修复】没有壁纸时，显示默认灰渐变，让卡片轮廓可见
                if (string.IsNullOrEmpty(path) || !System.IO.File.Exists(path))
                {
                    DefaultBg.Visibility = Visibility.Visible;
                    return;
                }

                // 有壁纸时，隐藏默认底色
                DefaultBg.Visibility = Visibility.Collapsed;

                string ext = System.IO.Path.GetExtension(path).ToLower();

                // 2. 如果选的是视频
                if (ext == ".mp4" || ext == ".wmv")
                {
                    BgImage.Visibility = Visibility.Collapsed;
                    BgVideo.Visibility = Visibility.Visible;

                    BgVideo.Source = new Uri(path, UriKind.Absolute);
                    BgVideo.Position = TimeSpan.Zero;
                    BgVideo.Play();
                }
                else
                {
                    // 3. 图片或 GIF：用原生 BitmapImage 加载，兼容性 100%
                    var bitmap = new System.Windows.Media.Imaging.BitmapImage();
                    bitmap.BeginInit();
                    bitmap.UriSource = new Uri(path, UriKind.Absolute);
                    bitmap.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
                    bitmap.EndInit();
                    BgImage.Source = bitmap;
                }
            }
            catch
            {
                // 图片损坏或视频解码失败，优雅降级到默认底色
                BgImage.Source = null;
                BgVideo.Visibility = Visibility.Collapsed;
                DefaultBg.Visibility = Visibility.Visible;
            }
        }

        // 视频播放结束后循环播放
        private void BgVideo_MediaEnded(object sender, RoutedEventArgs e)
        {
            BgVideo.Position = TimeSpan.Zero;
            BgVideo.Play();
        }

        /// <summary>
        /// 播放或停止背景音乐
        /// </summary>
        public void PlayBackgroundMusic(string path, bool enable)
        {
            try
            {
                if (enable && !string.IsNullOrEmpty(path) && System.IO.File.Exists(path))
                {
                    // 防止重复设置路径导致重新播放
                    if (BgMusicPlayer.Source == null || BgMusicPlayer.Source.LocalPath != path)
                    {
                        BgMusicPlayer.Source = new Uri(path, UriKind.Absolute);
                        BgMusicPlayer.Position = TimeSpan.Zero;
                    }

                    BgMusicPlayer.Play();
                }
                else
                {
                    BgMusicPlayer.Stop();
                    BgMusicPlayer.Source = null; // 释放文件占用
                }
            }
            catch { /* 音频损坏或格式不支持，静默忽略 */ }
        }

        /// <summary>暂停背景视频（启动游戏时调用，节省 CPU/显卡资源）</summary>
        public void PauseBackgroundVideo()
        {
            if (BgVideo.Visibility == Visibility.Visible) BgVideo.Pause();
        }

        /// <summary>恢复背景视频播放</summary>
        public void ResumeBackgroundVideo()
        {
            if (BgVideo.Visibility == Visibility.Visible) BgVideo.Play();
        }

        #endregion
    }
}
