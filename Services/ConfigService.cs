using System;
using System.IO;
using System.Text.Json;

namespace WpfJavaLauncher.Services
{
    /// <summary>
    /// 配置服务中心：统一负责全局设置与各版本实例配置的加载、保存、合并。
    /// 外界只需传版本号，即可拿到该版本完整的启动配置（全局设置 + 实例覆盖）。
    /// 以后要加“自动备份配置”“云同步配置”，全在本类里写。
    /// </summary>
    public class ConfigService
    {
        private readonly PathManager _paths;
        private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true };

        public ConfigService(PathManager paths)
        {
            _paths = paths;
        }

        // ============ 全局设置 ============

        /// <summary>加载全局设置（settings.json）。</summary>
        public AppSettings LoadGlobalSettings()
        {
            return LoadOrDefault<AppSettings>(_paths.GetSettingsPath(), () => new AppSettings());
        }

        /// <summary>保存全局设置。</summary>
        public void SaveGlobalSettings(AppSettings settings)
        {
            Save(settings, _paths.GetSettingsPath());
        }

        // ============ 实例配置 ============

        /// <summary>加载指定版本的实例配置（instance.json），不存在则返回新实例。</summary>
        public InstanceConfig LoadInstanceConfig(string version)
        {
            return LoadOrDefault<InstanceConfig>(_paths.GetInstanceConfigPath(version), () => new InstanceConfig
            {
                VersionName = version
            });
        }

        /// <summary>保存指定版本的实例配置。</summary>
        public void SaveInstanceConfig(string version, InstanceConfig config)
        {
            config.VersionName = version;
            string dir = Path.GetDirectoryName(_paths.GetInstanceConfigPath(version))!;
            Directory.CreateDirectory(dir);
            Save(config, _paths.GetInstanceConfigPath(version));
        }

        // ============ 合并：返回完整启动配置 ============

        /// <summary>
        /// 合并全局设置与指定版本的实例配置，返回该版本完整的启动配置。
        /// 实例配置有值的字段覆盖全局设置，无值的沿用全局设置。
        /// </summary>
        public LaunchConfig GetLaunchConfig(string version, AppSettings global)
        {
            InstanceConfig instance = LoadInstanceConfig(version);

            string javaPath = !string.IsNullOrEmpty(instance.JavaPath) ? instance.JavaPath : global.LastJava;
            string memory = !string.IsNullOrEmpty(instance.MaxMemory) ? instance.MaxMemory : global.Memory;
            string playerName = !string.IsNullOrEmpty(instance.PlayerName) ? instance.PlayerName : global.Username;

            return new LaunchConfig
            {
                Version = version,
                JavaPath = javaPath,
                MaxMemory = memory,
                PlayerName = playerName,
                CustomJvmArgs = instance.CustomJvmArgs,
                Language = string.IsNullOrEmpty(instance.Language) ? "zh_cn" : instance.Language,
                // 全局设置里的其余字段原样带出
                BackgroundImagePath = global.BackgroundImagePath,
                DownloadSource = global.DownloadSource,
                EnableMusic = global.EnableMusic,
                MusicPath = global.MusicPath,
            };
        }

        // ============ 内部工具 ============

        private T LoadOrDefault<T>(string path, Func<T> defaultFactory) where T : class
        {
            try
            {
                if (File.Exists(path))
                {
                    string json = File.ReadAllText(path);
                    return JsonSerializer.Deserialize<T>(json) ?? defaultFactory();
                }
            }
            catch
            {
                // 配置损坏时优雅降级到默认值
            }
            return defaultFactory();
        }

        private void Save<T>(T obj, string path)
        {
            try
            {
                string? dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir))
                    Directory.CreateDirectory(dir);
                File.WriteAllText(path, JsonSerializer.Serialize(obj, JsonOpts));
            }
            catch
            {
                // 保存失败静默忽略，避免影响 UI
            }
        }
    }

    /// <summary>
    /// 某版本合并后的完整启动配置（全局 + 实例覆盖）。
    /// </summary>
    public class LaunchConfig
    {
        public string Version { get; set; } = "";
        public string JavaPath { get; set; } = "";
        public string MaxMemory { get; set; } = "4";
        public string PlayerName { get; set; } = "Player";
        public string CustomJvmArgs { get; set; } = "";
        public string Language { get; set; } = "zh_cn";
        public string BackgroundImagePath { get; set; } = "";
        public string DownloadSource { get; set; } = "official";
        public bool EnableMusic { get; set; }
        public string MusicPath { get; set; } = "";
    }
}
