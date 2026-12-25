using System;
using System.Collections.ObjectModel;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfJavaLauncher.Services;

namespace WpfJavaLauncher.ViewModels
{
    public partial class JavaViewModel : ViewModelBase
    {
        private readonly LauncherContext _ctx;
        private readonly IDialogService _dialogService;

        public System.Collections.Generic.List<string> JavaPaths => _ctx.JavaScanner.JavaPaths;

        [ObservableProperty]
        private string? selectedJava;

        [ObservableProperty]
        private string statusText = "";

        [ObservableProperty]
        private string javaVersionText = "";

        [ObservableProperty]
        private bool isDownloading;

        public bool IsNotDownloading => !IsDownloading;

        public JavaViewModel(LauncherContext ctx, IDialogService dialogService)
        {
            _ctx = ctx;
            _dialogService = dialogService;

            _ctx.JavaPathsChanged += RefreshJavaCombo;
            RefreshJavaCombo();

            if (JavaPaths.Count > 0)
                SelectedJava = JavaPaths[0];
        }

        partial void OnIsDownloadingChanged(bool value)
        {
            OnPropertyChanged(nameof(IsNotDownloading));
        }

        partial void OnSelectedJavaChanged(string? value)
        {
            _ = UpdateJavaVersionAsync(value);
        }

        private void RefreshJavaCombo()
        {
            if (Application.Current?.Dispatcher.CheckAccess() != true)
            {
                Application.Current?.Dispatcher.Invoke(RefreshJavaCombo);
                return;
            }

            if (JavaPaths.Count > 0)
            {
                if (string.IsNullOrEmpty(SelectedJava) || !JavaPaths.Contains(SelectedJava))
                    SelectedJava = JavaPaths[0];
            }
            else
            {
                SelectedJava = null;
            }

            var selected = SelectedJava ?? "(无)";
            StatusText = $"共找到 {JavaPaths.Count} 个 Java。当前选中：{selected}";
        }

        private async Task UpdateJavaVersionAsync(string? selected)
        {
            try
            {
                if (string.IsNullOrEmpty(selected) || !File.Exists(selected))
                {
                    JavaVersionText = "";
                    return;
                }

                JavaVersionText = "正在读取版本...";
                string version = await _ctx.JavaScanner.GetJavaVersion(selected);

                if (SelectedJava == selected)
                    JavaVersionText = $"当前 JDK 版本：{version}";
            }
            catch (Exception ex)
            {
                _ctx.LogCallback($"[Java 版本检测失败] {ex.Message}\r\n");
                JavaVersionText = "读取失败";
            }
        }

        [RelayCommand]
        private async Task RefreshAsync()
        {
            await _ctx.JavaScanner.ScanJavaPathsAsync();
            _ctx.LogCallback($"[{DateTime.Now:HH:mm:ss}] 已重新扫描，共找到 {_ctx.JavaScanner.JavaPaths.Count} 个 Java。\r\n");
            _ctx.NotifyJavaPathsChanged();
            RefreshJavaCombo();
        }

        [RelayCommand]
        private void Apply()
        {
            if (string.IsNullOrEmpty(SelectedJava)) return;

            _ctx.SelectedJava = SelectedJava;
            _ctx.LogCallback($"[{DateTime.Now:HH:mm:ss}] 已将 Java 应用到启动页：{_ctx.SelectedJava}\r\n");
            _ctx.NotifyJavaApplied(_ctx.SelectedJava);
            _dialogService.ShowInfo("已应用到启动页，点击左侧「启动游戏」可使用。", "提示");
        }

        [RelayCommand]
        private Task DownloadJava21Async() => DownloadJavaAsync("21");

        [RelayCommand]
        private Task DownloadJava25Async() => DownloadJavaAsync("25");

        [RelayCommand]
        private Task DownloadJava8Async() => DownloadJavaAsync("8");

        private async Task DownloadJavaAsync(string javaVersion)
        {
            if (IsDownloading) return;
            IsDownloading = true;
            JavaVersionText = $"正在准备下载 Java {javaVersion}...";

            try
            {
                string minecraftDir = Path.Combine(Path.GetDirectoryName(Environment.ProcessPath)!, ".minecraft");

                var progress = new Progress<(string status, int progress)>(p =>
                {
                    Application.Current?.Dispatcher.BeginInvoke(() =>
                    {
                        JavaVersionText = p.status;
                    });
                });

                string newJavaPath = await _ctx.JavaScanner.DownloadAndInstallJavaAsync(minecraftDir, javaVersion, progress);

                if (!JavaPaths.Contains(newJavaPath))
                    JavaPaths.Add(newJavaPath);

                _ctx.NotifyJavaPathsChanged();
                SelectedJava = newJavaPath;

                _dialogService.ShowInfo(
                    $"Java {javaVersion} 下载并安装成功！\n已自动为你选中，点击「应用到启动页」即可使用。",
                    "安装成功");
            }
            catch (Exception ex)
            {
                _dialogService.ShowError($"下载失败：{ex.Message}", "错误");
                JavaVersionText = "下载失败";
            }
            finally
            {
                IsDownloading = false;
            }
        }
    }
}