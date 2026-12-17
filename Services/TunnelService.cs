using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading.Tasks;

namespace WpfJavaLauncher.Services
{
    public class TunnelService
    {
        private Process? _easyTierProcess;
        private readonly Action<string> _log;
        // 官方节点已挂，替换为社区维护的可用公共节点
        private const string PublicNode = "tcp://easytier.gd.nkbpal.cn:11010";

        // EasyTier 发行版版本与下载地址（GitHub release，经国内加速代理；最后一条走 GitHub 原始地址兜底）
        private const string EasyTierVersion = "v2.6.4";
        private static readonly string[] EasyTierDownloadUrls =
        {
            $"https://cdn.gh-proxy.org/https://github.com/EasyTier/EasyTier/releases/download/{EasyTierVersion}/easytier-windows-x86_64-{EasyTierVersion}.zip",
            $"https://ghfast.top/https://github.com/EasyTier/EasyTier/releases/download/{EasyTierVersion}/easytier-windows-x86_64-{EasyTierVersion}.zip",
            $"https://gh-proxy.com/https://github.com/EasyTier/EasyTier/releases/download/{EasyTierVersion}/easytier-windows-x86_64-{EasyTierVersion}.zip",
            $"https://github.com/EasyTier/EasyTier/releases/download/{EasyTierVersion}/easytier-windows-x86_64-{EasyTierVersion}.zip",
        };

        public TunnelService(Action<string> log)
        {
            _log = log;
            // 监听主程序退出事件，确保启动器关闭时强行杀掉 EasyTier
            AppDomain.CurrentDomain.ProcessExit += (s, e) => StopTunnel();
        }

        /// <summary>EasyTier 核心所在目录：程序目录\EasyTier</summary>
        public string GetEasyTierDir()
            => Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "EasyTier");

        /// <summary>EasyTier 核心的绝对路径</summary>
        public string GetEasyTierCorePath()
            => Path.Combine(GetEasyTierDir(), "easytier-core.exe");

        /// <summary>是否已经安装 EasyTier 核心</summary>
        public bool IsInstalled() => File.Exists(GetEasyTierCorePath());

        public string GenerateInviteCode()
        {
            const string chars = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
            var random = new Random();
            var code = new char[8];
            for (int i = 0; i < 8; i++) code[i] = chars[random.Next(chars.Length)];
            return $"{new string(code, 0, 4)}-{new string(code, 4, 4)}";
        }

        /// <summary>
        /// 下载并安装 EasyTier 核心到 程序目录\EasyTier。
        /// progress 回报 0-100 的下载进度（已在 UI 线程回调）。
        /// </summary>
        public async Task<bool> InstallEasyTierAsync(Action<int>? progress = null)
        {
            string targetDir = GetEasyTierDir();
            string zipPath = Path.Combine(targetDir, "easytier.zip");

            try
            {
                Directory.CreateDirectory(targetDir);

                // 清掉上次残留的坏包，避免「文件已存在就当下载完成」
                if (File.Exists(zipPath))
                {
                    try { File.Delete(zipPath); } catch { }
                }

                _log("[联机] 开始下载 EasyTier 核心...\r\n");

                bool downloaded = false;
                Exception? lastEx = null;

                foreach (var url in EasyTierDownloadUrls)
                {
                    try
                    {
                        _log($"[联机] 尝试下载源：{new Uri(url).Host}\r\n");

                        // 借用项目里的分块下载引擎：大文件分片并发、断点续传、进度聚合
                        // 进度只通过下面传入的 IProgress 上报，避免一条链路重复回调两次
                        var downloadService = new DownloadService(
                            msg => _log(msg),
                            _ => { },
                            _ => { });

                        await downloadService.DownloadFileSmartAsync(
                            url, zipPath, null, 0,
                            new Progress<int>(p => progress?.Invoke(p)));

                        if (File.Exists(zipPath) && new FileInfo(zipPath).Length > 0)
                        {
                            downloaded = true;
                            break;
                        }
                    }
                    catch (Exception ex)
                    {
                        lastEx = ex;
                        _log($"[联机] 下载源失败：{ex.Message}\r\n");
                    }
                }

                if (!downloaded)
                {
                    _log($"[联机] 所有下载源均失败：{lastEx?.Message}\r\n");
                    return false;
                }

                // 校验下载到的是不是一个完整可读的 zip
                try
                {
                    using var probe = ZipFile.OpenRead(zipPath);
                }
                catch (Exception ex)
                {
                    _log($"[联机] 下载的压缩包损坏：{ex.Message}\r\n");
                    try { File.Delete(zipPath); } catch { }
                    return false;
                }

                _log("[联机] 下载完成，正在解压...\r\n");

                // 先解到临时子目录，再把 easytier-core.exe 所在那一层平铺到 EasyTier 目录，
                // 兼容压缩包内多套一层文件夹（easytier-windows-x86_64/...）的情况
                string extractDir = Path.Combine(targetDir, "_extract");
                if (Directory.Exists(extractDir))
                {
                    try { Directory.Delete(extractDir, true); } catch { }
                }
                Directory.CreateDirectory(extractDir);

                ZipFile.ExtractToDirectory(zipPath, extractDir, true);

                string? corePath = Directory
                    .GetFiles(extractDir, "easytier-core.exe", SearchOption.AllDirectories)
                    .FirstOrDefault();

                if (corePath == null)
                {
                    _log("[联机] 安装失败：压缩包里没有 easytier-core.exe。\r\n");
                    try { Directory.Delete(extractDir, true); } catch { }
                    return false;
                }

                string coreDir = Path.GetDirectoryName(corePath)!;
                CopyDirectoryContents(coreDir, targetDir);

                try { Directory.Delete(extractDir, true); } catch { }
                try { File.Delete(zipPath); } catch { }

                if (IsInstalled())
                {
                    _log("[联机] EasyTier 安装成功！\r\n");
                    return true;
                }

                _log("[联机] 安装失败：解压后未找到 easytier-core.exe。\r\n");
                return false;
            }
            catch (Exception ex)
            {
                _log($"[联机] 安装失败：{ex.Message}\r\n");
                return false;
            }
        }

