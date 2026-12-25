using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;

namespace WpfJavaLauncher.Views
{
    /// <summary>
    /// 资源中心：在 Modrinth 上搜索模组 / 光影 / 资源包，一键下载到本地。
    /// </summary>
    /// <summary>CurseForge 搜索返回的 Mod 条目（MCIM 镜像返回结构同官方）</summary>
    public class CurseForgeMod
    {
        public int id { get; set; }
        public string name { get; set; } = "";
        public string summary { get; set; } = "";
        public long downloadCount { get; set; }
        public string? websiteUrl { get; set; }
        // CurseForge 官方结构：logo 是一个对象，里面有 thumbnailUrl 和 url
        public CurseForgeLogo? logo { get; set; }
    }

    public class CurseForgeLogo
    {
        public string? thumbnailUrl { get; set; }
        public string? url { get; set; }
    }
    public class CurseForgeSearchResponse
    {
        public List<CurseForgeMod> data { get; set; } = new();
        public CurseForgePagination? pagination { get; set; }
    }

    public class CurseForgePagination
    {
        public int index { get; set; }
        public int pageSize { get; set; }
        public int resultCount { get; set; }
        public int totalCount { get; set; }
    }
    public partial class ResourceCenterView : UserControl
    {
        private readonly LauncherContext _ctx;
        private string _currentType = "mod";
        private string _currentLoader = "fabric";
        private string _currentVersion = "";
        private int _currentPage = 0;
        private const int PAGE_SIZE = 21;
        private string _lastQuery = "";
        private bool _hasNextPage = false;
        private string _currentSource = "modrinth"; // "modrinth" 或 "curseforge"

        // 记录每个 Mod 的取消令牌（并发安全）
        private System.Collections.Concurrent.ConcurrentDictionary<string, CancellationTokenSource> _activeDownloads = new();

