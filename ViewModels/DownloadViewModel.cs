using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfJavaLauncher.Services;

namespace WpfJavaLauncher.ViewModels
{
    public class VersionDisplayItem
    {
        public string Id { get; set; } = "";
        public string ReleaseTime { get; set; } = "";
        public string Type { get; set; } = "";
    }

    public partial class DownloadViewModel : ViewModelBase
    {
        private readonly LauncherContext _ctx;
        private readonly IDialogService _dialogService;

        public ObservableCollection<VersionDisplayItem> ReleaseVersions { get; } = new();
        public ObservableCollection<VersionDisplayItem> SnapshotVersions { get; } = new();
        public ObservableCollection<VersionDisplayItem> OldVersions { get; } = new();

        private readonly List<VersionDisplayItem> _allVersions = new();

        public event Action? RequestPickModpack;

        [ObservableProperty]
        private string latestReleaseVersion = "加载中…";

        [ObservableProperty]
        private string latestReleaseTime = "最新正式版";

        [ObservableProperty]
        private string latestSnapshotVersion = "加载中…";

        [ObservableProperty]
        private string latestSnapshotTime = "最新预览版";

        [ObservableProperty]
        private string selectedVersionText = "当前选择：未选择版本";

        [ObservableProperty]
        private string downloadStatus = "准备就绪";

        [ObservableProperty]
        private double downloadProgress;

        [ObservableProperty]
        private bool isDownloading;

        [ObservableProperty]
        private bool isBusy;

        [ObservableProperty]
        private string downloadButtonText = "下载原版";

        [ObservableProperty]
        private Visibility cancelButtonVisibility = Visibility.Collapsed;

        [ObservableProperty]
        private string threadCount;

        [ObservableProperty]
        private string customVersionName = "";

        [ObservableProperty]
        private string downloadSource = "bmclapi";

        [ObservableProperty]
        private Brush latestReleaseBackground = Brushes.Transparent;

        [ObservableProperty]
        private Brush latestSnapshotBackground = Brushes.Transparent;

        [ObservableProperty]
        private Visibility oldExpanderVisibility = Visibility.Visible;

        [ObservableProperty]
        private Visibility snapshotExpanderVisibility = Visibility.Visible;

        private string _selectedVersion = "";
        private bool _versionsLoaded;
        private int _downloadThreads = 16;

        public DownloadViewModel(LauncherContext ctx, IDialogService dialogService)
        {
            _ctx = ctx;
            _dialogService = dialogService;

            ThreadCount = _ctx.DownloadService.DownloadThreads.ToString();

            string savedSource = _ctx.Settings.DownloadSource;
            if (!string.IsNullOrEmpty(savedSource))
            {
                DownloadSource = savedSource;
                _ctx.DownloadService.DownloadSource = savedSource;
            }

            _ctx.CancelAllRequested += OnCancelAllRequested;
        }

        public async Task OnLoadedAsync()
        {
            if (_versionsLoaded) return;
            _versionsLoaded = true;
            await LoadVersionsAsync();
        }

        private void OnCancelAllRequested()
        {
            Application.Current?.Dispatcher.Invoke(() =>
            {
                if (IsDownloading)
                {
                    DownloadStatus = "❌ 下载已被悬浮球取消。";
                    IsDownloading = false;
                    _ctx.IsDownloading = false;
                    _ctx.HasActiveDownload = false;
                    DownloadButtonText = "下载原版";
                    SetBusy(false);
                    CancelButtonVisibility = Visibility.Collapsed;
                }
            });
        }

        private void AppendLog(string msg) => _ctx.LogCallback(msg);

        public void SetDownloadProgress(int value)
        {
            Application.Current?.Dispatcher.BeginInvoke(() =>
            {
                DownloadProgress = value;
                _ctx.GlobalDownloadProgress = value;
            });
        }

        public void SetDownloadStatus(string text)
        {
            Application.Current?.Dispatcher.BeginInvoke(() => DownloadStatus = text);
        }

