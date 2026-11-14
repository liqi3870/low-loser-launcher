using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace WpfJavaLauncher.Services
{
    /// <summary>
    /// 模组加载器安装服务：把 Fabric / Quilt / NeoForge 的安装逻辑从 UI 层抽离。
    /// DownloadView 只负责：玩家点按钮 -> 弹选择框 -> 调用本服务的 InstallXXXAsync() -> 更新进度条。
    /// 所有网络请求、JSON 合并、文件读写、Processor 执行都在这里。
    /// </summary>
    public class ModLoaderInstaller
    {
        private readonly HttpClient _http;
        private readonly PathManager _paths;
        private readonly DownloadService _download;

        // UI 回调（由 View 注入，或经 LauncherContext 转发）
        public Action<string> Log { get; set; } = _ => { };
        public Action<int> Progress { get; set; } = _ => { };
        public Action<string> Status { get; set; } = _ => { };

        /// <summary>安装完成后通知（View 据此刷新版本列表）。</summary>
        public event Action? VersionsChanged;

        /// <summary>当前选中的 Java 路径（由 LauncherContext.SelectedJava 提供）。</summary>
        public Func<string> SelectedJavaProvider { get; set; } = () => "";

        public ModLoaderInstaller(HttpClient http, PathManager paths, DownloadService download)
        {
            _http = http;
            _paths = paths;
            _download = download;
        }

        private string MinecraftDir => _paths.GetMinecraftDir();

        // ============================================================
        // Fabric / Quilt：共用同一套 JSON 合并逻辑
        // ============================================================

        public Task<bool> InstallFabricAsync(string selectedVersion) =>
            InstallLoaderAsync(
                loaderDisplay: "Fabric",
                metaBase: "https://meta.fabricmc.net/v2/versions/loader",
                profileUrl: (bv, lv) => $"https://meta.fabricmc.net/v2/versions/loader/{bv}/{lv}/profile/json",
                loaderPrefix: "fabric-loader-",
                finalPrefix: "fabric-",
                selectedVersion
            );

        public Task<bool> InstallQuiltAsync(string selectedVersion) =>
            InstallLoaderAsync(
                loaderDisplay: "Quilt",
                metaBase: "https://meta.quiltmc.org/v3/versions/loader",
                profileUrl: (bv, lv) => $"https://meta.quiltmc.org/v3/versions/loader/{bv}/{lv}/profile/json",
                loaderPrefix: "quilt-loader-",
                finalPrefix: "quilt-",
                selectedVersion
            );

        /// <summary>
        /// Fabric/Quilt 通用安装流程：获取 loader 版本列表 -> 下载 profile JSON ->
        /// 与原版 JSON 合并（mainClass / libraries / arguments）-> 保存。
        /// </summary>
        private async Task<bool> InstallLoaderAsync(
            string loaderDisplay,
            string metaBase,
            Func<string, string, string> profileUrl,
            string loaderPrefix,
            string finalPrefix,
            string selectedVersion)
        {
            selectedVersion = selectedVersion.Trim();
            string minecraftDir = MinecraftDir;

            string? realVanillaVersion = GetRealVanillaVersion(selectedVersion, minecraftDir);
            if (string.IsNullOrEmpty(realVanillaVersion))
            {
                Status($"无法解析版本 {selectedVersion} 的真实原版对应关系，请确保它是基于标准原版下载的。");
                return false;
            }

            string baseVersion = realVanillaVersion;

            try
            {
                Progress(0);
                Status($"检测到本地原版 {baseVersion}，正在获取 {loaderDisplay} 版本信息...");

                Log($"请求 {loaderDisplay} 版本列表的 URL: {metaBase}/{baseVersion}\r\n");
                string loaderJson = await _http.GetStringAsync($"{metaBase}/{baseVersion}");
                var loaders = JsonSerializer.Deserialize<List<FabricLoaderEntry>>(loaderJson);
                if (loaders == null || loaders.Count == 0)
                {
                    Status($"未找到适配 {baseVersion} 的 {loaderDisplay} 版本");
                    return false;
                }

                string loaderVersion = loaders[0].loader.version;
                string versionName = $"{loaderPrefix}{loaderVersion}-{baseVersion}";

                Status($"正在下载 {loaderDisplay} {loaderVersion} 的依赖...");

                // 下载 profile JSON
                string profileText = await _http.GetStringAsync(profileUrl(baseVersion, loaderVersion));

                // 读取原版 JSON
                string vanillaJsonPath = Path.Combine(minecraftDir, "versions", baseVersion, $"{baseVersion}.json");
                if (!File.Exists(vanillaJsonPath))
                {
                    Status("找不到原版 JSON，请先下载原版游戏");
                    return false;
                }
                string vanillaJsonText = await File.ReadAllTextAsync(vanillaJsonPath);

                // 动态合并
                var vanillaNode = System.Text.Json.Nodes.JsonNode.Parse(vanillaJsonText);
                var loaderNode = System.Text.Json.Nodes.JsonNode.Parse(profileText);
                if (vanillaNode == null || loaderNode == null)
                {
                    Status("解析 JSON 失败");
                    return false;
                }

                // 替换 mainClass
                var mainClass = loaderNode["mainClass"];
                if (mainClass is System.Text.Json.Nodes.JsonObject mainClassObj)
                {
                    var clientMain = mainClassObj["client"]?.ToString();
                    if (!string.IsNullOrEmpty(clientMain))
                        vanillaNode["mainClass"] = clientMain;
                    else
                        throw new Exception($"{loaderDisplay} JSON 里找不到 mainClass.client");
                }
                else
                {
                    var clientMain = mainClass?.ToString();
                    if (!string.IsNullOrEmpty(clientMain))
                        vanillaNode["mainClass"] = clientMain;
                    else
                        throw new Exception($"{loaderDisplay} JSON 里 mainClass 为空");
                }

                vanillaNode["jar"] = baseVersion;
                vanillaNode["id"] = selectedVersion;
                vanillaNode["inheritsFrom"] = baseVersion;

                // 合并 libraries（剔除原版 ASM）
                try
                {
                    var vanillaLibs = vanillaNode["libraries"] as System.Text.Json.Nodes.JsonArray;
                    var loaderLibs = loaderNode["libraries"] as System.Text.Json.Nodes.JsonArray;

                    if (loaderLibs == null || loaderLibs.Count == 0)
                        throw new Exception($"{loaderDisplay} 官方 JSON 里没有 libraries 数组，网络可能被劫持了！");

                    if (vanillaLibs == null)
                    {
                        vanillaLibs = new System.Text.Json.Nodes.JsonArray();
                        vanillaNode["libraries"] = vanillaLibs;
                    }

                    for (int i = vanillaLibs.Count - 1; i >= 0; i--)
                    {
                        var name = vanillaLibs[i]?["name"]?.ToString() ?? "";
                        if (name.StartsWith("org.ow2.asm:"))
                            vanillaLibs.RemoveAt(i);
                    }

                    foreach (var lib in loaderLibs)
                    {
                        if (lib != null)
                            vanillaLibs.Add(lib.DeepClone());
                    }
                    Log($"  已成功合并 {loaderLibs.Count} 个 {loaderDisplay} 依赖库（已剔除原版 ASM）\r\n");
                }
                catch (Exception ex)
                {
                    Log($"  [致命错误] 合并 libraries 失败：{ex.Message}\r\n");
                    throw;
                }

                // 合并 arguments
                var vanillaArgs = vanillaNode["arguments"];
                var loaderArgs = loaderNode["arguments"];

                if (loaderArgs is System.Text.Json.Nodes.JsonObject fArgsObj)
                {
                    if (vanillaArgs is System.Text.Json.Nodes.JsonObject vArgsObj)
                    {
                        if (fArgsObj["jvm"] is System.Text.Json.Nodes.JsonArray fJvm)
                        {
                            if (vArgsObj["jvm"] is System.Text.Json.Nodes.JsonArray vJvm)
                            {
                                foreach (var item in fJvm) vJvm.Add(item?.DeepClone());
                            }
                            else
                                vArgsObj["jvm"] = fJvm.DeepClone();
                        }

                        if (fArgsObj["game"] is System.Text.Json.Nodes.JsonArray fGame)
                        {
                            if (vArgsObj["game"] is System.Text.Json.Nodes.JsonArray vGame)
                            {
                                foreach (var item in fGame) vGame.Add(item?.DeepClone());
                            }
                            else
                                vArgsObj["game"] = fGame.DeepClone();
                        }
                    }
                    else
                    {
                        vanillaNode["arguments"] = fArgsObj.DeepClone();
                    }
                }

                // 保存合并后的 JSON
                string finalVersionName = $"{finalPrefix}{selectedVersion}";
                string versionDir = Path.Combine(minecraftDir, "versions", finalVersionName);
                Directory.CreateDirectory(versionDir);
                string newJsonPath = Path.Combine(versionDir, $"{finalVersionName}.json");

                string mergedJson = vanillaNode.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
                await File.WriteAllTextAsync(newJsonPath, mergedJson);

                Status($"{loaderDisplay} {versionName} 安装完成！已加入版本列表");
                Progress(100);
                VersionsChanged?.Invoke();
                return true;
            }
            catch (Exception ex)
            {
                Status($"安装 {loaderDisplay} 失败：{ex.Message}");
                return false;
            }
        }

        // ============================================================
        // NeoForge 静默安装
        // ============================================================

        public async Task<bool> InstallNeoForgeAsync(string selectedVersion)
        {
            selectedVersion = selectedVersion.Trim();
            string minecraftDir = MinecraftDir;

            string? realVanillaVersion = GetRealVanillaVersion(selectedVersion, minecraftDir);
            if (string.IsNullOrEmpty(realVanillaVersion))
            {
                Status($"无法解析版本 {selectedVersion} 的真实原版对应关系，请确保它是基于标准原版下载的。");
                return false;
            }

            string baseVersion = realVanillaVersion;
            string installerJar = "";

            try
            {
                Progress(0);
                Status($"检测到本地原版 {baseVersion}，正在获取 NeoForge 版本信息...");

                string nfVersion = "";
                string[] mirrorHosts = {
                    "https://maven.neoforged.net",
                    "https://maven.fastmirror.net",
                    "https://neoforged.forgecdn.net"
                };

                string xml = "";
                foreach (var host in mirrorHosts)
                {
                    try
                    {
                        string testUrl = $"{host}/releases/net/neoforged/neoforge/maven-metadata.xml";
                        xml = await _http.GetStringAsync(testUrl);
                        if (!string.IsNullOrEmpty(xml)) break;
                    }
                    catch { /* 当前镜像失败，尝试下一个 */ }
                }

                if (string.IsNullOrEmpty(xml))
                {
                    Status("连接 NeoForge 仓库失败，请检查网络或配置代理。");
                    return false;
                }

                // 解析版本号（兼容 1.21.1 和 26.1）
                string[] parts = baseVersion.Split('.');
                string prefix = "";
                if (parts.Length >= 3 && parts[0] == "1")
                    prefix = $"{parts[1]}.{parts[2]}.";
                else if (parts.Length >= 2 && parts[0] != "1")
                    prefix = $"{parts[0]}.{parts[1]}.0.";

                if (!string.IsNullOrEmpty(prefix))
                {
                    var matches = Regex.Matches(xml, $"<version>({prefix.Replace(".", "\\.")}\\d+[^<]*)</version>");
                    if (matches.Count > 0)
                        nfVersion = matches[^1].Groups[1].Value;
                }

                if (string.IsNullOrEmpty(nfVersion))
                {
                    Status($"未找到适配 {baseVersion} 的 NeoForge 版本");
                    return false;
                }

                string nfVersionName = $"neoforge-{nfVersion}";
                string nfDir = Path.Combine(minecraftDir, "versions", nfVersionName);
                installerJar = Path.Combine(nfDir, "installer.jar");

                // 检查原版 jar
                string baseVersionJarPath = Path.Combine(minecraftDir, "versions", selectedVersion, $"{selectedVersion}.jar");
                if (!File.Exists(baseVersionJarPath))
                    baseVersionJarPath = Path.Combine(minecraftDir, "versions", baseVersion, $"{baseVersion}.jar");
                if (!File.Exists(baseVersionJarPath))
                {
                    Status($"原版 {baseVersion}.jar 缺失，请先重新下载原版游戏。");
                    return false;
                }

                Status("正在下载 NeoForge 官方安装器...");
                Directory.CreateDirectory(nfDir);

                bool downloadSuccess = File.Exists(installerJar) && new FileInfo(installerJar).Length > 1024;
                if (downloadSuccess)
                {
                    Log("检测到本地已有 installer.jar，跳过下载，直接开始安装...\r\n");
                }
                else
                {
                    string[] downloadMirrors = {
                        $"https://neoforged.forgecdn.net/releases/net/neoforged/neoforge/{nfVersion}/neoforge-{nfVersion}-installer.jar",
                        $"https://maven.neoforged.net/releases/net/neoforged/neoforge/{nfVersion}/neoforge-{nfVersion}-installer.jar"
                    };
                    foreach (var url in downloadMirrors)
                    {
                        try
                        {
                            Status($"尝试从 {new Uri(url).Host} 下载...");
                            await _download.DownloadFileWithRetryAsync(url, installerJar);
                            downloadSuccess = true;
                            break;
                        }
                        catch (Exception ex)
                        {
                            Log($"  [镜像失败] {new Uri(url).Host}: {ex.Message}\r\n");
                        }
                    }
                }

                if (!downloadSuccess)
                {
                    Status("下载安装器失败，请检查网络。");
                    return false;
                }

                // 校验安装器大小
                if (!File.Exists(installerJar) || new FileInfo(installerJar).Length < 1024 * 50)
                {
                    Log("[错误] 安装器文件损坏或下载不完整，请检查网络后重试。\r\n");
                    Status("安装器无效，安装中止。");
                    try { File.Delete(installerJar); } catch { }
                    return false;
                }

                string javaExe = SelectedJavaProvider();
                if (string.IsNullOrEmpty(javaExe) || !File.Exists(javaExe))
                {
                    Log("请先在 Java 设置里选择 Java！\r\n");
                    Status("未选择有效 Java，安装中止。");
                    return false;
                }

                Log("正在解析安装器并静默运行安装处理器...\r\n");
                Status("正在解析安装器...");

                string finalJsonPath = Path.Combine(nfDir, $"{nfVersionName}.json");

                var (versionJsonPath, processors, processorLibs) = await ExtractAndPrepareInstaller(
                    installerJar, minecraftDir, baseVersion, nfVersionName);

                // 暴力补全缺失的 neoform 映射文件
                string neoformVersion = "";
                try
                {
                    var vJson = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(versionJsonPath));
                    foreach (var lib in vJson?["libraries"]?.AsArray() ?? new System.Text.Json.Nodes.JsonArray())
                    {
                        string libName = lib?["name"]?.ToString() ?? "";
                        if (libName.StartsWith("net.neoforged:neoform:"))
                        {
                            neoformVersion = libName.Split(':')[2];
                            break;
                        }
                    }
                }
                catch { }

                if (!string.IsNullOrEmpty(neoformVersion))
                {
                    string txtFileName = $"neoform-{neoformVersion}.txt";
                    string targetDir = Path.Combine(minecraftDir, "libraries", "net", "neoforged", "neoform", neoformVersion);
                    string targetFilePath = Path.Combine(targetDir, txtFileName);

                    if (!File.Exists(targetFilePath) || new FileInfo(targetFilePath).Length == 0)
                    {
                        Log($"  [补全] 发现缺失映射文件 {txtFileName}，正在从官方源下载...\r\n");
                        Directory.CreateDirectory(targetDir);

                        string zipUrl = $"https://neoforged.forgecdn.net/releases/net/neoforged/neoform/{neoformVersion}/neoform-{neoformVersion}.zip";
                        string tempZip = Path.Combine(Path.GetTempPath(), $"neoform_{Guid.NewGuid():N}.zip");
                        try
                        {
                            await _download.DownloadFileWithRetryAsync(zipUrl, tempZip);
                            using var zip = ZipFile.OpenRead(tempZip);
                            var entry = zip.GetEntry(txtFileName);
                            if (entry != null)
                            {
                                entry.ExtractToFile(targetFilePath, true);
                                Log($"  [补全] 成功提取映射文件 {txtFileName}\r\n");
                            }
                            else
                                Log($"  [补全失败] 在 zip 包中找不到 {txtFileName}\r\n");
                            File.Delete(tempZip);
                        }
                        catch (Exception ex)
                        {
                            Log($"  [补全失败] 无法下载或解压 neoform 映射文件：{ex.Message}\r\n");
                        }
                    }
                }

                if (versionJsonPath != null && processors != null)
                {
                    await RunProcessors(processors, processorLibs, installerJar, minecraftDir, baseVersion, baseVersionJarPath);
                    Log("[OK] 安装处理器运行完毕。\r\n");
                }

                if (File.Exists(versionJsonPath))
                {
                    File.Copy(versionJsonPath, finalJsonPath, true);
                    Log("[OK] 已生成官方的 NeoForge JSON 配置文件。\r\n");
                }
                else
                {
                    throw new Exception("安装器未生成 version.json，安装失败。");
                }

                // 自定义原版则修正 inheritsFrom
                if (selectedVersion != baseVersion && File.Exists(finalJsonPath))
                {
                    try
                    {
                        var nfNode = System.Text.Json.Nodes.JsonNode.Parse(await File.ReadAllTextAsync(finalJsonPath));
                        if (nfNode != null)
                        {
                            nfNode["inheritsFrom"] = selectedVersion;
                            nfNode["id"] = $"neoforge-{selectedVersion}";
                            await File.WriteAllTextAsync(finalJsonPath, nfNode.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
                        }
                    }
                    catch { }
                }

                Status($"NeoForge {nfVersion} 安装流程结束，请检查版本列表。");
                Progress(100);
                VersionsChanged?.Invoke();
                return true;
            }
            catch (Exception ex)
            {
                Status($"安装失败：{ex.Message}");
                Log($"\r\n[致命错误] {ex.ToString()}\r\n");
                return false;
            }
        }

        // ============================================================
        // 辅助方法
        // ============================================================

        /// <summary>解析用户选择的版本对应的真实原版版本号。</summary>
        private string? GetRealVanillaVersion(string selectedVersion, string minecraftDir)
        {
            // 优先读取版本目录下的 json 里的 inheritsFrom
            string versionJson = Path.Combine(minecraftDir, "versions", selectedVersion, $"{selectedVersion}.json");
            if (File.Exists(versionJson))
            {
                try
                {
                    var node = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(versionJson));
                    string? inherits = node?["inheritsFrom"]?.ToString();
                    if (!string.IsNullOrEmpty(inherits))
                        return inherits;
                }
                catch { }
            }
            // 否则认为选中的就是真实原版
            return selectedVersion;
        }

        /// <summary>解压安装器并准备 processors / 依赖下载任务。</summary>
        private async Task<(string versionJsonPath, List<JsonElement> processors, List<string> processorLibs)> ExtractAndPrepareInstaller(
            string installerJar, string minecraftDir, string baseVersion, string nfVersionName)
        {
            string cacheDir = Path.Combine(minecraftDir, "cache", "installer_data", nfVersionName);
            Directory.CreateDirectory(cacheDir);

            string versionJsonPath = Path.Combine(cacheDir, "version.json");
            List<JsonElement> processors = new();
            List<string> processorLibs = new();

            using var zip = ZipFile.OpenRead(installerJar);

            // 1. 提取 version.json
            var versionEntry = zip.GetEntry("version.json");
            if (versionEntry == null) throw new Exception("安装器缺少 version.json");
            versionEntry.ExtractToFile(versionJsonPath, true);

            // 2. 提取 maven 库
            string libsDir = Path.Combine(minecraftDir, "libraries");
            foreach (var entry in zip.Entries)
            {
                if (entry.FullName.StartsWith("maven/") && !string.IsNullOrEmpty(entry.Name))
                {
                    string relPath = entry.FullName.Substring("maven/".Length).Replace('/', Path.DirectorySeparatorChar);
                    string dest = Path.Combine(libsDir, relPath);
                    if (!File.Exists(dest))
                    {
                        Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                        entry.ExtractToFile(dest, true);
                    }
                }
            }

            // 3. 解析 install_profile.json
            var profileEntry = zip.GetEntry("install_profile.json");
            if (profileEntry == null) throw new Exception("安装器缺少 install_profile.json");

            using var stream = profileEntry.Open();
            using var doc = await JsonDocument.ParseAsync(stream);
            var root = doc.RootElement;

            // 4. 准备依赖下载任务
            var downloadTasks = new List<(string Url, string Path, string Sha1, long Size)>();
            if (root.TryGetProperty("libraries", out var libs))
            {
                foreach (var lib in libs.EnumerateArray())
                {
                    if (!lib.TryGetProperty("downloads", out var dl)) continue;

                    if (dl.TryGetProperty("artifact", out var art))
                    {
                        string url = art.GetProperty("url").GetString() ?? "";
                        string path = art.GetProperty("path").GetString() ?? "";
                        string sha1 = art.TryGetProperty("sha1", out var s) ? s.GetString() ?? "" : "";
                        long size = art.TryGetProperty("size", out var z) ? z.GetInt64() : 0;

                        if (!string.IsNullOrEmpty(url) && url.Contains("maven.neoforged.net"))
                            url = url.Replace("https://maven.neoforged.net", "https://neoforged.forgecdn.net");

                        if (!string.IsNullOrEmpty(url) && !string.IsNullOrEmpty(path))
                            downloadTasks.Add((url, Path.Combine(libsDir, path.Replace('/', Path.DirectorySeparatorChar)), sha1, size));
                    }

                    if (dl.TryGetProperty("classifiers", out var classifiers))
                    {
                        foreach (var classifier in classifiers.EnumerateObject())
                        {
                            string cUrl = classifier.Value.TryGetProperty("url", out var cu) ? cu.GetString() ?? "" : "";
                            string cPath = classifier.Value.TryGetProperty("path", out var cp) ? cp.GetString() ?? "" : "";
                            string cSha1 = classifier.Value.TryGetProperty("sha1", out var cs) ? cs.GetString() ?? "" : "";
                            long cSize = classifier.Value.TryGetProperty("size", out var cz) ? cz.GetInt64() : 0;

                            if (string.IsNullOrEmpty(cPath)) continue;
                            cPath = cPath.Replace('/', Path.DirectorySeparatorChar).Replace('\\', Path.DirectorySeparatorChar);
                            string localFilePath = Path.Combine(libsDir, cPath);

                            if (!string.IsNullOrEmpty(cUrl))
                            {
                                int idx = cUrl.IndexOf("net/neoforged/");
                                if (idx != -1 && cUrl.EndsWith(".txt"))
                                {
                                    string relPath = cUrl.Substring(idx);
                                    cUrl = $"https://neoforged.forgecdn.net/releases/{relPath}";
                                }
                                else if (cUrl.Contains("maven.neoforged.net"))
                                {
                                    cUrl = cUrl.Replace("https://maven.neoforged.net", "https://neoforged.forgecdn.net");
                                }
                            }

                            if (!string.IsNullOrEmpty(cUrl))
                                downloadTasks.Add((cUrl, localFilePath, cSha1, cSize));
                        }
                    }
                }
            }

            // 5. 下载依赖
            if (downloadTasks.Count > 0)
            {
                Log($"  下载安装器依赖（共 {downloadTasks.Count} 个）...\r\n");
                await _download.DownloadAllAsync(downloadTasks, "下载安装器依赖");
            }

            // 6. 提取 processors
            if (root.TryGetProperty("processors", out var procs))
            {
                foreach (var p in procs.EnumerateArray())
                    processors.Add(p.Clone());
            }

            return (versionJsonPath, processors, processorLibs);
        }

        /// <summary>依次运行安装器里的 processor。</summary>
        private async Task RunProcessors(List<JsonElement> processors, List<string> processorLibs,
            string installerJar, string minecraftDir, string baseVersion, string clientJarPath)
        {
            if (processors.Count == 0) return;

            string javaExe = SelectedJavaProvider();
            if (string.IsNullOrEmpty(javaExe) || !File.Exists(javaExe))
                throw new Exception("运行安装器需要 Java，请先在「Java 设置」里选择一个有效的 Java。");

            string libsDir = Path.Combine(minecraftDir, "libraries");
            string clientJar = clientJarPath;
            string tempDir = Path.Combine(minecraftDir, "cache", "installer_data", Path.GetFileNameWithoutExtension(installerJar));
            Directory.CreateDirectory(tempDir);

            var dataDict = new Dictionary<string, string>();
            using (var zip = ZipFile.OpenRead(installerJar))
            {
                var profileEntry = zip.GetEntry("install_profile.json");
                if (profileEntry != null)
                {
                    using var stream = profileEntry.Open();
                    using var doc = await JsonDocument.ParseAsync(stream);
                    if (doc.RootElement.TryGetProperty("data", out var data))
                    {
                        foreach (var prop in data.EnumerateObject())
                        {
                            string val = "";
                            if (prop.Value.TryGetProperty("client", out var clientProp))
                                val = clientProp.GetString() ?? "";
                            else if (prop.Value.TryGetProperty("server", out var serverProp))
                                val = serverProp.GetString() ?? "";
                            else
                                continue;

                            if (val.StartsWith("[") && val.EndsWith("]"))
                            {
                                string relPath = val.Substring(1, val.Length - 2).Replace(':', '/');
                                var parts = relPath.Split('/');
                                if (parts.Length >= 3)
                                {
                                    string group = parts[0].Replace('.', '/');
                                    string artifact = parts[1];
                                    string version = parts[2];
                                    string ext = parts.Length > 3 && parts[3].Contains('@') ? parts[3].Split('@')[1] : "jar";
                                    string filename = $"{artifact}-{version}.{ext}";
                                    dataDict[prop.Name] = Path.Combine(libsDir, group, artifact, version, filename);
                                }
                            }
                            else if (val.StartsWith("'") && val.EndsWith("'"))
                            {
                                dataDict[prop.Name] = val.Substring(1, val.Length - 2);
                            }
                            else if (val.StartsWith("/"))
                            {
                                string dest = Path.Combine(tempDir, val.TrimStart('/').Replace('/', Path.DirectorySeparatorChar));
                                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                                var entry = zip.GetEntry(val.TrimStart('/'));
                                if (entry != null) entry.ExtractToFile(dest, true);
                                dataDict[prop.Name] = dest;
                            }
                            else
                            {
                                dataDict[prop.Name] = val;
                            }
                        }
                    }
                }
            }

            dataDict["SIDE"] = "client";
            dataDict["MINECRAFT_JAR"] = clientJar;
            dataDict["MINECRAFT_VERSION"] = baseVersion;
            dataDict["ROOT"] = minecraftDir;
            dataDict["INSTALLER"] = installerJar;
            dataDict["LIBRARY_DIR"] = libsDir;

            int idx = 0;
            foreach (var p in processors)
            {
                idx++;
                bool isClient = true;
                if (p.TryGetProperty("sides", out var sides))
                {
                    isClient = sides.EnumerateArray().Any(s => s.GetString() == "client");
                }
                if (!isClient) continue;

                string jar = p.GetProperty("jar").GetString() ?? "";
                string jarPath = GetMavenLocalPath(jar, libsDir);
                var classpath = new List<string> { jarPath };

                if (p.TryGetProperty("classpath", out var cp))
                {
                    foreach (var c in cp.EnumerateArray())
                        classpath.Add(GetMavenLocalPath(c.GetString() ?? "", libsDir));
                }

                var args = new List<string>();
                if (p.TryGetProperty("args", out var argsElem))
                {
                    foreach (var a in argsElem.EnumerateArray())
                    {
                        string arg = a.GetString() ?? "";
                        if (arg.StartsWith("[") && arg.EndsWith("]"))
                            arg = GetMavenLocalPath(arg.Substring(1, arg.Length - 2), libsDir);
                        else
                            arg = Regex.Replace(arg, @"\{([^}]+)\}",
                                m => dataDict.TryGetValue(m.Groups[1].Value, out var v) ? v : m.Value);
                        args.Add(arg);
                    }
                }

                string mainClass = GetMainClassFromJar(jarPath);
                string cpStr = string.Join(";", classpath);

                var psi = new ProcessStartInfo
                {
                    FileName = javaExe,
                    WorkingDirectory = minecraftDir,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                };

                psi.ArgumentList.Add("-cp");
                psi.ArgumentList.Add(cpStr);
                psi.ArgumentList.Add(mainClass);
                foreach (var a in args) psi.ArgumentList.Add(a);

                Log($"  运行 Processor {idx}/{processors.Count}: {Path.GetFileName(jarPath)}\r\n");

                using var proc = Process.Start(psi);
                if (proc != null)
                {
                    var stdoutTask = proc.StandardOutput.ReadToEndAsync();
                    var stderrTask = proc.StandardError.ReadToEndAsync();
                    await proc.WaitForExitAsync();
                    string stdout = await stdoutTask;
                    string stderr = await stderrTask;

                    if (proc.ExitCode != 0)
                    {
                        Log($"[失败] Processor 运行失败，退出代码：{proc.ExitCode}\r\n");
                        if (!string.IsNullOrEmpty(stdout)) Log(stdout + "\r\n");
                        if (!string.IsNullOrEmpty(stderr)) Log(stderr + "\r\n");
                        throw new Exception("Processor 运行失败，请查看日志。");
                    }
                }
            }

            try { Directory.Delete(tempDir, true); } catch { }
        }

        private string GetMavenLocalPath(string maven, string libsDir)
        {
            if (string.IsNullOrEmpty(maven)) return maven;

            string ext = "jar";
            if (maven.Contains("@"))
            {
                var exts = maven.Split('@');
                maven = exts[0];
                ext = exts[1];
            }

            var parts = maven.Split(':');
            if (parts.Length < 3) return maven;

            string group = parts[0].Replace('.', '/');
            string artifact = parts[1];
            string version = parts[2];

            string classifier = "";
            if (parts.Length > 3)
            {
                classifier = "-" + parts[3];
                if (classifier.Contains("@"))
                {
                    var subExts = parts[3].Split('@');
                    classifier = "-" + subExts[0];
                    ext = subExts[1];
                }
            }

            string filename = $"{artifact}-{version}{classifier}.{ext}";
            return Path.Combine(libsDir, group, artifact, version, filename);
        }

        private string GetMainClassFromJar(string jarPath)
        {
            using var zip = ZipFile.OpenRead(jarPath);
            var entry = zip.GetEntry("META-INF/MANIFEST.MF");
            if (entry == null) return "";
            using var reader = new StreamReader(entry.Open());
            string content = reader.ReadToEnd();
            var match = Regex.Match(content, @"Main-Class:\s*([^\r\n]+)");
            return match.Success ? match.Groups[1].Value.Trim() : "";
        }
    }
}
