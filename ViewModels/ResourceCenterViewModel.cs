using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfJavaLauncher.Services;

namespace WpfJavaLauncher.ViewModels
{
    public partial class ResourceCenterViewModel : ViewModelBase
    {
        private readonly LauncherContext _ctx;
        private readonly IDialogService _dialogService;
        private readonly HttpClient _resourceHttpClient = new() { Timeout = TimeSpan.FromSeconds(30) };

        private readonly ConcurrentDictionary<string, CancellationTokenSource> _activeDownloads = new();
        private readonly Dictionary<string, BitmapImage> _imageCache = new();

        public ObservableCollection<ModrinthProject> Results { get; } = new();

        private string _currentType = "mod";
        private string _currentLoader = "fabric";
        private string _currentVersion = "";
        private string _currentSource = "modrinth";
        private string _currentSort = "relevance";
        private string _lastQuery = "";
        private int _currentPage = 0;
        private bool _hasNextPage = false;
        private const int PAGE_SIZE = 21;
        public Func<string, string?>? PickFolder { get; set; }
        public Func<string, List<string>, string?>? PickVersion { get; set; }


        [ObservableProperty]
        private string searchQuery = "";

        [ObservableProperty]
        private string selectedType = "mod";

        [ObservableProperty]
        private string selectedLoader = "fabric";

        [ObservableProperty]
        private string selectedVersion = "";

        [ObservableProperty]
        private string selectedSort = "relevance";
        [ObservableProperty]
        private string selectedSource = "modrinth";

        [ObservableProperty]
        private string statusText = "";

        [ObservableProperty]
        private string pageInfoText = "第 1 页";

        [ObservableProperty]
        private bool isPrevEnabled;

        [ObservableProperty]
        private bool isNextEnabled;

        [ObservableProperty]
        private bool isCancelAllVisible;

        [ObservableProperty]
        private bool isCancelAllEnabled = true;

        [ObservableProperty]
        private Visibility loadingVisibility = Visibility.Collapsed;

        [ObservableProperty]
        private Visibility resultVisibility = Visibility.Visible;

        [ObservableProperty]
        private bool isSearching;
        [ObservableProperty]
        private bool isSearchEnabled = true;

        [ObservableProperty]
        private string searchButtonText = "搜索";
        public ObservableCollection<string> VersionOptions { get; } = new();

        public ResourceCenterViewModel(LauncherContext ctx, IDialogService dialogService)
        {
            _ctx = ctx;
            _dialogService = dialogService;

            _ctx.CancelAllRequested += OnCancelAllRequested;
            LoadLocalVersions();
        }

        private void OnCancelAllRequested()
        {
            foreach (var cts in _activeDownloads.Values)
                cts.Cancel();
            SetStatus("已取消所有下载任务。");
        }

        private void LoadLocalVersions()
        {
            VersionOptions.Clear();

            string? foundVersionsDir = null;
            var candidates = new List<string>();
            string processDir = Path.GetDirectoryName(Environment.ProcessPath)!;
            candidates.Add(Path.Combine(processDir, ".minecraft", "versions"));
            candidates.Add(Path.Combine(Directory.GetCurrentDirectory(), ".minecraft", "versions"));

            var parent = new DirectoryInfo(processDir);
            for (int i = 0; i < 3 && parent != null; i++)
            {
                parent = parent.Parent;
                if (parent != null)
                    candidates.Add(Path.Combine(parent.FullName, ".minecraft", "versions"));
            }

            foreach (var c in candidates)
            {
                if (Directory.Exists(c))
                {
                    foundVersionsDir = c;
                    break;
                }
            }

            var versions = new List<string>();
            if (foundVersionsDir != null)
            {
                try
                {
                    foreach (var dir in Directory.GetDirectories(foundVersionsDir))
                    {
                        string name = Path.GetFileName(dir);
                        if (string.IsNullOrWhiteSpace(name) || name.StartsWith(".")) continue;
                        versions.Add(name);
                    }
                }
                catch { }
            }

            if (versions.Count == 0)
            {
                foreach (var f in new[] { "1.21.1", "1.20.1", "1.19.2", "1.18.2", "1.16.5" })
                    VersionOptions.Add(f);
            }
            else
            {
                versions = versions
                    .OrderByDescending(v =>
                    {
                        var m = Regex.Match(v, @"(\d+)\.(\d+)(?:\.(\d+))?");
                        if (!m.Success) return 0d;
                        int major = int.Parse(m.Groups[1].Value);
                        int minor = int.Parse(m.Groups[2].Value);
                        int patch = m.Groups[3].Success ? int.Parse(m.Groups[3].Value) : 0;
                        return major * 10000d + minor * 100d + patch;
                    })
                    .ThenByDescending(v => v)
                    .ToList();

                foreach (var v in versions)
                    VersionOptions.Add(v);
            }

            SelectedVersion = VersionOptions.FirstOrDefault() ?? "";
            _currentVersion = SelectedVersion;
        }