        private void SetBusy(bool busy)
        {
            IsBusy = busy;
            IsDownloading = busy;
            _ctx.IsDownloading = busy;
        }
        public bool IsNotBusy => !IsBusy;

        partial void OnIsBusyChanged(bool value)
        {
            OnPropertyChanged(nameof(IsNotBusy));
        }
        partial void OnDownloadSourceChanged(string value)
        {
            if (string.IsNullOrEmpty(value)) return;
            _ctx.DownloadService.DownloadSource = value;
            _ctx.Settings.DownloadSource = value;
            _ctx.SaveSettings();
            AppendLog($"[提示] 下载源已切换为：{(value == "bmclapi" ? "国内镜像" : "官方直连")}\r\n");
        }

        [RelayCommand]
        private async Task RefreshVersionsAsync()
        {
            await LoadVersionsAsync();
        }

        private async Task LoadVersionsAsync()
        {
            try
            {
                SetDownloadStatus("正在获取版本列表...");
                const string manifestUrl = "https://launchermeta.mojang.com/mc/game/version_manifest.json";
                var token = _ctx.DownloadService.GetGlobalToken();
                var manifestJson = await _ctx.HttpClient.GetStringAsync(manifestUrl, token);
                var manifest = JsonSerializer.Deserialize<VersionManifest>(manifestJson,
                    new JsonSerializerOptions { PropertyNameCaseInsensitive = true });

                if (manifest?.versions == null)
                {
                    SetDownloadStatus("获取版本列表失败：返回数据为空。");
                    return;
                }

                _allVersions.Clear();
                ReleaseVersions.Clear();
                SnapshotVersions.Clear();
                OldVersions.Clear();

                int releaseCount = 0, snapshotCount = 0, oldCount = 0;
                foreach (var v in manifest.versions)
                {
                    var item = new VersionDisplayItem
                    {
                        Id = v.id,
                        ReleaseTime = v.releaseTime == default ? "" : v.releaseTime.ToString("yyyy/MM/dd HH:mm"),
                        Type = v.type
                    };
                    _allVersions.Add(item);

                    if (v.type == "release") { ReleaseVersions.Add(item); releaseCount++; }
                    else if (v.type == "snapshot") { SnapshotVersions.Add(item); snapshotCount++; }
                    else { OldVersions.Add(item); oldCount++; }
                }

                OldExpanderVisibility = oldCount > 0 ? Visibility.Visible : Visibility.Collapsed;
                SnapshotExpanderVisibility = snapshotCount > 0 ? Visibility.Visible : Visibility.Collapsed;

                var latestRelease = _allVersions.FirstOrDefault(x => x.Type == "release");
                if (latestRelease != null)
                {
                    LatestReleaseVersion = latestRelease.Id;
                    LatestReleaseTime = $"最新正式版 · {latestRelease.ReleaseTime}";
                }

                var latestSnapshot = _allVersions.FirstOrDefault(x => x.Type == "snapshot");
                if (latestSnapshot != null)
                {
                    LatestSnapshotVersion = latestSnapshot.Id;
                    LatestSnapshotTime = $"最新预览版 · {latestSnapshot.ReleaseTime}";
                }

                if (string.IsNullOrEmpty(_selectedVersion) && latestRelease != null)
                    SelectVersion(latestRelease.Id);

                SetDownloadStatus($"成功获取 {_allVersions.Count} 个版本（正式版 {releaseCount}、预览版 {snapshotCount}、远古版 {oldCount}）。");
            }
            catch (Exception ex)
            {
                LatestReleaseVersion = "获取失败";
                LatestReleaseTime = "检查网络后点右上角刷新重试";
                LatestSnapshotVersion = "获取失败";
                LatestSnapshotTime = "检查网络后点右上角刷新重试";
                SetDownloadStatus($"获取版本失败：{ex.Message}（可点右上角「刷新」重试）");
            }
        }

