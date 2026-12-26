extern alias ForgeLib;
extern alias NeoForgeLib;

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using CmlLib.Core;
using CmlLib.Core.Installers;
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
        private readonly MinecraftLauncher _launcher; // 【修改】使用 Launcher

        // UI 回调（由 View 注入，或经 LauncherContext 转发）
        public Action<string> Log { get; set; } = _ => { };
        public Action<int> Progress { get; set; } = _ => { };
        public Action<string> Status { get; set; } = _ => { };

        public event Action? VersionsChanged;
        public Func<string> SelectedJavaProvider { get; set; } = () => "";

        public ModLoaderInstaller(HttpClient http, PathManager paths, DownloadService download)
        {
            _http = http;
            _paths = paths;
            _download = download;

            // 【修改】初始化 CmlLib 的 Launcher
            var minecraftPath = new MinecraftPath(MinecraftDir);
            _launcher = new MinecraftLauncher(minecraftPath);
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
            
            string? realVanillaVersion = GetRealVanillaVersion(selectedVersion, MinecraftDir);
            if (string.IsNullOrEmpty(realVanillaVersion))
            {
                Status($"无法解析版本 {selectedVersion} 的真实原版对应关系。");
                return false;
            }

            string baseVersion = realVanillaVersion;
            string vanillaJsonPath = Path.Combine(MinecraftDir, "versions", baseVersion, $"{baseVersion}.json");
            string vanillaJarPath = Path.Combine(MinecraftDir, "versions", baseVersion, $"{baseVersion}.jar");

            try
            {
                // 【核心修复】自动下载缺失的原版文件（使用启动器自己的 DownloadService）
                if (!File.Exists(vanillaJsonPath) || !File.Exists(vanillaJarPath))
                {
                    Status($"本地缺少原版 {baseVersion}，正在自动下载游戏本体...");
                    
                    // 1. 从官方获取原版下载地址
                    string manifestJson = await _http.GetStringAsync("https://launchermeta.mojang.com/mc/game/version_manifest.json");
                    var manifest = JsonSerializer.Deserialize<VersionManifest>(manifestJson);
                    var versionEntry = manifest?.versions?.FirstOrDefault(v => v.id == baseVersion);
                    
                    if (versionEntry == null)
                    {
                        Status($"未找到原版 {baseVersion} 的下载信息");
                        return false;
                    }

                    string versionJsonText = await _http.GetStringAsync(versionEntry.url);
                    var versionJson = JsonSerializer.Deserialize<VersionJson>(versionJsonText);

                    // 2. 确保文件夹存在并下载 client.jar
                    Directory.CreateDirectory(Path.GetDirectoryName(vanillaJsonPath)!);
                    var jarUrl = versionJson?.downloads?.client?.url;
                    if (!string.IsNullOrEmpty(jarUrl))
                    {
                        Status($"正在下载原版 {baseVersion}.jar...");
                        // 注意：这里直接用你之前的 DownloadService
                        await _download.DownloadFileSmartAsync(
                            jarUrl, vanillaJarPath,
                            versionJson?.downloads?.client?.sha1,
                            versionJson?.downloads?.client?.size ?? 0);
                    }
                    else
                    {
                        throw new Exception("无法获取 client.jar 的下载地址");
                    }

                    // 3. 保存原版 JSON
                    await File.WriteAllTextAsync(vanillaJsonPath, versionJsonText);
                    
                    // 4. 顺便用你的服务把原版的 Libraries 和 Assets 补齐
                    Status($"正在下载原版 {baseVersion} 的 Libraries...");
                    await _download.DownloadMissingLibrariesAsync(vanillaJsonPath, MinecraftDir, new LaunchService(Log));
                    
                    Status($"正在下载原版 {baseVersion} 的 Assets...");
                    await _download.DownloadAssetsAsync(vanillaJsonPath, MinecraftDir);
                    
                    Log($"[原版] {baseVersion} 下载完成！\r\n");
                }

                Progress(0);
                Status($"正在获取 {loaderDisplay} 版本信息...");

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

                // 读取刚才确保下载好的原版 JSON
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
                string versionDir = Path.Combine(MinecraftDir, "versions", finalVersionName);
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
                /// <summary>
        /// 确保指定原版版本的 jar 和 json 在本地存在；缺失则自动下载。
        /// </summary>
        private async Task EnsureVanillaInstalledAsync(string baseVersion)
        {
            string vanillaJsonPath = Path.Combine(MinecraftDir, "versions", baseVersion, $"{baseVersion}.json");
            string vanillaJarPath = Path.Combine(MinecraftDir, "versions", baseVersion, $"{baseVersion}.jar");

            if (File.Exists(vanillaJsonPath) && File.Exists(vanillaJarPath))
                return; // 本地已有，直接装

            Status($"本地缺少原版 {baseVersion}，正在自动下载游戏本体...");

            string manifestJson = await _http.GetStringAsync("https://launchermeta.mojang.com/mc/game/version_manifest.json");
            var manifest = JsonSerializer.Deserialize<VersionManifest>(manifestJson,
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            var versionEntry = manifest?.versions?.FirstOrDefault(v => v.id == baseVersion);

            if (versionEntry == null)
                throw new Exception($"未找到原版 {baseVersion} 的下载信息");

            string versionJsonText = await _http.GetStringAsync(versionEntry.url);
            var versionJson = JsonSerializer.Deserialize<VersionJson>(versionJsonText,
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true });

            Directory.CreateDirectory(Path.GetDirectoryName(vanillaJsonPath)!);

            var jarUrl = versionJson?.downloads?.client?.url;
            if (string.IsNullOrEmpty(jarUrl))
                throw new Exception("无法获取 client.jar 的下载地址");

            Status($"正在下载原版 {baseVersion}.jar...");
            await _download.DownloadFileSmartAsync(
                jarUrl, vanillaJarPath,
                versionJson?.downloads?.client?.sha1,
                versionJson?.downloads?.client?.size ?? 0);

            await File.WriteAllTextAsync(vanillaJsonPath, versionJsonText);

            Status($"正在下载原版 {baseVersion} 的 Libraries...");
            await _download.DownloadMissingLibrariesAsync(vanillaJsonPath, MinecraftDir, new LaunchService(Log));

            Status($"正在下载原版 {baseVersion} 的 Assets...");
            await _download.DownloadAssetsAsync(vanillaJsonPath, MinecraftDir);

            Log($"[原版] {baseVersion} 下载完成！\r\n");
        }
        public async Task<bool> InstallNeoForgeAsync(string selectedVersion)
        {
            selectedVersion = selectedVersion.Trim();
            string? baseVersion = GetRealVanillaVersion(selectedVersion, MinecraftDir);
            if (string.IsNullOrEmpty(baseVersion)) baseVersion = selectedVersion;

            try
            {
                Progress(0);
                Status($"正在准备安装 NeoForge (基于 {baseVersion})...");
                await EnsureVanillaInstalledAsync(baseVersion);

                // 1. 从 CDN 拉 maven-metadata.xml，解析出适配的 NeoForge 版本
                string metadataUrl = "https://neoforged.forgecdn.net/releases/net/neoforged/neoforge/maven-metadata.xml";
                Status("正在从 CDN 获取 NeoForge 版本列表...");
                string metadataXml = await _http.GetStringAsync(metadataUrl);

                // baseVersion 例如 "1.21.11" → 前缀 "21.11."
                string mcShort = baseVersion.StartsWith("1.") ? baseVersion.Substring(2) : baseVersion;
                var matches = Regex.Matches(metadataXml, @"<version>([^<]+)</version>");
                string? nfVersion = matches
                    .Select(m => m.Groups[1].Value)
                    .Where(v => v.StartsWith(mcShort + "."))
                    .OrderByDescending(v => v, StringComparer.OrdinalIgnoreCase)
                    .FirstOrDefault();

                if (string.IsNullOrEmpty(nfVersion))
                {
                    Status($"未找到适配 MC {baseVersion} 的 NeoForge 版本");
                    return false;
                }

                Log($"[NeoForge] 选中版本: {nfVersion}\r\n");

                // 2. 从 CDN 下载 installer jar
                string cdnBase = "https://neoforged.forgecdn.net/releases/net/neoforged/neoforge";
                string installerUrl = $"{cdnBase}/{nfVersion}/neoforge-{nfVersion}-installer.jar";
                string installerJarPath = Path.Combine(MinecraftDir, "cache", "installer_data", $"neoforge-{nfVersion}-installer.jar");
                Directory.CreateDirectory(Path.GetDirectoryName(installerJarPath)!);

                Status($"正在下载 NeoForge {nfVersion} 安装器...");
                Log($"[NeoForge] 下载: {installerUrl}\r\n");
                await _download.DownloadFileSmartAsync(installerUrl, installerJarPath);

                // 3. 解压 installer 并准备 processors
                string clientJarPath = Path.Combine(MinecraftDir, "versions", baseVersion, $"{baseVersion}.jar");
                var (versionJsonPath, processors, processorLibs) =
                    await ExtractAndPrepareInstaller(installerJarPath, MinecraftDir, baseVersion, nfVersion);

                // 4. 运行 processors
                await RunProcessors(processors, processorLibs, installerJarPath, MinecraftDir, baseVersion, clientJarPath);
                // 手动给 minecraft-client-patched jar 补 Minecraft-Dists 属性
                string patchedJar = Path.Combine(MinecraftDir, "libraries", "net", "neoforged", "minecraft-client-patched", nfVersion, $"minecraft-client-patched-{nfVersion}.jar");
                if (File.Exists(patchedJar))
                {
                    try
                    {
                        using var zip = ZipFile.Open(patchedJar, ZipArchiveMode.Update);
                        var manifestEntry = zip.GetEntry("META-INF/MANIFEST.MF");
                        if (manifestEntry != null)
                        {
                            string manifestContent;
                            using (var reader = new StreamReader(manifestEntry.Open()))
                                manifestContent = reader.ReadToEnd();

                            if (!manifestContent.Contains("Minecraft-Dists"))
                            {
                                manifestEntry.Delete();
                                var newEntry = zip.CreateEntry("META-INF/MANIFEST.MF");
                                using var writer = new StreamWriter(newEntry.Open());
                                writer.Write(manifestContent.TrimEnd() + "\r\nMinecraft-Dists: client server\r\n");
                                Log("[NeoForge] 已手动注入 Minecraft-Dists 属性\r\n");
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        Log($"[NeoForge] 注入 Minecraft-Dists 失败: {ex.Message}\r\n");
                    }
                }
                // 5. 把 version.json 放到 versions/neoforge-{nfVersion}/
                string finalVersionName = $"neoforge-{nfVersion}";
                string versionDir = Path.Combine(MinecraftDir, "versions", finalVersionName);
                Directory.CreateDirectory(versionDir);
                string targetJsonPath = Path.Combine(versionDir, $"{finalVersionName}.json");

                string versionJsonText = await File.ReadAllTextAsync(versionJsonPath);
                var versionNode = System.Text.Json.Nodes.JsonNode.Parse(versionJsonText);
                if (versionNode != null)
                {
                    versionNode["id"] = finalVersionName;
                    versionJsonText = versionNode.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
                }
                await File.WriteAllTextAsync(targetJsonPath, versionJsonText);

                Status($"NeoForge 安装成功！版本号：{finalVersionName}");
                Log($"[NeoForge] 成功安装: {finalVersionName}\r\n");
                Progress(100);
                VersionsChanged?.Invoke();
                return true;
            }
            catch (OperationCanceledException)
            {
                Status("NeoForge 安装已取消。");
                Log("[NeoForge] 用户取消了安装。\r\n");
                return false;
            }
            catch (Exception ex)
            {
                Status($"安装 NeoForge 失败：{ex.Message}");
                Log($"\r\n[NeoForge 致命错误] {ex}\r\n");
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
        public async Task<bool> InstallForgeAsync(string selectedVersion)
        {
            selectedVersion = selectedVersion.Trim();
            string? baseVersion = GetRealVanillaVersion(selectedVersion, MinecraftDir);
            if (string.IsNullOrEmpty(baseVersion)) baseVersion = selectedVersion;

            try
            {
                Progress(0);
                Status($"正在准备安装 Forge (基于 {baseVersion})...");
                await EnsureVanillaInstalledAsync(baseVersion);

                var installer = new ForgeLib::CmlLib.Core.Installer.Forge.ForgeInstaller(_launcher);

                var cts = _download.GetGlobalToken();

                var options = new ForgeLib::CmlLib.Core.Installer.Forge.ForgeInstallOptions
                {
                    CancellationToken = cts,
                    FileProgress = new Progress<InstallerProgressChangedEventArgs>(e =>
                    {
                        if (e.TotalTasks > 0)
                            Progress((int)(e.ProgressedTasks * 100.0 / e.TotalTasks));
                        Status($"正在处理: {e.Name}");
                    })
                };

                string installedVersionName = await installer.Install(baseVersion, options);

                Status($"Forge 安装成功！版本号：{installedVersionName}");
                Log($"[Forge] 成功安装: {installedVersionName}\r\n");
                Progress(100);
                VersionsChanged?.Invoke();
                return true;
            }
            catch (OperationCanceledException)
            {
                Status("Forge 安装已取消。");
                Log("[Forge] 用户取消了安装。\r\n");
                return false;
            }
            catch (Exception ex)
            {
                Status($"安装 Forge 失败：{ex.Message}");
                Log($"\r\n[Forge 致命错误] {ex}\r\n");
                return false;
            }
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
                        if (!string.IsNullOrEmpty(url) && url.Contains("maven.minecraftforge.net"))
                            url = url.Replace("https://maven.minecraftforge.net", "https://maven.minecraftforge.net");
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
        /// <summary>
        /// 把发往 maven.neoforged.net 的请求重定向到 neoforged.forgecdn.net。
        /// </summary>
        public class NeoForgeCdnRedirectHandler : DelegatingHandler
        {
            public NeoForgeCdnRedirectHandler() : base(new HttpClientHandler()) { }

            protected override Task<HttpResponseMessage> SendAsync(
                HttpRequestMessage request, CancellationToken cancellationToken)
            { 
                if (request.RequestUri != null &&
                    request.RequestUri.Host.Equals("maven.neoforged.net", StringComparison.OrdinalIgnoreCase))
                {
                    var builder = new UriBuilder(request.RequestUri)
                    {
                        Host = "neoforged.forgecdn.net"
                    };
                    request.RequestUri = builder.Uri;
                }
                return base.SendAsync(request, cancellationToken);
            }
        }
    }
}