        public void SetCurrentVersion(string version)
        {
            _currentVersion = version;
        }

        [RelayCommand]
        private async Task SearchAsync()
        {
            _lastQuery = (SearchQuery ?? "").Trim();
            _currentVersion = SelectedVersion;
            _currentPage = 0;
            await LoadDataAsync();
        }

        [RelayCommand]
        private async Task PrevPageAsync()
        {
            if (_currentPage > 0)
            {
                _currentPage--;
                await LoadDataAsync();
            }
        }

        [RelayCommand]
        private async Task NextPageAsync()
        {
            if (_hasNextPage)
            {
                _currentPage++;
                _imageCache.Clear();
                await LoadDataAsync();
            }
        }

        [RelayCommand]
        private void CancelAll()
        {
            _ctx.DownloadService.CancelAllDownloads();
            foreach (var cts in _activeDownloads.Values)
                cts.Cancel();
            SetStatus("正在取消所有下载...");
            IsCancelAllEnabled = false;
        }

        private async Task LoadDataAsync()
        {
            try
            {
                IsPrevEnabled = false;
                IsNextEnabled = false;
                PageInfoText = "加载中...";
                LoadingVisibility = Visibility.Visible;
                ResultVisibility = Visibility.Collapsed;
                IsSearching = true;
                IsSearchEnabled = false;
                SearchButtonText = "正在搜索...";
                int offset = _currentPage * PAGE_SIZE;

                if (_currentSource == "curseforge")
                {
                    await LoadCurseForgeAsync(offset);
                    return;
                }

                var facets = new List<string> { $"[\"project_type:{_currentType}\"]" };

                string apiVersion = _currentVersion;
                if (!string.IsNullOrEmpty(apiVersion))
                {
                    var match = Regex.Match(apiVersion, @"1\.\d+(?:\.\d+)?");
                    if (match.Success) apiVersion = match.Value;
                    else if (apiVersion.Contains('-')) apiVersion = apiVersion.Split('-').Last();
                    facets.Add($"[\"versions:{apiVersion}\"]");
                }

                if (_currentType == "mod" && !string.IsNullOrEmpty(_currentLoader))
                    facets.Add($"[\"categories:{_currentLoader}\"]");

                string facetsParam = Uri.EscapeDataString($"[{string.Join(",", facets)}]");
                string url = $"https://api.modrinth.com/v2/search?query={Uri.EscapeDataString(_lastQuery)}&limit={PAGE_SIZE}&offset={offset}&index={_currentSort}&facets={facetsParam}";

                using var request = new HttpRequestMessage(HttpMethod.Get, url);
                request.Headers.Add("User-Agent", "LLL_Launcher/1.0");

                using var response = await _resourceHttpClient.SendAsync(request);
                response.EnsureSuccessStatusCode();

                string json = await response.Content.ReadAsStringAsync();
                var result = JsonSerializer.Deserialize<ModrinthSearchResult>(json,
                    new JsonSerializerOptions { PropertyNameCaseInsensitive = true });

                if (result?.hits == null || result.hits.Count == 0)
                {
                    Results.Clear();
                    _dialogService.ShowInfo("没有更多搜索结果了哦！", "提示");
                    if (_currentPage > 0)
                    {
                        _currentPage--;
                        PageInfoText = $"第 {_currentPage + 1} 页";
                    }
                    else
                    {
                        PageInfoText = "第 1 页";
                    }
                    return;
                }

                Results.Clear();
                foreach (var hit in result.hits)
                    Results.Add(hit);

                _ = Task.Run(async () =>
                {
                    var parallelOptions = new ParallelOptions { MaxDegreeOfParallelism = 10 };
                    await Parallel.ForEachAsync(result.hits, parallelOptions, async (mod, token) =>
                    {
                        if (string.IsNullOrEmpty(mod.icon_url)) return;

                        if (_imageCache.TryGetValue(mod.icon_url, out var cached))
                        {
                            Application.Current?.Dispatcher.Invoke(() => mod.CachedIcon = cached);
                            return;
                        }

                        try
                        {
                            using var imgReq = new HttpRequestMessage(HttpMethod.Get, mod.icon_url);
                            imgReq.Headers.Add("User-Agent", "LLL_Launcher/1.0");
                            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                            using var res = await _resourceHttpClient.SendAsync(imgReq, cts.Token);
                            res.EnsureSuccessStatusCode();
                            var bytes = await res.Content.ReadAsByteArrayAsync(cts.Token);

                            var bitmap = new BitmapImage();
                            bitmap.BeginInit();
                            bitmap.CacheOption = BitmapCacheOption.OnLoad;
                            bitmap.DecodePixelWidth = 96;
                            bitmap.StreamSource = new MemoryStream(bytes);
                            bitmap.EndInit();
                            bitmap.Freeze();

                            _imageCache[mod.icon_url] = bitmap;
                            Application.Current?.Dispatcher.Invoke(() => mod.CachedIcon = bitmap);
                        }
                        catch { }
                    });
                });

                PageInfoText = $"第 {_currentPage + 1} 页";
                IsPrevEnabled = _currentPage > 0;
                _hasNextPage = result.hits.Count == PAGE_SIZE;
                IsNextEnabled = _hasNextPage;

                SetStatus(result.total_hits > 0
                    ? $"搜索完成，共找到 {result.total_hits} 个结果，当前第 {_currentPage + 1} 页（{result.hits.Count} 个）。"
                    : "没有找到匹配的资源，换个关键词试试？");
            }
            catch (Exception ex)
            {
                string msg = ex is HttpRequestException hre && hre.StatusCode == System.Net.HttpStatusCode.BadRequest
                    ? "筛选条件不合法，请检查游戏版本或加载器设置。"
                    : "网络请求失败，请稍后重试。";
                _dialogService.ShowError(msg, "网络异常");
                PageInfoText = $"第 {_currentPage + 1} 页";
                IsPrevEnabled = _currentPage > 0;
                IsNextEnabled = true;
            }
            finally
            {
                IsSearching = false;
                IsSearchEnabled = true;
                SearchButtonText = "搜索";
                LoadingVisibility = Visibility.Collapsed;
                ResultVisibility = Visibility.Visible;
            }
        }