        public void SelectVersion(string versionId)
        {
            _selectedVersion = versionId;
            SelectedVersionText = $"当前选择：{versionId}";

            var highlight = new SolidColorBrush(Color.FromRgb(0xE5, 0xF0, 0xFF));
            LatestReleaseBackground = LatestReleaseVersion == versionId ? highlight : Brushes.Transparent;
            LatestSnapshotBackground = LatestSnapshotVersion == versionId ? highlight : Brushes.Transparent;
        }

        [RelayCommand]
        private void SelectLatestRelease()
        {
            if (!string.IsNullOrEmpty(LatestReleaseVersion) && LatestReleaseVersion != "加载中…" && LatestReleaseVersion != "获取失败")
                SelectVersion(LatestReleaseVersion);
        }

        [RelayCommand]
        private void SelectLatestSnapshot()
        {
            if (!string.IsNullOrEmpty(LatestSnapshotVersion) && LatestSnapshotVersion != "加载中…" && LatestSnapshotVersion != "获取失败")
                SelectVersion(LatestSnapshotVersion);
        }

        [RelayCommand]
        private async Task DownloadVanillaAsync()
        {
            if (IsDownloading) return;

            if (_ctx.IsLaunching)
            {
                SetDownloadStatus("游戏正在启动中，请稍后再下载。");
                return;
            }

            try
            {
                if (!int.TryParse(ThreadCount, out _downloadThreads) || _downloadThreads <= 0)
                    _downloadThreads = _ctx.DownloadService.DownloadThreads;
                _ctx.DownloadService.DownloadThreads = _downloadThreads;

                SetBusy(true);
                DownloadButtonText = "正在下载...";
                DownloadProgress = 0;
                CancelButtonVisibility = Visibility.Visible;

                _ctx.DownloadService.ResetCancellation();
                _ctx.HasActiveDownload = true;
                _ctx.CurrentDownloadTaskName = "Minecraft 下载";

                await DownloadMinecraftAsync();
            }
            catch (OperationCanceledException)
            {
                SetDownloadStatus("❌ 下载已取消。");
            }
            catch (Exception ex)
            {
                SetDownloadStatus($"下载失败：{ex.Message}");
            }
            finally
            {
                DownloadButtonText = "下载原版";
                SetBusy(false);
                _ctx.HasActiveDownload = false;
                CancelButtonVisibility = Visibility.Collapsed;
            }
        }

        [RelayCommand]
        private void CancelDownload()
        {
            _ctx.DownloadService.CancelAndCleanupAllDownloads();
            SetDownloadStatus("正在取消下载并清理残留...");
            IsDownloading = false;
            _ctx.IsDownloading = false;
        }

        private async Task DownloadMinecraftAsync()
        {
            string originalVersion = _selectedVersion;
            if (string.IsNullOrEmpty(originalVersion))
            {
                SetDownloadStatus("请先在上方列表或最新版本卡片中选择一个版本。");
                return;
            }

            string customName = (CustomVersionName ?? "").Trim();
            string finalVersionName = string.IsNullOrEmpty(customName) ? originalVersion : customName;

            if (finalVersionName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            {
                SetDownloadStatus("自定义版本名包含非法字符（如 : * ? \" < > | 等），请修改。");
                return;
            }

            const string manifestUrl = "https://launchermeta.mojang.com/mc/game/version_manifest.json";

            SetDownloadProgress(0);
            SetDownloadStatus("正在获取版本清单...");

            var token = _ctx.DownloadService.GetGlobalToken();
            var manifestJson = await _ctx.HttpClient.GetStringAsync(manifestUrl, token);
            var manifest = JsonSerializer.Deserialize<VersionManifest>(manifestJson,
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true });

            var entry = manifest?.versions?.FirstOrDefault(v => v.id == originalVersion);
            if (entry == null)
            {
                SetDownloadStatus($"未找到版本 {originalVersion}");
                return;
            }

            SetDownloadStatus("正在获取版本信息...");
            var versionJsonText = await _ctx.HttpClient.GetStringAsync(entry.url, token);
            var versionJson = JsonSerializer.Deserialize<VersionJson>(versionJsonText,
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true });

