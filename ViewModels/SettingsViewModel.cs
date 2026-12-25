using System;
using System.IO;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfJavaLauncher.Services;
using WpfJavaLauncher.Views;
namespace WpfJavaLauncher.ViewModels
{
    public partial class SettingsViewModel : ViewModelBase
    {
        private readonly LauncherContext _ctx;
        private readonly IDialogService _dialogService;

        public event Action? PickBackgroundRequested;
        public event Action? PickMusicRequested;
        public event Action? ApplyMusicRequested;

        public SettingsViewModel(LauncherContext ctx, IDialogService dialogService)
        {
            _ctx = ctx;
            _dialogService = dialogService;

            backgroundImagePath = _ctx.Settings.BackgroundImagePath ?? "";
            splashTitle = _ctx.Settings.SplashText ?? "LLL 启动器";
            splashSubTitle = _ctx.Settings.SplashSubText ?? "正在准备...";
            splashDuration = _ctx.Settings.SplashDuration is > 0 and <= 6 ? _ctx.Settings.SplashDuration : 2.5;
            splashColor = _ctx.Settings.SplashColor ?? "#3B82F6";
            memory = string.IsNullOrEmpty(_ctx.Settings.Memory) ? "4" : _ctx.Settings.Memory;
            customJvm = _ctx.Settings.CustomJvmArgs ?? "";
            customClientId = _ctx.Settings.CustomClientId ?? "";
            musicPath = _ctx.Settings.MusicPath ?? "";
            enableMusic = _ctx.Settings.EnableMusic;

            RefreshEasyTierButtonState();
        }

        // ==================== 外观与音乐 ====================

        [ObservableProperty]
        private string backgroundImagePath;

        [ObservableProperty]
        private Visibility statusVisibility = Visibility.Collapsed;

        [ObservableProperty]
        private string musicPath;

        [ObservableProperty]
        private bool enableMusic;

        [ObservableProperty]
        private string saveStatusText = "✅ 设置已保存，背景已更新！";

        partial void OnEnableMusicChanged(bool value)
        {
            _ctx.Settings.EnableMusic = value;
            _ctx.SaveSettings();
            ApplyMusicRequested?.Invoke();
        }

        [RelayCommand]
        private void BrowseBackground() => PickBackgroundRequested?.Invoke();

        public void SetBackgroundPath(string path)
        {
            BackgroundImagePath = path;
            _ctx.Settings.BackgroundImagePath = path;
            _ctx.SaveSettings();
            _ctx.ApplyBackground();
            ShowSuccess();
        }

        [RelayCommand]
        private void ClearBackground()
        {
            BackgroundImagePath = "";
            _ctx.Settings.BackgroundImagePath = "";
            _ctx.SaveSettings();
            _ctx.ApplyBackground();
            ShowSuccess();
        }

        [RelayCommand]
        private void BrowseMusic() => PickMusicRequested?.Invoke();

        public void SetMusicPath(string path)
        {
            MusicPath = path;
            _ctx.Settings.MusicPath = path;
            _ctx.SaveSettings();
            ApplyMusicRequested?.Invoke();
        }

        private void ShowSuccess()
        {
            StatusVisibility = Visibility.Visible;
            var timer = new System.Windows.Threading.DispatcherTimer();
            timer.Interval = TimeSpan.FromSeconds(2);
            timer.Tick += (s, e) =>
            {
                StatusVisibility = Visibility.Collapsed;
                timer.Stop();
            };
            timer.Start();
        }

        // ==================== 启动动画 ====================

        [ObservableProperty]
        private string splashTitle;

        [ObservableProperty]
        private string splashSubTitle;

        [ObservableProperty]
        private double splashDuration;

        [ObservableProperty]
        private string splashColor;

        [ObservableProperty]
        private string splashDurationText = "2.5 秒";

        partial void OnSplashDurationChanged(double value)
        {
            SplashDurationText = $"{value:0.0} 秒";
        }

        [RelayCommand]
        private void SaveSplash()
        {
            _ctx.Settings.SplashText = string.IsNullOrWhiteSpace(SplashTitle) ? "LLL 启动器" : SplashTitle.Trim();
            _ctx.Settings.SplashSubText = string.IsNullOrWhiteSpace(SplashSubTitle) ? "正在准备..." : SplashSubTitle.Trim();
            _ctx.Settings.SplashDuration = Math.Clamp(SplashDuration, 0, 6);
            _ctx.Settings.SplashColor = SplashColor;
            _ctx.SaveSettings();
            _dialogService.ShowInfo("动画设置已保存！下次启动生效。", "保存成功");
        }

        // ==================== 账号 ====================

        [ObservableProperty]
        private string customClientId;

        [RelayCommand]
        private void SaveClientId()
        {
            _ctx.Settings.CustomClientId = (CustomClientId ?? "").Trim();
            _ctx.SaveSettings();
            _dialogService.ShowInfo("Client ID 已保存！", "保存成功");
        }