        /// <summary>把 src 目录下的文件/子目录递归复制到 dst（覆盖同名文件）</summary>
        private static void CopyDirectoryContents(string src, string dst)
        {
            Directory.CreateDirectory(dst);

            foreach (var file in Directory.GetFiles(src))
            {
                string target = Path.Combine(dst, Path.GetFileName(file));
                try
                {
                    File.Copy(file, target, true);
                }
                catch
                {
                    // 源目录里可能有只读文件，去掉只读再试一次
                    try
                    {
                        File.SetAttributes(target, FileAttributes.Normal);
                        File.Copy(file, target, true);
                    }
                    catch { }
                }
            }

            foreach (var dir in Directory.GetDirectories(src))
            {
                CopyDirectoryContents(dir, Path.Combine(dst, Path.GetFileName(dir)));
            }
        }

        public async Task<bool> StartTunnelAsync(string inviteCode, bool isHost)
        {
            if (string.IsNullOrWhiteSpace(inviteCode)) return false;

            string cleanCode = inviteCode.Replace("-", "").ToUpperInvariant();
            if (cleanCode.Length != 8)
            {
                _log("[联机] 邀请码格式错误，应为 XXXX-XXXX。\r\n");
                return false;
            }

            string networkName = $"LLL-{cleanCode.Substring(0, 4)}";
            string networkSecret = cleanCode.Substring(4, 4);

            string exePath = GetEasyTierCorePath();
            if (!File.Exists(exePath))
            {
                _log("[联机] 未找到 EasyTier 核心文件，请先前往「设置」页面一键安装！\r\n");
                return false;
            }

            string ipArg = isHost 
                ? "--ipv4 10.144.144.1 --enable-udp-broadcast-relay" 
                : "-d";
            string arguments = $" -d --network-name {networkName} --network-secret {networkSecret} {ipArg} -p {PublicNode}";

            _log($"[联机] 正在启动隧道（{(isHost ? "房主" : "加入者")}）...\r\n");

            try
            {
                StopTunnel(); // 先清理旧进程

                var psi = new ProcessStartInfo
                {
                    FileName = exePath,
                    Arguments = arguments,
                    // 【核心修复】改为 true！
                    UseShellExecute = true,
                    // 需要管理员权限，让系统弹 UAC
                    Verb = "runas",
                    // 无窗口
                    WindowStyle = ProcessWindowStyle.Hidden,
                    // 【重要】工作目录必须是 EasyTier 目录，否则找不到旁边的 wintun.dll / packet.dll 直接闪退
                    WorkingDirectory = Path.GetDirectoryName(exePath)!
                };

                // 启动它，不再重定向输出，它崩了不会影响宿主
                _easyTierProcess = Process.Start(psi);

                // 给它 1 秒钟启动
                await Task.Delay(1000);

                if (_easyTierProcess == null || _easyTierProcess.HasExited)
                {
                    _log($"[联机] EasyTier 启动失败！请检查管理员权限或是否有杀毒软件拦截。\r\n");
                    return false;
                }

                _log("[联机] 隧道启动成功！\r\n");
                return true;
            }
            catch (Exception ex)
            {
                _log($"[联机] 启动异常：{ex.Message}\r\n");
                return false;
            }
        }

        public void StopTunnel()
        {
            if (_easyTierProcess != null && !_easyTierProcess.HasExited)
            {
                try
                {
                    _easyTierProcess.Kill();
                    _easyTierProcess.Dispose();
                }
                catch { }
                _easyTierProcess = null;
                _log("[联机] 隧道已关闭。\r\n");
            }
        }
    }
}