using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Threading.Tasks;

namespace WpfJavaLauncher.Services
{
    public class TunnelService
    {
        private Process? _easyTierProcess;
        private readonly Action<string> _log;

        private const string PublicNode = "tcp://easytier.gd.nkbpal.cn:11010";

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
            AppDomain.CurrentDomain.ProcessExit += (s, e) => StopTunnel();
        }

        public string GetEasyTierDir()
            => Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "EasyTier");

        public string GetEasyTierCorePath()
            => Path.Combine(GetEasyTierDir(), "easytier-core.exe");

        public bool IsInstalled() => File.Exists(GetEasyTierCorePath());

        public string GenerateInviteCode()
        {
            const string chars = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
            var code = new char[8];
            for (int i = 0; i < 8; i++)
                code[i] = chars[RandomNumberGenerator.GetInt32(chars.Length)];
            return $"{new string(code, 0, 4)}-{new string(code, 4, 4)}";
        }

        public async Task<bool> InstallEasyTierAsync(Action<int>? progress = null)
        {
            StopTunnel();

            string targetDir = GetEasyTierDir();
            string zipPath = Path.Combine(targetDir, "easytier.zip");

            try
            {
                Directory.CreateDirectory(targetDir);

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

                        var downloadService = new DownloadService(
                            msg => _log(msg),
                            _ => { },
                            _ => { });

                        await downloadService.DownloadFileSmartAsync(
                            url, zipPath, null, 0,
                            new Progress<int>(p => progress?.Invoke(p)));

                        if (File.Exists(zipPath) && new FileInfo(zipPath).Length > 0)
                        {
                            using var probe = ZipFile.OpenRead(zipPath);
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

                _log("[联机] 下载完成，正在解压...\r\n");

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

        private void CopyDirectoryContents(string src, string dst)
        {
            Directory.CreateDirectory(dst);

            foreach (var file in Directory.GetFiles(src))
            {
                string target = Path.Combine(dst, Path.GetFileName(file));
                try
                {
                    File.Copy(file, target, true);
                }
                catch (Exception ex)
                {
                    _log($"[联机] 复制文件失败 {Path.GetFileName(file)}：{ex.Message}\r\n");
                    try
                    {
                        File.SetAttributes(target, FileAttributes.Normal);
                        File.Copy(file, target, true);
                    }
                    catch (Exception ex2)
                    {
                        _log($"[联机] 重试复制仍失败：{ex2.Message}\r\n");
                    }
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

            string ipArg = isHost ? "--ipv4 10.144.144.1 --enable-udp-broadcast-relay" : "--dhcp";
            string arguments = $"-d --network-name {networkName} --network-secret {networkSecret} {ipArg} -p {PublicNode}";

            _log($"[联机] 正在启动隧道（{(isHost ? "房主" : "加入者")}）...\r\n");

            try
            {
                StopTunnel();

                // 不重定向输出，避免 OutputDataReceived 在线程池线程回调 _log 导致闪退
                var psi = new ProcessStartInfo
                {
                    FileName = exePath,
                    Arguments = arguments,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    WorkingDirectory = Path.GetDirectoryName(exePath)!
                };

                _easyTierProcess = Process.Start(psi);

                await Task.Delay(1500);

                if (_easyTierProcess == null || _easyTierProcess.HasExited)
                {
                    _log($"[联机] EasyTier 启动失败！\r\n");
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
            if (_easyTierProcess != null)
            {
                try
                {
                    if (!_easyTierProcess.HasExited)
                    {
                        _easyTierProcess.Kill(entireProcessTree: true);
                        _easyTierProcess.WaitForExit(3000);
                    }
                }
                catch { }
                finally
                {
                    _easyTierProcess.Dispose();
                    _easyTierProcess = null;
                }
            }

            foreach (var p in Process.GetProcessesByName("easytier-core"))
            {
                try
                {
                    p.Kill(entireProcessTree: true);
                    p.WaitForExit(3000);
                }
                catch { }
                finally { p.Dispose(); }
            }
        }
    }
}