        private async Task LoadCurseForgeAsync(int offset)
        {
            int classId = _currentType switch
            {
                "mod" => 6,
                "resourcepack" => 12,
                "shader" => 6552,
                _ => 6
            };

            int? loaderType = _currentType == "mod" ? _currentLoader switch
            {
                "forge" => 1,
                "fabric" => 4,
                "quilt" => 5,
                "neoforge" => 6,
                _ => null
            } : null;

            var query = new List<string>
            {
                "gameId=432",
                $"classId={classId}",
                $"index={offset}",
                $"pageSize={PAGE_SIZE}",
                $"searchFilter={Uri.EscapeDataString(_lastQuery)}"
            };
            if (loaderType.HasValue) query.Add($"modLoaderType={loaderType.Value}");

            string apiVersion = _currentVersion;
            if (!string.IsNullOrEmpty(apiVersion))
            {
                var m = Regex.Match(apiVersion, @"\d+\.\d+(?:\.\d+)?");
                if (m.Success) apiVersion = m.Value;
                else if (apiVersion.Contains('-')) apiVersion = apiVersion.Split('-').Last();
                query.Add($"gameVersion={Uri.EscapeDataString(apiVersion)}");
            }

            string? sortField = _currentSort switch
            {
                "downloads" => "6",
                "newest" => "3",
                _ => null
            };
            if (sortField != null)
            {
                query.Add($"sortField={sortField}");
                query.Add("sortOrder=desc");
            }

            string url = $"https://mod.mcimirror.top/curseforge/v1/mods/search?{string.Join("&", query)}";
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.Add("User-Agent", "LLL_Launcher/1.0");
            request.Headers.Add("Accept", "application/json");

            using var response = await _resourceHttpClient.SendAsync(request);
            if (!response.IsSuccessStatusCode)
            {
                SetStatus($"CurseForge 镜像返回 {(int)response.StatusCode}，请稍后重试或改用 Modrinth 源。");
                Results.Clear();
                return;
            }

            string json = await response.Content.ReadAsStringAsync();
            var cf = JsonSerializer.Deserialize<CurseForgeSearchResponse>(json,
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true });