        // 【核心新增】图片内存缓存池，Key 是图片 URL，Value 是加载好的位图
        private readonly Dictionary<string, BitmapImage> _imageCache = new();
        // 资源中心专用 HttpClient，避免全局 10 秒超时导致获取 Mod 版本失败
        private static readonly HttpClient _resourceHttpClient = new HttpClient
        {
            Timeout = TimeSpan.FromSeconds(30)
        };
        public ResourceCenterView(LauncherContext ctx)
        {
            _ctx = ctx;
            InitializeComponent();
            // 【新增】监听悬浮球发出的全局取消事件
            _ctx.CancelAllRequested += () =>
            {
                foreach (var cts in _activeDownloads.Values)
                {
                    cts.Cancel();
                }
                SetStatus("已取消所有下载任务。");
            };
            // 初始化游戏版本下拉框
            LoadLocalVersions();

            // 绑定过滤栏事件
            TypeCombo.SelectionChanged += TypeCombo_SelectionChanged;
            LoaderCombo.SelectionChanged += LoaderCombo_SelectionChanged;
            SourceCombo.SelectionChanged += (s, e) =>
            {
                _currentSource = (SourceCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "modrinth";
            };
            VersionCombo.SelectionChanged += (s, e) => UpdateCurrentVersion();
            SearchBtn.Click += SearchBtn_Click;
            PrevPageBtn.Click += PrevPageBtn_Click;
            NextPageBtn.Click += NextPageBtn_Click;
            CancelAllBtn.Click += (s, e) =>
            {
                _ctx.DownloadService.CancelAllDownloads();
                foreach (var cts in _activeDownloads.Values)
                {
                    cts.Cancel();
                }
                SetStatus("正在取消所有下载...");
                CancelAllBtn.IsEnabled = false;
            };

            // 【核心修复】劫持鼠标滚轮事件
            // 只要鼠标在这个 UserControl 里面滚动，就强制让外层 ScrollViewer 滚动
            this.PreviewMouseWheel += (s, e) =>
            {
                // 向上滚
                if (e.Delta > 0)
                {
                    MainScrollViewer.ScrollToVerticalOffset(MainScrollViewer.VerticalOffset - 50);
                }
                // 向下滚
                else
                {
                    MainScrollViewer.ScrollToVerticalOffset(MainScrollViewer.VerticalOffset + 50);
                }

                // 标记事件已处理，防止内部的 ListBox 再抢走
                e.Handled = true;
            };
        }

                /// <summary>
        /// 读取本地 .minecraft/versions 文件夹，填充版本下拉框。
        /// 优先展示已下载版本（倒序），无版本时兜底默认值。
        /// 会尝试多个路径查找 .minecraft（开发运行时 ProcessPath 在 bin 目录）。
        /// </summary>
        private void LoadLocalVersions()
        {
            VersionCombo.Items.Clear();

            // 尝试多个路径查找 .minecraft/versions
            var candidateDirs = new List<string>();

            // 1. 进程所在目录（发布版正常路径）
            string processDir = Path.GetDirectoryName(Environment.ProcessPath)!;
            candidateDirs.Add(Path.Combine(processDir, ".minecraft", "versions"));

            // 2. 当前工作目录
            string currentDir = Directory.GetCurrentDirectory();
            candidateDirs.Add(Path.Combine(currentDir, ".minecraft", "versions"));

            // 3. 向上找最多 3 层（开发运行时 bin\Debug\... → 项目根目录）
            var parentDir = new DirectoryInfo(processDir);
            for (int i = 0; i < 3 && parentDir != null; i++)
            {
                parentDir = parentDir.Parent;
                if (parentDir != null)
                    candidateDirs.Add(Path.Combine(parentDir.FullName, ".minecraft", "versions"));
            }

            // 逐个尝试，找到第一个存在的就停止
            string? foundVersionsDir = null;
            foreach (var candidate in candidateDirs)
            {
                if (Directory.Exists(candidate))
                {
                    foundVersionsDir = candidate;
                    break;
                }
            }

            // 没找到任何 versions 目录：兜底填几个常用值，保证下拉框不是空的
            if (foundVersionsDir == null)
            {
                foreach (var fallback in new[] { "1.21.1", "1.20.1", "1.19.2", "1.18.2", "1.16.5" })
                    VersionCombo.Items.Add(fallback);
                VersionCombo.SelectedIndex = 0;
                return;
            }

            // 读版本目录：每个子文件夹就是一个版本，优先用文件夹名
            var versions = new List<string>();
            try
            {
                foreach (var dir in Directory.GetDirectories(foundVersionsDir))
                {
                    string name = Path.GetFileName(dir);
                    if (string.IsNullOrWhiteSpace(name)) continue;
                    // 跳过明显不是版本的目录（可选，按需保留）
                    if (name.StartsWith(".")) continue;
                    versions.Add(name);
                }
            }
            catch
            {
                // 权限问题或目录被占用，静默降级到兜底值
            }

            // 按版本号倒序（新的在前）。解析失败的直接按字符串倒序兜底
            versions = versions
                .OrderByDescending(v =>
                {
                    // 提取 1.21.1 里的数字段做排序键；解析不了返回 0
                    var m = System.Text.RegularExpressions.Regex.Match(v, @"(\d+)\.(\d+)(?:\.(\d+))?");
                    if (!m.Success) return 0d;
                    int major = int.Parse(m.Groups[1].Value);
                    int minor = int.Parse(m.Groups[2].Value);
                    int patch = m.Groups[3].Success ? int.Parse(m.Groups[3].Value) : 0;
                    return major * 10000d + minor * 100d + patch;
                })
                .ThenByDescending(v => v)
                .ToList();

            if (versions.Count == 0)
            {
                foreach (var fallback in new[] { "1.21.1", "1.20.1", "1.19.2", "1.18.2", "1.16.5" })
                    VersionCombo.Items.Add(fallback);
                VersionCombo.SelectedIndex = 0;
                return;
            }

            foreach (var v in versions)
                VersionCombo.Items.Add(v);

            // 默认选中最新版本
            VersionCombo.SelectedIndex = 0;
            _currentVersion = VersionCombo.SelectedItem?.ToString() ?? "";
        }
        private void TypeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            _currentType = (TypeCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "mod";
        }

        private void LoaderCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            _currentLoader = (LoaderCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "";
        }

        private void UpdateCurrentVersion()
        {
            // 优先读 Text（用户手打的或者选中的），没有再读 SelectedItem
            _currentVersion = !string.IsNullOrWhiteSpace(VersionCombo.Text) 
                ? VersionCombo.Text.Trim() 
                : (VersionCombo.SelectedItem?.ToString() ?? "");
        }

        #region 搜索 & 分页

        private async void SearchBtn_Click(object sender, RoutedEventArgs e)
        {
            _lastQuery = SearchBox.Text.Trim();
            UpdateCurrentVersion(); // 从下拉框读取当前版本
            _currentPage = 0;
            await LoadDataAsync();
        }

        private async void PrevPageBtn_Click(object sender, RoutedEventArgs e)
        {
            if (_currentPage > 0)
            {
                _currentPage--;
                await LoadDataAsync();
            }
        }

        private async void NextPageBtn_Click(object sender, RoutedEventArgs e)
        {
            if (_hasNextPage)
            {
                _currentPage++;
                _imageCache.Clear(); // 翻页时清空旧缓存，释放内存
                await LoadDataAsync();
            }
        }

        /// <summary>
        /// 核心数据加载方法：构建带 offset 的请求，绑定数据，更新分页 UI。
        /// 多层 try-catch 保护，就算翻到空页或网络断了也不会闪退。
        /// </summary>
        private async Task LoadDataAsync()
        {
            try
            {
                // 1. 禁用按钮防连点
                PrevPageBtn.IsEnabled = false;
                NextPageBtn.IsEnabled = false;
                SearchBtn.IsEnabled = false;
                PageInfoText.Text = "加载中...";

                // 启动搜索按钮旋转动画
                SearchBtn.Content = "⏳";
                (FindResource("SearchSpinner") as Storyboard)?.Begin(SearchBtn);

                // 【新增】显示骨架屏
                LoadingOverlay.Visibility = Visibility.Visible;
                ResultListBox.Visibility = Visibility.Collapsed;

                int offset = _currentPage * PAGE_SIZE;


                // ============ CurseForge（MCIM 无 Key 镜像）分支 ============
                if (_currentSource == "curseforge")
                {
                    await LoadCurseForgeAsync(offset);
                    return;
                }

                var facetsList = new List<string>();

                facetsList.Add($"[\"project_type:{_currentType}\"]");

                // 【修复】清洗本地版本名，避免 fabric-1.21.11 这种带前缀的版本导致 Modrinth 搜不到
                string apiVersion = _currentVersion;
                if (!string.IsNullOrEmpty(apiVersion))
                {
                    // 优先用正则提取纯版本号（1.21.11 / 1.20.1 / 1.16.5 等）
                    var match = System.Text.RegularExpressions.Regex.Match(apiVersion, @"1\.\d+(?:\.\d+)?");
                    if (match.Success)
                    {
                        apiVersion = match.Value;
                    }
                    else if (apiVersion.Contains('-'))
                    {
                        // 正则没匹配到，兜底按 - 拆分取最后一段
                        apiVersion = apiVersion.Split('-').Last();
                    }

    facetsList.Add($"[\"versions:{apiVersion}\"]");
}

                if (_currentType == "mod" && !string.IsNullOrEmpty(_currentLoader))
                    facetsList.Add($"[\"categories:{_currentLoader}\"]");
                string facetsParam = Uri.EscapeDataString($"[{string.Join(",", facetsList)}]");

                string sort = (SortCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "relevance";
                string url = $"https://api.modrinth.com/v2/search?query={Uri.EscapeDataString(_lastQuery)}&limit={PAGE_SIZE}&offset={offset}&index={sort}&facets={facetsParam}";

                // 加 User-Agent，Modrinth 官方推荐
                var request = new HttpRequestMessage(HttpMethod.Get, url);
                request.Headers.Add("User-Agent", "LLL_Launcher/1.0");

                var response = await _ctx.HttpClient.SendAsync(request);
                response.EnsureSuccessStatusCode();

                string json = await response.Content.ReadAsStringAsync();
                var result = JsonSerializer.Deserialize<ModrinthSearchResult>(json,
                    new JsonSerializerOptions { PropertyNameCaseInsensitive = true });

                // 2. 如果没数据（比如点到第3页没东西了）
                if (result?.hits == null || result.hits.Count == 0)
                {
                    ResultListBox.ItemsSource = null;
                    MacMessageBox.Show("没有更多搜索结果了哦！", "提示");

                    // 退回上一页状态
                    if (_currentPage > 0)
                    {
                        _currentPage--;
                        PageInfoText.Text = $"第 {_currentPage + 1} 页";
                    }
                    else
                    {
                        PageInfoText.Text = "第 1 页";
                    }
                    return;
                }

                // 3. 安全绑定数据
                ResultListBox.ItemsSource = result.hits;

                // ==========================================
                // 【终极版】：带内存缓存 + 重试找控件
                // ==========================================
                _ = Task.Run(async () =>
                {
                    var parallelOptions = new ParallelOptions { MaxDegreeOfParallelism = 10 };

                    await Parallel.ForEachAsync(result.hits, parallelOptions, async (mod, token) =>
                    {
                        if (string.IsNullOrEmpty(mod.icon_url)) return;

                        // 1. 命中缓存
                        if (_imageCache.TryGetValue(mod.icon_url, out var cachedBitmap))
                        {
                            Dispatcher.Invoke(() => mod.CachedIcon = cachedBitmap);
                            return;
                        }

                        try
                        {
                            using var request = new HttpRequestMessage(HttpMethod.Get, mod.icon_url);
                            request.Headers.Add("User-Agent", "LLL_Launcher/1.0");

                            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                            using var response = await _ctx.HttpClient.SendAsync(request, cts.Token);
                            response.EnsureSuccessStatusCode();

                            var bytes = await response.Content.ReadAsByteArrayAsync(cts.Token);

                            var bitmap = new BitmapImage();
                            bitmap.BeginInit();
                            bitmap.CacheOption = BitmapCacheOption.OnLoad;
                            bitmap.DecodePixelWidth = 96; // 防爆内存
                            bitmap.StreamSource = new MemoryStream(bytes);
                            bitmap.EndInit();
                            bitmap.Freeze();

                            // 写入缓存
                            _imageCache[mod.icon_url] = bitmap;

                            // 2. 赋值给模型，UI 自动刷新
                            Dispatcher.Invoke(() => mod.CachedIcon = bitmap);
                        }
                        catch { }
                    });
                });

                // 4. 安全重置滚动条
                if (ResultListBox.Items.Count > 0)
                {
                    ResultListBox.ScrollIntoView(ResultListBox.Items[0]);
                }

                // 5. 更新按钮状态
                PageInfoText.Text = $"第 {_currentPage + 1} 页";
                PrevPageBtn.IsEnabled = _currentPage > 0;
                _hasNextPage = result.hits.Count == PAGE_SIZE;
                NextPageBtn.IsEnabled = _hasNextPage;

                // 状态文本
                if (result.total_hits > 0)
                {
                    SetStatus($"搜索完成，共找到 {result.total_hits} 个结果，当前第 {_currentPage + 1} 页（{result.hits.Count} 个）。");
                }
                else
                {
                    SetStatus("没有找到匹配的资源，换个关键词试试？");
                }
            }
            catch (Exception ex)
            {
                // 就算网络断了也不会闪退
                string msg = ex is HttpRequestException hre && hre.StatusCode == System.Net.HttpStatusCode.BadRequest
                    ? "筛选条件不合法，请检查游戏版本或加载器设置。"
                    : "网络请求失败，请稍后重试。";
                MacMessageBox.Show(msg, "网络异常", MessageBoxButton.OK, MessageBoxImage.Warning);
                PageInfoText.Text = $"第 {_currentPage + 1} 页";
                PrevPageBtn.IsEnabled = _currentPage > 0;
                NextPageBtn.IsEnabled = true;
            }
            finally
            {
                // 停止搜索按钮旋转动画，恢复文字
                (FindResource("SearchSpinner") as Storyboard)?.Stop(SearchBtn);
                SearchBtn.Content = "搜索";
                SearchBtn.IsEnabled = true;

                // 【新增】隐藏骨架屏，显示列表
                LoadingOverlay.Visibility = Visibility.Collapsed;
                ResultListBox.Visibility = Visibility.Visible;
            }
        }

        #endregion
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
                var m = System.Text.RegularExpressions.Regex.Match(apiVersion, @"\d+\.\d+(?:\.\d+)?");
                if (m.Success) apiVersion = m.Value;
                else if (apiVersion.Contains('-')) apiVersion = apiVersion.Split('-').Last();
                query.Add($"gameVersion={Uri.EscapeDataString(apiVersion)}");
            }
                        string keyword = _lastQuery;
            if (string.IsNullOrWhiteSpace(keyword))
            {
                // 空关键词时给一个默认排序热门结果，或者直接提示
                keyword = "";
            }
            string sort = (SortCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "relevance";
            string? sortField = sort switch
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

            var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.Add("User-Agent", "LLL_Launcher/1.0");
            request.Headers.Add("Accept", "application/json");

            var response = await _ctx.HttpClient.SendAsync(request);
            if (!response.IsSuccessStatusCode)
            {
                SetStatus($"CurseForge 镜像返回 {(int)response.StatusCode}，请稍后重试或改用 Modrinth 源。");
                ResultListBox.ItemsSource = null;
                return;
            }

            string json = await response.Content.ReadAsStringAsync();
            var cf = JsonSerializer.Deserialize<CurseForgeSearchResponse>(json,
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true });

            if (cf?.data == null || cf.data.Count == 0)
            {
                ResultListBox.ItemsSource = null;
                SetStatus("CurseForge 镜像没有找到匹配结果（可能是缓存未同步，或该类型未缓存）。");
                return;
            }

            var hits = cf.data.Select(m => new ModrinthProject
            {
                project_id = m.id.ToString(),
                title = m.name,
                description = m.summary,
                downloads = m.downloadCount,
                icon_url = m.logo?.thumbnailUrl ?? m.logo?.url ?? ""
            }).ToList();

            ResultListBox.ItemsSource = hits;

            _ = Task.Run(async () =>
            {
                var parallelOptions = new ParallelOptions { MaxDegreeOfParallelism = 10 };
                await Parallel.ForEachAsync(hits, parallelOptions, async (mod, token) =>
                {
                    if (string.IsNullOrEmpty(mod.icon_url)) return;
                    if (_imageCache.TryGetValue(mod.icon_url, out var cached))
                    {
                        Dispatcher.Invoke(() => mod.CachedIcon = cached);
                        return;
                    }
                    try
                    {
                        using var req = new HttpRequestMessage(HttpMethod.Get, mod.icon_url);
                        req.Headers.Add("User-Agent", "LLL_Launcher/1.0");
                        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                        using var res = await _ctx.HttpClient.SendAsync(req, cts.Token);
                        res.EnsureSuccessStatusCode();
                        var bytes = await res.Content.ReadAsByteArrayAsync(cts.Token);

                        var bmp = new BitmapImage();
                        bmp.BeginInit();
                        bmp.CacheOption = BitmapCacheOption.OnLoad;
                        bmp.DecodePixelWidth = 96;
                        bmp.StreamSource = new MemoryStream(bytes);
                        bmp.EndInit();
                        bmp.Freeze();

                        _imageCache[mod.icon_url] = bmp;
                        Dispatcher.Invoke(() => mod.CachedIcon = bmp);
                    }
                    catch { }
                });
            });

            if (ResultListBox.Items.Count > 0)
                ResultListBox.ScrollIntoView(ResultListBox.Items[0]);

            PageInfoText.Text = $"第 {_currentPage + 1} 页";
            PrevPageBtn.IsEnabled = _currentPage > 0;
            int total = cf.pagination?.totalCount ?? hits.Count;
            _hasNextPage = offset + hits.Count < total;
            NextPageBtn.IsEnabled = _hasNextPage;
            SetStatus($"CurseForge 镜像搜索完成，共 {total} 个结果，当前第 {_currentPage + 1} 页。");
        }
        #region 下载