            var jarUrl = versionJson?.downloads?.client?.url;
            if (string.IsNullOrEmpty(jarUrl))
            {
                SetDownloadStatus("未找到 client.jar 下载地址");
                return;
            }

            SetDownloadStatus($"正在下载 {finalVersionName} 游戏文件...");
            var saveDir = Path.Combine(Path.GetDirectoryName(Environment.ProcessPath)!, ".minecraft", "versions", finalVersionName);
            Directory.CreateDirectory(saveDir);
            var savePath = Path.Combine(saveDir, $"{finalVersionName}.jar");

            await _ctx.DownloadService.DownloadFileSmartAsync(
                jarUrl, savePath,
                versionJson?.downloads?.client?.sha1,
                versionJson?.downloads?.client?.size ?? 0,
                null,
                token);
            SetDownloadProgress(100);

            if (finalVersionName != originalVersion)
            {
                var jsonNode = System.Text.Json.Nodes.JsonNode.Parse(versionJsonText);
                if (jsonNode != null)
                {
                    jsonNode["id"] = finalVersionName;
                    jsonNode.AsObject().Remove("jar");
                    jsonNode["custom_origin_version"] = originalVersion;
                    versionJsonText = jsonNode.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
                }
            }

            token.ThrowIfCancellationRequested();

            string jsonPath = Path.Combine(saveDir, $"{finalVersionName}.json");
            File.WriteAllText(jsonPath, versionJsonText);

            string minecraftDir = Path.Combine(Path.GetDirectoryName(Environment.ProcessPath)!, ".minecraft");

            SetDownloadStatus($"正在下载 {finalVersionName} 的 libraries...");
            await _ctx.DownloadService.DownloadMissingLibrariesAsync(jsonPath, minecraftDir, _ctx.LaunchService);

            SetDownloadStatus($"正在下载 {finalVersionName} 的 Assets 资源...");
            await _ctx.DownloadService.DownloadAssetsAsync(jsonPath, minecraftDir);

            token.ThrowIfCancellationRequested();

            SetDownloadStatus($"下载完成！文件已保存到：{savePath}");
            _ctx.NotifyVersionsChanged();
        }

        [RelayCommand]
        private async Task InstallFabricAsync()
        {
            if (IsDownloading) return;

            string? selectedVersion = _selectedVersion;
            if (string.IsNullOrEmpty(selectedVersion))
            {
                _dialogService.ShowInfo("请先在上方列表中选择一个原版版本！", "提示");
                return;
            }

            SetBusy(true);
            try
            {
                _ctx.HasActiveDownload = true;
                _ctx.GlobalDownloadProgress = 0;
                _ctx.CurrentDownloadTaskName = $"Fabric {selectedVersion}";

                bool ok = await _ctx.ModLoaderInstaller.InstallFabricAsync(selectedVersion);
                if (ok)
                {
                    _ctx.NotifyVersionsChanged();
                    _dialogService.ShowInfo("Fabric 已成功安装到版本列表！\n请前往「启动游戏」页面启动。", "安装成功");
                }
            }
            catch (Exception ex)
            {
                SetDownloadStatus($"安装 Fabric 失败：{ex.Message}");
            }
            finally
            {
                SetBusy(false);
                _ctx.HasActiveDownload = false;
            }
        }

        [RelayCommand]
        private async Task InstallQuiltAsync()
        {
            if (IsDownloading) return;

            string? selectedVersion = _selectedVersion;
            if (string.IsNullOrEmpty(selectedVersion))
            {
                _dialogService.ShowInfo("请先在上方列表中选择一个原版版本！", "提示");
                return;
            }

            SetBusy(true);
            try
            {
                _ctx.HasActiveDownload = true;
                _ctx.GlobalDownloadProgress = 0;
                _ctx.CurrentDownloadTaskName = $"Quilt {selectedVersion}";

                bool ok = await _ctx.ModLoaderInstaller.InstallQuiltAsync(selectedVersion);
                if (ok)
                {
                    _ctx.NotifyVersionsChanged();
                    _dialogService.ShowInfo("Quilt 已成功安装到版本列表！\n请前往「启动游戏」页面启动。", "安装成功");
                }
            }
            catch (Exception ex)
            {
                SetDownloadStatus($"安装 Quilt 失败：{ex.Message}");
            }
            finally
            {
                SetBusy(false);
                _ctx.HasActiveDownload = false;
            }
        }

