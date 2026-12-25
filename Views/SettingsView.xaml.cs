using System;
using System.IO;
using System.Windows;
using WpfJavaLauncher.ViewModels;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
using WpfJavaLauncher.Services;
namespace WpfJavaLauncher.Views
{
        /// <summary>
    /// 底层 Windows API，用于内存优化
    /// </summary>
    public static class NativeMethods
    {
        [System.Runtime.InteropServices.DllImport("psapi.dll")]
        private static extern int EmptyWorkingSet(IntPtr hProcess);

        [System.Runtime.InteropServices.DllImport("kernel32.dll")]
        private static extern IntPtr OpenProcess(uint processAccess, bool bInheritHandle, int processId);

        [System.Runtime.InteropServices.DllImport("kernel32.dll")]
        private static extern bool CloseHandle(IntPtr hObject);

        // 权限：PROCESS_QUERY_INFORMATION (0x0400) | PROCESS_SET_QUOTA (0x0100)
        private const uint PROCESS_ACCESS = 0x0400 | 0x0100;

        /// <summary>
        /// 清理所有可访问进程的工作集（腾出物理内存）
        /// </summary>
        public static void EmptyAllWorkingSets()
        {
            var processes = System.Diagnostics.Process.GetProcesses();
            foreach (var p in processes)
            {
                try
                {
                    // 跳过系统核心进程，防止误杀
                    if (p.Id <= 4 || p.ProcessName.Contains("System") || p.ProcessName.Contains("Idle"))
                        continue;

                    IntPtr hProcess = OpenProcess(PROCESS_ACCESS, false, p.Id);
                    if (hProcess != IntPtr.Zero)
                    {
                        EmptyWorkingSet(hProcess);
                        CloseHandle(hProcess);
                    }
                }
                catch { /* 忽略没有权限访问的进程 */ }
            }
        }
    }
    public partial class SettingsView : UserControl
    {
        private readonly LauncherContext _ctx;

        public SettingsView(LauncherContext ctx)
        {
            _ctx = ctx;
            InitializeComponent();

            BgPathBox.Text = _ctx.Settings.BackgroundImagePath;

            BrowseBtn.Click += BrowseBtn_Click;
            ClearBtn.Click += ClearBtn_Click;

            // 初始化动画设置
            SplashTitleBox.Text = _ctx.Settings.SplashText;
            SplashSubBox.Text = _ctx.Settings.SplashSubText;
            // 初始化动画时长滑动条
            double duration = _ctx.Settings.SplashDuration;
            if (duration < 0 || duration > 6) duration = 2.5; // 兜底限制在 0-6
            SplashDurationSlider.Value = duration;
            SplashDurationText.Text = $"{duration:0.0} 秒";

            // 拖动时实时更新文字
            SplashDurationSlider.ValueChanged += (s, e) =>
            {
                SplashDurationText.Text = $"{SplashDurationSlider.Value:0.0} 秒";
            };

            foreach (ComboBoxItem item in SplashColorCombo.Items)
            {
                if (item.Tag?.ToString() == _ctx.Settings.SplashColor)
                {
                    SplashColorCombo.SelectedItem = item;
                    break;
                }
            } // <--- 注意这里把大括号提前闭合了！

            // 初始化游戏参数
            MemoryBox.Text = string.IsNullOrEmpty(_ctx.Settings.Memory) ? "4" : _ctx.Settings.Memory;
            JvmBox.Text = _ctx.Settings.CustomJvmArgs ?? "";
            
            // 绑定按钮点击事件
            SaveGameSettingsBtn.Click += SaveGameSettingsBtn_Click;
            // 初始化 Client ID 并绑定保存事件
            ClientIdBox.Text = _ctx.Settings.CustomClientId ?? "";
            SaveClientIdBtn.Click += (s, e) =>
            {
                _ctx.Settings.CustomClientId = ClientIdBox.Text.Trim();
                _ctx.SaveSettings();
                MacMessageBox.Show("Client ID 已保存！", "保存成功");
            };
            SaveSplashBtn.Click += SaveSplashBtn_Click;

            // 初始化音乐设置
            MusicPathBox.Text = _ctx.Settings.MusicPath;
            EnableMusicCheck.IsChecked = _ctx.Settings.EnableMusic;

            BrowseMusicBtn.Click += BrowseMusicBtn_Click;
            EnableMusicCheck.Checked += EnableMusicCheck_Changed;
            EnableMusicCheck.Unchecked += EnableMusicCheck_Changed;

            // ================== 工具设置：EasyTier 联机核心 ==================
            InstallEasyTierBtn.Click += InstallEasyTierBtn_Click;
            CheckUpdateBtn.Click += CheckUpdateBtn_Click;
            RefreshEasyTierButtonState();
        }

