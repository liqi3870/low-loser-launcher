using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace WpfJavaLauncher.Services
{
    /// <summary>
    /// Java 扫描与自动选择服务。
    /// 从 MainWindow 拆出，方法体原样搬运，不改逻辑。
    /// 扫描 JAVA_HOME、注册表、where 命令、官方启动器 runtime、全盘递归。
    /// </summary>
    public class JavaScanner
    {
        private readonly Action<string> _log;
        private readonly Func<string> _getMinecraftDir; // 注入游戏目录获取方法（.minecraft 根目录）
        // 【新增】锁对象，用于保护 JavaPaths 的并发读写
        private readonly object _lock = new object();
        /// <summary>
        /// 扫描到的 Java 可执行文件列表，供 UI 下拉框绑定。
        /// </summary>
        public List<string> JavaPaths { get; } = new();

        // Java 路径到版本号的缓存，避免重复探测
        private Dictionary<string, string> _javaVersions = new();

        // Minecraft 版本前缀 → 所需 Java 主版本号（新版本加一行规则即可）
        private static readonly (string Prefix, int JavaMajor)[] VersionRules = new[]
        {
            ("26.", 25),
            ("27.", 25),
            ("1.21", 21),
            ("1.20.5", 21),
            ("1.20.6", 21),
            ("1.20", 17),
            ("1.19", 17),
            ("1.18", 17),
            ("1.17", 16),
            ("1.16", 8),
        };

        // 微软官方 OpenJDK 下载配置：版本号 → (下载链接, 显示版本号, 解压目录名)
        private static readonly Dictionary<string, (string Url, string DisplayVersion, string ExtractDir)> JavaDownloadConfigs = new()
        {
            // 使用清华镜像站的 Adoptium (Eclipse Temurin) JDK 直链：无短链接跳转，国内 CDN 速度稳定。
            // 版本号若有变动，去 https://mirrors.tuna.tsinghua.edu.cn/Adoptium/ 对应目录取最新文件名即可。
            ["25"] = ("https://mirrors.tuna.tsinghua.edu.cn/Adoptium/25/jdk/x64/windows/OpenJDK25U-jdk_x64_windows_hotspot_25.0.5.1_2.zip", "25.0.5.1", "jdk-25"),
            ["21"] = ("https://mirrors.tuna.tsinghua.edu.cn/Adoptium/21/jdk/x64/windows/OpenJDK21U-jdk_x64_windows_hotspot_21.0.13.1_2.zip", "21.0.13.1", "jdk-21"),
            ["8"] = ("https://mirrors.tuna.tsinghua.edu.cn/Adoptium/8/jdk/x64/windows/OpenJDK8U-jdk_x64_windows_hotspot_8u514b01.zip", "8.0.514", "jdk-8"),
        };

        public JavaScanner(Action<string> log, Func<string> getMinecraftDir)
        {
            _log = log;
            _getMinecraftDir = getMinecraftDir;
        }

        /// <summary>
        /// 根据 Minecraft 版本自动选择合适的 Java（查缓存，零 I/O）
        /// </summary>
        public string GetAutoSelectedJava(string minecraftVersion)
        {
            // 【新增】加锁，防止后台扫描正在修改 JavaPaths 时，这里遍历崩溃
            lock (_lock)
            {
                // 过滤掉「未找到 Java」占位符
                var validPaths = JavaPaths.Where(p => !p.StartsWith("未找到")).ToList();
                if (validPaths.Count == 0) return string.Empty;
                if (validPaths.Count == 1) return validPaths[0];

                // 解析需要的 Java 主版本号（查规则表，新版本加一行即可）
                int requiredMajor = 8;

                foreach (var rule in VersionRules)
                {
                    if (minecraftVersion.StartsWith(rule.Prefix))
                    {
                        requiredMajor = rule.JavaMajor;
                        break;
                    }
                }

                if (minecraftVersion.StartsWith("fabric-") || minecraftVersion.StartsWith("neoforge-"))
                {
                    var match = System.Text.RegularExpressions.Regex.Match(minecraftVersion, @"(\d+\.\d+(?:\.\d+)?)");
                    if (match.Success) return GetAutoSelectedJava(match.Value);
                    requiredMajor = 17;
                }

                string bestJava = string.Empty;
                int bestMajor = int.MaxValue;

                foreach (var java in validPaths)
                {
                    if (!_javaVersions.TryGetValue(java, out string? versionStr)) continue;
                    var match = System.Text.RegularExpressions.Regex.Match(versionStr, @"^(\d+)");
                    if (!match.Success) continue;

                    int major = int.Parse(match.Groups[1].Value);
                    // Java 1.x 系列：1.8 → 8, 1.7 → 7, 1.6 → 6（避免把 Java 7 误判为 8）
                    if (major == 1)
                    {
                        var minorMatch = System.Text.RegularExpressions.Regex.Match(versionStr, @"^1\.(\d+)");
                        if (minorMatch.Success)
                            major = int.Parse(minorMatch.Groups[1].Value);
                    }

                    // 如果这个 Java 版本符合要求，且比当前最佳版本更合适
                    if (major >= requiredMajor && major < bestMajor)
                    {
                        bestJava = java;
                        bestMajor = major;
                    }
                }

                // 如果找到了符合条件的 Java，直接返回
                if (!string.IsNullOrEmpty(bestJava)) return bestJava;

                bestJava = validPaths.FirstOrDefault(p =>
                {
                    if (_javaVersions.TryGetValue(p, out var v))
                    {
                        return v.Contains("21");
                    }
                    return false;
                }) ?? string.Empty;

                return bestJava;
            } // lock 结束
        }

        /// <summary>
        /// 根据 Minecraft 版本返回所需的 Java 主版本号
        /// </summary>
        public int GetRequiredJavaMajor(string minecraftVersion)
        {
            // 如果 Fabric/NeoForge 等子版本，提取原版版本号
            if (minecraftVersion.StartsWith("fabric-") || minecraftVersion.StartsWith("neoforge-"))
            {
                var match = System.Text.RegularExpressions.Regex.Match(minecraftVersion, @"(\d+\.\d+(?:\.\d+)?)");
                if (match.Success) return GetRequiredJavaMajor(match.Value);
            }

            int requiredMajor = 8; // 默认 Java 8
            foreach (var rule in VersionRules)
            {
                if (minecraftVersion.StartsWith(rule.Prefix))
                {
                    requiredMajor = rule.JavaMajor;
                    break;
                }
            }
            return requiredMajor;
        }

        public async Task<string> GetJavaVersion(string javaPath)
        {
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = javaPath,
                    Arguments = "-version",
                    RedirectStandardError = true,
                    RedirectStandardOutput = true,
                    UseShellExecute = false,
                    CreateNoWindow = true
                };

                using var proc = new Process { StartInfo = psi };
                proc.Start();

                // 【核心修复】stdout 和 stderr 并行读，防止管道满导致卡死
                var errTask = proc.StandardError.ReadToEndAsync();
                var outTask = proc.StandardOutput.ReadToEndAsync();
                await proc.WaitForExitAsync();

                string output = await errTask;
                if (string.IsNullOrEmpty(output)) output = await outTask;

                var match = System.Text.RegularExpressions.Regex.Match(output, "version \"([^\"]+)\"");
                if (match.Success) return match.Groups[1].Value;

                return "未知版本";
            }
            catch
            {
                return "读取失败";
            }
        }

        /// <summary>
        /// 扫描 JAVA_HOME、Path 环境变量及 .minecraft runtime 目录，查找 java.exe / javaw.exe
        /// </summary>
        public async Task ScanJavaPathsAsync()
        {
            JavaPaths.Clear();
            _javaVersions.Clear();

            var foundPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            // 【最高优先级】扫描所有可能存放 Java 的 runtime 目录（官方启动器 + 自身启动器）
            var runtimeRoots = new List<string>();
            try
            {
                runtimeRoots.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), ".minecraft", "runtime"));
                runtimeRoots.Add(Path.Combine(_getMinecraftDir(), "runtime"));
            }
            catch { }
            runtimeRoots.Add(Path.Combine(Environment.CurrentDirectory, ".minecraft", "runtime"));
            runtimeRoots.Add(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, ".minecraft", "runtime"));

            foreach (var root in runtimeRoots.Distinct())
            {
                if (!Directory.Exists(root)) continue;
                try
                {
                    // 扫描 runtime 下所有子目录（java-runtime-delta、java-21.0.7 等）
                    foreach (var dir in Directory.GetDirectories(root))
                    {
                        string jw = Path.Combine(dir, "bin", "javaw.exe");
                        string j = Path.Combine(dir, "bin", "java.exe");
                        if (File.Exists(jw)) foundPaths.Add(jw);
                        else if (File.Exists(j)) foundPaths.Add(j);

                        // 解压出来可能多一层（如 jdk-21.0.7+11），再往下找一层
                        foreach (var subDir in Directory.GetDirectories(dir))
                        {
                            string subJw = Path.Combine(subDir, "bin", "javaw.exe");
                            string subJ = Path.Combine(subDir, "bin", "java.exe");
                            if (File.Exists(subJw)) foundPaths.Add(subJw);
                            else if (File.Exists(subJ)) foundPaths.Add(subJ);
                        }
                    }
                }
                catch { }
            }

            // 1. 必查：环境变量 JAVA_HOME
            // ... 下面保持你原来的代码
            // 1. 必查：环境变量 JAVA_HOME
            string? javaHome = Environment.GetEnvironmentVariable("JAVA_HOME");
            if (!string.IsNullOrWhiteSpace(javaHome))
            {
                string jw = Path.Combine(javaHome, "bin", "javaw.exe");
                string j = Path.Combine(javaHome, "bin", "java.exe");
                if (File.Exists(jw)) foundPaths.Add(jw);
                else if (File.Exists(j)) foundPaths.Add(j);
            }

            // 2. 必查：注册表
            try
            {
                var keys = new[]
                {
                    @"SOFTWARE\JavaSoft\Java Development Kit",
                    @"SOFTWARE\JavaSoft\Java Runtime Environment",
                    @"SOFTWARE\JavaSoft\JRE",
                    @"SOFTWARE\JavaSoft\JDK",
                    @"SOFTWARE\WOW6432Node\JavaSoft\Java Development Kit",
                    @"SOFTWARE\WOW6432Node\JavaSoft\Java Runtime Environment"
                };
                foreach (var keyName in keys)
                {
                    using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(keyName);
                    if (key != null)
                    {
                        foreach (var subKeyName in key.GetSubKeyNames())
                        {
                            using var subKey = key.OpenSubKey(subKeyName);
                            var home = subKey?.GetValue("JavaHome")?.ToString();
                            if (!string.IsNullOrEmpty(home))
                            {
                                string jw = Path.Combine(home, "bin", "javaw.exe");
                                string j = Path.Combine(home, "bin", "java.exe");
                                if (File.Exists(jw)) foundPaths.Add(jw);
                                else if (File.Exists(j)) foundPaths.Add(j);
                            }
                        }
                    }
                }
            }
            catch { }

            // 3. 必查：where 命令
            try
            {
                var psi = new ProcessStartInfo { FileName = "where", Arguments = "java", RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true };
                using var proc = Process.Start(psi);
                if (proc != null)
                {
                    string output = await proc.StandardOutput.ReadToEndAsync();
                    foreach (var line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
                    {
                        string path = line.Trim();
                        if (!string.IsNullOrEmpty(path))
                        {
                            string dir = Path.GetDirectoryName(path) ?? "";
                            string javaw = Path.Combine(dir, "javaw.exe");
                            foundPaths.Add(File.Exists(javaw) ? javaw : path);
                        }
                    }
                }
            }
            catch { }

            // 4. 全局暴力搜索（在后台线程跑，不卡 UI）
            await Task.Run(() =>
            {
                var drives = DriveInfo.GetDrives()
                    .Where(d => d.IsReady && (d.DriveType == DriveType.Fixed || d.DriveType == DriveType.Removable))
                    .Select(d => d.RootDirectory.FullName)
                    .ToList();

                string[] skipDirs = { "Windows", "System Volume Information", "$Recycle.Bin", "Recovery", "AppData", "ProgramData", "node_modules", ".git", "Temp" };

                foreach (var drive in drives)
                {
                    try
                    {
                        BruteForceSearch(drive, 0, foundPaths, skipDirs);
                    }
                    catch { }
                }
            });

            // 5. 汇总：先汇集到临时 List，不要直接碰 JavaPaths
            var tempPaths = new List<string>();
            foreach (var path in foundPaths)
            {
                if (File.Exists(path) && !tempPaths.Contains(path))
                    tempPaths.Add(path);
            }

            if (tempPaths.Count == 0)
                tempPaths.Add("未找到 Java，请先安装或手动配置");

            // 6. 先在这个后台方法里把所有版本都测完
            foreach (var java in tempPaths)
            {
                if (java.StartsWith("未找到")) continue;
                try { _javaVersions[java] = await GetJavaVersion(java); }
                catch { _javaVersions[java] = "0"; }
            }

            // 7. 【核心修复】切回 UI 线程，一次性清空并替换，避免外部在遍历时崩溃
            System.Windows.Application.Current?.Dispatcher.Invoke(() =>
            {
                lock (_lock)
                {
                    JavaPaths.Clear();
                    JavaPaths.AddRange(tempPaths);
                }
            });
        } // ScanJavaPathsAsync 结束

        private void BruteForceSearch(string currentDir, int depth, HashSet<string> foundPaths, string[] skipDirs)
        {
            if (depth > 5) return; // 最多下钻5层

            try
            {
                string jw = Path.Combine(currentDir, "bin", "javaw.exe");
                string j = Path.Combine(currentDir, "bin", "java.exe");
                if (File.Exists(jw)) foundPaths.Add(jw);
                else if (File.Exists(j)) foundPaths.Add(j);

                foreach (var dir in Directory.GetDirectories(currentDir))
                {
                    string name = Path.GetFileName(dir).ToLowerInvariant();
                    if (skipDirs.Any(s => name == s.ToLowerInvariant() || name.StartsWith("."))) continue;
                    BruteForceSearch(dir, depth + 1, foundPaths, skipDirs);
                }
            }
            catch { }
        }

        /// <summary>
        /// 如果文件存在且未重复，则添加到列表
        /// </summary>
        private void AddJavaIfExists(string path)
        {
            if (File.Exists(path) && !JavaPaths.Contains(path))
            {
                JavaPaths.Add(path);
            }
        }

        /// <summary>
        /// 下载并解压指定版本的 Microsoft OpenJDK 到 .minecraft/runtime 目录
        /// </summary>
        /// <param name="minecraftDir">.minecraft 目录</param>
        /// <param name="javaVersion">Java 主版本号（25/21/8）</param>
        /// <param name="progress">进度回调</param>
        public async Task<string> DownloadAndInstallJavaAsync(string minecraftDir, string javaVersion, IProgress<(string status, int progress)> progress)
        {
            if (!JavaDownloadConfigs.TryGetValue(javaVersion, out var config))
                throw new ArgumentException($"不支持的 JDK 版本：{javaVersion}（支持：25/21/8）");

            string url = config.Url;

            string runtimeDir = Path.Combine(minecraftDir, "runtime");
            Directory.CreateDirectory(runtimeDir);

            string zipPath = Path.Combine(runtimeDir, $"java{javaVersion}.zip");

            progress.Report(($"正在下载 Java {javaVersion} (约 180MB)...", 0));

            try
            {
                // 使用现有的 DownloadService 下载（带镜像降级、断点续传、SHA1 校验）
                // 100MB+ 的大包走分块多线程；源不支持 Range 时会自动回退单线程
                var downloadService = new DownloadService(_log, p => progress.Report(("正在下载...", p)), s => progress.Report((s, 0)));
                await downloadService.DownloadFileSmartAsync(url, zipPath);

                // 【核心修复】解压前检查文件大小，太小的绝对是坏文件或报错网页
                if (!File.Exists(zipPath) || new FileInfo(zipPath).Length < 1024 * 1024) // 小于 1MB 肯定不对
                {
                    try { File.Delete(zipPath); } catch { }
                    throw new Exception("下载的 Java 压缩包不完整或已损坏，请检查网络后重试。");
                }

                progress.Report(("下载完成，正在解压...", 100));

                // 微软的压缩包解压出来自带一层 `jdk-21.0.5+11` 这样的文件夹
                string extractDir = Path.Combine(runtimeDir, config.ExtractDir);
                if (Directory.Exists(extractDir)) Directory.Delete(extractDir, true);

                await Task.Run(() => System.IO.Compression.ZipFile.ExtractToDirectory(zipPath, extractDir));

                // 清理 zip
                try { File.Delete(zipPath); } catch { }

                // 找到解压出来的 javaw.exe
                var javawFiles = Directory.GetFiles(extractDir, "javaw.exe", SearchOption.AllDirectories);
                if (javawFiles.Length > 0)
                {
                    string javawPath = javawFiles[0];
                    // 缓存版本
                    _javaVersions[javawPath] = config.DisplayVersion;
                    _log($"[Java] 成功安装并解压 Java {javaVersion}，路径：{javawPath}\r\n");
                    return javawPath;
                }

                throw new Exception("解压后未找到 javaw.exe");
            }
            catch (Exception ex)
            {
                _log($"[Java] 下载 Java {javaVersion} 失败：{ex.Message}\r\n");
                throw;
            }
        }
    }
}