        // ==================== 游戏运行参数 ====================

        [ObservableProperty]
        private string memory;

        [ObservableProperty]
        private string customJvm;

        [RelayCommand]
        private void SaveGameSettings()
        {
            _ctx.Settings.Memory = string.IsNullOrWhiteSpace(Memory) ? "4" : Memory.Trim();
            _ctx.Settings.CustomJvmArgs = (CustomJvm ?? "").Trim();
            _ctx.SaveSettings();
            _dialogService.ShowInfo("游戏运行参数已保存！下次启动将使用新的内存和 JVM 参数。", "保存成功");
        }

        [RelayCommand]
        private void AutoAllocateMemory()
        {
            try
            {
                string currentVersion = _ctx.CurrentVersion;
                if (string.IsNullOrEmpty(currentVersion)) currentVersion = _ctx.Settings.LastVersion;
                if (string.IsNullOrEmpty(currentVersion)) currentVersion = "1.20.1";

                var tempVm = new LaunchViewModel(_ctx, _dialogService);
                var result = tempVm.GetSmartMemoryRecommendation(currentVersion);

                if (result.IsSuccess)
                {
                    Memory = result.MemoryGb.ToString();
                    _ctx.Settings.Memory = result.MemoryGb.ToString();
                    _ctx.SaveSettings();
                    _dialogService.ShowInfo(result.Message, "智能分配成功");
                }
                else
                {
                    _dialogService.ShowInfo(result.Message, "内存不足");
                }
            }
            catch (Exception ex)
            {
                _dialogService.ShowError($"智能分配失败：{ex.Message}", "错误");
            }
        }

        [RelayCommand]
        private void OptimizeMemory()
        {
            try
            {
                NativeMethods.EmptyAllWorkingSets();

                GC.Collect();
                GC.WaitForPendingFinalizers();

                string currentVersion = _ctx.CurrentVersion;
                if (string.IsNullOrEmpty(currentVersion)) currentVersion = _ctx.Settings.LastVersion ?? "1.20.1";

                var tempVm = new LaunchViewModel(_ctx, _dialogService);
                var result = tempVm.GetSmartMemoryRecommendation(currentVersion);

                if (result.IsSuccess)
                {
                    Memory = result.MemoryGb.ToString();
                    _ctx.Settings.Memory = result.MemoryGb.ToString();

                    if (string.IsNullOrWhiteSpace(CustomJvm))
                    {
                        CustomJvm = "-XX:+UseG1GC -XX:+ParallelRefProcEnabled -XX:MaxGCPauseMillis=200 -XX:+UnlockExperimentalVMOptions -XX:+DisableExplicitGC -XX:+AlwaysPreTouch";
                    }

                    _ctx.SaveSettings();
                    _dialogService.ShowInfo($"内存优化成功！\n\n{result.Message}\n已自动为你填入高级 G1GC 优化参数。", "优化完成");
                }
                else
                {
                    _dialogService.ShowInfo(result.Message, "内存不足");
                }
            }
            catch (Exception ex)
            {
                _dialogService.ShowError($"内存优化失败：{ex.Message}", "错误");
            }
        }

        // ==================== EasyTier ====================

        [ObservableProperty]
        private string easyTierButtonText = "📥 一键安装 EasyTier";

        [ObservableProperty]
        private Brush easyTierButtonBackground = new SolidColorBrush(Color.FromRgb(139, 92, 246));

        [ObservableProperty]
        private bool isEasyTierButtonEnabled = true;

        [ObservableProperty]
        private Visibility installProgressVisibility = Visibility.Collapsed;

        [ObservableProperty]
        private double installProgress;

        [ObservableProperty]
        private string installStatusText = "";

        [ObservableProperty]
        private Brush installStatusForeground = Brushes.Black;

        [RelayCommand]
        private void RefreshEasyTierButtonState()
        {
            if (_ctx.TunnelService.IsInstalled())
            {
                EasyTierButtonText = "✅ 已安装";
                EasyTierButtonBackground = new SolidColorBrush(Color.FromRgb(16, 185, 129));
                IsEasyTierButtonEnabled = false;
                InstallStatusText = "EasyTier 核心已就绪，可直接去「实用工具」页面开房间。";
            }
            else
            {
                EasyTierButtonText = "📥 一键安装 EasyTier";
                EasyTierButtonBackground = new SolidColorBrush(Color.FromRgb(139, 92, 246));
                IsEasyTierButtonEnabled = true;
                InstallStatusText = "";
            }
        }

