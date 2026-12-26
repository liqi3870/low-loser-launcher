using System;
using System.Windows;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfJavaLauncher.Services;

namespace WpfJavaLauncher.ViewModels
{
    public partial class FloatingDownloadBallViewModel : ViewModelBase
    {
        private readonly LauncherContext _ctx;
        private readonly IDialogService _dialogService;

        // ===== 新增：速度采样 =====
        private readonly DispatcherTimer _speedTimer;
        private long _lastBytes;
        private DateTime _lastSampleTime;

        [ObservableProperty]
        private double downloadProgress;

        [ObservableProperty]
        private string percentText = "0%";

        [ObservableProperty]
        private string statusText = "已下载 0%";

        [ObservableProperty]
        private string speedText = "";

        [ObservableProperty]
        private string taskName = "正在下载...";

        [ObservableProperty]
        private bool hasActiveDownload;

        [ObservableProperty]
        private Visibility panelVisibility = Visibility.Collapsed;

        public FloatingDownloadBallViewModel(LauncherContext ctx, IDialogService dialogService)
        {
            _ctx = ctx;
            _dialogService = dialogService;
            _ctx.DownloadStateChanged += Refresh;

            _speedTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
            _speedTimer.Tick += OnSpeedTick;

            Refresh();
        }

        public void Refresh()
        {
            var progress = _ctx.GlobalDownloadProgress;
            DownloadProgress = progress;
            PercentText = $"{progress}%";
            TaskName = _ctx.CurrentDownloadTaskName;
            HasActiveDownload = _ctx.HasActiveDownload;

            if (HasActiveDownload)
            {
                if (!_speedTimer.IsEnabled)
                {
                    _lastBytes = _ctx.GlobalBytesDownloaded;
                    _lastSampleTime = DateTime.UtcNow;
                    _speedTimer.Start();
                }
            }
            else
            {
                _speedTimer.Stop();
                SpeedText = "";
                StatusText = $"已下载 {progress}%";
            }
        }

        private void OnSpeedTick(object? sender, EventArgs e)
        {
            long nowBytes = _ctx.GlobalBytesDownloaded;
            var now = DateTime.UtcNow;
            double seconds = (now - _lastSampleTime).TotalSeconds;

            if (seconds > 0)
            {
                double bytesPerSec = (nowBytes - _lastBytes) / seconds;
                SpeedText = FormatSpeed(bytesPerSec);
                StatusText = $"已下载 {DownloadProgress}%  ·  {SpeedText}";
            }

            _lastBytes = nowBytes;
            _lastSampleTime = now;
        }

        private static string FormatSpeed(double bytesPerSec)
        {
            if (bytesPerSec < 1024) return $"{bytesPerSec:0} B/s";
            if (bytesPerSec < 1024 * 1024) return $"{bytesPerSec / 1024:0.0} KB/s";
            return $"{bytesPerSec / 1024 / 1024:0.00} MB/s";
        }

        [RelayCommand]
        private void CancelDownload()
        {
            _ctx.RequestCancelAll();
            PanelVisibility = Visibility.Collapsed;
        }

        public void TogglePanel()
        {
            PanelVisibility = PanelVisibility == Visibility.Visible
                ? Visibility.Collapsed
                : Visibility.Visible;
        }

        public void CollapsePanel()
        {
            PanelVisibility = Visibility.Collapsed;
        }
    }
}