        [RelayCommand]
        private async Task InstallForgeAsync()
        {
            if (IsDownloading) return;

            string? selectedVersion = _selectedVersion;
            if (string.IsNullOrEmpty(selectedVersion))
            {
                _dialogService.ShowInfo("请先在上方列表中选择一个原版版本！", "提示");
                return;
            }

            SetBusy(true);
            try
            {
                _ctx.HasActiveDownload = true;
                _ctx.GlobalDownloadProgress = 0;
                _ctx.CurrentDownloadTaskName = $"Forge {selectedVersion}";

                bool ok = await _ctx.ModLoaderInstaller.InstallForgeAsync(selectedVersion.Trim());
                if (ok)
                {
                    _ctx.NotifyVersionsChanged();
                    _dialogService.ShowInfo("Forge 已成功安装到版本列表！\n请前往「启动游戏」页面启动。", "安装成功");
                }
            }
            catch (Exception ex)
            {
                SetDownloadStatus($"安装 Forge 失败：{ex.Message}");
                AppendLog($"\r\n[致命错误] {ex}\r\n");
            }
            finally
            {
                SetBusy(false);
                _ctx.HasActiveDownload = false;
            }
        }

        [RelayCommand]
        private async Task InstallNeoForgeAsync()
        {
            if (IsDownloading) return;

            string? selectedVersion = _selectedVersion;
            if (string.IsNullOrEmpty(selectedVersion))
            {
                _dialogService.ShowInfo("请先在上方列表中选择一个原版版本！", "提示");
                return;
            }

            SetBusy(true);
            _ctx.HasActiveDownload = true;
            _ctx.GlobalDownloadProgress = 0;
            _ctx.CurrentDownloadTaskName = $"NeoForge {selectedVersion}";

            try
            {
                bool ok = await _ctx.ModLoaderInstaller.InstallNeoForgeAsync(selectedVersion.Trim());
                if (ok)
                {
                    _ctx.NotifyVersionsChanged();
                    _dialogService.ShowInfo("NeoForge 已静默安装完毕！\n请前往「启动游戏」页面启动。", "安装成功");
                }
            }
            catch (Exception ex)
            {
                SetDownloadStatus($"安装失败：{ex.Message}");
                AppendLog($"\r\n[致命错误] {ex}\r\n");
            }
            finally
            {
                SetBusy(false);
                _ctx.HasActiveDownload = false;
            }
        }

        [RelayCommand]
        private void ImportModpack()
        {
            RequestPickModpack?.Invoke();
        }