        [RelayCommand]
        private async Task InstallEasyTierAsync()
        {
            if (_ctx.TunnelService.IsInstalled())
            {
                _dialogService.ShowInfo("EasyTier 已经安装好了，无需重复安装。", "提示");
                return;
            }

            IsEasyTierButtonEnabled = false;
            EasyTierButtonText = "正在安装...";
            InstallProgressVisibility = Visibility.Visible;
            InstallProgress = 0;
            InstallStatusForeground = new SolidColorBrush(Color.FromRgb(59, 130, 246));
            InstallStatusText = "准备下载...";

            bool success = await _ctx.TunnelService.InstallEasyTierAsync(p =>
            {
                Application.Current?.Dispatcher.BeginInvoke(new Action(() =>
                {
                    InstallProgress = p;
                    InstallStatusText = p >= 100 ? "正在解压..." : $"下载中 {p}%";
                }));
            });

            if (success)
            {
                InstallProgress = 100;
                InstallProgressVisibility = Visibility.Collapsed;
                InstallStatusForeground = new SolidColorBrush(Color.FromRgb(16, 185, 129));
                InstallStatusText = "✅ 安装成功";
                EasyTierButtonText = "✅ 已安装";
                EasyTierButtonBackground = new SolidColorBrush(Color.FromRgb(16, 185, 129));
                IsEasyTierButtonEnabled = false;
                _dialogService.ShowInfo("EasyTier 联机核心安装成功！\n请前往「实用工具」页面使用。", "安装成功");
            }
            else
            {
                InstallProgressVisibility = Visibility.Collapsed;
                InstallStatusForeground = new SolidColorBrush(Color.FromRgb(239, 68, 68));
                InstallStatusText = "❌ 安装失败，请检查网络或查看运行日志";
                EasyTierButtonText = "📥 一键安装 EasyTier";
                IsEasyTierButtonEnabled = true;
                _dialogService.ShowError("安装失败，请检查网络是否连通，或查看运行日志。", "错误");
            }
        }

        // ==================== 检查更新 ====================

        [ObservableProperty]
        private bool isCheckUpdateEnabled = true;

        [ObservableProperty]
        private string checkUpdateButtonText = "🔄 检查更新";

        [ObservableProperty]
        private string updateStatusText = "";

        [ObservableProperty]
        private Brush updateStatusForeground = new SolidColorBrush(Color.FromRgb(100, 116, 139));

        [RelayCommand]
        private async Task CheckUpdateAsync()
        {
            IsCheckUpdateEnabled = false;
            CheckUpdateButtonText = "正在检查...";
            UpdateStatusForeground = new SolidColorBrush(Color.FromRgb(100, 116, 139));
            UpdateStatusText = "正在连接 Gitee Release...";

            try
            {
                var currentVersion = Assembly.GetExecutingAssembly().GetName().Version ?? new Version(1, 0, 0);
                var update = await _ctx.UpdateService.CheckForUpdateAsync(currentVersion);

                if (update == null)
                {
                    UpdateStatusText = $"当前已是最新版本（v{currentVersion}）。";
                    return;
                }

                string notes = string.IsNullOrWhiteSpace(update.ReleaseNotes)
                    ? "（无更新说明）"
                    : (update.ReleaseNotes.Length > 300 ? update.ReleaseNotes[..300] + "..." : update.ReleaseNotes);

                bool confirm = _dialogService.Confirm(
                    $"发现新版本 v{update.LatestVersion}\n\n{notes}\n\n是否立即下载并更新？更新完成后启动器会自动重启。",
                    "检查到更新");

                if (!confirm)
                {
                    UpdateStatusText = "已跳过本次更新。";
                    return;
                }

                UpdateStatusText = "正在下载更新...";
                string? tempExe = await _ctx.UpdateService.DownloadUpdateAsync(update.DownloadUrl, _ => { });

                if (tempExe == null || !File.Exists(tempExe))
                {
                    UpdateStatusForeground = new SolidColorBrush(Color.FromRgb(239, 68, 68));
                    UpdateStatusText = "❌ 下载更新失败，请稍后重试。";
                    _dialogService.ShowError("下载更新失败，请稍后重试或手动从 Gitee 下载。", "更新失败");
                    return;
                }

                UpdateStatusText = "下载完成，正在准备重启...";

                string currentExe = Environment.ProcessPath!;
                string batPath = Path.Combine(Path.GetTempPath(), $"lll_update_{Guid.NewGuid():N}.bat");
                string batContent =
                    "@echo off\r\n" +
                    "timeout /t 2 /nobreak >nul\r\n" +
                    $"taskkill /f /im \"{Path.GetFileName(currentExe)}\" >nul 2>&1\r\n" +
                    "timeout /t 1 /nobreak >nul\r\n" +
                    $"copy /y \"{tempExe}\" \"{currentExe}\" >nul\r\n" +
                    $"start \"\" \"{currentExe}\"\r\n" +
                    "del \"%~f0\"\r\n";

                File.WriteAllText(batPath, batContent, System.Text.Encoding.Default);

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
                UpdateStatusForeground = new SolidColorBrush(Color.FromRgb(239, 68, 68));
                UpdateStatusText = $"❌ 检查更新失败：{ex.Message}";
            }
            finally
            {
                IsCheckUpdateEnabled = true;
                CheckUpdateButtonText = "🔄 检查更新";
            }
        }
    }
}