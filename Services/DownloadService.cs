using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace WpfJavaLauncher.Services
{
    /// <summary>
    /// 下载引擎服务：BMCLAPI 镜像降级、SHA1 校验、多线程批量下载。
    /// 从 MainWindow 拆出，方法体原样搬运，不改逻辑。
    /// </summary>
    public class DownloadService
    {
        private readonly HttpClient _downloadClient = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
        private readonly Action<string> _log;
        private readonly Action<int> _setProgress;
        private readonly Action<string> _setStatus;

        /// <summary>
        /// 主机健康追踪器：连续失败 3 次的源进入 45 秒冷却，成功即洗白。
        /// </summary>
        private readonly DownloadHostHealthTracker _healthTracker = new();

        // 全局取消令牌
        private CancellationTokenSource? _globalCts;

        // 记录当前正在下载的所有临时文件路径
        private readonly System.Collections.Concurrent.ConcurrentDictionary<string, byte> _activeTempFiles = new();

        /// <summary>取消当前所有下载任务</summary>
        public void CancelAllDownloads()
        {
            _globalCts?.Cancel();
        }

        /// <summary>
        /// 重新开始下载前，重置取消令牌
        /// </summary>
        public void ResetCancellation()
        {
            _globalCts?.Dispose();
            _globalCts = new CancellationTokenSource();
        }

        /// <summary>是否正在取消</summary>
        public bool IsCancellationRequested => _globalCts?.IsCancellationRequested ?? false;

        /// <summary>获取全局取消令牌，供外部下载任务使用</summary>
        public CancellationToken GetGlobalToken()
        {
            if (_globalCts == null || _globalCts.IsCancellationRequested)
            {
                _globalCts = new CancellationTokenSource();
            }
            return _globalCts.Token;
        }

        /// <summary>
        /// 取消所有下载并清理 .part 残留文件（连根拔起版：删文件 + 删空文件夹）
        /// </summary>
        public void CancelAndCleanupAllDownloads()
        {
            // 1. 先取消所有网络请求
            CancelAllDownloads();

            // 2. 异步清理残留
            Task.Delay(500).ContinueWith(_ =>
            {
                foreach (var tempPath in _activeTempFiles.Keys)
                {
                    try
                    {
                        // 第一步：删掉 .part 文件
                        if (File.Exists(tempPath))
                        {
                            File.Delete(tempPath);
                            SafeLog($"[清理] 已删除下载残留：{Path.GetFileName(tempPath)}\r\n");
                        }

                        // 第二步：看看它所在的文件夹是不是空的，是空的就删掉
                        string? parentDir = Path.GetDirectoryName(tempPath);
                        if (!string.IsNullOrEmpty(parentDir) && Directory.Exists(parentDir))
                        {
                            // 判断文件夹里是不是没东西了
                            if (Directory.GetFiles(parentDir).Length == 0 && Directory.GetDirectories(parentDir).Length == 0)
                            {
                                Directory.Delete(parentDir, false); // 只删空目录，有其他文件会报错跳过
                                SafeLog($"[清理] 已删除空文件夹：{Path.GetFileName(parentDir)}\r\n");
                            }
                        }
                    }
                    catch { /* 权限问题或文件被占用，静默跳过 */ }
                }
                _activeTempFiles.Clear();
            });
        }

        /// <summary>
        /// 并发下载线程数，由调用方在开始下载前设置。
        /// </summary>
        public int DownloadThreads { get; set; } = 15;

        /// <summary>
        /// 下载源：bmclapi（镜像优先，官方兜底）或 official（官方直连）。
        /// </summary>
        public string DownloadSource { get; set; } = "bmclapi";

        // 官方地址前缀 -> BMCLAPI 镜像前缀
        private static readonly (string Official, string Mirror)[] _mirrorRules = new[]
        {
            ("https://piston-meta.mojang.com", "https://bmclapi2.bangbang93.com"),
            ("https://launchermeta.mojang.com", "https://bmclapi2.bangbang93.com"),
            ("https://piston-data.mojang.com", "https://bmclapi2.bangbang93.com"),
            ("https://launcher.mojang.com", "https://bmclapi2.bangbang93.com"),
            ("https://resources.download.minecraft.net", "https://bmclapi2.bangbang93.com/assets"),
            ("https://libraries.minecraft.net", "https://bmclapi2.bangbang93.com/maven"),
            ("https://meta.fabricmc.net", "https://bmclapi2.bangbang93.com/fabric-meta"),
            ("https://maven.fabricmc.net", "https://bmclapi2.bangbang93.com/maven"),
            ("https://maven.minecraftforge.net", "https://bmclapi2.bangbang93.com/maven"),
            ("https://files.minecraftforge.net/maven", "https://bmclapi2.bangbang93.com/maven"),
            ("https://maven.neoforged.net/releases", "https://bmclapi2.bangbang93.com/maven"),
            ("https://cdn.modrinth.com", "https://mod.mcimirror.top")
        };

        public DownloadService(
            Action<string> log,
            Action<int> setProgress,
            Action<string> setStatus)
        {
            _log = log;
            _setProgress = setProgress;
            _setStatus = setStatus;
        }

        // ============ 线程安全回调包装 ============
        // DownloadService 在 Parallel.ForEachAsync 的 worker 线程上调用回调，
        // 外部注入的 _log/_setStatus/_setProgress 可能直接碰 UI 控件。
        // 统一走 Dispatcher.BeginInvoke，无论当前是否在 UI 线程都安全（排队，不死锁）。
        private void SafeLog(string msg) =>
            System.Windows.Application.Current?.Dispatcher.BeginInvoke(() => _log(msg));

        private void SafeStatus(string msg) =>
            System.Windows.Application.Current?.Dispatcher.BeginInvoke(() => _setStatus(msg));

        private void SafeProgress(int v) =>
            System.Windows.Application.Current?.Dispatcher.BeginInvoke(() => _setProgress(v));

        /// <summary>
        /// 根据当前下载源，给出要尝试的地址列表（镜像在前，官方兜底）
        /// </summary>
        private List<string> GetCandidateUrls(string url)
        {
            var urls = new List<string>();
            if (DownloadSource == "bmclapi")
            {
                foreach (var (official, mirror) in _mirrorRules)
                {
                    if (url.StartsWith(official))
                    {
                        urls.Add(mirror + url.Substring(official.Length));
                        break;
                    }
                }
            }
            urls.Add(url); // 官方源兜底
            return urls.Distinct().ToList();
        }

        /// <summary>
        /// 计算文件的 SHA1（用于校验）
        /// </summary>
        private async Task<string> ComputeSha1Async(string filePath)
        {
            using var sha1 = System.Security.Cryptography.SHA1.Create();
            using var stream = File.OpenRead(filePath);
            var hash = await sha1.ComputeHashAsync(stream);
            return Convert.ToHexString(hash).ToLowerInvariant();
        }

        /// <summary>
        /// 检查本地文件是否可用（大小优先，SHA1 精确校验）
        /// </summary>
        private async Task<bool> IsFileValidAsync(string path, string? expectedSha1, long expectedSize)
        {
            if (!File.Exists(path)) return false;
            var info = new FileInfo(path);
            if (expectedSize > 0 && info.Length != expectedSize) return false; // 大小不符直接重建

            if (!string.IsNullOrEmpty(expectedSha1))
            {
                var actualHash = await ComputeSha1Async(path);
                return actualHash.Equals(expectedSha1, StringComparison.OrdinalIgnoreCase);
            }
            return true; // 没给 SHA1 且大小通过
        }

        /// <summary>
        /// 下载单个文件（带镜像降级、智能重试、主机健康冷却、断点续传、SHA1 校验、临时文件保护）
        /// 失败分类策略：
        ///   NetworkError/Timeout → 重试当前源
        ///   NotFound/ServerError/Unknown → 立即换源
        /// 连续失败 3 次的源进入 45 秒冷却，冷却期间直接跳过
        /// 断点续传：.part 文件保留断点，重发 Range 头从断点继续，支持 206 Partial Content
        /// </summary>
        public async Task<bool> DownloadFileWithRetryAsync(string url, string savePath, string? sha1 = null, long size = 0, int retries = 3, IProgress<int>? progress = null, CancellationToken externalToken = default)
        {
            if (await IsFileValidAsync(savePath, sha1, size)) return false;

            Directory.CreateDirectory(Path.GetDirectoryName(savePath)!);
            var candidateUrls = GetCandidateUrls(url);
            Exception? lastEx = null;

            // 断点续传的临时文件路径，固定下来，断网后不会丢
            string tempPath = $"{savePath}.part";
            _activeTempFiles.TryAdd(tempPath, 0); // 登记

            // 直接使用外部传进来的 Token
            var token = externalToken;

            foreach (var u in candidateUrls)
            {
                var uri = new Uri(u);
                string host = uri.Host;

                // 1. 检查主机是否在冷却中
                if (!_healthTracker.IsHostAvailable(host))
                {
                    SafeLog($"[跳过] {host} 正在冷却中...\r\n");
                    continue;
                }

                for (int attempt = 1; attempt <= retries; attempt++)
                {
                    try
                    {
                        token.ThrowIfCancellationRequested(); // 开始前检查取消

                        // 2. 检查临时文件是否存在，决定是否要断点续传
                        long existingLength = 0;
                        if (File.Exists(tempPath))
                        {
                            existingLength = new FileInfo(tempPath).Length;

                            // 如果文件是 0 字节，说明之前下载一半断网了，直接删掉重下，别发 Range 请求了
                            if (existingLength == 0)
                            {
                                try { File.Delete(tempPath); } catch { }
                            }
                        }

                        var request = new HttpRequestMessage(HttpMethod.Get, u);
                        if (existingLength > 0)
                        {
                            request.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(existingLength, null);
                            SafeLog($"  [续传] {host} 从 {existingLength} 字节处继续下载...\r\n");
                        }

                        // 每次尝试设置 15 秒的"连接超时"，而不是全局超时
                        using var connCts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
                        using var mergedCts = CancellationTokenSource.CreateLinkedTokenSource(token, connCts.Token);

                        // 请求头返回后，取消 15 秒倒计时，后续流复制交给全局令牌
                        using var response = await _downloadClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, mergedCts.Token);
                        connCts.CancelAfter(Timeout.InfiniteTimeSpan);

                        // 错误分类
                        if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
                            throw new DownloadAttemptException(DownloadFailureReason.NotFound, "404 未找到");
                        if ((int)response.StatusCode >= 500)
                            throw new DownloadAttemptException(DownloadFailureReason.ServerError, $"服务器错误 {(int)response.StatusCode}");

                        // 如果发起了续传，但服务器返回了 200 OK（不支持 Range），说明只能从头下
                        if (existingLength > 0 && response.StatusCode == System.Net.HttpStatusCode.OK)
                        {
                            SafeLog($"  [警告] {host} 不支持断点续传，将从头开始下载。\r\n");
                            existingLength = 0;
                            try { File.Delete(tempPath); } catch { }
                        }
                        else
                        {
                            response.EnsureSuccessStatusCode();
                        }

                        // 3. 写入文件（追加模式），带进度回调
                        var fileMode = existingLength > 0 ? FileMode.Append : FileMode.Create;
                        await using (var contentStream = await response.Content.ReadAsStreamAsync(token))
                        await using (var fileStream = new FileStream(tempPath, fileMode, FileAccess.Write, FileShare.None))
                        {
                            long totalSize = size > 0 ? size : (response.Content.Headers.ContentLength ?? 0);
                            long totalRead = existingLength;
                            var buffer = new byte[64 * 1024];
                            int read;
                            while ((read = await contentStream.ReadAsync(buffer, 0, buffer.Length, token)) > 0)
                            {
                                token.ThrowIfCancellationRequested(); // 发现取消立刻抛出异常
                                await fileStream.WriteAsync(buffer, 0, read, token);
                                totalRead += read;
                                if (totalSize > 0 && progress != null)
                                {
                                    progress.Report((int)(totalRead * 100 / totalSize));
                                }
                            }
                        }

                        // 4. 校验并发布
                        if (await IsFileValidAsync(tempPath, sha1, size))
                        {
                            // 校验通过，重命名为正式文件
                            File.Move(tempPath, savePath, true);
                            _healthTracker.ReportSuccess(host);
                            _activeTempFiles.TryRemove(tempPath, out _); // 成功后移除登记
                            return true;
                        }
                        else
                        {
                            try { File.Delete(tempPath); } catch { }
                            throw new DownloadAttemptException(DownloadFailureReason.Unknown, "SHA1 校验失败或文件不完整");
                        }
                    }
                    catch (DownloadAttemptException ex)
                    {
                        lastEx = ex;
                        SafeLog($"  [失败] {host} - {ex.Message}\r\n");
                        if (!ex.ShouldRetryCurrentSource) break;

                        if (attempt < retries)
                        {
                            // 【核心修复】指数退避：第 1 次失败等 1 秒，第 2 次等 2 秒，第 3 次等 4 秒
                            int delayMs = 1000 * (int)Math.Pow(2, attempt - 1);
                            SafeLog($"  [等待] {delayMs / 1000.0} 秒后重试...\r\n");
                            await Task.Delay(delayMs);
                        }
                    }
                    catch (OperationCanceledException)
                    {
                        throw; // 取消异常直接抛出，不重试
                    }
                    catch (HttpRequestException ex) when (ex.StatusCode == System.Net.HttpStatusCode.RequestedRangeNotSatisfiable)
                    {
                        // 416 续传失败（残留脏数据），强制删临时文件重下
                        try { File.Delete(tempPath); } catch { }
                        lastEx = ex;
                        SafeLog($"  [416] {host} 续传失败，删除临时文件重下...\r\n");
                        if (attempt < retries)
                        {
                            // 【核心修复】同样应用指数退避
                            int delayMs = 1000 * (int)Math.Pow(2, attempt - 1);
                            await Task.Delay(delayMs);
                        }
                    }
                    catch (Exception ex)
                    {
                        lastEx = ex;
                        SafeLog($"  [重试 {attempt}/{retries}] {host} - 网络异常: {ex.Message}\r\n");
                        if (attempt < retries)
                        {
                            // 【核心修复】同样应用指数退避
                            int delayMs = 1000 * (int)Math.Pow(2, attempt - 1);
                            await Task.Delay(delayMs);
                        }
                    }
                }
                
                _healthTracker.ReportFailure(host);
            }

            _activeTempFiles.TryRemove(tempPath, out _); // 彻底失败后移除登记
            throw new Exception($"下载失败：{Path.GetFileName(savePath)} - {lastEx?.Message}");
        }

        /// <summary>
        /// 多线程批量下载
        /// </summary>
        public async Task DownloadAllAsync(List<(string Url, string Path, string Sha1, long Size)> tasks, string label = "下载文件")
        {
            // 确保全局取消令牌已初始化，避免 _globalCts 为 null 时传入 default 令牌导致漏网之鱼
            if (_globalCts == null) _globalCts = new CancellationTokenSource();

            // 去重：同一个路径只下最后一次
            var unique = new Dictionary<string, (string Url, string Path, string Sha1, long Size)>(StringComparer.OrdinalIgnoreCase);
            foreach (var t in tasks) unique[t.Path] = t;
            var finalTasks = unique.Values.ToList();

            int total = finalTasks.Count;
            int done = 0;
            SafeProgress(0);
            SafeStatus($"{label}（共 {total} 个文件）...");

            var parallelOptions = new ParallelOptions { MaxDegreeOfParallelism = DownloadThreads };
            var failed = new System.Collections.Concurrent.ConcurrentBag<string>();

            try
            {
                await Parallel.ForEachAsync(finalTasks, parallelOptions, async (task, token) =>
                {
                    // 将 Parallel 自带的 token 和全局的 token 合并
                    using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(token, _globalCts.Token);

                    int current = Interlocked.Increment(ref done);
                    // 每个文件都更新进度，确保进度条实时响应
                    SafeProgress((int)((double)current / total * 100));
                    SafeStatus($"{label} {current}/{total}...");

                    try
                    {
                        await DownloadFileWithRetryAsync(task.Url, task.Path, task.Sha1, task.Size, 3, null, linkedCts.Token);
                    }
                    catch (OperationCanceledException)
                    {
                        throw; // 必须抛出，不然 Parallel 不知道要停
                    }
                    catch (Exception ex)
                    {
                        failed.Add($"{Path.GetFileName(task.Path)}: {ex.Message}");
                    }
                });
            }
            catch (OperationCanceledException)
            {
                SafeStatus("下载已取消");
                throw; // 继续往上抛，让 UI 层捕获
            }

            // 失败时不报 100，避免进度条跳到 100 又报错
            if (failed.IsEmpty)
            {
                SafeProgress(100);
            }
            else
            {
                var msg = $"有 {failed.Count} 个文件下载失败：\r\n" + string.Join("\r\n", failed.Take(5));
                if (failed.Count > 5) msg += $"\r\n……等共 {failed.Count} 个";
                throw new Exception(msg);
            }
        }

        // ============ 下载 libraries（从 LaunchViewModel 迁入，LaunchService 按参数传避免循环依赖） ============
        public async Task DownloadMissingLibrariesAsync(string versionJsonPath, string minecraftDir, LaunchService launchService)
        {
            var jsonText = File.ReadAllText(versionJsonPath);
            var versionJson = System.Text.Json.JsonSerializer.Deserialize<VersionJson>(jsonText,
                new System.Text.Json.JsonSerializerOptions { PropertyNameCaseInsensitive = true });

            // 如果有父版本（Fabric/NeoForge/自定义名），先递归下父版本的 libraries
            if (!string.IsNullOrEmpty(versionJson?.inheritsFrom))
            {
                string parentJsonPath = Path.Combine(minecraftDir, "versions", versionJson.inheritsFrom, $"{versionJson.inheritsFrom}.json");
                if (File.Exists(parentJsonPath))
                    await DownloadMissingLibrariesAsync(parentJsonPath, minecraftDir, launchService);
            }

            var downloadTasks = new List<(string Url, string Path, string Sha1, long Size)>();
            var libsToDownload = versionJson?.libraries?.Where(lib => !launchService.ShouldSkipLibrary(lib)).ToList() ?? new List<LibraryInfo>();

            foreach (var lib in libsToDownload)
            {
                var parts = lib.name.Split(':');
                if (parts.Length < 3) continue;

                var localPath = launchService.GetLibraryLocalPath(lib.name, minecraftDir);
                if (string.IsNullOrEmpty(localPath)) continue;

                if (!string.IsNullOrEmpty(lib.downloads?.artifact?.url))
                {
                    downloadTasks.Add((lib.downloads.artifact.url, localPath, lib.downloads.artifact.sha1, lib.downloads.artifact.size));
                }
                else
                {
                    string groupId = parts[0].Replace('.', '/');
                    string artifactId = parts[1];
                    string ver = parts[2];
                    string classifier = parts.Length > 3 ? parts[3] : "";
                    string fileName = classifier.Length > 0 ? $"{artifactId}-{ver}-{classifier}.jar" : $"{artifactId}-{ver}.jar";

                    string fallbackUrl;
                    if (lib.name.StartsWith("net.fabricmc:") || lib.name.StartsWith("org.ow2.asm:"))
                        fallbackUrl = $"https://maven.fabricmc.net/{groupId}/{artifactId}/{ver}/{fileName}";
                    else if (lib.name.StartsWith("org.quiltmc:"))
                        fallbackUrl = $"https://maven.quiltmc.org/repository/release/{groupId}/{artifactId}/{ver}/{fileName}";
                    else if (lib.name.StartsWith("net.neoforged") || lib.name.StartsWith("cpw.mods") || lib.name.StartsWith("net.minecraftforge"))
                        fallbackUrl = $"https://neoforged.forgecdn.net/releases/{groupId}/{artifactId}/{ver}/{fileName}";
                    else
                        fallbackUrl = $"https://libraries.minecraft.net/{groupId}/{artifactId}/{ver}/{fileName}";

                    downloadTasks.Add((fallbackUrl, localPath, "", 0));
                }

                if (lib.downloads?.classifiers != null)
                {
                    foreach (var kv in lib.downloads.classifiers)
                    {
                        if (!kv.Key.StartsWith("natives-windows")) continue;
                        var classifierPath = kv.Value.path;
                        if (string.IsNullOrEmpty(classifierPath)) continue;
                        var classifierLocal = Path.Combine(minecraftDir, "libraries", classifierPath.Replace('/', Path.DirectorySeparatorChar));

                        string nativeUrl = kv.Value.url;
                        if (nativeUrl != null && nativeUrl.Contains("maven.neoforged.net"))
                            nativeUrl = nativeUrl.Replace("https://maven.neoforged.net", "https://neoforged.forgecdn.net");
                        if (!string.IsNullOrEmpty(nativeUrl))
                            downloadTasks.Add((nativeUrl, classifierLocal, kv.Value.sha1, kv.Value.size));
                    }
                }
            }

            await DownloadAllAsync(downloadTasks, "下载 libraries");
        }

        // ============ 下载 Assets（从 LaunchViewModel 迁入） ============
        public async Task DownloadAssetsAsync(string versionJsonPath, string minecraftDir)
        {
            var jsonText = File.ReadAllText(versionJsonPath);
            var versionJson = System.Text.Json.JsonSerializer.Deserialize<VersionJson>(jsonText,
                new System.Text.Json.JsonSerializerOptions { PropertyNameCaseInsensitive = true });

            if (versionJson?.assetIndex == null || string.IsNullOrEmpty(versionJson.assetIndex.url))
                return;

            var assetsDir = Path.Combine(minecraftDir, "assets");
            var indexesDir = Path.Combine(assetsDir, "indexes");
            Directory.CreateDirectory(indexesDir);
            Directory.CreateDirectory(Path.Combine(assetsDir, "objects"));

            var indexFilePath = Path.Combine(indexesDir, $"{versionJson.assetIndex.id}.json");

            if (!File.Exists(indexFilePath))
            {
                SafeLog("  下载资源索引文件...\r\n");
                var indexJson = await _downloadClient.GetStringAsync(versionJson.assetIndex.url);
                await File.WriteAllTextAsync(indexFilePath, indexJson);
            }

            var indexText = await File.ReadAllTextAsync(indexFilePath);
            var assetIndex = System.Text.Json.JsonSerializer.Deserialize<AssetIndexInfo>(indexText);

            if (assetIndex?.objects == null) return;

            SafeLog($"  共需检查 {assetIndex.objects.Count} 个资源文件（多线程加速下载）...\r\n");

            int count = 0;
            int total = assetIndex.objects.Count;
            var parallelOptions = new ParallelOptions { MaxDegreeOfParallelism = DownloadThreads };

            var failedAssets = new System.Collections.Concurrent.ConcurrentBag<(string prefix, string hash)>();
            await Parallel.ForEachAsync(assetIndex.objects.Values, parallelOptions, async (obj, token) =>
            {
                var hash = obj.hash;
                var prefix = hash.Substring(0, 2);
                var filePath = Path.Combine(assetsDir, "objects", prefix, hash);
                var fileDir = Path.GetDirectoryName(filePath);
                if (!string.IsNullOrEmpty(fileDir) && !Directory.Exists(fileDir))
                    Directory.CreateDirectory(fileDir);

                int current = Interlocked.Increment(ref count);
                if (current % 50 == 0 || current == total)
                {
                    SafeProgress((int)((double)current / total * 100));
                    SafeStatus($"正在检查资源 {current}/{total}...");
                    if (current % 200 == 0) SafeLog($"  已检查/下载 {current}/{total} 个资源...\r\n");
                }

                var url = $"https://resources.download.minecraft.net/{prefix}/{hash}";
                try
                {
                    await DownloadFileWithRetryAsync(url, filePath, hash);
                }
                catch
                {
                    failedAssets.Add((prefix, hash));
                }
            });

            if (!failedAssets.IsEmpty)
            {
                SafeLog($"  有 {failedAssets.Count} 个资源下载失败，开始补下...\r\n");
                int stillFailed = 0;
                foreach (var (prefix, hash) in failedAssets)
                {
                    var filePath = Path.Combine(assetsDir, "objects", prefix, hash);
                    if (File.Exists(filePath)) continue;
                    var fileDir2 = Path.GetDirectoryName(filePath);
                    if (!string.IsNullOrEmpty(fileDir2)) Directory.CreateDirectory(fileDir2);
                    var url = $"https://resources.download.minecraft.net/{prefix}/{hash}";
                    try
                    {
                        await DownloadFileWithRetryAsync(url, filePath, hash);
                    }
                    catch (Exception ex)
                    {
                        stillFailed++;
                        SafeLog($"  [放弃] {hash[..8]}... {ex.Message}\r\n");
                    }
                }

                if (stillFailed == 0)
                    SafeLog("  补下完成，全部成功。\r\n");
                else
                    SafeLog($"  补下结束，仍有 {stillFailed} 个文件失败。可以稍后再试，或检查网络。\r\n");
            }

            SafeLog("  资源下载完成！\r\n");
        }
    }
}
