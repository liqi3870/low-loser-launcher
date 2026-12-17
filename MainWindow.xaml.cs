using System;
using System.Collections.Generic;
using System.IO;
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

        // 侧边栏折叠控制
        private bool _isNavCollapsed = false;

        public MainWindow()
        {
            InitializeComponent();

            // 创建共享上下文与页面
            _ctx = new LauncherContext();
            string minecraftDir = Path.Combine(Path.GetDirectoryName(Environment.ProcessPath)!, ".minecraft");
            Directory.CreateDirectory(minecraftDir);
            EnsureDirectoryPermissions(minecraftDir);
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

            DownloadBall.Initialize(_ctx);
            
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

            // 监听窗口尺寸变化，窗口过窄时自动折叠侧边栏
            this.SizeChanged += MainWindow_SizeChanged;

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
            // 初始页面直接赋值，不播放动画
            ContentArea.Content = _launchView;

            // 扫描系统 Java（异步探测版本，不阻塞 UI），扫描完广播给各页面刷新下拉框
            _ = InitializeJavaAsync();

            // 关闭窗口时保存配置（先移交焦点，让「玩家名字」这类 LostFocus 绑定的输入框把最新内容提交上来）
            this.Closing += (s, e) =>
            {
                Keyboard.ClearFocus();
                _launchView.SaveSettings();
            };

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
                        // 启动后异步检查更新
            _ = CheckUpdateAsync();
        }

        // ==========================================
        // 侧边栏折叠：手动按钮切换 + 窗口过窄时自动折叠
        // ==========================================
        private void MainWindow_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            // 窗口过窄时自动折叠，变宽时自动展开（仅在状态不符时触发切换）
            if (e.NewSize.Width < 700 && !_isNavCollapsed)
                ToggleNavBtn_Click(this, null!);
            else if (e.NewSize.Width >= 700 && _isNavCollapsed)
                ToggleNavBtn_Click(this, null!);
        }

        private void ToggleNavBtn_Click(object sender, RoutedEventArgs e)
        {
            _isNavCollapsed = !_isNavCollapsed;

            // 1. 宽度平滑收缩/展开动画
            var widthAnimation = new GridLengthAnimation
            {
                From = new GridLength(NavColumn.ActualWidth),
                To = new GridLength(_isNavCollapsed ? 70 : 220),
                Duration = TimeSpan.FromMilliseconds(250),
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };
            NavColumn.BeginAnimation(System.Windows.Controls.ColumnDefinition.WidthProperty, widthAnimation);

            // 2. 箭头方向切换
            ToggleIcon.Text = _isNavCollapsed ? "\uE76C" : "\uE76B";

            // 3. 准备控件数组
            var buttons = new[] { NavLaunch, NavVersion, NavJava, NavDownload, NavResource, NavTool, NavFortune, NavStats, NavSettings, NavAbout };

            if (_isNavCollapsed)
            {
                // 【阶段一】折叠：先让所有按钮和 Logo 淡出（0.1秒）
                var fadeOut = new System.Windows.Media.Animation.DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(100));

                // 当淡出完成后，立刻切换文字和样式，然后再淡入
                fadeOut.Completed += (s, ev) =>
                {
                    Dispatcher.Invoke(() =>
                    {
                        LogoText.Visibility = Visibility.Collapsed;

                        var miniStyle = (Style)FindResource("MiniNavStyle");
                        NavLaunch.Content = new TextBlock { Text = "🚀", Foreground = Brushes.White };
                        NavVersion.Content = new TextBlock { Text = "📦", Foreground = Brushes.White };
                        NavJava.Content = new TextBlock { Text = "☕", Foreground = Brushes.White };
                        NavDownload.Content = new TextBlock { Text = "📥", Foreground = Brushes.White };
                        NavResource.Content = new TextBlock { Text = "🛒", Foreground = Brushes.White };
                        NavTool.Content = new TextBlock { Text = "🔧", Foreground = Brushes.White };
                        NavFortune.Content = new TextBlock { Text = "🔮", Foreground = Brushes.White };
                        NavStats.Content = new TextBlock { Text = "📊", Foreground = Brushes.White };
                        NavSettings.Content = new TextBlock { Text = "⚙️", Foreground = Brushes.White };
                        NavAbout.Content = new TextBlock { Text = "ℹ️", Foreground = Brushes.White };

                        foreach (var btn in buttons)
                        {
                            btn.Style = miniStyle;
                            btn.Foreground = System.Windows.Media.Brushes.White;

                            // 重新淡入
                            var fadeIn = new System.Windows.Media.Animation.DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(150));
                            btn.BeginAnimation(UIElement.OpacityProperty, fadeIn);
                        }
                    });
                };

                foreach (var btn in buttons)
                {
                    btn.BeginAnimation(UIElement.OpacityProperty, fadeOut);
                }
            }
            else
            {
                // 【阶段二】展开：同样的逻辑，先淡出
                var fadeOut = new System.Windows.Media.Animation.DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(100));

                fadeOut.Completed += (s, ev) =>
                {
                    Dispatcher.Invoke(() =>
                    {
                        LogoText.Visibility = Visibility.Visible;

                        var normalStyle = (Style)FindResource("NavRadioStyle");
                        NavLaunch.Content = new TextBlock { Text = "🚀 启动页", Foreground = Brushes.White, FontWeight = FontWeights.Bold };
                        NavVersion.Content = new TextBlock { Text = "📦 版本管理", Foreground = Brushes.White };
                        NavJava.Content = new TextBlock { Text = "☕ Java 设置", Foreground = Brushes.White };
                        NavDownload.Content = new TextBlock { Text = "📥 下载页", Foreground = Brushes.White };
                        NavResource.Content = new TextBlock { Text = "🛒 资源中心", Foreground = Brushes.White };
                        NavTool.Content = new TextBlock { Text = "🔧 实用工具", Foreground = Brushes.White };
                        NavFortune.Content = new TextBlock { Text = "🔮 没用功能", Foreground = Brushes.White };
                        NavStats.Content = new TextBlock { Text = "📊 战绩签到", Foreground = Brushes.White };
                        NavSettings.Content = new TextBlock { Text = "⚙️ 设置", Foreground = Brushes.White };
                        NavAbout.Content = new TextBlock { Text = "ℹ️ 关于", Foreground = Brushes.White };

                        foreach (var btn in buttons)
                        {
                            btn.Style = normalStyle;
                            btn.Foreground = System.Windows.Media.Brushes.White;

                            // 重新淡入
                            var fadeIn = new System.Windows.Media.Animation.DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(150));
                            btn.BeginAnimation(UIElement.OpacityProperty, fadeIn);
                        }
                    });
                };

                foreach (var btn in buttons)
                {
                    btn.BeginAnimation(UIElement.OpacityProperty, fadeOut);
                }
            }
        }

        private async Task InitializeJavaAsync()
        {
            await _ctx.JavaScanner.ScanJavaPathsAsync();
            _ctx.NotifyJavaPathsChanged();
        }
        /// <summary>
        /// 启动时给 .minecraft 目录补全当前用户和 Administrators 的完全控制权限。
        /// </summary>
        private static void EnsureDirectoryPermissions(string dir)
        {
            try
            {
                if (!Directory.Exists(dir)) return;

                string user = Environment.UserName;
                string args = $"\"{dir}\" /grant \"{user}:(OI)(CI)F\" /grant \"Administrators:(OI)(CI)F\" /T /Q";

                var psi = new System.Diagnostics.ProcessStartInfo
                {
                    FileName = "icacls.exe",
                    Arguments = args,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                };

                using var proc = System.Diagnostics.Process.Start(psi);
                proc?.WaitForExit(5000);
            }
            catch { /* 赋权失败不阻断启动 */ }
        }
        #region 全局滚轮劫持

        /// <summary>
        /// 劫持全局鼠标滚轮：默认强制让外层 MainScrollViewer 滚动；
        /// 但当鼠标在下拉框（ComboBox）的弹出列表内、或在 TextBox（日志框等需内部滚动）上时，放行。
        /// </summary>
        private void MainWindow_PreviewMouseWheel(object sender, System.Windows.Input.MouseWheelEventArgs e)
        {
            if (e.Handled) return;

            var originalSource = e.OriginalSource as DependencyObject;
            if (originalSource != null)
            {
                var parent = originalSource;
                while (parent != null)
                {
                    // 放行可独立滚动的控件：下拉框让ComboBox自己换选中项
                    if (parent is ComboBoxItem || parent is ComboBox)
                    {
                        return;
                    }

                    // 放行 TextBox：日志框等需要内部滚动的输入框，让它们自己处理滚轮
                    if (parent is TextBox)
                    {
                        return;
                    }

                    // 放行 ListBox：仅当它“确实还能往这个方向滚”时
                    // （下载页版本列表有固定高度，内部能滚；资源中心列表是撑开的，内部滚不动 -> 仍由页面接管）
                    if (parent is ListBox listBox)
                    {
                        var sv = FindChildScrollViewer(listBox);
                        if (sv != null)
                        {
                            bool canScroll = e.Delta > 0
                                ? sv.VerticalOffset > 0
                                : sv.VerticalOffset < sv.ScrollableHeight;
                            if (canScroll) return;
                        }
                    }

                    // 【核心修复】必须先判断它是不是 Visual 或 Visual3D 才能往上找，否则会直接崩溃
                    if (parent is System.Windows.Media.Visual || parent is System.Windows.Media.Media3D.Visual3D)
                    {
                        parent = System.Windows.Media.VisualTreeHelper.GetParent(parent);
                    }
                    else
                    {
                        break; // 遇到像 Run 这种非 Visual 的文本元素，直接停住，防止报错
                    }
                }
            }

            // 全局滚轮劫持
            if (e.Delta > 0)
            {
                MainScrollViewer.ScrollToVerticalOffset(MainScrollViewer.VerticalOffset - 50);
            }
            else
            {
                MainScrollViewer.ScrollToVerticalOffset(MainScrollViewer.VerticalOffset + 50);
            }

            e.Handled = true;
        }

        /// <summary>向下递归找控件内部的 ScrollViewer（ListBox 的内部滚动容器）</summary>
        private static ScrollViewer? FindChildScrollViewer(DependencyObject parent)
        {
            for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(parent); i++)
            {
                var child = System.Windows.Media.VisualTreeHelper.GetChild(parent, i);
                if (child is ScrollViewer sv) return sv;
                var found = FindChildScrollViewer(child);
                if (found != null) return found;
            }
            return null;
        }

        #endregion

        #region 导航切换

        private async void Nav_Checked(object sender, RoutedEventArgs e)
        {
            var radio = sender as RadioButton;
            if (radio == null) return;

            UserControl? targetPage = null;

            switch (radio.Tag?.ToString())
            {
                case "Launch": targetPage = _launchView; break;
                case "Version": targetPage = _versionView; break;
                case "Java": targetPage = _javaView; break;
                case "Download": targetPage = _downloadView; break;
                case "Resource": targetPage = _resourceView; break;
                case "Tool": targetPage = _toolView; break;
                case "Fortune": targetPage = _fortuneView; break;
                case "Stats": targetPage = _statsView; break;
                case "Settings": targetPage = _settingsView; break;
                case "About": targetPage = _aboutView; break;
            }

            if (targetPage != null)
            {
                // 【兜底修复】每次切回启动页，强制触发一次版本刷新
                if (radio.Tag?.ToString() == "Launch")
                {
                    _ctx.NotifyVersionsChanged();
                }

                await SwitchPageWithAnimationAsync(targetPage);
            }
        }

        // ==========================================
        // 【核心】带交错动画的页面切换
        // ==========================================
        private async Task SwitchPageWithAnimationAsync(UserControl targetPage)
        {
            if (ContentArea.Content == targetPage) return;

            // 1. 旧页面缩小淡出
            if (ContentArea.Content != null)
            {
                if (Resources["PageSlideOut"] is Storyboard slideOut)
                {
                    slideOut.Begin(ContentArea);
                }
                await Task.Delay(200); // 等旧页面缩成一个小点并消失
            }

            // 2. 替换新页面
            ContentArea.Content = targetPage;

            // 3. 让新页面瞬间变为"稍小且透明"的状态
            ContentArea.Opacity = 0;
            if (ContentArea.RenderTransform is ScaleTransform transform)
            {
                transform.ScaleX = 0.96;
                transform.ScaleY = 0.96;
            }

            // 4. 新页面放大淡入
            if (Resources["PageSlideIn"] is Storyboard slideIn)
            {
                slideIn.Begin(ContentArea);
            }
        }

        private void SwitchToLaunch() => _ = SwitchPageWithAnimationAsync(_launchView);
        private void SwitchToVersion() => _ = SwitchPageWithAnimationAsync(_versionView);
        private void SwitchToJava() => _ = SwitchPageWithAnimationAsync(_javaView);
        private void SwitchToDownload() => _ = SwitchPageWithAnimationAsync(_downloadView);
        private void SwitchToResource() => _ = SwitchPageWithAnimationAsync(_resourceView);
        private void SwitchToTool() => _ = SwitchPageWithAnimationAsync(_toolView);
        private void SwitchToStats() => _ = SwitchPageWithAnimationAsync(_statsView);
        private void SwitchToSettings() => _ = SwitchPageWithAnimationAsync(_settingsView);
        private void SwitchToAbout() => _ = SwitchPageWithAnimationAsync(_aboutView);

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
        /// <summary>启动后检查 Gitee Release 是否有新版本，有则全自动下载替换并重启</summary>
        private async Task CheckUpdateAsync()
        {
            try
            {
                await Task.Delay(3000); // 等 Splash 和主界面稳定

                var currentVersion = System.Reflection.Assembly.GetExecutingAssembly().GetName().Version ?? new Version(1, 0, 0);
                var update = await _ctx.UpdateService.CheckForUpdateAsync(currentVersion);
                if (update == null) return;

                string notes = string.IsNullOrWhiteSpace(update.ReleaseNotes)
                    ? "（无更新说明）"
                    : (update.ReleaseNotes.Length > 300 ? update.ReleaseNotes[..300] + "..." : update.ReleaseNotes);

                bool confirm = MacMessageBox.Confirm(
                    $"发现新版本 v{update.LatestVersion}\n\n{notes}\n\n是否立即下载并更新？更新完成后启动器会自动重启。",
                    "检查到更新");
                if (!confirm) return;

                // 下载新 exe 到临时目录
                string? tempExe = await _ctx.UpdateService.DownloadUpdateAsync(update.DownloadUrl, _ => { });
                if (tempExe == null || !System.IO.File.Exists(tempExe))
                {
                    MacMessageBox.Show("下载更新失败，请稍后重试或手动从 Gitee 下载。", "更新失败");
                    return;
                }

                // 写替换批处理（等当前进程退出后覆盖 exe 并重启）
                string currentExe = Environment.ProcessPath!;
                string batPath = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"lll_update_{Guid.NewGuid():N}.bat");
                string batContent =
                    "@echo off\r\n" +
                    "timeout /t 2 /nobreak >nul\r\n" +
                    $"taskkill /f /im \"{System.IO.Path.GetFileName(currentExe)}\" >nul 2>&1\r\n" +
                    "timeout /t 1 /nobreak >nul\r\n" +
                    $"copy /y \"{tempExe}\" \"{currentExe}\" >nul\r\n" +
                    $"start \"\" \"{currentExe}\"\r\n" +
                    "del \"%~f0\"\r\n";

                System.IO.File.WriteAllText(batPath, batContent, System.Text.Encoding.Default);

                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                {
                    FileName = "cmd.exe",
                    Arguments = $"/c \"{batPath}\"",
                    WindowStyle = System.Diagnostics.ProcessWindowStyle.Hidden,
                    UseShellExecute = true
                });

                Application.Current.Shutdown();
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[更新] 检查/更新异常：{ex.Message}");
            }
        }
        #endregion
    }
}
