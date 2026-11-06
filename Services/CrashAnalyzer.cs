using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace WpfJavaLauncher.Services
{
    /// <summary>
    /// 崩溃日志分析器：自动匹配 Minecraft 常见崩溃原因并给出诊断建议。
    /// 读取 latest.log 末尾 200 行，用正则匹配崩溃特征。
    /// </summary>
    public class CrashAnalyzer
    {
        // 常见崩溃特征与建议
        private static readonly (Regex Pattern, string Suggestion)[] Rules = new[]
        {
            (new Regex(@"java\.lang\.OutOfMemoryError", RegexOptions.IgnoreCase),
                "【内存不足】游戏内存溢出。请调大启动器里的『最大内存』设置（建议 4GB 以上），或减少 Mod 数量。"),

            (new Regex(@"java\.lang\.ClassNotFoundException|NoClassDefFoundError", RegexOptions.IgnoreCase),
                "【缺少依赖库】找不到必要的类。可能是游戏文件损坏，或某个 Mod 缺少前置库。建议删除 libraries 文件夹重新启动。"),

            (new Regex(@"java\.lang\.UnsupportedClassVersionError", RegexOptions.IgnoreCase),
                "【Java 版本不匹配】你使用的 Java 版本过高或过低。高版本游戏（1.17+）请使用 Java 17 或 21，低版本（1.12.2）请使用 Java 8。"),

            (new Regex(@"ModResolutionException|Missing or unsupported mandatory dependencies|Missing dependency", RegexOptions.IgnoreCase),
                "【缺失前置 Mod / 依赖冲突】某个 Mod 缺少前置，或者两个 Mod 不兼容。请查看日志中的 'Missing' 提示，补充对应的前置 Mod。"),

            (new Regex(@"java\.lang\.NoSuchMethodError|java\.lang\.NoSuchFieldError", RegexOptions.IgnoreCase),
                "【Mod 版本冲突】方法或字段找不到。通常是两个 Mod 调用了不同版本的库，或者 Mod 版本与游戏版本不匹配。建议二分法排查 Mod。"),

            (new Regex(@"java\.lang\.IllegalAccessError", RegexOptions.IgnoreCase),
                "【Mod 冲突】非法的访问权限。通常是 Mixin 或核心 Mod 冲突，建议检查最近安装的 Mod。"),

            (new Regex(@"Pixel format not accelerated|Failed to create window|OpenGL", RegexOptions.IgnoreCase),
                "【显卡/OpenGL 错误】显卡驱动太旧，或者没有安装显卡驱动。请更新显卡驱动。"),

            (new Regex(@"Session has expired|AuthenticationException|Invalid credentials", RegexOptions.IgnoreCase),
                "【登录失效】正版账户登录状态过期（离线模式不应出现此问题）。")
        };

        /// <summary>
        /// 分析游戏日志文件，返回诊断建议。如果没发现问题，返回 null。
        /// </summary>
        public string? AnalyzeLog(string logFilePath)
        {
            if (!File.Exists(logFilePath)) return null;

            try
            {
                // 游戏崩溃时，核心错误通常在日志的最末尾。我们只读最后 200 行。
                var lastLines = File.ReadLines(logFilePath).TakeLast(200);
                string logContent = string.Join("\n", lastLines);

                foreach (var (pattern, suggestion) in Rules)
                {
                    if (pattern.IsMatch(logContent))
                    {
                        return suggestion;
                    }
                }
            }
            catch { /* 读取失败不阻塞主流程 */ }

            return null;
        }
    }
}
