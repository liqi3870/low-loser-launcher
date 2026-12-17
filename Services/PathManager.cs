using System;
using System.IO;

namespace WpfJavaLauncher.Services
{
    /// <summary>
    /// 路径管理服务：集中计算启动器与 Minecraft 相关的所有文件/目录路径。
    /// 全项目所有找路径的地方统一调用本类，以后要支持“自定义游戏目录”只改这里。
    /// </summary>
    public class PathManager
    {
        /// <summary>启动器安装根目录（exe 所在目录）。</summary>
        public string AppRootDir => Path.GetDirectoryName(Environment.ProcessPath)!;

        /// <summary>.minecraft 根目录。</summary>
        public string GetMinecraftDir() => Path.Combine(AppRootDir, ".minecraft");

        /// <summary>指定版本的版本目录：.minecraft/versions/{version}</summary>
        public string GetVersionDir(string version) =>
            Path.Combine(GetMinecraftDir(), "versions", version);

        /// <summary>指定版本的 mod 放置目录：.minecraft/versions/{version}/game</summary>
        /// 若该 game 目录不存在则回退到版本目录本身。
        public string GetModsDir(string version)
        {
            string gameDir = Path.Combine(GetVersionDir(version), "game");
            return Directory.Exists(gameDir) ? gameDir : GetVersionDir(version);
        }

        /// <summary>指定版本的日志文件路径：.minecraft/logs/{version}-latest.log</summary>
        public string GetLogFilePath(string version)
        {
            string safeVersion = string.IsNullOrWhiteSpace(version) ? "unknown" : version;
            return Path.Combine(GetMinecraftDir(), "logs", $"{safeVersion}-latest.log");
        }

        /// <summary>统一配置目录：启动器工作目录/setting/</summary>
        public string GetSettingDir()
        {
            string dir = Path.Combine(AppRootDir, "setting");
            Directory.CreateDirectory(dir);
            return dir;
        }

        /// <summary>全局设置文件路径。</summary>
        public string GetSettingsPath() => Path.Combine(GetSettingDir(), "settings.json");

        /// <summary>战绩数据文件路径。</summary>
        public string GetStatsPath() => Path.Combine(GetSettingDir(), "stats.json");

        /// <summary>指定版本的实例配置文件路径：.minecraft/instances/{version}/instance.json</summary>
        public string GetInstanceConfigPath(string version)
        {
            string safeVersion = string.IsNullOrWhiteSpace(version) ? "unknown" : version;
            return Path.Combine(GetMinecraftDir(), "instances", safeVersion, "instance.json");
        }

        /// <summary>启动器日志目录。</summary>
        public string GetLauncherLogDir() => Path.Combine(AppRootDir, "logs");
    }
}
