using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace WpfJavaLauncher.Views
{
    /// <summary>版本列表展示项（折叠列表与最新版本卡片共用）</summary>
    public class VersionDisplayItem
    {
        public string Id { get; set; } = "";
        public string ReleaseTime { get; set; } = "";
        public string Type { get; set; } = ""; // release / snapshot / old_alpha / old_beta
    }

    /// <summary>
    /// 下载页：原版下载、Fabric/NeoForge 一键安装、整合包导入。
    /// 所有下载逻辑从 MainWindow 迁出，逻辑原样保留，仅修复迁移中发现的 bug。
    /// </summary>
    public partial class DownloadView : UserControl
    {
        private readonly LauncherContext _ctx;
        private bool _isDownloading;
        private int _downloadThreads = 16;

        // ===== 版本选择状态 =====
        private readonly List<VersionDisplayItem> _allVersions = new();
        private string _selectedVersion = "";
        private bool _versionsLoaded;

        public DownloadView(LauncherContext ctx)
        {
            _ctx = ctx;
            InitializeComponent();

            // 用 DownloadService 的当前值回填线程数输入框，避免 XAML 写死和代码默认值不一致
            ThreadCountBox.Text = _ctx.DownloadService.DownloadThreads.ToString();

            // 读取保存的下载源配置
            string savedSource = _ctx.Settings.DownloadSource;
            if (!string.IsNullOrEmpty(savedSource))
            {
                foreach (ComboBoxItem item in SourceCombo.Items)
                {
                    if (item.Tag?.ToString() == savedSource)
                    {
                        SourceCombo.SelectedItem = item;
                        break;
                    }
                }
            }
            _ctx.DownloadService.DownloadSource = savedSource;

            FetchVersionsBtn.Click += FetchVersionsBtn_Click;
            DownloadBtn.Click += DownloadBtn_Click;
            CancelDownloadBtn.Click += CancelDownloadBtn_Click;
            FabricBtn.Click += FabricBtn_Click;
            QuiltBtn.Click += QuiltBtn_Click;
            ForgeBtn.Click += ForgeBtn_Click;
            NeoForgeBtn.Click += NeoForgeBtn_Click;
            ImportModpackBtn.Click += ImportModpackBtn_Click;
            SourceCombo.SelectionChanged += SourceCombo_SelectionChanged;

            // 首次显示时自动拉取在线版本列表（弹窗打开即有内容，不用先点刷新）
            Loaded += DownloadView_Loaded;
            // 【核心修复】订阅全局取消事件，当悬浮球点取消时，强制打断本地下载
            _ctx.CancelAllRequested += () =>
            {
                Dispatcher.Invoke(() =>
                {
                    if (_isDownloading)
                    {
                        SetDownloadStatus("❌ 下载已被悬浮球取消。");
                        _isDownloading = false;
                        _ctx.IsDownloading = false;
                        _ctx.HasActiveDownload = false; // 关掉悬浮球
                        
                        // 恢复按钮状态
                        DownloadBtn.Content = "开始下载";
                        SetBusy(false);
                        CancelDownloadBtn.Visibility = Visibility.Collapsed;
                    }
                });
            };
        }

        private async void DownloadView_Loaded(object sender, RoutedEventArgs e)
        {
            if (_versionsLoaded) return;
            _versionsLoaded = true;
            await LoadVersionsAsync();
        }

        #region 工具

        private void AppendLog(string msg) => _ctx.LogCallback(msg);

        // 供 MainWindow 路由 DownloadService 的进度/状态回调
        public void SetDownloadProgress(int value) 
        { 
            Dispatcher.BeginInvoke(() => 
            {
                DownloadProgress.Value = value; 
                _ctx.GlobalDownloadProgress = value; // 【修复】同步给悬浮球
            }); 
        }
        public void SetDownloadStatus(string text) => Dispatcher.BeginInvoke(() => DownloadStatus.Text = text);

        /// <summary>下载源切换事件</summary>
        private void SourceCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (SourceCombo.SelectedItem is ComboBoxItem item && item.Tag is string source)
            {
                _ctx.DownloadService.DownloadSource = source;
                _ctx.Settings.DownloadSource = source;
                _ctx.SaveSettings();
                AppendLog($"[提示] 下载源已切换为：{(source == "bmclapi" ? "国内镜像" : "官方直连")}\r\n");
            }
        }

        /// <summary>统一忙闲状态：设置标志位并禁用全部操作按钮（修复：NeoForge 原来多处手动复位易漏）</summary>
        private void SetBusy(bool busy)
        {
            _isDownloading = busy;
            _ctx.IsDownloading = busy;
            DownloadBtn.IsEnabled = !busy;
            FabricBtn.IsEnabled = !busy;
            QuiltBtn.IsEnabled = !busy;
            ForgeBtn.IsEnabled = !busy;   // 加上这行
            NeoForgeBtn.IsEnabled = !busy;
            ImportModpackBtn.IsEnabled = !busy;
        }

        /// <summary>下载/安装完成后通知启动页刷新版本下拉框</summary>
        private void NotifyVersionsChanged()
        {
            // 强制同步刷新，防止 Dispatcher 排队导致扫的时候文件还没写完
            _ctx.NotifyVersionsChanged();
        }

        #endregion

        #region 版本列表

        private async void FetchVersionsBtn_Click(object sender, RoutedEventArgs e)
            => await LoadVersionsAsync();

        /// <summary>拉取在线版本清单，分流到正式版/预览版/远古版三个折叠列表，并填充最新版本卡片</summary>
        private async Task LoadVersionsAsync()
        {
            try
            {
                SetDownloadStatus("正在获取版本列表...");
                const string manifestUrl = "https://launchermeta.mojang.com/mc/game/version_manifest.json";
                var token = _ctx.DownloadService.GetGlobalToken(); // 获取取消令牌
                var manifestJson = await _ctx.HttpClient.GetStringAsync(manifestUrl, token);
                var manifest = JsonSerializer.Deserialize<VersionManifest>(manifestJson,
                    new JsonSerializerOptions { PropertyNameCaseInsensitive = true });

                if (manifest?.versions == null)
                {
                    SetDownloadStatus("获取版本列表失败：返回数据为空。");
                    return;
                }

                _allVersions.Clear();
                ReleaseListBox.Items.Clear();
                SnapshotListBox.Items.Clear();
                OldListBox.Items.Clear();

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

                    if (v.type == "release") { ReleaseListBox.Items.Add(item); releaseCount++; }
                    else if (v.type == "snapshot") { SnapshotListBox.Items.Add(item); snapshotCount++; }
                    else { OldListBox.Items.Add(item); oldCount++; } // old_alpha / old_beta
                }

                // 没有内容的分类直接隐藏，避免空面板占地方
                OldExpander.Visibility = oldCount > 0 ? Visibility.Visible : Visibility.Collapsed;
                SnapshotExpander.Visibility = snapshotCount > 0 ? Visibility.Visible : Visibility.Collapsed;

                // 顶部最新版本卡片
                var latestRelease = _allVersions.FirstOrDefault(x => x.Type == "release");
                if (latestRelease != null)
                {
                    LatestReleaseVersion.Text = latestRelease.Id;
                    LatestReleaseTime.Text = $"最新正式版 · {latestRelease.ReleaseTime}";
                    LatestReleasePanel.Tag = latestRelease.Id;
                }

                var latestSnapshot = _allVersions.FirstOrDefault(x => x.Type == "snapshot");
                if (latestSnapshot != null)
                {
                    LatestSnapshotVersion.Text = latestSnapshot.Id;
                    LatestSnapshotTime.Text = $"最新预览版 · {latestSnapshot.ReleaseTime}";
                    LatestSnapshotPanel.Tag = latestSnapshot.Id;
                }

                // 默认选中最新正式版（用户不动也能直接下载），但不覆盖用户已有的手动选择
                if (string.IsNullOrEmpty(_selectedVersion) && latestRelease != null)
                    SelectVersion(latestRelease.Id);

                SetDownloadStatus($"成功获取 {_allVersions.Count} 个版本（正式版 {releaseCount}、预览版 {snapshotCount}、远古版 {oldCount}）。");
            }
            catch (Exception ex)
            {
                // 失败的“加载中…”不能一直挂着，给明确提示
                LatestReleaseVersion.Text = "获取失败";
                LatestReleaseTime.Text = "检查网络后点右上角刷新重试";
                LatestSnapshotVersion.Text = "获取失败";
                LatestSnapshotTime.Text = "检查网络后点右上角刷新重试";
                SetDownloadStatus($"获取版本失败：{ex.Message}（可点右上角「刷新」重试）");
            }
        }

        /// <summary>三个列表共用一个选择逻辑，选中时互斥取消并同步“当前选择”</summary>
        private void VersionList_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (sender is not ListBox listBox || listBox.SelectedItem is not VersionDisplayItem item)
                return;

            // 互斥：取消其它两个列表的选中态
            foreach (var other in new[] { ReleaseListBox, SnapshotListBox, OldListBox })
            {
                if (!ReferenceEquals(other, listBox) && other.SelectedItem != null)
                    other.SelectedItem = null;
            }

            SelectVersion(item.Id);
        }

        /// <summary>点击最新版本卡片（正式版/预览版）</summary>
        private void LatestPanel_Click(object sender, MouseButtonEventArgs e)
        {
            if (sender is FrameworkElement fe && fe.Tag is string versionId && !string.IsNullOrEmpty(versionId))
            {
                // 手动点卡片时清空列表选中态，避免两处高亮
                ReleaseListBox.SelectedItem = null;
                SnapshotListBox.SelectedItem = null;
                OldListBox.SelectedItem = null;
                SelectVersion(versionId);
            }
        }

        /// <summary>统一更新当前选择：文字提示 + 最新卡片的选中高亮</summary>
        private void SelectVersion(string versionId)
        {
            _selectedVersion = versionId;
            SelectedVersionText.Text = $"当前选择：{versionId}";

            var highlight = new SolidColorBrush(Color.FromRgb(0xE5, 0xF0, 0xFF));
            LatestReleasePanel.Background = (LatestReleasePanel.Tag as string) == versionId ? highlight : Brushes.Transparent;
            LatestSnapshotPanel.Background = (LatestSnapshotPanel.Tag as string) == versionId ? highlight : Brushes.Transparent;
        }

        #endregion

        #region 下载原版

        private async void DownloadBtn_Click(object sender, RoutedEventArgs e)
        {
            if (_isDownloading) return;

            _ctx.DownloadService.DownloadSource = (SourceCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "bmclapi";

            if (_ctx.IsLaunching)
            {
                SetDownloadStatus("游戏正在启动中，请稍后再下载。");
                return;
            }

            try
            {
                if (!int.TryParse(ThreadCountBox.Text, out _downloadThreads) || _downloadThreads <= 0)
                {
                    _downloadThreads = _ctx.DownloadService.DownloadThreads;
                }
                _ctx.DownloadService.DownloadThreads = _downloadThreads;

                SetBusy(true);
                DownloadBtn.Content = "正在下载...";
                DownloadProgress.Value = 0;
                DownloadProgress.IsIndeterminate = false;

                // 显示取消按钮
                CancelDownloadBtn.Visibility = Visibility.Visible;
                CancelDownloadBtn.IsEnabled = true;

                // 每次开始下载前，重置取消令牌
                _ctx.DownloadService.ResetCancellation();

                _ctx.HasActiveDownload = true;
                _ctx.CurrentDownloadTaskName = "Minecraft 下载";
                await DownloadMinecraft(); 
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
                DownloadBtn.Content = "开始下载";
                SetBusy(false);
                // 【修复】下载结束，关掉悬浮球
                _ctx.HasActiveDownload = false;
                CancelDownloadBtn.Visibility = Visibility.Collapsed;
                CancelDownloadBtn.IsEnabled = true;
            }
        }

        private void CancelDownloadBtn_Click(object sender, RoutedEventArgs e)
        {
            // 调用带清理功能的方法：取消网络请求 + 删除 .part 残留
            _ctx.DownloadService.CancelAndCleanupAllDownloads();

            SetDownloadStatus("正在取消下载并清理残留...");
            CancelDownloadBtn.IsEnabled = false; // 防止连续点击

            // 解开全局状态，让 MainWindow 知道现在没在下载
            _isDownloading = false;
            _ctx.IsDownloading = false;
        }

        private async Task DownloadMinecraft()
        {
            // 版本来自折叠列表 / 最新版本卡片的选择
            string originalVersion = _selectedVersion;
            if (string.IsNullOrEmpty(originalVersion))
            {
                SetDownloadStatus("请先在上方列表或最新版本卡片中选择一个版本。");
                return;
            }

            // 获取用户填写的自定义版本名
            string customName = CustomVersionNameBox?.Text?.Trim() ?? "";
            string finalVersionName = string.IsNullOrEmpty(customName) ? originalVersion : customName;

            // 简单的文件夹命名合法性检查（防呆）
            if (finalVersionName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            {
                SetDownloadStatus("自定义版本名包含非法字符（如 : * ? \" < > | 等），请修改。");
                return;
            }

            const string manifestUrl = "https://launchermeta.mojang.com/mc/game/version_manifest.json";

            SetDownloadProgress(0);
            SetDownloadStatus("正在获取版本清单...");

            // 获取全局取消令牌
            var token = _ctx.DownloadService.GetGlobalToken();
            var manifestJson = await _ctx.HttpClient.GetStringAsync(manifestUrl, token);
            var manifest = JsonSerializer.Deserialize<VersionManifest>(manifestJson,
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true });

            // 必须用原版名字去查下载列表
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
                null, // progress 回调
                token); // <--- 【核心修复】传入 token，取消才有效
            SetDownloadProgress(100);

            if (finalVersionName != originalVersion)
            {
                var jsonNode = System.Text.Json.Nodes.JsonNode.Parse(versionJsonText);
                if (jsonNode != null)
                {
                    jsonNode["id"] = finalVersionName;
                    jsonNode.AsObject().Remove("jar"); // 防止它去父版本目录找 jar

                    // 【核心修复】在 JSON 里私藏一个字段，记录它的真实原版版本号
                    jsonNode["custom_origin_version"] = originalVersion;

                    versionJsonText = jsonNode.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
                }
            }

            // 【核心修复】在落盘 JSON 和刷新列表前，再检查一次是否已经取消
            token.ThrowIfCancellationRequested();

            string jsonPath = Path.Combine(saveDir, $"{finalVersionName}.json");
            File.WriteAllText(jsonPath, versionJsonText);

            string minecraftDir = Path.Combine(Path.GetDirectoryName(Environment.ProcessPath)!, ".minecraft");

            // 下载 libraries
            SetDownloadStatus($"正在下载 {finalVersionName} 的 libraries...");
            await _ctx.DownloadService.DownloadMissingLibrariesAsync(jsonPath, minecraftDir, _ctx.LaunchService);

            // 下载 assets
            SetDownloadStatus($"正在下载 {finalVersionName} 的 Assets 资源...");
            await _ctx.DownloadService.DownloadAssetsAsync(jsonPath, minecraftDir);

            // 【核心修复】全都下完了，再检查一次，如果中途被取消，就不刷新版本列表
            token.ThrowIfCancellationRequested();

            SetDownloadStatus($"下载完成！文件已保存到：{savePath}");
            NotifyVersionsChanged();
        }

        #endregion

        #region 原版解析辅助（Fabric/NeoForge 共用）

        /// <summary>
        /// 通过读取版本 JSON，推断它到底基于哪个真实原版（支持纯自定义名字如 "我的mc"）
        /// </summary>
        private string? GetRealVanillaVersion(string selectedName, string minecraftDir)
        {
            string versionDir = Path.Combine(minecraftDir, "versions", selectedName);
            string jsonPath = Path.Combine(versionDir, $"{selectedName}.json");
            if (!File.Exists(jsonPath)) return null;

            try
            {
                string text = File.ReadAllText(jsonPath);
                using var doc = JsonDocument.Parse(text);
                var root = doc.RootElement;

                // 1. 如果是 Fabric/NeoForge 等子版本，直接看 inheritsFrom 或 jar
                if (root.TryGetProperty("inheritsFrom", out var inherit) && inherit.ValueKind == JsonValueKind.String)
                    return inherit.GetString();
                if (root.TryGetProperty("jar", out var jar) && jar.ValueKind == JsonValueKind.String)
                    return jar.GetString();

                // 2. 如果名字里带标准版本号（如 "我的1.21.11"），正则直接抽
                var match = System.Text.RegularExpressions.Regex.Match(selectedName, @"(\d+\.\d+(\.\d+)?)");
                if (match.Success && File.Exists(Path.Combine(minecraftDir, "versions", match.Value, $"{match.Value}.json")))
                    return match.Value;

                // 3. 如果名字里纯中文（如 "我的mc"），走文件大小/哈希匹配方案
                string jarPath = Path.Combine(versionDir, $"{selectedName}.jar");
                if (File.Exists(jarPath))
                {
                    long targetSize = new FileInfo(jarPath).Length;

                    // 遍历本地所有原版（没有 inheritsFrom 的版本）
                    foreach (var dir in Directory.GetDirectories(Path.Combine(minecraftDir, "versions")))
                    {
                        string vName = Path.GetFileName(dir);
                        string vJson = Path.Combine(dir, $"{vName}.json");
                        string vJar = Path.Combine(dir, $"{vName}.jar");

                        if (vName == selectedName) continue; // 跳过自己
                        if (!File.Exists(vJson) || !File.Exists(vJar)) continue;

                        // 确保它是纯原版
                        var vText = File.ReadAllText(vJson);
                        if (vText.Contains("\"inheritsFrom\"") || vText.Contains("\"jar\"")) continue;

                        // 核心判断：如果找到了一模一样大小的原版 jar
                        if (new FileInfo(vJar).Length == targetSize)
                        {
                            return vName;
                        }
                    }
                }

                // 4. 实在找不到，返回用户选的名字，让 API 去报错，我们拿到报错信息
                return selectedName!;
            }
            catch
            {
                return null;
            }
        }

        private List<string> GetLocalVanillaVersions()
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

        private string? ShowVanillaSelectionDialog(string title)
        {
            var localVanilla = GetLocalVanillaVersions();
            if (localVanilla.Count == 0)
            {
                MacMessageBox.Show("本地没有找到任何原版游戏，请先在下载页下载一个原版。", "提示");
                return null;
            }

            // 如果只有一个版本，直接帮用户选了，省得弹窗
            if (localVanilla.Count == 1)
            {
                return localVanilla[0];
            }

            // 【核心修复】使用漂亮的 MacDialog 替代原生 Window
            var dialog = new MacDialog(title, "请选择要基于哪个原版安装：", true, localVanilla);
            dialog.Owner = Window.GetWindow(this);
            dialog.ShowDialog();

            if (dialog.Result && !string.IsNullOrEmpty(dialog.SelectedValue))
            {
                return dialog.SelectedValue;
            }
            return null;
        }

        #endregion

        #region 模组加载器安装（逻辑已抽离到 ModLoaderInstaller）

        private async void FabricBtn_Click(object sender, RoutedEventArgs e)
        {
            if (_isDownloading) return;
            
            // 直接使用界面上选中的版本
            string? selectedVersion = _selectedVersion;
            if (string.IsNullOrEmpty(selectedVersion))
            {
                MacMessageBox.Show("请先在上方列表中选择一个原版版本！", "提示");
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
                    NotifyVersionsChanged();
                    MacMessageBox.Show($"Fabric 已成功安装到版本列表！\n请前往「启动游戏」页面启动。", "安装成功");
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

        private async void QuiltBtn_Click(object sender, RoutedEventArgs e)
        {
            if (_isDownloading) return;
            
            string? selectedVersion = _selectedVersion;
            if (string.IsNullOrEmpty(selectedVersion))
            {
                MacMessageBox.Show("请先在上方列表中选择一个原版版本！", "提示");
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
                    NotifyVersionsChanged();
                    MacMessageBox.Show($"Quilt 已成功安装到版本列表！\n请前往「启动游戏」页面启动。", "安装成功");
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
        private async void ForgeBtn_Click(object sender, RoutedEventArgs e)
        {
            if (_isDownloading) return;
            _ctx.DownloadService.DownloadSource = (SourceCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "bmclapi";

            string? selectedVersion = _selectedVersion;
            if (string.IsNullOrEmpty(selectedVersion))
            {
                MacMessageBox.Show("请先在上方列表中选择一个原版版本！", "提示");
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
                    NotifyVersionsChanged();
                    MacMessageBox.Show("Forge 已成功安装到版本列表！\n请前往「启动游戏」页面启动。", "安装成功");
                }
            }
            catch (Exception ex)
            {
                SetDownloadStatus($"安装 Forge 失败：{ex.Message}");
                AppendLog($"\r\n[致命错误] {ex.ToString()}\r\n");
            }
            finally
            {
                SetBusy(false);
                _ctx.HasActiveDownload = false;
            }
        }        
        private async void NeoForgeBtn_Click(object sender, RoutedEventArgs e)
        {
            if (_isDownloading) return;
            _ctx.DownloadService.DownloadSource = (SourceCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "bmclapi";

            string? selectedVersion = _selectedVersion;
            if (string.IsNullOrEmpty(selectedVersion))
            {
                MacMessageBox.Show("请先在上方列表中选择一个原版版本！", "提示");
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
                    NotifyVersionsChanged();
                    MacMessageBox.Show("NeoForge 已静默安装完毕！\n请前往「启动游戏」页面启动。", "安装成功");
                }
            }
            catch (Exception ex)
            {
                SetDownloadStatus($"安装失败：{ex.Message}");
                AppendLog($"\r\n[致命错误] {ex.ToString()}\r\n");
            }
            finally
            {
                SetBusy(false);
                _ctx.HasActiveDownload = false;
            }
        }

        #endregion

        #region 整合包导入

        private async void ImportModpackBtn_Click(object sender, RoutedEventArgs e)
        {
            _ctx.DownloadService.DownloadSource = (SourceCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "bmclapi";

            var openFileDialog = new Microsoft.Win32.OpenFileDialog
            {
                Filter = "Minecraft 整合包 (*.mrpack)|*.mrpack",
                Title = "选择要导入的 Modrinth 整合包"
            };

            if (openFileDialog.ShowDialog() != true) return;

            string modpackPath = openFileDialog.FileName;
            string modpackName = Path.GetFileNameWithoutExtension(modpackPath);
            modpackName = string.Join("_", modpackName.Split(Path.GetInvalidFileNameChars()));
            if (string.IsNullOrWhiteSpace(modpackName)) modpackName = "ImportedModpack";

            string minecraftDir = Path.Combine(Path.GetDirectoryName(Environment.ProcessPath)!, ".minecraft");
            string targetVersionDir = Path.Combine(minecraftDir, "versions", modpackName);
            string gameDir = targetVersionDir; // 【修改】直接就是版本根目录，不要 game 了
            string tempExtractDir = Path.Combine(Path.GetTempPath(), "LLL_Modpack_" + Guid.NewGuid().ToString("N"));

            SetBusy(true);
            DownloadBtn.Content = "正在下载...";
            DownloadProgress.Value = 0;
            DownloadProgress.IsIndeterminate = false;

            // 【修复】通知全局悬浮球开始工作
            _ctx.HasActiveDownload = true;
            _ctx.GlobalDownloadProgress = 0;
            _ctx.CurrentDownloadTaskName = $"Minecraft {_selectedVersion}";

            try
            {
                // 1. 安全解压（防 Zip Slip 路径遍历攻击 CWE-22）
                Directory.CreateDirectory(tempExtractDir);
                string tempRootFull = Path.GetFullPath(tempExtractDir);
                using var zipArchive = System.IO.Compression.ZipFile.OpenRead(modpackPath);
                foreach (var entry in zipArchive.Entries)
                {
                    string entryFullName = entry.FullName.Replace('/', Path.DirectorySeparatorChar);
                    string destPath = Path.GetFullPath(Path.Combine(tempExtractDir, entryFullName));
                    // 校验目标路径必须在 tempExtractDir 内，防止 ../ 越界写入缓存目录之外
                    if (!destPath.StartsWith(tempRootFull + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
                        && destPath != tempRootFull)
                    {
                        SetDownloadStatus($"整合包包含非法路径条目，已跳过：{entry.FullName}");
                        continue;
                    }
                    if (string.IsNullOrEmpty(entry.Name))
                    {
                        // 目录条目：只创建目录
                        Directory.CreateDirectory(destPath);
                        continue;
                    }
                    // 文件条目：创建父目录后解压
                    Directory.CreateDirectory(Path.GetDirectoryName(destPath)!);
                    entry.ExtractToFile(destPath, true);
                }

                // 2. 读取 modrinth.index.json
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

                if (string.IsNullOrEmpty(mcVersion))
                {
                    SetDownloadStatus("整合包未指定 Minecraft 版本！");
                    return;
                }

                if (string.IsNullOrEmpty(fabricVersion))
                {
                    SetDownloadStatus("目前仅支持 Fabric 整合包（未找到 fabric-loader 依赖）。");
                    return;
                }

                // 3. 检查原版
                string vanillaJsonPath = Path.Combine(minecraftDir, "versions", mcVersion, $"{mcVersion}.json");
                if (!File.Exists(vanillaJsonPath))
                {
                    SetDownloadStatus($"请先在下载页下载原版 {mcVersion}！");
                    return;
                }

                // 4. 请求 Fabric API 获取对应 Loader 版本
                SetDownloadStatus($"检测到 MC {mcVersion} + Fabric {fabricVersion}，正在配置基础环境...");
                string fabricJsonUrl = $"https://meta.fabricmc.net/v2/versions/loader/{mcVersion}/{fabricVersion}/profile/json";
                string fabricJsonText = await _ctx.HttpClient.GetStringAsync(fabricJsonUrl);

                // 5. 合并 JSON
                var vanillaNode = System.Text.Json.Nodes.JsonNode.Parse(await File.ReadAllTextAsync(vanillaJsonPath));
                var fabricNode = System.Text.Json.Nodes.JsonNode.Parse(fabricJsonText);
                if (vanillaNode == null || fabricNode == null) throw new Exception("解析 JSON 失败");

                // mainClass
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

                // 合并 libraries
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

                // 合并 arguments
                var vanillaArgs = vanillaNode["arguments"];
                var fabricArgs = fabricNode["arguments"];

                if (fabricArgs is System.Text.Json.Nodes.JsonObject fArgsObj)
                {
                    if (vanillaArgs is System.Text.Json.Nodes.JsonObject vArgsObj)
                    {
                        // 合并 jvm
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

                        // 合并 game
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
                Directory.CreateDirectory(gameDir); // 创建 game 目录
                string targetJsonPath = Path.Combine(targetVersionDir, $"{modpackName}.json");
                await File.WriteAllTextAsync(targetJsonPath, vanillaNode.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));

                // ===== 6. 多线程并发下载 Mods（镜像降级版） =====
                int totalMods = manifest.files?.Count ?? 0;
                Directory.CreateDirectory(Path.Combine(gameDir, "mods"));
                int downloadedMods = 0;
                int failedMods = 0;

                // 修复：原来写死 15 线程，这里用用户设置的下载线程数
                var parallelOptions = new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, _ctx.DownloadService.DownloadThreads) };

                if (manifest.files != null && manifest.files.Count > 0)
                {
                    await Parallel.ForEachAsync(manifest.files, parallelOptions, async (file, token) =>
                    {
                        if (file.downloads == null || file.downloads.Count == 0) return;

                        string originalUrl = file.downloads[0];
                        string fileName = Path.GetFileName(file.path);

                        string relativePath = file.path;
                        if (relativePath.StartsWith("mods/"))
                        {

                        }
                        string savePath = Path.Combine(targetVersionDir, relativePath.Replace("/", "\\"));
                        Directory.CreateDirectory(Path.GetDirectoryName(savePath)!);

                        int current = Interlocked.Increment(ref downloadedMods);
                        if (current % 5 == 0 || current == totalMods)
                        {
                            SetDownloadProgress((int)((double)current / totalMods * 100));
                            SetDownloadStatus($"正在并发下载 Mod {current}/{totalMods}...");
                        }

                        if (File.Exists(savePath)) return;

                        try
                        {
                            await _ctx.DownloadService.DownloadFileWithRetryAsync(originalUrl, savePath);
                        }
                        catch (Exception ex)
                        {
                            Interlocked.Increment(ref failedMods);
                            AppendLog($"  [放弃] {fileName} 下载失败：{ex.Message}\r\n");
                        }
                    });
                }

                // 7. 解压 overrides 配置文件（解压到 game 目录）
                string overridesDir = Path.Combine(tempExtractDir, "overrides");
                if (Directory.Exists(overridesDir))
                {
                    SetDownloadStatus("正在解压配置文件...");
                    await Task.Run(() =>
                    {
                        foreach (var file in Directory.GetFiles(overridesDir, "*.*", SearchOption.AllDirectories))
                        {
                            string relativePath = Path.GetRelativePath(overridesDir, file);
                            string destPath = Path.Combine(gameDir, relativePath); // 解压到 game 目录
                            Directory.CreateDirectory(Path.GetDirectoryName(destPath)!);
                            File.Copy(file, destPath, true);
                        }
                    });
                }

                // 8. 清理临时文件
                try { Directory.Delete(tempExtractDir, true); } catch { }

                SetDownloadStatus($"整合包 {modpackName} 导入成功！");
                SetDownloadProgress(100);
                NotifyVersionsChanged();
                MacMessageBox.Show($"整合包 {modpackName} 导入成功！\n请前往「启动游戏」页面启动。", "导入成功", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                SetDownloadStatus($"导入整合包失败：{ex.Message}");
                AppendLog($"[致命错误] {ex}\r\n");
            }
            finally
            {
                SetBusy(false);
                _ctx.HasActiveDownload = false;
                try { if (Directory.Exists(tempExtractDir)) Directory.Delete(tempExtractDir, true); } catch { }
            }
        }

        #endregion
    }
}
