using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfJavaLauncher.Services;

namespace WpfJavaLauncher.ViewModels
{
    public partial class FloatingDownloadBallViewModel : ViewModelBase
    {
        private readonly LauncherContext _ctx;
        private readonly IDialogService _dialogService;

        [ObservableProperty]
        private double downloadProgress;

        [ObservableProperty]
        private string percentText = "0%";

        [ObservableProperty]
        private string statusText = "已下载 0%";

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
            Refresh();
        }

        public void Refresh()
        {
            var progress = _ctx.GlobalDownloadProgress;
            DownloadProgress = progress;
            PercentText = $"{progress}%";
            StatusText = $"已下载 {progress}%";
            TaskName = _ctx.CurrentDownloadTaskName;
            HasActiveDownload = _ctx.HasActiveDownload;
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