            if (cf?.data == null || cf.data.Count == 0)
            {
                Results.Clear();
                SetStatus("CurseForge 镜像没有找到匹配结果（可能是缓存未同步，或该类型未缓存）。");
                return;
            }

            Results.Clear();
            foreach (var m in cf.data)
            {
                Results.Add(new ModrinthProject
                {
                    project_id = m.id.ToString(),
                    title = m.name,
                    description = m.summary,
                    downloads = m.downloadCount,
                    icon_url = m.logo?.thumbnailUrl ?? m.logo?.url ?? ""
                });
            }

            PageInfoText = $"第 {_currentPage + 1} 页";
            IsPrevEnabled = _currentPage > 0;
            int total = cf.pagination?.totalCount ?? Results.Count;
            _hasNextPage = offset + Results.Count < total;
            IsNextEnabled = _hasNextPage;
            SetStatus($"CurseForge 镜像搜索完成，共 {total} 个结果，当前第 {_currentPage + 1} 页。");
        }

        [RelayCommand]
        private async Task DownloadModAsync(ModrinthProject? selectedMod)
        {
            if (selectedMod == null) return;

            if (selectedMod.DownloadState == ModDownloadState.Downloading)
            {
                if (_activeDownloads.TryGetValue(selectedMod.project_id, out var cts))
                    cts.Cancel();
                _ctx.DownloadService.CancelAllDownloads();
                SetStatus($"正在取消 {selectedMod.title} 的下载...");
                return;
            }

            if (selectedMod.DownloadState == ModDownloadState.Fetching) return;

            selectedMod.DownloadState = ModDownloadState.Fetching;

            ModrinthVersion? selectedVersion = null;
            string? pickedFolder = null;

            try
            {
                string url = $"https://api.modrinth.com/v2/project/{selectedMod.project_id}/version";

                using var request = new HttpRequestMessage(HttpMethod.Get, url);
                request.Headers.Add("User-Agent", "LLL_Launcher/1.0");

                using var response = await _resourceHttpClient.SendAsync(request);
                response.EnsureSuccessStatusCode();

                string versionJson = await response.Content.ReadAsStringAsync();
                var allVersions = JsonSerializer.Deserialize<List<ModrinthVersion>>(versionJson,
                    new JsonSerializerOptions { PropertyNameCaseInsensitive = true });

                if (allVersions == null || allVersions.Count == 0)
                {
                    _dialogService.ShowInfo("该资源没有可用的下载版本。", "提示");
                    return;
                }

                var versionNames = allVersions.Select(v => v.name).ToList();
                string? selectedName = PickVersion?.Invoke($"选择 {selectedMod.title} 的版本", versionNames);
                if (string.IsNullOrEmpty(selectedName)) return;

                selectedVersion = allVersions.FirstOrDefault(v => v.name == selectedName);
                if (selectedVersion == null) return;

                var targetFile = selectedVersion.files.FirstOrDefault(f => f.primary) ?? selectedVersion.files[0];

                string gameDir = _ctx.GetGameDir();
                string defaultFolder = _currentType switch
                {
                    "mod" => Path.Combine(gameDir, "mods"),
                    "shader" => Path.Combine(gameDir, "shaderpacks"),
                    "resourcepack" => Path.Combine(gameDir, "resourcepacks"),
                    _ => Path.Combine(gameDir, "mods")
                };

                string lastPath = _ctx.Settings.LastModDownloadPath;
                string initialPath = (!string.IsNullOrEmpty(lastPath) && Directory.Exists(lastPath))
                    ? lastPath
                    : defaultFolder;

                pickedFolder = PickFolder?.Invoke(initialPath);
                if (string.IsNullOrEmpty(pickedFolder)) return;
            }
            catch (Exception ex)
            {
                _dialogService.ShowError($"获取版本信息失败：{ex.Message}", "错误");
            }
            finally
            {
                if (selectedVersion == null || string.IsNullOrEmpty(pickedFolder))
                    selectedMod.DownloadState = ModDownloadState.Idle;
            }

            var downloadCts = new CancellationTokenSource();
            _activeDownloads[selectedMod.project_id] = downloadCts;
            selectedMod.DownloadState = ModDownloadState.Downloading;

            _ = Task.Run(() => ContinueDownloadAsync(selectedMod, selectedVersion!, pickedFolder!, downloadCts));
        }

