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

namespace WpfJavaLauncher.Views
{
    /// <summary>
    /// 下载页：原版下载、Fabric/NeoForge 一键安装、整合包导入。
    /// 所有下载逻辑从 MainWindow 迁出，逻辑原样保留，仅修复迁移中发现的 bug。
    /// </summary>
    public partial class DownloadView : UserControl
    {
        private readonly LauncherContext _ctx;
        private bool _isDownloading;
        private int _downloadThreads = 15;

        public DownloadView(LauncherContext ctx)
        {
            _ctx = ctx;
            InitializeComponent();

            VersionCombo.Items.Add("1.12.2");
            VersionCombo.SelectedIndex = 0;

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
            NeoForgeBtn.Click += NeoForgeBtn_Click;
            ImportModpackBtn.Click += ImportModpackBtn_Click;
            SourceCombo.SelectionChanged += SourceCombo_SelectionChanged;
        }

        #region 工具

        private void AppendLog(string msg) => _ctx.LogCallback(msg);

        // 供 MainWindow 路由 DownloadService 的进度/状态回调
        public void SetDownloadProgress(int value) => Dispatcher.BeginInvoke(() => DownloadProgress.Value = value);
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
            ImportModpackBtn.IsEnabled = !busy;
            NeoForgeBtn.IsEnabled = !busy;
        }

        /// <summary>下载/安装完成后通知启动页刷新版本下拉框</summary>
        private void NotifyVersionsChanged() => Dispatcher.BeginInvoke(() => _ctx.NotifyVersionsChanged());

        #endregion

        #region 版本列表

        private async void FetchVersionsBtn_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                SetDownloadStatus("正在获取版本列表...");
                const string manifestUrl = "https://launchermeta.mojang.com/mc/game/version_manifest.json";
                var manifestJson = await _ctx.HttpClient.GetStringAsync(manifestUrl);
                var manifest = JsonSerializer.Deserialize<VersionManifest>(manifestJson,
                    new JsonSerializerOptions { PropertyNameCaseInsensitive = true });