        private async void DownloadModBtn_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not Button btn || btn.Tag is not ModrinthProject selectedMod) return;

            // 如果按钮显示"取消"，说明正在下载，点击就是取消这个 Mod 的下载
            if (btn.Content?.ToString() == "取消")
            {
                if (_activeDownloads.TryGetValue(selectedMod.project_id, out var cancelCts))
                {
                    cancelCts.Cancel();
                }
                return;
            }

            // 防止当前按钮连点（只禁用自己，不影响其他卡片的下载按钮）
            btn.IsEnabled = false;
            string originalContent = btn.Content?.ToString() ?? "下载";
            btn.Content = "获取中...";

            try
            {
                // 1. 获取该资源的所有版本（不传 game_versions，让玩家自己选兼容版本）
                string url = $"https://api.modrinth.com/v2/project/{selectedMod.project_id}/version";

                using var request = new HttpRequestMessage(HttpMethod.Get, url);
                request.Headers.Add("User-Agent", "LLL_Launcher/1.0");

                using var versionResponse = await _resourceHttpClient.SendAsync(request);
                versionResponse.EnsureSuccessStatusCode();

                string versionJson = await versionResponse.Content.ReadAsStringAsync();
                var allVersions = JsonSerializer.Deserialize<List<ModrinthVersion>>(versionJson,
                    new JsonSerializerOptions { PropertyNameCaseInsensitive = true });

                if (allVersions == null || allVersions.Count == 0)
                {
                    MacMessageBox.Show("该资源没有可用的下载版本。", "提示");
                    return;
                }

                // 提取版本名称列表
                var versionNames = allVersions.Select(v => v.name).ToList();

                // 弹窗让用户选（useListBox: true 用列表而非下拉框）
                var dialog = new MacDialog($"选择 {selectedMod.title} 的版本", "请选择要下载的版本（默认展示最新版）：", true, versionNames, useListBox: true);
                dialog.Owner = Window.GetWindow(this);
                dialog.ShowDialog();

                // 根据名字找回原本的 ModrinthVersion 对象
                var selectedVersion = (dialog.Result && !string.IsNullOrEmpty(dialog.SelectedValue))
                    ? allVersions.FirstOrDefault(v => v.name == dialog.SelectedValue)
                    : null;

                if (selectedVersion == null) return; // 用户取消

                // 3. 找到主文件（primary=true），没有则取第一个
                var targetFile = selectedVersion.files.FirstOrDefault(f => f.primary) ?? selectedVersion.files[0];

                // ==========================================
                // 【修复】提前创建取消令牌：前置下载和主下载共享同一令牌
                // 登记到 _activeDownloads，使"全部取消"和单卡"取消"都能中断前置
                // ==========================================
                var cts = new CancellationTokenSource();
                _activeDownloads[selectedMod.project_id] = cts;
                var token = cts.Token;

                // 有下载任务进行中，显示"全部取消下载"按钮
                CancelAllBtn.Visibility = Visibility.Visible;

                // 按钮先变"取消"（红色），支持随时取消
                btn.Content = "取消";
                btn.Background = Brushes.Red;
                btn.IsEnabled = true;

                // ==========================================
                // 【修复】一键下载前置依赖（后台执行，不阻塞 UI，支持取消）
                // ==========================================
                var requiredDeps = selectedVersion.dependencies
                    .Where(d => d.dependency_type == "required" && !string.IsNullOrEmpty(d.project_id))
                    .ToList();

                if (requiredDeps.Count > 0)
                {
                    var confirm = MacMessageBox.Confirm(
                        $"该资源有 {requiredDeps.Count} 个必需的前置 Mod。\n是否自动为你下载并安装这些前置？\n\n(如果不下载前置，游戏极大概率会崩溃)",
                        "发现前置依赖");

                    if (confirm)
                    {
                        SetStatus("正在后台下载前置 Mod...");
                        // 后台下载前置，不阻塞 UI，传入共享取消令牌
                        _ = Task.Run(async () =>
                        {
                            try
                            {
                                // 【新增】前置下载也触发悬浮球
                                Dispatcher.Invoke(() =>
                                {
                                    _ctx.HasActiveDownload = true;
                                    _ctx.CurrentDownloadTaskName = $"下载前置 Mod...";
                                    _ctx.GlobalDownloadProgress = 0;
                                });
                                _ctx.CurrentDownloadTaskName = $"下载前置 Mod...";
                                _ctx.GlobalDownloadProgress = 0;

                                foreach (var dep in requiredDeps)
                                {
                                    token.ThrowIfCancellationRequested();
                                    try
                                    {
                                        // 1. 获取前置项目详细信息
                                        string projectUrl = $"https://api.modrinth.com/v2/project/{dep.project_id}";
                                        var pReq = new HttpRequestMessage(HttpMethod.Get, projectUrl);
                                        pReq.Headers.Add("User-Agent", "LLL_Launcher/1.0");
                                        var pRes = await _resourceHttpClient.SendAsync(pReq, token);
                                        if (!pRes.IsSuccessStatusCode) continue;

                                        var pJson = await pRes.Content.ReadAsStringAsync(token);
                                        var depProject = JsonSerializer.Deserialize<ModrinthProject>(pJson, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });

                                        if (depProject == null) continue;

                                        // 2. 获取该前置项目所有版本
                                        string versionsUrl = $"https://api.modrinth.com/v2/project/{dep.project_id}/version";
                                        var vReq = new HttpRequestMessage(HttpMethod.Get, versionsUrl);
                                        vReq.Headers.Add("User-Agent", "LLL_Launcher/1.0");
                                        var vRes = await _resourceHttpClient.SendAsync(vReq, token);
                                        if (!vRes.IsSuccessStatusCode) continue;

                                        var vJson = await vRes.Content.ReadAsStringAsync(token);
                                        var depVersions = JsonSerializer.Deserialize<List<ModrinthVersion>>(vJson, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });

                                        // 3. 过滤：优先找当前选定版本 (version_id)，没找到就找当前 MC 版本的
                                        var targetDepVersion = depVersions?.FirstOrDefault(v => v.id == dep.version_id);

                                        if (targetDepVersion == null && depVersions != null)
                                        {
                                            targetDepVersion = depVersions.FirstOrDefault(v => v.game_versions.Contains(_currentVersion));
                                        }

                                        if (targetDepVersion == null) targetDepVersion = depVersions?.FirstOrDefault();

                                        var depFile = targetDepVersion?.files.FirstOrDefault(f => f.primary) ?? targetDepVersion?.files[0];

                                        if (depFile != null && depProject != null)
                                        {
                                            // 前置一定下在 mods 文件夹（哪怕你下的是光影）
                                            string modsDir = Path.Combine(_ctx.GetGameDir(), "mods");
                                            Directory.CreateDirectory(modsDir);
                                            string depSavePath = Path.Combine(modsDir, depFile.filename);

                                            if (!File.Exists(depSavePath))
                                            {
                                                SetStatus($"正在下载前置：{depProject.title}...");
                                                string depDownloadUrl = depFile.url;
                                                if (_ctx.DownloadService.DownloadSource == "bmclapi" && depDownloadUrl.Contains("cdn.modrinth.com"))
                                                {
                                                    depDownloadUrl = depDownloadUrl.Replace("cdn.modrinth.com", "mod.mcimirror.top");
                                                }

                                                await _ctx.DownloadService.DownloadFileWithRetryAsync(depDownloadUrl, depSavePath, externalToken: token);
                                            }
                                        }
                                    }
                                    catch (OperationCanceledException) { throw; }
                                    catch (Exception ex)
                                    {
                                        SetStatus($"前置 {dep.project_id} 下载失败: {ex.Message}");
                                    }
                                }
                                // 前置下载完成，回到 UI 线程继续主下载流程
                                Dispatcher.Invoke(() => ContinueMainDownload());
                            }
                            catch (OperationCanceledException)
                            {
                                Dispatcher.Invoke(() =>
                                {
                                    SetStatus("前置下载已取消。");
                                    ResetButton(btn);
                                    _activeDownloads.TryRemove(selectedMod.project_id, out _);
                                    cts.Dispose();
                                });
                            }
                        });
                        // 前置下载已丢给后台，直接返回，由后台任务回调 ContinueMainDownload
                        return;
                    }
                    // 用户选择不下载前置，直接继续主下载流程
                    ContinueMainDownload();
                    return;
                }
                // 没有前置依赖，直接继续主下载流程
                ContinueMainDownload();
                return;

                // 主下载流程（局部函数）：弹窗选目录 + 后台下载主文件
                // CTS/token 已提前创建，此处直接使用
                void ContinueMainDownload()
                {
                    try
                    {
                        // 4. 弹窗让用户选择保存目录
                        string gameDir = _ctx.GetGameDir();
                        string defaultFolder = "";
                        if (_currentType == "mod") defaultFolder = Path.Combine(gameDir, "mods");
                        else if (_currentType == "shader") defaultFolder = Path.Combine(gameDir, "shaderpacks");
                        else if (_currentType == "resourcepack") defaultFolder = Path.Combine(gameDir, "resourcepacks");

                        // 优先用上次选的路径，否则用默认目录作为初始值
                        string lastPath = _ctx.Settings.LastModDownloadPath;
                        string initialPath = (!string.IsNullOrEmpty(lastPath) && Directory.Exists(lastPath))
                            ? lastPath
                            : defaultFolder;

                        var folderDialog = new OpenFolderDialog
                        {
                            Title = $"选择 {selectedMod.title} 的保存目录",
                            InitialDirectory = initialPath
                        };

                        var owner = Window.GetWindow(this);
                        if (folderDialog.ShowDialog(owner) != true)
                        {
                            // 用户取消选目录，清理并恢复按钮
                            ResetButton(btn);
                            _activeDownloads.TryRemove(selectedMod.project_id, out _);
                            cts.Dispose();
                            return;
                        }

                        string targetFolder = folderDialog.FolderName;
                        Directory.CreateDirectory(targetFolder);

                        // 记住上次选择的路径，下次默认打开
                        _ctx.Settings.LastModDownloadPath = targetFolder;
                        _ctx.SaveSettings();

                        string savePath = Path.Combine(targetFolder, targetFile.filename);

                        // 5. 下载（根据玩家选择的下载源决定是否用镜像）
                        SetStatus($"正在后台下载 {selectedMod.title} ({targetFile.size / 1024 / 1024} MB)...");
                        string downloadUrl = targetFile.url;
                        if (_ctx.DownloadService.DownloadSource == "bmclapi" && downloadUrl.Contains("cdn.modrinth.com"))
                        {
                            downloadUrl = downloadUrl.Replace("cdn.modrinth.com", "mod.mcimirror.top");
                        }
                        else
                        {
                            SetStatus("[提示] 正在使用官方源下载 Mod...");
                        }

                        // 后台下载主文件，使用提前创建的 CTS/token
                                                // 后台下载主文件，使用提前创建的 CTS/token
                        _ = Task.Run(async () =>
                        {
                            try
                            {
                                // 在后台线程通过 Dispatcher 通知 UI 线程开启悬浮球
                                Dispatcher.Invoke(() =>
                                {
                                    _ctx.HasActiveDownload = true;
                                    _ctx.GlobalDownloadProgress = 0;
                                    _ctx.CurrentDownloadTaskName = $"下载 Mod: {selectedMod.title}";
                                });

                                // 执行真正的下载
                                await _ctx.DownloadService.DownloadFileSmartAsync(downloadUrl, savePath, null, targetFile.size, null, token);
                                
                                // 下载完成
                                Dispatcher.Invoke(() =>
                                {
                                    SetStatus($"【{selectedMod.title}】下载完成！已保存到：{savePath}");
                                    ResetButton(btn);
                                });
                            }
                            catch (OperationCanceledException)
                            {
                                Dispatcher.Invoke(() =>
                                {
                                    SetStatus($"【{selectedMod.title}】下载已取消。");
                                    ResetButton(btn);
                                });
                            }
                            catch (Exception ex)
                            {
                                Dispatcher.Invoke(() =>
                                {
                                    SetStatus($"【{selectedMod.title}】下载失败：{ex.Message}");
                                    ResetButton(btn);
                                });
                            }
                            finally
                            {
                                _activeDownloads.TryRemove(selectedMod.project_id, out _);
                                cts.Dispose();

                                // 关掉悬浮球
                                Dispatcher.Invoke(() => { _ctx.HasActiveDownload = false; });

                                // 没有其他下载了，隐藏取消按钮
                                if (_activeDownloads.Count == 0)
                                {
                                    Dispatcher.Invoke(() =>
                                    {
                                        CancelAllBtn.Visibility = Visibility.Collapsed;
                                        CancelAllBtn.IsEnabled = true;
                                    });
                                }
                            }
                        });
                    }
                    catch (Exception ex)
                    {
                        SetStatus($"下载失败：{ex.Message}");
                        ResetButton(btn);
                        _activeDownloads.TryRemove(selectedMod.project_id, out _);
                        cts.Dispose();
                    }
                }
            }
            catch (Exception ex)
            {
                SetStatus($"获取版本信息失败：{ex.Message}");
                MacMessageBox.Show($"获取版本信息失败：{ex.Message}", "错误");
            }
            finally
            {
                // 如果是在获取版本或选目录时异常/取消，恢复按钮
                if (btn.Content?.ToString() == "获取中...")
                {
                    btn.IsEnabled = true;
                    btn.Content = originalContent;
                }
            }
        }

        #endregion

        #region 工具

        private void SetStatus(string text)
            => Dispatcher.BeginInvoke(() => StatusText.Text = text);

        /// <summary>恢复下载按钮原状</summary>
        private void ResetButton(Button btn)
        {
            btn.Content = "下载";
            btn.Background = (Brush)Application.Current.Resources["ThemePrimary"];
            btn.IsEnabled = true;
        }

        /// <summary>
        /// 递归查找可视化子元素（用于在 ListBox 容器里找到 DataTemplate 中的 Image）
        /// </summary>
        private static T? FindVisualChild<T>(DependencyObject parent, string name) where T : FrameworkElement
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
            {
                var child = VisualTreeHelper.GetChild(parent, i);
                if (child is T t && t.Name == name)
                    return t;
                var result = FindVisualChild<T>(child, name);
                if (result != null) return result;
            }
            return null;
        }

        // 鼠标在卡片内移动时，让径向光晕跟随鼠标
        private void ModCard_MouseMove(object sender, System.Windows.Input.MouseEventArgs e)
        {
            if (sender is Border border)
            {
                var glow = FindVisualChild<Border>(border, "HoverGlow");
                if (glow == null) return;

                // 1. 获取鼠标在卡片内的相对坐标
                System.Windows.Point mousePos = e.GetPosition(border);

                // 2. 计算相对百分比位置 (0.0 到 1.0)
                double xPercent = Math.Max(0, Math.Min(1, mousePos.X / border.ActualWidth));
                double yPercent = Math.Max(0, Math.Min(1, mousePos.Y / border.ActualHeight));

                // 3. 【核心修复】每次移动都创建一个全新的 RadialGradientBrush，避免修改被冻结的对象
                var newBrush = new System.Windows.Media.RadialGradientBrush
                {
                    Center = new System.Windows.Point(xPercent, yPercent),
                    GradientOrigin = new System.Windows.Point(xPercent, yPercent),
                    RadiusX = 0.6,
                    RadiusY = 0.6
                };

                // 添加颜色：中心是半透明蓝色，边缘全透明
                newBrush.GradientStops.Add(new System.Windows.Media.GradientStop(System.Windows.Media.Color.FromArgb(0x55, 0x3B, 0x82, 0xF6), 0));
                newBrush.GradientStops.Add(new System.Windows.Media.GradientStop(System.Windows.Media.Color.FromArgb(0x00, 0x3B, 0x82, 0xF6), 1));

                glow.Background = newBrush;

                // 4. 显示光晕
                glow.Opacity = 1;
            }
        }

        // 鼠标离开卡片时，隐藏光晕
        private void ModCard_MouseLeave(object sender, System.Windows.Input.MouseEventArgs e)
        {
            if (sender is Border border)
            {
                var glow = FindVisualChild<Border>(border, "HoverGlow");
                if (glow != null)
                {
                    // 隐藏光晕
                    glow.Opacity = 0;
                }
            }
        }

        #endregion
    }
}