        public async Task ContinueDownloadAsync(ModrinthProject selectedMod, ModrinthVersion selectedVersion, string targetFolder, CancellationTokenSource cts)
        {
            var targetFile = selectedVersion.files.FirstOrDefault(f => f.primary) ?? selectedVersion.files[0];
            Directory.CreateDirectory(targetFolder);
            _ctx.Settings.LastModDownloadPath = targetFolder;
            _ctx.SaveSettings();

            string savePath = Path.Combine(targetFolder, targetFile.filename);

            string downloadUrl = targetFile.url;
            if (_ctx.DownloadService.DownloadSource == "bmclapi" && downloadUrl.Contains("cdn.modrinth.com"))
                downloadUrl = downloadUrl.Replace("cdn.modrinth.com", "mod.mcimirror.top");

            var token = cts.Token;

            Application.Current?.Dispatcher.BeginInvoke(() =>
            {
                IsCancelAllVisible = true;
                SetStatus($"正在后台下载 {selectedMod.title} ({targetFile.size / 1024 / 1024} MB)...");
            });

            try
            {
                Application.Current?.Dispatcher.BeginInvoke(() =>
                {
                    _ctx.HasActiveDownload = true;
                    _ctx.GlobalDownloadProgress = 0;
                    _ctx.CurrentDownloadTaskName = $"下载 Mod: {selectedMod.title}";
                });

                await _ctx.DownloadService.DownloadFileSmartAsync(downloadUrl, savePath, null, targetFile.size, null, token);

                Application.Current?.Dispatcher.BeginInvoke(() =>
                {
                    SetStatus($"【{selectedMod.title}】下载完成！已保存到：{savePath}");
                });
            }
            catch (OperationCanceledException)
            {
                Application.Current?.Dispatcher.BeginInvoke(() =>
                {
                    SetStatus($"【{selectedMod.title}】下载已取消。");
                });
            }
            catch (Exception ex)
            {
                Application.Current?.Dispatcher.BeginInvoke(() =>
                {
                    SetStatus($"【{selectedMod.title}】下载失败：{ex.Message}");
                });
            }
            finally
            {
                _activeDownloads.TryRemove(selectedMod.project_id, out _);
                cts.Dispose();

                Application.Current?.Dispatcher.BeginInvoke(() =>
                {
                    _ctx.HasActiveDownload = false;
                    selectedMod.DownloadState = ModDownloadState.Idle;

                    if (_activeDownloads.Count == 0)
                    {
                        IsCancelAllVisible = false;
                        IsCancelAllEnabled = true;
                    }
                });
            }
        }



        private void SetStatus(string text)
        {
            Application.Current?.Dispatcher.BeginInvoke(() => StatusText = text);
        }
        partial void OnSelectedTypeChanged(string value)
        {
            _currentType = value;
        }

        partial void OnSelectedLoaderChanged(string value)
        {
            _currentLoader = value;
        }

        partial void OnSelectedSortChanged(string value)
        {
            _currentSort = value;
        }

        partial void OnSelectedSourceChanged(string value)
        {
            _currentSource = value;
        }
    }
}