        /// <summary>根据 EasyTier 是否已安装，刷新安装按钮的文案与颜色</summary>
        private void RefreshEasyTierButtonState()
        {
            if (_ctx.TunnelService.IsInstalled())
            {
                InstallEasyTierBtn.Content = "✅ 已安装";
                InstallEasyTierBtn.Background = new SolidColorBrush(Color.FromRgb(16, 185, 129)); // 绿色
                InstallEasyTierBtn.Foreground = Brushes.White;
                InstallEasyTierBtn.IsEnabled = false;
                InstallStatusText.Text = "EasyTier 核心已就绪，可直接去「实用工具」页面开房间。";
            }
            else
            {
                InstallEasyTierBtn.Content = "📥 一键安装 EasyTier";
                InstallEasyTierBtn.Background = new SolidColorBrush(Color.FromRgb(139, 92, 246));
                InstallEasyTierBtn.Foreground = Brushes.White;
                InstallEasyTierBtn.IsEnabled = true;
                InstallStatusText.Text = "";
            }
        }

        private async void InstallEasyTierBtn_Click(object sender, RoutedEventArgs e)
        {
            if (_ctx.TunnelService.IsInstalled())
            {
                MacMessageBox.Show("EasyTier 已经安装好了，无需重复安装。", "提示");
                return;
            }

            InstallEasyTierBtn.IsEnabled = false;
            InstallEasyTierBtn.Content = "正在安装...";
            InstallProgressBar.Visibility = Visibility.Visible;
            InstallProgressBar.Value = 0;
            InstallStatusText.Foreground = new SolidColorBrush(Color.FromRgb(59, 130, 246));
            InstallStatusText.Text = "准备下载...";

            bool success = await _ctx.TunnelService.InstallEasyTierAsync(p =>
            {
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    InstallProgressBar.Value = p;
                    InstallStatusText.Text = p >= 100 ? "正在解压..." : $"下载中 {p}%";
                }));
            });

            if (success)
            {
                InstallProgressBar.Value = 100;
                InstallProgressBar.Visibility = Visibility.Collapsed;
                InstallStatusText.Foreground = new SolidColorBrush(Color.FromRgb(16, 185, 129));
                InstallStatusText.Text = "✅ 安装成功";
                InstallEasyTierBtn.Content = "✅ 已安装";
                InstallEasyTierBtn.Background = new SolidColorBrush(Color.FromRgb(16, 185, 129));
                InstallEasyTierBtn.Foreground = Brushes.White;
                InstallEasyTierBtn.IsEnabled = false;
                MacMessageBox.Show("EasyTier 联机核心安装成功！\n请前往「实用工具」页面使用。", "安装成功");
            }
            else
            {
                InstallProgressBar.Visibility = Visibility.Collapsed;
                InstallStatusText.Foreground = new SolidColorBrush(Color.FromRgb(239, 68, 68));
                InstallStatusText.Text = "❌ 安装失败，请检查网络或查看运行日志";
                InstallEasyTierBtn.Content = "📥 一键安装 EasyTier";
                InstallEasyTierBtn.IsEnabled = true;
                MacMessageBox.Show("安装失败，请检查网络是否连通，或查看运行日志。", "错误");
            }
        }

        private void BrowseBtn_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFileDialog
            {
                Filter = "背景文件 (*.jpg;*.jpeg;*.png;*.gif;*.mp4;*.wmv)|*.jpg;*.jpeg;*.png;*.gif;*.mp4;*.wmv|所有文件 (*.*)|*.*",
                Title = "选择背景图片或视频"
            };

            if (dialog.ShowDialog() == true)
            {
                BgPathBox.Text = dialog.FileName;
                _ctx.Settings.BackgroundImagePath = dialog.FileName;
                _ctx.SaveSettings();
                _ctx.ApplyBackground();

                ShowSuccess();
            }
        }
        private void SaveGameSettingsBtn_Click(object sender, RoutedEventArgs e)
        {
            _ctx.Settings.Memory = string.IsNullOrWhiteSpace(MemoryBox.Text) ? "4" : MemoryBox.Text.Trim();
            _ctx.Settings.CustomJvmArgs = JvmBox.Text.Trim();
            
            _ctx.SaveSettings();
            
            // 【修复】去掉后面多余的 MessageBoxButton 和 MessageBoxImage 参数，直接调用
            MacMessageBox.Show("游戏运行参数已保存！下次启动将使用新的内存和 JVM 参数。", "保存成功");
        }
        private void ClearBtn_Click(object sender, RoutedEventArgs e)
        {
            BgPathBox.Text = "";
            _ctx.Settings.BackgroundImagePath = "";
            _ctx.SaveSettings();
            _ctx.ApplyBackground();

            ShowSuccess();
        }

        private void ShowSuccess()
        {
            StatusText.Visibility = Visibility.Visible;
            var timer = new System.Windows.Threading.DispatcherTimer();
            timer.Interval = TimeSpan.FromSeconds(2);
            timer.Tick += (s, e) => { StatusText.Visibility = Visibility.Collapsed; timer.Stop(); };
            timer.Start();
        }

        private void SaveSplashBtn_Click(object sender, RoutedEventArgs e)
        {
            _ctx.Settings.SplashText = string.IsNullOrWhiteSpace(SplashTitleBox.Text) ? "LLL 启动器" : SplashTitleBox.Text.Trim();
            _ctx.Settings.SplashSubText = string.IsNullOrWhiteSpace(SplashSubBox.Text) ? "正在准备..." : SplashSubBox.Text.Trim();

            // 从滑动条读取数值，并限制在 0 - 6 秒
            _ctx.Settings.SplashDuration = SplashDurationSlider.Value;

            if (SplashColorCombo.SelectedItem is ComboBoxItem colorItem && colorItem.Tag is string color)
            {
                _ctx.Settings.SplashColor = color;
            }

            _ctx.SaveSettings();
            MacMessageBox.Show("动画设置已保存！下次启动生效。", "保存成功");
        }

        private void BrowseMusicBtn_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFileDialog
            {
                Filter = "音频文件 (*.mp3;*.wav)|*.mp3;*.wav",
                Title = "选择背景音乐"
            };

            if (dialog.ShowDialog() == true)
            {
                MusicPathBox.Text = dialog.FileName;
                _ctx.Settings.MusicPath = dialog.FileName;
                _ctx.SaveSettings();
                ApplyMusic();
            }
        }

        private void EnableMusicCheck_Changed(object sender, RoutedEventArgs e)
        {
            _ctx.Settings.EnableMusic = EnableMusicCheck.IsChecked == true;
            _ctx.SaveSettings();
            ApplyMusic();
        }

        // 让主窗口应用音乐设置
        private void ApplyMusic()
        {
            if (Window.GetWindow(this) is MainWindow mw)
            {
                mw.PlayBackgroundMusic(_ctx.Settings.MusicPath, _ctx.Settings.EnableMusic);
            }
        }

        // 主题色换肤
        private void ThemeColor_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is string colorHex)
            {
                try
                {
                    // 1. 把颜色转成 WPF 的 Color 对象
                    var color = (Color)ColorConverter.ConvertFromString(colorHex);
                    var newBrush = new SolidColorBrush(color);
                    newBrush.Freeze(); // 冻结资源，提升性能并防止跨线程报错

                    // 2. 【核心】强制覆盖 Application 的全局资源字典
                    Application.Current.Resources["ThemePrimary"] = newBrush;

                    // 3. 保存配置
                    _ctx.Settings.ThemeColor = colorHex;
                    _ctx.SaveSettings();

                    // 4. 日志提示（去启动页看看有没有打印这句）
                    _ctx.LogCallback($"[提示] 主题色已切换为：{colorHex}\r\n");
                }
                catch (Exception ex)
                {
                    MessageBox.Show($"换肤失败：{ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
        }
                // ==========================================
        // 内存智能分配事件（具体位置在类的末尾）
        // ==========================================
        private void AutoAllocateMemoryBtn_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                string currentVersion = _ctx.CurrentVersion;
                if (string.IsNullOrEmpty(currentVersion)) currentVersion = _ctx.Settings.LastVersion;
                if (string.IsNullOrEmpty(currentVersion)) currentVersion = "1.20.1";

                var tempVm =new LaunchViewModel(_ctx, new DialogService());
                
                // 【核心修复】接收元组返回值
                var result = tempVm.GetSmartMemoryRecommendation(currentVersion);

                if (result.IsSuccess)
                {
                    // 成功分配
                    MemoryBox.Text = result.MemoryGb.ToString();
                    _ctx.Settings.Memory = result.MemoryGb.ToString();
                    _ctx.SaveSettings();

                    MacMessageBox.Show(result.Message, "智能分配成功");
                }
                else
                {
                    // 分配失败（可用内存不够）
                    MacMessageBox.Show(result.Message, "内存不足");
                }
            }
            catch (Exception ex)
            {
                MacMessageBox.Show($"智能分配失败：{ex.Message}", "错误");
            }
        }
        private void OptimizeMemoryBtn_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                // 1. 强制 Windows 回收物理内存（EmptyWorkingSet）
                // 这是 PCL 等启动器常用的做法，把其他进程占用的物理内存压到虚拟内存中
                NativeMethods.EmptyAllWorkingSets();

                // 2. 顺便清空一下当前的 GC 内存（如果是第一次点，通常没大用，但聊胜于无）
                GC.Collect();
                GC.WaitForPendingFinalizers();

                // 3. 获取优化后的真实内存并重新分配
                string currentVersion = _ctx.CurrentVersion;
                if (string.IsNullOrEmpty(currentVersion)) currentVersion = _ctx.Settings.LastVersion ?? "1.20.1";

                var tempVm = new LaunchViewModel(_ctx, new DialogService());
                var result = tempVm.GetSmartMemoryRecommendation(currentVersion);

                if (result.IsSuccess)
                {
                    MemoryBox.Text = result.MemoryGb.ToString();
                    _ctx.Settings.Memory = result.MemoryGb.ToString();
                    
                    // 4. 自动注入高级 GC 参数（只在原来的输入框为空时注入，不覆盖玩家自己填的）
                    if (string.IsNullOrWhiteSpace(JvmBox.Text))
                    {
                        JvmBox.Text = "-XX:+UseG1GC -XX:+ParallelRefProcEnabled -XX:MaxGCPauseMillis=200 -XX:+UnlockExperimentalVMOptions -XX:+DisableExplicitGC -XX:+AlwaysPreTouch";
                    }

                    _ctx.SaveSettings();
                    MacMessageBox.Show($"内存优化成功！\n\n{result.Message}\n已自动为你填入高级 G1GC 优化参数。", "优化完成");
                }
                else
                {
                    MacMessageBox.Show(result.Message, "内存不足");
                }
            }
            catch (Exception ex)
            {
                MacMessageBox.Show($"内存优化失败：{ex.Message}", "错误");
            }
        }
        private async void CheckUpdateBtn_Click(object sender, RoutedEventArgs e)
        {
            CheckUpdateBtn.IsEnabled = false;
            CheckUpdateBtn.Content = "正在检查...";
            UpdateStatusText.Foreground = new SolidColorBrush(Color.FromRgb(100, 116, 139));
            UpdateStatusText.Text = "正在连接 Gitee Release...";

            try
            {
                var currentVersion = System.Reflection.Assembly.GetExecutingAssembly().GetName().Version ?? new Version(1, 0, 0);
                var update = await _ctx.UpdateService.CheckForUpdateAsync(currentVersion);

                if (update == null)
                {
                    UpdateStatusText.Foreground = new SolidColorBrush(Color.FromRgb(100, 116, 139));
                    UpdateStatusText.Text = $"当前已是最新版本（v{currentVersion}）。";
                    return;
                }

                string notes = string.IsNullOrWhiteSpace(update.ReleaseNotes)
                    ? "（无更新说明）"
                    : (update.ReleaseNotes.Length > 300 ? update.ReleaseNotes[..300] + "..." : update.ReleaseNotes);

                bool confirm = MacMessageBox.Confirm(
                    $"发现新版本 v{update.LatestVersion}\n\n{notes}\n\n是否立即下载并更新？更新完成后启动器会自动重启。",
                    "检查到更新");

                if (!confirm)
                {
                    UpdateStatusText.Text = "已跳过本次更新。";
                    return;
                }

                UpdateStatusText.Text = "正在下载更新...";
                string? tempExe = await _ctx.UpdateService.DownloadUpdateAsync(update.DownloadUrl, _ => { });

                if (tempExe == null || !System.IO.File.Exists(tempExe))
                {
                    UpdateStatusText.Foreground = new SolidColorBrush(Color.FromRgb(239, 68, 68));
                    UpdateStatusText.Text = "❌ 下载更新失败，请稍后重试。";
                    MacMessageBox.Show("下载更新失败，请稍后重试或手动从 Gitee 下载。", "更新失败");
                    return;
                }

                UpdateStatusText.Text = "下载完成，正在准备重启...";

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
                UpdateStatusText.Foreground = new SolidColorBrush(Color.FromRgb(239, 68, 68));
                UpdateStatusText.Text = $"❌ 检查更新失败：{ex.Message}";
            }
            finally
            {
                CheckUpdateBtn.IsEnabled = true;
                CheckUpdateBtn.Content = "🔄 检查更新";
            }
        }
    }
}
