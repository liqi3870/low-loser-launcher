using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfJavaLauncher.Services;

namespace WpfJavaLauncher.ViewModels
{
    public partial class ToolViewModel : ViewModelBase
    {
        private readonly LauncherContext _ctx;
        private readonly IDialogService _dialogService;

        public ToolViewModel(LauncherContext ctx, IDialogService dialogService)
        {
            _ctx = ctx;
            _dialogService = dialogService;
            savePath = Environment.GetFolderPath(Environment.SpecialFolder.Desktop);
        }

        // ================== 联机 ==================

        [ObservableProperty]
        private string inviteCode = "XXXX-XXXX";

        [ObservableProperty]
        private string linkStatus = "等待操作…";

        [ObservableProperty]
        private string gameIp = "";

        [ObservableProperty]
        private Visibility gameIpVisibility = Visibility.Collapsed;

        [ObservableProperty]
        private bool isCopyCodeEnabled;

        [ObservableProperty]
        private bool isCreateRoomEnabled = true;

        [ObservableProperty]
        private bool isJoinRoomEnabled = true;

        [ObservableProperty]
        private bool isStopRoomEnabled;

        [RelayCommand]
        private async Task CreateRoomAsync()
        {
            try
            {
                if (!_ctx.TunnelService.IsInstalled())
                {
                    _dialogService.ShowInfo("未检测到 EasyTier 联机核心，请前往「设置」页面一键安装。", "缺少组件");
                    return;
                }

                IsCreateRoomEnabled = false;
                LinkStatus = "正在启动 EasyTier...";

                string code = _ctx.TunnelService.GenerateInviteCode();
                bool ok = await _ctx.TunnelService.StartTunnelAsync(code, isHost: true);
                if (ok)
                {
                    InviteCode = code;
                    IsCopyCodeEnabled = true;
                    IsStopRoomEnabled = true;
                    IsJoinRoomEnabled = false;

                    LinkStatus = "✅ 房间已创建！请把邀请码发给朋友。\n\n朋友加入后，在游戏里开启「对局域网开放」，对方连接 10.144.144.1 即可。";
                    GameIp = "你的虚拟 IP：10.144.144.1";
                    GameIpVisibility = Visibility.Visible;
                }
                else
                {
                    LinkStatus = "❌ 房间创建失败，请查看日志。";
                    IsCreateRoomEnabled = true;
                }
            }
            catch (Exception ex)
            {
                LinkStatus = $"💥 崩溃：{ex.GetType().Name}\n{ex.Message}";
                _ctx.LogCallback($"[联机崩溃] {ex}\r\n");
                IsCreateRoomEnabled = true;
            }
        }

        [RelayCommand]
        private async Task JoinRoomAsync()
        {
            try
            {
                if (!_ctx.TunnelService.IsInstalled())
                {
                    _dialogService.ShowInfo("未检测到 EasyTier 联机核心，请前往「设置」页面一键安装。", "缺少组件");
                    return;
                }

                string code = (InviteCode ?? "").Trim();
                if (code == "XXXX-XXXX" || string.IsNullOrWhiteSpace(code))
                {
                    _dialogService.ShowInfo("请先输入朋友的邀请码。", "提示");
                    return;
                }

                IsJoinRoomEnabled = false;
                LinkStatus = "正在加入 EasyTier 网络...";

                bool ok = await _ctx.TunnelService.StartTunnelAsync(code, isHost: false);
                if (ok)
                {
                    IsStopRoomEnabled = true;
                    IsCreateRoomEnabled = false;

                    LinkStatus = "✅ 已加入房间！\n\n请打开游戏，在多人游戏中直接连接：\n10.144.144.1";
                    GameIp = "请连接：10.144.144.1";
                    GameIpVisibility = Visibility.Visible;
                }
                else
                {
                    LinkStatus = "❌ 加入失败，请检查邀请码或查看日志。";
                    IsJoinRoomEnabled = true;
                }
            }
            catch (Exception ex)
            {
                LinkStatus = $"💥 崩溃：{ex.GetType().Name}\n{ex.Message}";
                _ctx.LogCallback($"[联机崩溃] {ex}\r\n");
                IsJoinRoomEnabled = true;
            }
        }

