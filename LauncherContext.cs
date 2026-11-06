using System;
using System.Net.Http;
using WpfJavaLauncher.Services;

namespace WpfJavaLauncher
{
    /// <summary>
    /// 启动器共享上下文：持有所有 Service、HttpClient、共享状态和 UI 回调。
    /// 各页面（UserControl）通过本类通信，MainWindow 只负责导航。
    /// </summary>
    public class LauncherContext
    {
        public Services.DownloadService DownloadService { get; }
        public Services.LaunchService LaunchService { get; }
        public Services.JavaScanner JavaScanner { get; }
        public Services.CrashAnalyzer CrashAnalyzer { get; }
        public HttpClient HttpClient { get; }

        // 跨页共享状态
        public string SelectedJava { get; set; } = string.Empty;
        public bool IsLaunching { get; set; }
        public bool IsDownloading { get; set; }

        // UI 回调 — 由 MainWindow 在 UserControl 创建后设置。
        // Services 的内部回调委托通过这些属性动态转发，
        // 更新属性即更新所有 Service 的行为。
        public Action<string> LogCallback { get; set; } = _ => { };
        public Action<int> ProgressCallback { get; set; } = _ => { };
        public Action<string> StatusCallback { get; set; } = _ => { };

        // 跨页事件：
        // JavaPathsChanged — Java 列表变化（启动扫描/重新扫描后广播，各页面刷新下拉框）
        // VersionsChanged   — 版本列表变化（下载/Fabric/NeoForge/整合包完成后广播，启动页刷新版本下拉框）
        // JavaApplied       — Java 设置页点击「应用到启动页」，启动页同步下拉框选中项
        public event Action? JavaPathsChanged;
        public event Action? VersionsChanged;
        public event Action<string>? JavaApplied;

        // 事件触发统一走这三个方法（事件只能在声明类内部 invoke）
        public void NotifyJavaPathsChanged() => JavaPathsChanged?.Invoke();
        public void NotifyVersionsChanged() => VersionsChanged?.Invoke();
        public void NotifyJavaApplied(string path) => JavaApplied?.Invoke(path);

        public LauncherContext()
        {
            HttpClient = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
            DownloadService = new Services.DownloadService(
                msg => LogCallback(msg),
                value => ProgressCallback(value),
                status => StatusCallback(status)
            );
            LaunchService = new Services.LaunchService(msg => LogCallback(msg));
            JavaScanner = new Services.JavaScanner(msg => LogCallback(msg));
            CrashAnalyzer = new Services.CrashAnalyzer();
        }
    }
}