                if (manifest?.versions != null)
                {
                    VersionCombo.Items.Clear();
                    foreach (var v in manifest.versions)
                    {
                        if (v.type == "release")
                        {
                            VersionCombo.Items.Add(v.id);
                        }
                    }

                    if (VersionCombo.Items.Count > 0)
                    {
                        VersionCombo.SelectedIndex = 0;
                    }
                    SetDownloadStatus($"成功获取 {VersionCombo.Items.Count} 个版本。");
                }
            }
            catch (Exception ex)
            {
                SetDownloadStatus($"获取版本失败：{ex.Message}");
            }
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
                    _downloadThreads = 15;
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
            string originalVersion = VersionCombo.SelectedItem?.ToString() ?? "1.12.2";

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

            var manifestJson = await _ctx.HttpClient.GetStringAsync(manifestUrl);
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
            var versionJsonText = await _ctx.HttpClient.GetStringAsync(entry.url);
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

            await _ctx.DownloadService.DownloadFileWithRetryAsync(jarUrl, savePath);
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

            File.WriteAllText(Path.Combine(saveDir, $"{finalVersionName}.json"), versionJsonText);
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

        #region Fabric 一键安装

        private async void FabricBtn_Click(object sender, RoutedEventArgs e)
        {
            if (_isDownloading) return;

            _ctx.DownloadService.DownloadSource = (SourceCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "bmclapi";

            // 让用户弹窗选择（可以选到自定义名字的版本）
            string? selectedVersion = ShowVanillaSelectionDialog("选择 Fabric 基础原版");
            if (string.IsNullOrEmpty(selectedVersion)) return;

            selectedVersion = selectedVersion.Trim();
            string minecraftDir = Path.Combine(Path.GetDirectoryName(Environment.ProcessPath)!, ".minecraft");

            // 解析真实原版版本号
            string? realVanillaVersion = GetRealVanillaVersion(selectedVersion, minecraftDir);
            if (string.IsNullOrEmpty(realVanillaVersion))
            {
                SetDownloadStatus($"无法解析版本 {selectedVersion} 的真实原版对应关系，请确保它是基于标准原版下载的。");
                return;
            }

            string baseVersion = realVanillaVersion;

            try
            {
                SetBusy(true);
                SetDownloadStatus($"检测到本地原版 {baseVersion}，正在获取 Fabric 版本信息...");
                SetDownloadProgress(0);

                AppendLog($"请求 Fabric 版本列表的 URL: https://meta.fabricmc.net/v2/versions/loader/{baseVersion}\r\n");
                // 1. 获取 Fabric Loader 版本列表
                var loaderJson = await _ctx.HttpClient.GetStringAsync($"https://meta.fabricmc.net/v2/versions/loader/{baseVersion}");
                var loaders = JsonSerializer.Deserialize<List<FabricLoaderEntry>>(loaderJson);
                if (loaders == null || loaders.Count == 0)
                {
                    SetDownloadStatus($"未找到适配 {baseVersion} 的 Fabric 版本");
                    return;
                }

                string loaderVersion = loaders[0].loader.version;
                string fabricVersionName = $"fabric-loader-{loaderVersion}-{baseVersion}";

                SetDownloadStatus($"正在下载 Fabric {loaderVersion} 的依赖...");

                // 2. 下载 Fabric 的 JSON
                string fabricJsonUrl = $"https://meta.fabricmc.net/v2/versions/loader/{baseVersion}/{loaderVersion}/profile/json";
                string fabricJsonText = await _ctx.HttpClient.GetStringAsync(fabricJsonUrl);

                // 3. 读取原版 JSON
                string vanillaJsonPath = Path.Combine(minecraftDir, "versions", baseVersion, $"{baseVersion}.json");
                if (!File.Exists(vanillaJsonPath))
                {
                    SetDownloadStatus("找不到原版 JSON，请先下载原版游戏");
                    return;
                }

                string vanillaJsonText = await File.ReadAllTextAsync(vanillaJsonPath);

                // 4. 极其安全的动态合并逻辑
                var vanillaNode = System.Text.Json.Nodes.JsonNode.Parse(vanillaJsonText);
                var fabricNode = System.Text.Json.Nodes.JsonNode.Parse(fabricJsonText);

                if (vanillaNode == null || fabricNode == null)
                {
                    SetDownloadStatus("解析 JSON 失败");
                    return;
                }

                // 替换 mainClass（Fabric 的 mainClass 是对象，需要提取 client 字段）
                var fabricMainClass = fabricNode["mainClass"];
                if (fabricMainClass is System.Text.Json.Nodes.JsonObject mainClassObj)
                {
                    var clientMain = mainClassObj["client"]?.ToString();
                    if (!string.IsNullOrEmpty(clientMain))
                        vanillaNode["mainClass"] = clientMain;
                    else
                        throw new Exception("Fabric JSON 里找不到 mainClass.client");
                }
                else
                {
                    var clientMain = fabricMainClass?.ToString();
                    if (!string.IsNullOrEmpty(clientMain))
                        vanillaNode["mainClass"] = clientMain;
                    else
                        throw new Exception("Fabric JSON 里 mainClass 为空");
                }
                // 设置 jar 继承，并且让最终生成的名字叫用户选择的那个名字
                vanillaNode["jar"] = baseVersion; // 依然依赖真实的原版 jar
                vanillaNode["id"] = selectedVersion;
                // inheritsFrom 用真实原版，否则启动器会找不到底层
                vanillaNode["inheritsFrom"] = baseVersion;

                // ====== 安全合并 libraries（带 ASM 去重版） ======
                try
                {
                    var vanillaLibs = vanillaNode["libraries"] as System.Text.Json.Nodes.JsonArray;
                    var fabricLibs = fabricNode["libraries"] as System.Text.Json.Nodes.JsonArray;

                    if (fabricLibs == null || fabricLibs.Count == 0)
                    {
                        throw new Exception("Fabric 官方 JSON 里没有 libraries 数组，网络可能被劫持了！");
                    }

                    if (vanillaLibs == null)
                    {
                        vanillaLibs = new System.Text.Json.Nodes.JsonArray();
                        vanillaNode["libraries"] = vanillaLibs;
                    }

                    // 【第一步】先把原版里的 org.ow2.asm 全删了，防止和 Fabric 的版本冲突
                    for (int i = vanillaLibs.Count - 1; i >= 0; i--)
                    {
                        var name = vanillaLibs[i]?["name"]?.ToString() ?? "";
                        if (name.StartsWith("org.ow2.asm:"))
                        {
                            vanillaLibs.RemoveAt(i);
                        }
                    }

                    // 【第二步】再追加 Fabric 的 libraries
                    foreach (var lib in fabricLibs)
                    {
                        if (lib != null)
                        {
                            vanillaLibs.Add(lib.DeepClone());
                        }
                    }
                    AppendLog($"  已成功合并 {fabricLibs.Count} 个 Fabric 依赖库（已剔除原版 ASM）\r\n");
                }
                catch (Exception ex)
                {
                    AppendLog($"  [致命错误] 合并 libraries 失败：{ex.Message}\r\n");
                    throw;
                }

                // ====== 安全合并 arguments ======
                var vanillaArgs = vanillaNode["arguments"];
                var fabricArgs = fabricNode["arguments"];

                if (fabricArgs is System.Text.Json.Nodes.JsonObject fArgsObj)
                {
                    if (vanillaArgs is System.Text.Json.Nodes.JsonObject vArgsObj)
                    {
                        // 1. 合并 jvm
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

                        // 2. 合并 game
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

                // 5. 保存合并后的 JSON 到本地
                // 文件名格式：fabric-用户自定义名
                string finalFabricVersionName = $"fabric-{selectedVersion}";
                string fabricDir = Path.Combine(minecraftDir, "versions", finalFabricVersionName);
                Directory.CreateDirectory(fabricDir);
                string newJsonPath = Path.Combine(fabricDir, $"{finalFabricVersionName}.json");

                string mergedJson = vanillaNode.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
                await File.WriteAllTextAsync(newJsonPath, mergedJson);

                SetDownloadStatus($"Fabric {fabricVersionName} 安装完成！已加入版本列表");
                SetDownloadProgress(100);
                NotifyVersionsChanged();
                MacMessageBox.Show($"Fabric {loaderVersion} 已成功安装到版本列表！\n请前往「启动游戏」页面启动。", "安装成功", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                SetDownloadStatus($"安装 Fabric 失败：{ex.Message}");
            }
            finally
            {
                SetBusy(false);
            }
        }

        #endregion

        #region Quilt 一键安装

        private async void QuiltBtn_Click(object sender, RoutedEventArgs e)
        {
            if (_isDownloading) return;

            _ctx.DownloadService.DownloadSource = (SourceCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "bmclapi";

            // 让用户弹窗选择（可以选到自定义名字的版本）
            string? selectedVersion = ShowVanillaSelectionDialog("选择 Quilt 基础原版");
            if (string.IsNullOrEmpty(selectedVersion)) return;

            selectedVersion = selectedVersion.Trim();
            string minecraftDir = Path.Combine(Path.GetDirectoryName(Environment.ProcessPath)!, ".minecraft");

            // 解析真实原版版本号
            string? realVanillaVersion = GetRealVanillaVersion(selectedVersion, minecraftDir);
            if (string.IsNullOrEmpty(realVanillaVersion))
            {
                SetDownloadStatus($"无法解析版本 {selectedVersion} 的真实原版对应关系，请确保它是基于标准原版下载的。");
                return;
            }

            string baseVersion = realVanillaVersion;

            try
            {
                SetBusy(true);
                SetDownloadStatus($"检测到本地原版 {baseVersion}，正在获取 Quilt 版本信息...");
                SetDownloadProgress(0);

                AppendLog($"请求 Quilt 版本列表的 URL: https://meta.quiltmc.org/v3/versions/loader/{baseVersion}\r\n");
                // 1. 获取 Quilt Loader 版本列表（API 结构与 Fabric 相同）
                var loaderJson = await _ctx.HttpClient.GetStringAsync($"https://meta.quiltmc.org/v3/versions/loader/{baseVersion}");
                var loaders = JsonSerializer.Deserialize<List<FabricLoaderEntry>>(loaderJson);
                if (loaders == null || loaders.Count == 0)
                {
                    SetDownloadStatus($"未找到适配 {baseVersion} 的 Quilt 版本");
                    return;
                }

                string loaderVersion = loaders[0].loader.version;
                string quiltVersionName = $"quilt-loader-{loaderVersion}-{baseVersion}";

                SetDownloadStatus($"正在下载 Quilt {loaderVersion} 的依赖...");

                // 2. 下载 Quilt 的 JSON
                string quiltJsonUrl = $"https://meta.quiltmc.org/v3/versions/loader/{baseVersion}/{loaderVersion}/profile/json";
                string quiltJsonText = await _ctx.HttpClient.GetStringAsync(quiltJsonUrl);

                // 3. 读取原版 JSON
                string vanillaJsonPath = Path.Combine(minecraftDir, "versions", baseVersion, $"{baseVersion}.json");
                if (!File.Exists(vanillaJsonPath))
                {
                    SetDownloadStatus("找不到原版 JSON，请先下载原版游戏");
                    return;
                }

                string vanillaJsonText = await File.ReadAllTextAsync(vanillaJsonPath);

                // 4. 极其安全的动态合并逻辑
                var vanillaNode = System.Text.Json.Nodes.JsonNode.Parse(vanillaJsonText);
                var quiltNode = System.Text.Json.Nodes.JsonNode.Parse(quiltJsonText);

                if (vanillaNode == null || quiltNode == null)
                {
                    SetDownloadStatus("解析 JSON 失败");
                    return;
                }

                // 替换 mainClass（Quilt 的 mainClass 是对象，需要提取 client 字段）
                var quiltMainClass = quiltNode["mainClass"];
                if (quiltMainClass is System.Text.Json.Nodes.JsonObject mainClassObj)
                {
                    var clientMain = mainClassObj["client"]?.ToString();
                    if (!string.IsNullOrEmpty(clientMain))
                        vanillaNode["mainClass"] = clientMain;
                    else
                        throw new Exception("Quilt JSON 里找不到 mainClass.client");
                }
                else
                {
                    var clientMain = quiltMainClass?.ToString();
                    if (!string.IsNullOrEmpty(clientMain))
                        vanillaNode["mainClass"] = clientMain;
                    else
                        throw new Exception("Quilt JSON 里 mainClass 为空");
                }
                // 设置 jar 继承，并且让最终生成的名字叫用户选择的那个名字
                vanillaNode["jar"] = baseVersion; // 依然依赖真实的原版 jar
                vanillaNode["id"] = selectedVersion;
                // inheritsFrom 用真实原版，否则启动器会找不到底层
                vanillaNode["inheritsFrom"] = baseVersion;

                // ====== 安全合并 libraries（带 ASM 去重版） ======
                try
                {
                    var vanillaLibs = vanillaNode["libraries"] as System.Text.Json.Nodes.JsonArray;
                    var quiltLibs = quiltNode["libraries"] as System.Text.Json.Nodes.JsonArray;

                    if (quiltLibs == null || quiltLibs.Count == 0)
                    {
                        throw new Exception("Quilt 官方 JSON 里没有 libraries 数组，网络可能被劫持了！");
                    }

                    if (vanillaLibs == null)
                    {
                        vanillaLibs = new System.Text.Json.Nodes.JsonArray();
                        vanillaNode["libraries"] = vanillaLibs;
                    }

                    // 【第一步】先把原版里的 org.ow2.asm 全删了，防止和 Quilt 的版本冲突
                    for (int i = vanillaLibs.Count - 1; i >= 0; i--)
                    {
                        var name = vanillaLibs[i]?["name"]?.ToString() ?? "";
                        if (name.StartsWith("org.ow2.asm:"))
                        {
                            vanillaLibs.RemoveAt(i);
                        }
                    }

                    // 【第二步】再追加 Quilt 的 libraries
                    foreach (var lib in quiltLibs)
                    {
                        if (lib != null)
                        {
                            vanillaLibs.Add(lib.DeepClone());
                        }
                    }
                    AppendLog($"  已成功合并 {quiltLibs.Count} 个 Quilt 依赖库（已剔除原版 ASM）\r\n");
                }
                catch (Exception ex)
                {
                    AppendLog($"  [致命错误] 合并 libraries 失败：{ex.Message}\r\n");
                    throw;
                }

                // ====== 安全合并 arguments ======
                var vanillaArgs = vanillaNode["arguments"];
                var quiltArgs = quiltNode["arguments"];

                if (quiltArgs is System.Text.Json.Nodes.JsonObject qArgsObj)
                {
                    if (vanillaArgs is System.Text.Json.Nodes.JsonObject vArgsObj)
                    {
                        // 1. 合并 jvm
                        if (qArgsObj["jvm"] is System.Text.Json.Nodes.JsonArray qJvm)
                        {
                            if (vArgsObj["jvm"] is System.Text.Json.Nodes.JsonArray vJvm)
                            {
                                foreach (var item in qJvm) vJvm.Add(item?.DeepClone());
                            }
                            else
                            {
                                vArgsObj["jvm"] = qJvm.DeepClone();
                            }
                        }

                        // 2. 合并 game
                        if (qArgsObj["game"] is System.Text.Json.Nodes.JsonArray qGame)
                        {
                            if (vArgsObj["game"] is System.Text.Json.Nodes.JsonArray vGame)
                            {
                                foreach (var item in qGame) vGame.Add(item?.DeepClone());
                            }
                            else
                            {
                                vArgsObj["game"] = qGame.DeepClone();
                            }
                        }
                    }
                    else
                    {
                        vanillaNode["arguments"] = qArgsObj.DeepClone();
                    }
                }

                // 5. 保存合并后的 JSON 到本地
                // 文件名格式：quilt-用户自定义名
                string finalQuiltVersionName = $"quilt-{selectedVersion}";
                string quiltDir = Path.Combine(minecraftDir, "versions", finalQuiltVersionName);
                Directory.CreateDirectory(quiltDir);
                string newJsonPath = Path.Combine(quiltDir, $"{finalQuiltVersionName}.json");

                string mergedJson = vanillaNode.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
                await File.WriteAllTextAsync(newJsonPath, mergedJson);

                SetDownloadStatus($"Quilt {quiltVersionName} 安装完成！已加入版本列表");
                SetDownloadProgress(100);
                NotifyVersionsChanged();
                MacMessageBox.Show($"Quilt {loaderVersion} 已成功安装到版本列表！\n请前往「启动游戏」页面启动。", "安装成功", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                SetDownloadStatus($"安装 Quilt 失败：{ex.Message}");
            }
            finally
            {
                SetBusy(false);
            }
        }

        #endregion

        #region NeoForge 静默安装

        // ===== 静默安装核心逻辑（转译自 MeowLauncher） =====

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

            // 2. 提取 maven 自带的库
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

                    // 1. 下载 artifact（主 jar）
                    if (dl.TryGetProperty("artifact", out var art))
                    {
                        string url = art.GetProperty("url").GetString() ?? "";
                        string path = art.GetProperty("path").GetString() ?? "";
                        string sha1 = art.TryGetProperty("sha1", out var s) ? s.GetString() ?? "" : "";
                        long size = art.TryGetProperty("size", out var z) ? z.GetInt64() : 0;

                        // 【核心修复】将官方 Maven 替换为国内可通的 ForgeCDN 镜像
                        if (!string.IsNullOrEmpty(url) && url.Contains("maven.neoforged.net"))
                        {
                            url = url.Replace("https://maven.neoforged.net", "https://neoforged.forgecdn.net");
                        }

                        if (!string.IsNullOrEmpty(url) && !string.IsNullOrEmpty(path))
                        {
                            downloadTasks.Add((url, Path.Combine(libsDir, path.Replace('/', Path.DirectorySeparatorChar)), sha1, size));
                        }
                    }

                    // 2. 下载 classifiers（如 neoform 的 .txt mappings 文件）
                    // 【修复】原来只下载 artifact 不下载 classifiers，导致 neoform/client 的 .txt 映射文件缺失，
                    // MERGE_MAPPING 任务找不到 Left 文件直接报错退出
                    if (dl.TryGetProperty("classifiers", out var classifiers))
                    {
                        foreach (var classifier in classifiers.EnumerateObject())
                        {
                            string cUrl = classifier.Value.TryGetProperty("url", out var cu) ? cu.GetString() ?? "" : "";
                            string cPath = classifier.Value.TryGetProperty("path", out var cp) ? cp.GetString() ?? "" : "";
                            string cSha1 = classifier.Value.TryGetProperty("sha1", out var cs) ? cs.GetString() ?? "" : "";
                            long cSize = classifier.Value.TryGetProperty("size", out var cz) ? cz.GetInt64() : 0;

                            // 【核心修复 1】清理可能出问题的路径，强制转换成 Windows 标准的路径分隔符
                            if (string.IsNullOrEmpty(cPath)) continue;
                            cPath = cPath.Replace('/', Path.DirectorySeparatorChar).Replace('\\', Path.DirectorySeparatorChar);
                            string localFilePath = Path.Combine(libsDir, cPath);

                            // 【核心修复 2】智能重写 URL，不管 JSON 里写的是哪个废弃的 maven，统统换成 ForgeCDN
                            if (!string.IsNullOrEmpty(cUrl))
                            {
                                // 从路径中提取相对路径，例如：net/neoforged/neoform/1.21.1-20240808.144430/neoform-1.21.1-20240808.144430.txt
                                // 我们利用这个相对路径去拼出绝对正确的 ForgeCDN 链接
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

                            // 如果重写后，URL 还是空的，就跳过
                            if (!string.IsNullOrEmpty(cUrl))
                            {
                                downloadTasks.Add((cUrl, localFilePath, cSha1, cSize));
                            }
                        }
                    }
                }
            }

            // 5. 下载依赖
            if (downloadTasks.Count > 0)
            {
                AppendLog($"  下载安装器依赖（共 {downloadTasks.Count} 个）...\r\n");
                await _ctx.DownloadService.DownloadAllAsync(downloadTasks, "下载安装器依赖");
            }

            // 6. 提取 processors
            if (root.TryGetProperty("processors", out var procs))
            {
                foreach (var p in procs.EnumerateArray())
                {
                    processors.Add(p.Clone());
                }
            }

            return (versionJsonPath, processors, processorLibs);
        }

        private async Task RunProcessors(List<JsonElement> processors, List<string> processorLibs,
            string installerJar, string minecraftDir, string baseVersion, string clientJarPath)
        {
            if (processors.Count == 0) return;

            string javaExe = _ctx.SelectedJava;
            if (string.IsNullOrEmpty(javaExe) || !File.Exists(javaExe))
                throw new Exception("运行安装器需要 Java，请先在「Java 设置」里选择一个有效的 Java。");

            string libsDir = Path.Combine(minecraftDir, "libraries");
            string clientJar = clientJarPath;
            string tempDir = Path.Combine(minecraftDir, "cache", "installer_data", Path.GetFileNameWithoutExtension(installerJar));
            Directory.CreateDirectory(tempDir);

            // 读取安装器里的 data 字段（包含参数替换变量）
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
                            {
                                val = clientProp.GetString() ?? "";
                            }
                            else if (prop.Value.TryGetProperty("server", out var serverProp))
                            {
                                // 兼容某些只有一个 side 的配置
                                val = serverProp.GetString() ?? "";
                            }
                            else
                            {
                                continue; // 找不到直接跳过
                            }

                            // 处理 [maven:path] 格式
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
                            // 处理 '文字' 格式
                            else if (val.StartsWith("'") && val.EndsWith("'"))
                            {
                                dataDict[prop.Name] = val.Substring(1, val.Length - 2);
                            }
                            // 处理 /path 格式（需要从 jar 里提取）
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

            // 内置变量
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
                bool isClient = true; // 默认认为是客户端需要运行的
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
                    {
                        classpath.Add(GetMavenLocalPath(c.GetString() ?? "", libsDir));
                    }
                }

                var args = new List<string>();
                if (p.TryGetProperty("args", out var argsElem))
                {
                    foreach (var a in argsElem.EnumerateArray())
                    {
                        string arg = a.GetString() ?? "";
                        if (arg.StartsWith("[") && arg.EndsWith("]"))
                        {
                            arg = GetMavenLocalPath(arg.Substring(1, arg.Length - 2), libsDir);
                        }
                        else
                        {
                            arg = System.Text.RegularExpressions.Regex.Replace(arg, @"\{([^}]+)\}",
                                m => dataDict.TryGetValue(m.Groups[1].Value, out var v) ? v : m.Value);
                        }
                        args.Add(arg);
                    }
                }

                // 拼接命令行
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

                // 用 ArgumentList.Add 逐个加，让 .NET 处理转义（和 LaunchGame 一致）
                psi.ArgumentList.Add("-cp");
                psi.ArgumentList.Add(cpStr);
                psi.ArgumentList.Add(mainClass);
                foreach (var a in args) psi.ArgumentList.Add(a);

                AppendLog($"  运行 Processor {idx}/{processors.Count}: {Path.GetFileName(jarPath)}\r\n");

                using var proc = Process.Start(psi);
                if (proc != null)
                {
                    // 并行读 stdout/stderr，防止管道填满导致死锁（JavaScanner.GetJavaVersion 同款写法）
                    var stdoutTask = proc.StandardOutput.ReadToEndAsync();
                    var stderrTask = proc.StandardError.ReadToEndAsync();
                    await proc.WaitForExitAsync();
                    string stdout = await stdoutTask;
                    string stderr = await stderrTask;

                    if (proc.ExitCode != 0)
                    {
                        AppendLog($"[失败] Processor 运行失败，退出代码：{proc.ExitCode}\r\n");
                        if (!string.IsNullOrEmpty(stdout)) AppendLog(stdout + "\r\n");
                        if (!string.IsNullOrEmpty(stderr)) AppendLog(stderr + "\r\n");
                        throw new Exception($"Processor 运行失败，请查看日志。");
                    }
                }
            }

            try { Directory.Delete(tempDir, true); } catch { }
        }

        private string GetMavenLocalPath(string maven, string libsDir)
        {
            if (string.IsNullOrEmpty(maven)) return maven;

            // 处理可能存在的 @ext 后缀（如 xxx@jar）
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

            // 处理 classifier（比如 :fatjar, :client, :natives-windows）
            string classifier = "";
            if (parts.Length > 3)
            {
                classifier = "-" + parts[3];
                // 如果第四个部分包含了 @，比如 4.0.12@fatjar
                if (classifier.Contains("@"))
                {
                    var subExts = parts[3].Split('@');
                    classifier = "-" + subExts[0];
                    ext = subExts[1];
                }
            }

            // 拼接真正的文件名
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
            var match = System.Text.RegularExpressions.Regex.Match(content, @"Main-Class:\s*([^\r\n]+)");
            return match.Success ? match.Groups[1].Value.Trim() : "";
        }

        private async void NeoForgeBtn_Click(object sender, RoutedEventArgs e)
        {
            if (_isDownloading) return;

            _ctx.DownloadService.DownloadSource = (SourceCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "bmclapi";

            // 让用户弹窗选择
            string? selectedVersion = ShowVanillaSelectionDialog("选择 NeoForge 基础原版");
            if (string.IsNullOrEmpty(selectedVersion)) return;

            selectedVersion = selectedVersion.Trim();
            string minecraftDir = Path.Combine(Path.GetDirectoryName(Environment.ProcessPath)!, ".minecraft");

            // 解析真实原版版本号
            string? realVanillaVersion = GetRealVanillaVersion(selectedVersion, minecraftDir);
            if (string.IsNullOrEmpty(realVanillaVersion))
            {
                SetDownloadStatus($"无法解析版本 {selectedVersion} 的真实原版对应关系，请确保它是基于标准原版下载的。");
                return;
            }

            string baseVersion = realVanillaVersion;
            string installerJar = "";

            bool installSuccess = false;
            try
            {
                SetBusy(true);
                SetDownloadStatus($"检测到本地原版 {baseVersion}，正在获取 NeoForge 版本信息...");
                SetDownloadProgress(0);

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
                        xml = await _ctx.HttpClient.GetStringAsync(testUrl);
                        if (!string.IsNullOrEmpty(xml)) break;
                    }
                    catch { /* 当前镜像失败，尝试下一个 */ }
                }

                if (string.IsNullOrEmpty(xml))
                {
                    SetDownloadStatus("连接 NeoForge 仓库失败，请检查网络或配置代理。");
                    return;
                }

                // 解析版本号（兼容 1.21.1 和 26.1）
                string[] parts = baseVersion.Split('.');
                string prefix = "";

                if (parts.Length >= 3 && parts[0] == "1")
                {
                    // 老格式：1.21.1 -> 找 21.1.
                    prefix = $"{parts[1]}.{parts[2]}.";
                }
                else if (parts.Length >= 2 && parts[0] != "1")
                {
                    // 新格式：26.1 -> 找 26.1.0.
                    prefix = $"{parts[0]}.{parts[1]}.0.";
                }

                if (!string.IsNullOrEmpty(prefix))
                {
                    var matches = System.Text.RegularExpressions.Regex.Matches(xml, $"<version>({prefix.Replace(".", "\\.")}\\d+[^<]*)</version>");
                    if (matches.Count > 0)
                    {
                        // 获取最后一个（最新的）版本号
                        nfVersion = matches[^1].Groups[1].Value;
                    }
                }

                if (string.IsNullOrEmpty(nfVersion))
                {
                    SetDownloadStatus($"未找到适配 {baseVersion} 的 NeoForge 版本");
                    return;
                }

                string nfVersionName = $"neoforge-{nfVersion}";
                string nfDir = Path.Combine(minecraftDir, "versions", nfVersionName);
                installerJar = Path.Combine(nfDir, "installer.jar");

                // 检查原版 jar 是否存在
                // 优先用用户选择的自定义版本的 jar，找不到再用原版真实名字的 jar
                string baseVersionJarPath = Path.Combine(minecraftDir, "versions", selectedVersion, $"{selectedVersion}.jar");
                if (!File.Exists(baseVersionJarPath))
                {
                    baseVersionJarPath = Path.Combine(minecraftDir, "versions", baseVersion, $"{baseVersion}.jar");
                }
                if (!File.Exists(baseVersionJarPath))
                {
                    SetDownloadStatus($"原版 {baseVersion}.jar 缺失，请先重新下载原版游戏。");
                    return;
                }

                SetDownloadStatus("正在下载 NeoForge 官方安装器...");
                Directory.CreateDirectory(nfDir);

                // 下载安装器
                bool downloadSuccess = File.Exists(installerJar) && new FileInfo(installerJar).Length > 1024;

                if (downloadSuccess)
                {
                    AppendLog("检测到本地已有 installer.jar，跳过下载，直接开始安装...\r\n");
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
                            SetDownloadStatus($"尝试从 {new Uri(url).Host} 下载...");
                            await _ctx.DownloadService.DownloadFileWithRetryAsync(url, installerJar);
                            downloadSuccess = true;
                            break;
                        }
                        catch (Exception ex)
                        {
                            AppendLog($"  [镜像失败] {new Uri(url).Host}: {ex.Message}\r\n");
                        }
                    }
                }

                if (!downloadSuccess)
                {
                    SetDownloadStatus("下载安装器失败，请检查网络。");
                    return;
                }

                // 【新增】强制校验安装器大小（防止下载到 404 页面或损坏的包）
                if (!File.Exists(installerJar) || new FileInfo(installerJar).Length < 1024 * 50) // 小于 50KB 肯定是坏的
                {
                    AppendLog($"[错误] 安装器文件损坏或下载不完整，请检查网络后重试。\r\n");
                    SetDownloadStatus("安装器无效，安装中止。");
                    try { File.Delete(installerJar); } catch { }
                    return;
                }

                // 检查 Java
                string javaExe = _ctx.SelectedJava;
                if (string.IsNullOrEmpty(javaExe) || !File.Exists(javaExe))
                {
                    AppendLog("请先在 Java 设置里选择 Java！\r\n");
                    SetDownloadStatus("未选择有效 Java，安装中止。");
                    return;
                }

                // ===== 开始静默安装 NeoForge =====
                AppendLog("正在解析安装器并静默运行安装处理器...\r\n");
                SetDownloadStatus("正在解析安装器...");

                string finalJsonPath = Path.Combine(nfDir, $"{nfVersionName}.json");

                try
                {
                    var (versionJsonPath, processors, processorLibs) = await ExtractAndPrepareInstaller(
                        installerJar, minecraftDir, baseVersion, nfVersionName);

                    // ==========================================
                    // 【终极补全】暴力下载缺失的 neoform 映射文件
                    // ==========================================
                    string neoformVersion = "";
                    try
                    {
                        // 从 NeoForge 的 version.json 里提取 neoform 的版本号（例如 1.21.1-20240808.144430）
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

                        // 检查文件是否存在（如果存在且大小 > 0，就跳过）
                        if (!File.Exists(targetFilePath) || new FileInfo(targetFilePath).Length == 0)
                        {
                            AppendLog($"  [补全] 发现缺失映射文件 {txtFileName}，正在从官方源下载...\r\n");
                            Directory.CreateDirectory(targetDir);

                            string zipUrl = $"https://neoforged.forgecdn.net/releases/net/neoforged/neoform/{neoformVersion}/neoform-{neoformVersion}.zip";
                            string tempZip = Path.Combine(Path.GetTempPath(), $"neoform_{Guid.NewGuid():N}.zip");

                            try
                            {
                                // 1. 下载完整的 zip 包
                                await _ctx.DownloadService.DownloadFileWithRetryAsync(zipUrl, tempZip);

                                // 2. 从 zip 包里解压出我们需要的 txt 文件
                                using var zip = System.IO.Compression.ZipFile.OpenRead(tempZip);
                                var entry = zip.GetEntry(txtFileName);
                                if (entry != null)
                                {
                                    entry.ExtractToFile(targetFilePath, true);
                                    AppendLog($"  [补全] 成功提取映射文件 {txtFileName}\r\n");
                                }
                                else
                                {
                                    AppendLog($"  [补全失败] 在 zip 包中找不到 {txtFileName}\r\n");
                                }

                                // 清理临时文件
                                File.Delete(tempZip);
                            }
                            catch (Exception ex)
                            {
                                AppendLog($"  [补全失败] 无法下载或解压 neoform 映射文件：{ex.Message}\r\n");
                            }
                        }
                    }
                    // ==========================================

                    if (versionJsonPath != null && processors != null)
                    {
                        await RunProcessors(processors, processorLibs, installerJar, minecraftDir, baseVersion, baseVersionJarPath);
                        AppendLog("[OK] 安装处理器运行完毕。\r\n");
                    }

                    if (File.Exists(versionJsonPath))
                    {
                        File.Copy(versionJsonPath, finalJsonPath, true);
                        AppendLog("[OK] 已生成官方的 NeoForge JSON 配置文件。\r\n");
                    }
                    else
                    {
                        throw new Exception("安装器未生成 version.json，安装失败。");
                    }
                }
                catch (Exception ex)
                {
                    AppendLog($"[致命错误] 安装器依赖下载不完整：{ex.Message}\r\n");
                    AppendLog("请检查网络后重试，如果持续失败，请尝试切换下载源或挂载代理。\r\n");
                    throw; // 让外层 catch 再处理一次
                }

                // 如果用户装的是自定义原版（比如 我的1.21.11），要手动改 inheritsFrom
                if (selectedVersion != baseVersion)
                {
                    if (File.Exists(finalJsonPath))
                    {
                        try
                        {
                            var nfJsonText = await File.ReadAllTextAsync(finalJsonPath);
                            var nfNode = System.Text.Json.Nodes.JsonNode.Parse(nfJsonText);
                            if (nfNode != null)
                            {
                                nfNode["inheritsFrom"] = selectedVersion;
                                nfNode["id"] = $"neoforge-{selectedVersion}";
                                await File.WriteAllTextAsync(finalJsonPath, nfNode.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
                            }
                        }
                        catch { }
                    }
                }

                installSuccess = true;
                SetDownloadStatus($"NeoForge {nfVersion} 安装流程结束，请检查版本列表。");
                SetDownloadProgress(100);
                NotifyVersionsChanged();
                MacMessageBox.Show($"NeoForge {nfVersion} 已静默安装完毕！\n请前往「启动游戏」页面启动。", "安装成功", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                SetDownloadStatus($"安装失败：{ex.Message}");
                AppendLog($"\r\n[致命错误] {ex.ToString()}\r\n");
            }
            finally
            {
                SetBusy(false);
                if (installSuccess && !string.IsNullOrEmpty(installerJar) && File.Exists(installerJar))
                {
                    try { File.Delete(installerJar); } catch { }
                }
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
            string gameDir = Path.Combine(targetVersionDir, "game"); // 整合包独立游戏目录
            string tempExtractDir = Path.Combine(Path.GetTempPath(), "LLL_Modpack_" + Guid.NewGuid().ToString("N"));

            SetBusy(true); // 修复：导入期间同时禁用导入按钮本身
            SetDownloadProgress(0);
            SetDownloadStatus($"正在解析整合包：{modpackName}...");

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
                            relativePath = relativePath.Replace("mods/", "game/mods/");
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
                try { if (Directory.Exists(tempExtractDir)) Directory.Delete(tempExtractDir, true); } catch { }
            }
        }

        #endregion
    }
}
