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

        // 重构新增服务
        public Services.PathManager Paths { get; }
        public Services.ConfigService Config { get; }
        public Services.ModLoaderInstaller ModLoaderInstaller { get; }
        public Services.AuthService AuthService { get; }
        public Services.TunnelService TunnelService { get; private set; } = null!;
        public Services.UpdateService UpdateService { get; }
        // 跨页共享状态
        public string SelectedJava { get; set; } = string.Empty;
        public bool IsLaunching { get; set; }
        public bool IsDownloading { get; set; }


        // ===== 全局悬浮球控制 =====
        private string _currentDownloadTaskName = "准备下载...";
        public string CurrentDownloadTaskName
        {
            get => _currentDownloadTaskName;
            set { _currentDownloadTaskName = value; DownloadStateChanged?.Invoke(); }
        }
        
        private bool _hasActiveDownload = false;
        public bool HasActiveDownload
        {
            get => _hasActiveDownload;
            set 
            { 
                if (_hasActiveDownload != value)
                {
                    _hasActiveDownload = value; 
                    DownloadStateChanged?.Invoke(); 
                }
            }
        }

        private int _globalDownloadProgress = 0;
        public int GlobalDownloadProgress
        {
            get => _globalDownloadProgress;
            set { _globalDownloadProgress = value; DownloadStateChanged?.Invoke(); }
        }

        /// <summary>本次下载会话累计已下载字节数，供悬浮球计算速度。</summary>
        public long GlobalBytesDownloaded => DownloadService.TotalBytesDownloaded;

        public event Action? DownloadStateChanged;
        
        // 【新增】全局取消请求事件
        public event Action? CancelAllRequested;

        /// <summary>
        /// 请求取消所有下载（包括悬浮球点击取消时调用）
        /// </summary>
        public void RequestCancelAll()
        {
            CancelAllRequested?.Invoke();
            DownloadService.CancelAllDownloads();
            
            // 【核心修复】强行通知悬浮球隐藏，并且重置进度
            HasActiveDownload = false; 
            GlobalDownloadProgress = 0;
            CurrentDownloadTaskName = "准备下载...";
        }
        
        public string CurrentVersion { get; set; } = string.Empty;

        /// <summary>
        /// 获取当前游戏版本的目录路径。
        /// 优先返回 .minecraft/versions/{version}/game（mod 放置目录），
        /// 不存在则回退到 .minecraft 根目录。
        /// </summary>
        public string GetGameDir()
        {
            string minecraftDir = System.IO.Path.Combine(
                System.IO.Path.GetDirectoryName(Environment.ProcessPath)!, ".minecraft");
                
            if (!string.IsNullOrEmpty(CurrentVersion) && CurrentVersion != "暂无已下载版本")
            {
                // 【修改】直接返回版本目录本身，不往 game 里面套
                return System.IO.Path.Combine(minecraftDir, "versions", CurrentVersion);
            }
            return minecraftDir;
        }

        // 用户战绩数据
        public StatsConfig UserStats { get; private set; } = new();

        // 全局设置
        public AppSettings Settings { get; private set; } = new();

        /// <summary>
        /// 启动页玩家名字的实时取值器：由 LaunchViewModel 注入。
        /// 这样任何页面点「保存设置」时，都能把启动页上最新的玩家名字一起写进配置。
        /// </summary>
        public Func<string?>? PlayerNameProvider { get; set; }

        // 背景变化事件
        public event Action? BackgroundChanged;
        public void ApplyBackground() => BackgroundChanged?.Invoke();

        /// <summary>统一配置目录：启动器工作目录/setting/</summary>


        private string GetSettingsPath() => System.IO.Path.Combine(SettingDir, "settings.json");


        public void LoadSettings()
        {
            try
            {
                string path = GetSettingsPath();
                if (System.IO.File.Exists(path))
                {
                    string json = System.IO.File.ReadAllText(path);
                    Settings = System.Text.Json.JsonSerializer.Deserialize<AppSettings>(json) ?? new AppSettings();
                }
            }
            catch { }
        }

        public void SaveSettings()
        {
            try
            {
                // 先把启动页当前填写的玩家名字同步进来，再落盘
                string? liveName = PlayerNameProvider?.Invoke()?.Trim();
                if (!string.IsNullOrEmpty(liveName))
                    Settings.Username = liveName;
                else if (string.IsNullOrWhiteSpace(Settings.Username))
                    Settings.Username = "Player";

                string json = System.Text.Json.JsonSerializer.Serialize(Settings, new System.Text.Json.JsonSerializerOptions { WriteIndented = true });
                System.IO.File.WriteAllText(GetSettingsPath(), json);
            }
            catch (Exception ex)
            {
                LogCallback($"[警告] 保存配置失败：{ex.Message}\r\n");
            }
        }

        /// <summary>统一配置目录：启动器工作目录/setting/</summary>
        public string SettingDir
        {
            get
            {
                string dir = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(Environment.ProcessPath)!, "setting");
                System.IO.Directory.CreateDirectory(dir);
                return dir;
            }
        }


        private string GetStatsPath() => System.IO.Path.Combine(SettingDir, "stats.json");
        /// <summary>把旧版根目录下的配置迁移到 setting/，只迁一次</summary>
        private void MigrateLegacyConfig()
        {
            try
            {
                string root = System.IO.Path.GetDirectoryName(Environment.ProcessPath)!;
                string oldSettings = System.IO.Path.Combine(root, "settings.json");
                string oldStats = System.IO.Path.Combine(root, "stats.json");

                if (System.IO.File.Exists(oldSettings) && !System.IO.File.Exists(GetSettingsPath()))
                    System.IO.File.Move(oldSettings, GetSettingsPath());

                if (System.IO.File.Exists(oldStats) && !System.IO.File.Exists(GetStatsPath()))
                    System.IO.File.Move(oldStats, GetStatsPath());
            }
            catch { /* 迁移失败不阻断启动 */ }
        }
        public void LoadStats()
        {
            try
            {
                string path = GetStatsPath();
                if (System.IO.File.Exists(path))
                {
                    string json = System.IO.File.ReadAllText(path);
                    UserStats = System.Text.Json.JsonSerializer.Deserialize<StatsConfig>(json) ?? new StatsConfig();
                }
            }
            catch { }
        }

        public void SaveStats()
        {
            try
            {
                string json = System.Text.Json.JsonSerializer.Serialize(UserStats, new System.Text.Json.JsonSerializerOptions { WriteIndented = true });
                System.IO.File.WriteAllText(GetStatsPath(), json);
            }
            catch { }
        }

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
            CrashAnalyzer = new Services.CrashAnalyzer();

            // 重构新增服务（PathManager 先建，JavaScanner 需要用它取游戏目录）
            Paths = new Services.PathManager();
            Config = new Services.ConfigService(Paths);

            // 注入游戏目录：runtime 扫描用 .minecraft 根目录，比版本 mods 目录更准确
            JavaScanner = new Services.JavaScanner(msg => LogCallback(msg), () => Paths.GetMinecraftDir());
            ModLoaderInstaller = new Services.ModLoaderInstaller(HttpClient, Paths, DownloadService);
            AuthService = new Services.AuthService();
            TunnelService = new Services.TunnelService(msg => LogCallback(msg));
            UpdateService = new Services.UpdateService(msg => LogCallback(msg), "LLL__111111", "low-loser-launcher");
            ModLoaderInstaller.Log = msg => LogCallback(msg);
            ModLoaderInstaller.Progress = value => ProgressCallback(value);
            ModLoaderInstaller.Status = status => StatusCallback(status);
            ModLoaderInstaller.SelectedJavaProvider = () => SelectedJava;
            ModLoaderInstaller.VersionsChanged += () => NotifyVersionsChanged();
            MigrateLegacyConfig();
            LoadSettings();
            LoadStats();
            // 监听进程退出，强行清理所有 EasyTier 残留进程
            AppDomain.CurrentDomain.ProcessExit += (s, e) =>
            {
                try
                {
                    var processes = System.Diagnostics.Process.GetProcessesByName("easytier-core");
                    foreach (var p in processes)
                    {
                        p.Kill();
                    }
                }
                catch { }
            };
        }
    }
}