        public async Task ImportModpackAsync(string modpackPath)
        {
            string modpackName = Path.GetFileNameWithoutExtension(modpackPath);
            modpackName = string.Join("_", modpackName.Split(Path.GetInvalidFileNameChars()));
            if (string.IsNullOrWhiteSpace(modpackName)) modpackName = "ImportedModpack";

            string minecraftDir = Path.Combine(Path.GetDirectoryName(Environment.ProcessPath)!, ".minecraft");
            string targetVersionDir = Path.Combine(minecraftDir, "versions", modpackName);
            string gameDir = targetVersionDir;
            string tempExtractDir = Path.Combine(Path.GetTempPath(), "LLL_Modpack_" + Guid.NewGuid().ToString("N"));

            SetBusy(true);
            DownloadButtonText = "正在下载...";
            DownloadProgress = 0;
            _ctx.HasActiveDownload = true;
            _ctx.GlobalDownloadProgress = 0;
            _ctx.CurrentDownloadTaskName = $"整合包 {modpackName}";

            try
            {
                Directory.CreateDirectory(tempExtractDir);
                string tempRootFull = Path.GetFullPath(tempExtractDir);
                using var zipArchive = ZipFile.OpenRead(modpackPath);
                foreach (var entry in zipArchive.Entries)
                {
                    string entryFullName = entry.FullName.Replace('/', Path.DirectorySeparatorChar);
                    string destPath = Path.GetFullPath(Path.Combine(tempExtractDir, entryFullName));
                    if (!destPath.StartsWith(tempRootFull + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
                        && destPath != tempRootFull)
                    {
                        SetDownloadStatus($"整合包包含非法路径条目，已跳过：{entry.FullName}");
                        continue;
                    }
                    if (string.IsNullOrEmpty(entry.Name))
                    {
                        Directory.CreateDirectory(destPath);
                        continue;
                    }
                    Directory.CreateDirectory(Path.GetDirectoryName(destPath)!);
                    entry.ExtractToFile(destPath, true);
                }

                string manifestPath = Path.Combine(tempExtractDir, "modrinth.index.json");
                if (!File.Exists(manifestPath))
                {
                    SetDownloadStatus("未找到 modrinth.index.json，目前仅支持 Modrinth 格式整合包。");
                    return;
                }

                var manifestText = await File.ReadAllTextAsync(manifestPath);
                var manifest = JsonSerializer.Deserialize<ModrinthManifest>(manifestText, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });

                if (manifest == null || manifest.dependencies == null)
                {
                    SetDownloadStatus("解析 manifest.json 失败！");
                    return;
                }

                string mcVersion = manifest.dependencies.GetValueOrDefault("minecraft", "");
                string fabricVersion = manifest.dependencies.GetValueOrDefault("fabric-loader", "");
                string quiltVersion = manifest.dependencies.GetValueOrDefault("quilt-loader", "");
                string neoforgeVersion = manifest.dependencies.GetValueOrDefault("neoforge", "");
                string forgeVersion = manifest.dependencies.GetValueOrDefault("forge", "");

                if (string.IsNullOrEmpty(mcVersion))
                {
                    SetDownloadStatus("整合包未指定 Minecraft 版本！");
                    return;
                }

                // 判断加载器类型：Fabric / Quilt / NeoForge / Forge
                string loaderType;
                if (!string.IsNullOrEmpty(fabricVersion)) loaderType = "fabric";
                else if (!string.IsNullOrEmpty(quiltVersion)) loaderType = "quilt";
                else if (!string.IsNullOrEmpty(neoforgeVersion)) loaderType = "neoforge";
                else if (!string.IsNullOrEmpty(forgeVersion)) loaderType = "forge";
                else
                {
                    SetDownloadStatus("整合包未指定任何 Mod Loader 依赖（fabric-loader / quilt-loader / neoforge / forge 都没有）。");
                    return;
                }

                AppendLog($"[整合包] 检测到 MC {mcVersion}，Loader = {loaderType}\r\n");

                string vanillaJsonPath = Path.Combine(minecraftDir, "versions", mcVersion, $"{mcVersion}.json");
                if (!File.Exists(vanillaJsonPath))
                {
                    SetDownloadStatus($"本地缺少原版 {mcVersion}，正在自动下载...");
                    await _ctx.ModLoaderInstaller.EnsureVanillaInstalledAsync(mcVersion);
                }

                SetDownloadStatus($"检测到 MC {mcVersion} + Fabric {fabricVersion}，正在配置基础环境...");
                string fabricJsonUrl = $"https://meta.fabricmc.net/v2/versions/loader/{mcVersion}/{fabricVersion}/profile/json";
                string fabricJsonText = await _ctx.HttpClient.GetStringAsync(fabricJsonUrl);

                var vanillaNode = System.Text.Json.Nodes.JsonNode.Parse(await File.ReadAllTextAsync(vanillaJsonPath));
                var fabricNode = System.Text.Json.Nodes.JsonNode.Parse(fabricJsonText);
                if (vanillaNode == null || fabricNode == null) throw new Exception("解析 JSON 失败");

                var fabricMainClass = fabricNode["mainClass"];
                if (fabricMainClass is System.Text.Json.Nodes.JsonObject mainClassObj)
                {
                    var clientMain = mainClassObj["client"]?.ToString();
                    if (!string.IsNullOrEmpty(clientMain)) vanillaNode["mainClass"] = clientMain;
                }
                else
                {
                    var clientMain = fabricMainClass?.ToString();
                    if (!string.IsNullOrEmpty(clientMain)) vanillaNode["mainClass"] = clientMain;
                }

                vanillaNode["jar"] = mcVersion;
                vanillaNode["inheritsFrom"] = mcVersion;
                vanillaNode["id"] = modpackName;

                var vanillaLibs = vanillaNode["libraries"] as System.Text.Json.Nodes.JsonArray;
                var fabricLibs = fabricNode["libraries"] as System.Text.Json.Nodes.JsonArray;
                if (vanillaLibs == null)
                {
                    vanillaLibs = new System.Text.Json.Nodes.JsonArray();
                    vanillaNode["libraries"] = vanillaLibs;
                }
                if (fabricLibs != null)
                {
                    for (int i = vanillaLibs.Count - 1; i >= 0; i--)
                    {
                        var name = vanillaLibs[i]?["name"]?.ToString() ?? "";
                        if (name.StartsWith("org.ow2.asm:")) vanillaLibs.RemoveAt(i);
                    }
                    foreach (var lib in fabricLibs) vanillaLibs.Add(lib?.DeepClone());
                }

                var vanillaArgs = vanillaNode["arguments"];
                var fabricArgs = fabricNode["arguments"];

                if (fabricArgs is System.Text.Json.Nodes.JsonObject fArgsObj)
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
                            {
                                vArgsObj["jvm"] = fJvm.DeepClone();
                            }
                        }

                        if (fArgsObj["game"] is System.Text.Json.Nodes.JsonArray fGame)
                        {
                            if (vArgsObj["game"] is System.Text.Json.Nodes.JsonArray vGame)
                            {
                                foreach (var item in fGame) vGame.Add(item?.DeepClone());
                            }
                            else
                            {
                                vArgsObj["game"] = fGame.DeepClone();
                            }
                        }
                    }
                    else
                    {
                        vanillaNode["arguments"] = fArgsObj.DeepClone();
                    }
                }

                Directory.CreateDirectory(targetVersionDir);
                Directory.CreateDirectory(gameDir);
                string targetJsonPath = Path.Combine(targetVersionDir, $"{modpackName}.json");
                await File.WriteAllTextAsync(targetJsonPath, vanillaNode.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));

                int totalMods = manifest.files?.Count ?? 0;
                Directory.CreateDirectory(Path.Combine(gameDir, "mods"));
                int downloadedMods = 0;
                int failedMods = 0;

                var parallelOptions = new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, _ctx.DownloadService.DownloadThreads) };

                if (manifest.files != null && manifest.files.Count > 0)
                {
                    await Parallel.ForEachAsync(manifest.files, parallelOptions, async (file, token) =>
                    {
                        if (file.downloads == null || file.downloads.Count == 0) return;

                        // env.client 处理：unsupported 跳过，optional 跳过（简化版，不弹窗）
                        if (file.env != null && !string.IsNullOrEmpty(file.env.client))
                        {
                            if (file.env.client == "unsupported") return;
                            // optional 也跳过——要弹窗问用户的话得在 Parallel 外先筛一遍
                            if (file.env.client == "optional") return;
                        }

                        // downloads 列表里可能有多条 URL（主站 + 镜像），全部传给 DownloadFileWithRetryAsync 的候选列表
                        // 但 DownloadFileWithRetryAsync 只接受单个 url + 内部镜像降级，所以这里取第一条，
                        // 其余 URL 作为备用——简化版先取第一条，镜像降级靠 DownloadService 内部的 _mirrorRules
                        string originalUrl = file.downloads[0];
                        string fileName = Path.GetFileName(file.path);
                        string savePath = Path.GetFullPath(Path.Combine(gameDir, file.path.Replace("/", "\\")));
                        string gameDirFull = Path.GetFullPath(gameDir);
                        if (!savePath.StartsWith(gameDirFull + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
                            && savePath != gameDirFull)
                        {
                            AppendLog($"  [跳过] 文件路径超出游戏目录：{file.path}\r\n");
                            return;
                        }
                        Directory.CreateDirectory(Path.GetDirectoryName(savePath)!);

                        int current = Interlocked.Increment(ref downloadedMods);
                        if (current % 5 == 0 || current == totalMods)
                        {
                            SetDownloadProgress((int)((double)current / totalMods * 100));
                            SetDownloadStatus($"正在并发下载 Mod {current}/{totalMods}...");
                        }

                        try
                        {
                            string? sha1 = file.hashes?.GetValueOrDefault("sha1");
                            await _ctx.DownloadService.DownloadFileWithRetryAsync(originalUrl, savePath, sha1, file.fileSize);
                        }
                        catch (Exception ex)
                        {
                            Interlocked.Increment(ref failedMods);
                            AppendLog($"  [放弃] {fileName} 下载失败：{ex.Message}\r\n");
                        }
                    });
                }

                SetDownloadStatus("正在解压配置文件...");
                await Task.Run(() =>
                {
                    foreach (var overrideName in new[] { "overrides", "client-overrides" })
                    {
                        string overridesDir = Path.Combine(tempExtractDir, overrideName);
                        if (!Directory.Exists(overridesDir)) continue;

                        foreach (var file in Directory.GetFiles(overridesDir, "*.*", SearchOption.AllDirectories))
                        {
                            string relativePath = Path.GetRelativePath(overridesDir, file);
                            string destPath = Path.Combine(gameDir, relativePath);
                            Directory.CreateDirectory(Path.GetDirectoryName(destPath)!);
                            File.Copy(file, destPath, true);
                        }
                    }
                });

                try { Directory.Delete(tempExtractDir, true); } catch { }

                SetDownloadStatus($"整合包 {modpackName} 导入成功！");
                SetDownloadProgress(100);
                _ctx.NotifyVersionsChanged();
                _dialogService.ShowInfo($"整合包 {modpackName} 导入成功！\n请前往「启动游戏」页面启动。", "导入成功");
            }
            catch (Exception ex)
            {
                SetDownloadStatus($"导入整合包失败：{ex.Message}");
                AppendLog($"[致命错误] {ex}\r\n");
            }
            finally
            {
                DownloadButtonText = "下载原版";
                SetBusy(false);
                _ctx.HasActiveDownload = false;
                try { if (Directory.Exists(tempExtractDir)) Directory.Delete(tempExtractDir, true); } catch { }
            }
        }
        public List<string> GetLocalVanillaVersions()
        {
            var list = new List<string>();
            string minecraftDir = Path.Combine(Path.GetDirectoryName(Environment.ProcessPath)!, ".minecraft");
            string versionsDir = Path.Combine(minecraftDir, "versions");

            if (Directory.Exists(versionsDir))
            {
                foreach (var dir in Directory.GetDirectories(versionsDir))
                {
                    string versionName = Path.GetFileName(dir);
                    string jsonPath = Path.Combine(dir, $"{versionName}.json");
                    if (File.Exists(jsonPath))
                    {
                        try
                        {
                            var text = File.ReadAllText(jsonPath);
                            using var doc = JsonDocument.Parse(text);
                            if (!doc.RootElement.TryGetProperty("inheritsFrom", out _) &&
                                !doc.RootElement.TryGetProperty("jar", out _))
                            {
                                list.Add(versionName);
                            }
                        }
                        catch { }
                    }
                }
            }

            list.Sort((a, b) => string.Compare(b, a, StringComparison.OrdinalIgnoreCase));
            return list;
        }
    }
}