        [RelayCommand]
        private void StopRoom()
        {
            CloseLink();
            LinkStatus = "⏹ 联机已断开。";
        }

        [RelayCommand]
        private void CopyCode()
        {
            try
            {
                Clipboard.SetText(InviteCode ?? "");
                LinkStatus = "📋 邀请码已复制到剪贴板。";
            }
            catch
            {
                _dialogService.ShowInfo("复制失败，请手动选择复制。", "提示");
            }
        }

        public void CloseLink()
        {
            _ctx.TunnelService.StopTunnel();

            InviteCode = "XXXX-XXXX";
            IsCopyCodeEnabled = false;
            IsCreateRoomEnabled = true;
            IsJoinRoomEnabled = true;
            IsStopRoomEnabled = false;
            GameIpVisibility = Visibility.Collapsed;
        }

        // ================== 高速下载器 ==================

        [ObservableProperty]
        private string url = "";

        [ObservableProperty]
        private string savePath;

        [ObservableProperty]
        private string threadCount = "15";

        [ObservableProperty]
        private string downloadStatus = "";

        [ObservableProperty]
        private double downloadProgress;

        [ObservableProperty]
        private bool isDownloading;

        [ObservableProperty]
        private string downloadButtonText = "🚀 开始高速下载";

        public bool IsNotDownloading => !IsDownloading;

        partial void OnIsDownloadingChanged(bool value)
        {
            OnPropertyChanged(nameof(IsNotDownloading));
        }

        [RelayCommand]
        private async Task DownloadAsync()
        {
            if (IsDownloading) return;

            string urlValue = (Url ?? "").Trim();
            string saveDir = (SavePath ?? "").Trim();

            if (string.IsNullOrEmpty(urlValue) || !urlValue.StartsWith("http"))
            {
                _dialogService.ShowInfo("请输入有效的 http/https 下载链接！", "提示");
                return;
            }

            if (!Directory.Exists(saveDir))
            {
                _dialogService.ShowInfo("保存目录不存在！", "提示");
                return;
            }

            if (!int.TryParse(ThreadCount, out int threads) || threads <= 0)
                threads = 15;

            string fileName = Path.GetFileName(new Uri(urlValue).LocalPath);
            if (string.IsNullOrEmpty(fileName))
                fileName = "downloaded_file_" + DateTime.Now.ToString("yyyyMMddHHmmss");

            string saveFullPath = Path.Combine(saveDir, fileName);

            if (File.Exists(saveFullPath))
            {
                var result = _dialogService.Confirm(
                    $"文件 {fileName} 已存在，是否覆盖？\n(如果选择否，将自动添加时间戳后缀)",
                    "文件已存在");
                if (!result)
                {
                    saveFullPath = Path.Combine(saveDir,
                        $"{Path.GetFileNameWithoutExtension(fileName)}_{DateTime.Now:HHmmss}{Path.GetExtension(fileName)}");
                }
            }

            IsDownloading = true;
            DownloadButtonText = "正在下载...";
            DownloadProgress = 0;
            DownloadStatus = "正在连接服务器...";

            try
            {
                _ctx.DownloadService.DownloadThreads = threads;

                var progressHandler = new Progress<int>(p =>
                {
                    Application.Current?.Dispatcher.BeginInvoke(() => DownloadProgress = p);
                });

                DownloadStatus = "下载中... 请查看进度条";

                await _ctx.DownloadService.DownloadFileSmartAsync(urlValue, saveFullPath, progress: progressHandler);

                DownloadProgress = 100;
                DownloadStatus = "✅ 下载完成！";
                _dialogService.ShowInfo($"下载完成！\n已保存至：{saveFullPath}", "成功");
            }
            catch (Exception ex)
            {
                DownloadStatus = "❌ 下载失败";
                _dialogService.ShowError($"下载失败：{ex.Message}", "错误");
            }
            finally
            {
                IsDownloading = false;
                DownloadButtonText = "🚀 开始高速下载";
            }
        }
    }
}