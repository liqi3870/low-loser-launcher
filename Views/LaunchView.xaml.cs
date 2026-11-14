using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace WpfJavaLauncher.Views
{
    /// <summary>
    /// 启动页：版本/Java 选择、启动游戏、缺库与 Assets 下载、日志与设置读写。
    /// 逻辑从 MainWindow 迁出，行为保持不变。
    /// </summary>
    public partial class LaunchView : UserControl
    {
        private readonly LauncherContext _ctx;
        private Process? _currentGameProcess;

        public LaunchView(LauncherContext ctx)
        {
            _ctx = ctx;
            InitializeComponent();

            LaunchCombo.SelectionChanged += LaunchCombo_SelectionChanged;
            LaunchVersionCombo.SelectionChanged += LaunchVersionCombo_SelectionChanged;
            StartBtn.Click += StartBtn_Click;
            CancelLaunchBtn.Click += CancelLaunchBtn_Click;
            CopyLogBtn.Click += CopyLogBtn_Click;
            OpenGameDirBtn.Click += OpenGameDirBtn_Click;
            OpenShaderDirBtn.Click += OpenShaderDirBtn_Click;
            OpenScreenshotBtn.Click += OpenScreenshotBtn_Click;
            OpenLogBtn.Click += OpenLogBtn_Click;
            SearchModsBtn.Click += SearchModsBtn_Click;
            ClearLogBtn.Click += ClearLogBtn_Click;
            CollapseLogBtn.Click += CollapseLogBtn_Click;

            // 跨页事件：Java 列表变化 / 版本列表变化 / Java 应用到启动页
            _ctx.JavaPathsChanged += RefreshLaunchCombo;
            _ctx.VersionsChanged += RefreshLaunchVersionCombo;
            _ctx.JavaApplied += ApplyJava;

            // 填充数据
            RefreshLaunchCombo();
            RefreshLaunchVersionCombo();

            // 加载用户配置
            var settings = LoadSettings();
            if (!string.IsNullOrEmpty(settings.Username)) UsernameBox.Text = settings.Username;
            if (!string.IsNullOrEmpty(settings.Memory)) MemoryBox.Text = settings.Memory;
            if (!string.IsNullOrEmpty(settings.LastJava)) ApplyJava(settings.LastJava);
            if (!string.IsNullOrEmpty(settings.LastVersion))
            {
                for (int i = 0; i < LaunchVersionCombo.Items.Count; i++)
                {
                    if (LaunchVersionCombo.Items[i]?.ToString() == settings.LastVersion)
                    {
                        LaunchVersionCombo.SelectedIndex = i;
                        break;
                    }
                }
            }
            // 同步到上下文，供资源中心下载时使用
            _ctx.CurrentVersion = LaunchVersionCombo.SelectedItem?.ToString() ?? "";
        }

        /// <summary>日志写入（供 LauncherContext.LogCallback 路由到本页日志框）</summary>
        public void AppendLog(string msg)
        {
            Dispatcher.BeginInvoke(() =>
            {
                LogBox.AppendText(msg);
                LogBox.ScrollToEnd();
            });
        }

        #region 数据刷新

        /// <summary>把 JavaView「应用到启动页」选中的 Java 同步到本页下拉框</summary>
        private void ApplyJava(string path)
        {
            for (int i = 0; i < LaunchCombo.Items.Count; i++)
            {
                if (LaunchCombo.Items[i]?.ToString() == path)
                {
                    LaunchCombo.SelectedIndex = i;
                    break;
                }
            }
        }

        private void RefreshLaunchCombo()
        {
            LaunchCombo.ItemsSource = _ctx.JavaScanner.JavaPaths;
            if (_ctx.JavaScanner.JavaPaths.Count > 0)
            {
                // 优先恢复已选 Java，否则选第一个
                if (!string.IsNullOrEmpty(_ctx.SelectedJava))
                {
                    for (int i = 0; i < LaunchCombo.Items.Count; i++)
                    {
                        if (LaunchCombo.Items[i]?.ToString() == _ctx.SelectedJava)
                        {
                            LaunchCombo.SelectedIndex = i;
                            return;
                        }
                    }
                }
                LaunchCombo.SelectedIndex = 0;
            }
            else
            {
                _ctx.SelectedJava = string.Empty;
            }
        }

        private void LaunchCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            object? item = LaunchCombo.SelectedItem;
            if (item != null)
            {
                _ctx.SelectedJava = item.ToString() ?? string.Empty;
            }
        }

        /// <summary>版本切换时，加载该版本的独立实例配置</summary>
        private void LaunchVersionCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            string version = LaunchVersionCombo.SelectedItem?.ToString() ?? "";
            if (string.IsNullOrEmpty(version) || version == "暂无已下载版本") return;

            // 同步到上下文，供资源中心下载时定位游戏目录
            _ctx.CurrentVersion = version;

            // 读取该版本自己的配置
            var config = LoadInstanceConfig(version);

            // 应用配置到界面
            MemoryBox.Text = config.MaxMemory;
            UsernameBox.Text = config.PlayerName;
            CustomJvmBox.Text = config.CustomJvmArgs;

            // 【新增】应用语言选择
            if (!string.IsNullOrEmpty(config.Language))
            {
                foreach (ComboBoxItem item in LanguageCombo.Items)
                {
                    if (item.Tag?.ToString() == config.Language)
                    {
                        LanguageCombo.SelectedItem = item;
                        break;
                    }
                }
            }

            // Java 如果存在且合法，就选它
            if (!string.IsNullOrEmpty(config.JavaPath))
            {
                _ctx.SelectedJava = config.JavaPath;
                ApplyJava(config.JavaPath);
            }
        }

        private void RefreshLaunchVersionCombo()
        {
            LaunchVersionCombo.Items.Clear();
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
                        // 检查是不是子版本（比如 Fabric 依赖原版 jar）
                        bool isChild = false;
                        try
                        {
                            var text = File.ReadAllText(jsonPath);
                            using var doc = JsonDocument.Parse(text);
                            if (doc.RootElement.TryGetProperty("inheritsFrom", out _) ||
                                doc.RootElement.TryGetProperty("jar", out _))
                            {
                                isChild = true;
                            }
                        }
                        catch { }

                        // 强制让 neoforge、fabric、quilt 显示出来
                        if (isChild ||
                            versionName.StartsWith("neoforge") ||
                            versionName.StartsWith("fabric") ||
                            versionName.StartsWith("quilt") ||
                            File.Exists(Path.Combine(dir, $"{versionName}.jar")))
                        {
                            LaunchVersionCombo.Items.Add(versionName);
                        }
                    }
                }
            }

            if (LaunchVersionCombo.Items.Count > 0)
                LaunchVersionCombo.SelectedIndex = 0;
            else
            {
                LaunchVersionCombo.Items.Add("暂无已下载版本");
                LaunchVersionCombo.SelectedIndex = 0;
            }
        }

        #endregion

        #region 复制日志

        private void CopyLogBtn_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var sb = new StringBuilder();

                // 1. 收集系统与硬件信息
                sb.AppendLine("=== 启动器诊断报告 ===");
                sb.AppendLine($"操作系统: {Environment.OSVersion}");
                sb.AppendLine($"CPU 架构: {Environment.GetEnvironmentVariable("PROCESSOR_ARCHITECTURE")}");
                sb.AppendLine($"逻辑处理器数: {Environment.ProcessorCount}");
                sb.AppendLine($"物理内存 (GB): {Math.Round(GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / 1024.0 / 1024.0 / 1024.0, 1)}");

                // 2. 收集启动配置
                sb.AppendLine($"\n=== 当前启动配置 ===");
                sb.AppendLine($"游戏版本: {LaunchVersionCombo.SelectedItem}");
                sb.AppendLine($"Java 路径: {_ctx.SelectedJava}");
                sb.AppendLine($"玩家名字: {UsernameBox.Text}");
                sb.AppendLine($"分配内存: {MemoryBox.Text} GB");
                sb.AppendLine($"自定义 JVM 参数: {CustomJvmBox.Text}");
                sb.AppendLine($"游戏语言: {LanguageCombo.Text}");
                sb.AppendLine($"启动器版本: V2.3 极客版");

                // 3. 附加运行日志
                sb.AppendLine("\n=== 运行日志 ===");
                sb.AppendLine(LogBox.Text);

                // 4. 复制到剪贴板
                Clipboard.SetText(sb.ToString());

                // 5. 交互反馈
                MessageBox.Show("诊断报告已生成并复制到剪贴板！\n请直接粘贴发给 AI 排错。",
                    "复制成功", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"复制失败: {ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        #endregion

        #region 打开游戏目录

        private void OpenGameDirBtn_Click(object sender, RoutedEventArgs e)
        {
            string version = LaunchVersionCombo.SelectedItem?.ToString() ?? "";
            if (string.IsNullOrEmpty(version) || version == "暂无已下载版本") return;

            string minecraftDir = Path.Combine(Path.GetDirectoryName(Environment.ProcessPath)!, ".minecraft");
            // 检查是不是有自定义隔离的 game 目录，没有就用根目录
            string gameDir = Path.Combine(minecraftDir, "versions", version, "game");
            if (!Directory.Exists(gameDir)) gameDir = minecraftDir;

            Process.Start("explorer.exe", gameDir);
        }

        private void OpenShaderDirBtn_Click(object sender, RoutedEventArgs e)
        {
            string version = LaunchVersionCombo.SelectedItem?.ToString() ?? "";
            if (string.IsNullOrEmpty(version) || version == "暂无已下载版本") return;

            string minecraftDir = Path.Combine(Path.GetDirectoryName(Environment.ProcessPath)!, ".minecraft");
            string gameDir = Path.Combine(minecraftDir, "versions", version, "game");
            if (!Directory.Exists(gameDir)) gameDir = minecraftDir;

            // 光影包必须在 shaderpacks 文件夹里
            string shaderDir = Path.Combine(gameDir, "shaderpacks");

            // 如果玩家还没进过游戏，这个文件夹可能不存在，帮他们建一个
            if (!Directory.Exists(shaderDir))
            {
                Directory.CreateDirectory(shaderDir);
            }

            Process.Start("explorer.exe", shaderDir);
        }

        private void OpenScreenshotBtn_Click(object sender, RoutedEventArgs e)
        {
            string version = LaunchVersionCombo.SelectedItem?.ToString() ?? "";
            if (string.IsNullOrEmpty(version) || version == "暂无已下载版本") return;

            string minecraftDir = Path.Combine(Path.GetDirectoryName(Environment.ProcessPath)!, ".minecraft");
            string gameDir = Path.Combine(minecraftDir, "versions", version, "game");
            if (!Directory.Exists(gameDir)) gameDir = minecraftDir;

            string screenshotDir = Path.Combine(gameDir, "screenshots");

            // 如果玩家还没截过图，帮他们建一个
            if (!Directory.Exists(screenshotDir))
            {
                Directory.CreateDirectory(screenshotDir);
            }

            Process.Start("explorer.exe", screenshotDir);
        }

        private void OpenLogBtn_Click(object sender, RoutedEventArgs e)
        {
            string minecraftDir = Path.Combine(Path.GetDirectoryName(Environment.ProcessPath)!, ".minecraft");
            string version = LaunchVersionCombo.SelectedItem?.ToString() ?? "";
            string gameDir = Path.Combine(minecraftDir, "versions", version, "game");

            // 优先打开当前版本隔离目录的日志，否则打开根目录
            string logPath = Path.Combine(gameDir, "logs", "latest.log");
            if (!File.Exists(logPath)) logPath = Path.Combine(minecraftDir, "logs", "latest.log");

            if (File.Exists(logPath))
            {
                // 用系统默认的文本编辑器打开
                Process.Start(new ProcessStartInfo(logPath) { UseShellExecute = true });
            }
            else
            {
                MessageBox.Show("没有找到日志文件，请先启动一次游戏。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
            }
        }

        private void ClearLogBtn_Click(object sender, RoutedEventArgs e)
        {
            LogBox.Clear();
            AppendLog($"[{DateTime.Now:HH:mm:ss}] 日志已清空。\r\n");
        }

        private bool _isLogCollapsed = false;

        private void CollapseLogBtn_Click(object sender, RoutedEventArgs e)
        {
            _isLogCollapsed = !_isLogCollapsed;

            if (_isLogCollapsed)
            {
                LogBox.Height = 30;
                LogBox.MinHeight = 0;
                CollapseLogBtn.Content = "⬇ 展开";
            }
            else
            {
                LogBox.Height = double.NaN;
                LogBox.MinHeight = 250;
                CollapseLogBtn.Content = "⬆ 折叠";
            }
        }

        /// <summary>
        /// 修改游戏目录下的 options.txt，强制设置语言
        /// </summary>
        private void ApplyGameLanguage(string gameDir, string langCode)
        {
            string optionsPath = Path.Combine(gameDir, "options.txt");

            try
            {
                if (File.Exists(optionsPath))
                {
                    // 读取所有行
                    var lines = File.ReadAllLines(optionsPath).ToList();
                    bool found = false;

                    // 寻找 lang: 并替换
                    for (int i = 0; i < lines.Count; i++)
                    {
                        if (lines[i].StartsWith("lang:"))
                        {
                            lines[i] = $"lang:{langCode}";
                            found = true;
                            break;
                        }
                    }

                    // 如果文件里没写 lang，就加一行
                    if (!found)
                    {
                        lines.Add($"lang:{langCode}");
                    }

                    File.WriteAllLines(optionsPath, lines);
                }
                else
                {
                    // 如果玩家是第一次启动，连 options.txt 都没有，直接生成一个
                    File.WriteAllText(optionsPath, $"lang:{langCode}\n");
                }
            }
            catch (Exception ex)
            {
                AppendLog($"[警告] 修改游戏语言失败：{ex.Message}\r\n");
            }
        }

        #endregion

        #region 搜索 Mod

        private void SearchModsBtn_Click(object sender, RoutedEventArgs e)
        {
            string version = LaunchVersionCombo.SelectedItem?.ToString() ?? "";
            if (version == "暂无已下载版本") return;

            // 解析当前版本对应的原版版本号（用于过滤 Mod）
            string mcVersion = version;
            if (version.Contains("fabric-") || version.Contains("quilt-") || version.Contains("neoforge-"))
            {
                var match = System.Text.RegularExpressions.Regex.Match(version, @"(\d+\.\d+(\.\d+)?)");
                if (match.Success) mcVersion = match.Value;
            }

            // 创建搜索对话框
            var dialog = new Window
            {
                Title = $"资源下载中心 (适配 MC {mcVersion})",
                Width = 650, Height = 550,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Owner = Window.GetWindow(this)
            };

            var grid = new Grid { Margin = new Thickness(15) };
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            var searchPanel = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };

            var typeCombo = new ComboBox { Width = 100, Margin = new Thickness(0, 0, 10, 0) };
            typeCombo.Items.Add("Mod");
            typeCombo.Items.Add("光影");
            typeCombo.Items.Add("资源包");
            typeCombo.SelectedIndex = 0; // 默认选 Mod
            DockPanel.SetDock(typeCombo, Dock.Left);
            searchPanel.Children.Add(typeCombo);

            var searchBtn = new Button { Content = "搜索", Width = 60, Margin = new Thickness(10, 0, 0, 0) };
            DockPanel.SetDock(searchBtn, Dock.Right);
            searchPanel.Children.Add(searchBtn);

            var searchBox = new TextBox { Height = 30, Padding = new Thickness(5) };
            searchPanel.Children.Add(searchBox);

            var listBox = new ListBox { DisplayMemberPath = "title" };

            Grid.SetRow(searchPanel, 0);
            Grid.SetRow(listBox, 1);
            grid.Children.Add(searchPanel);
            grid.Children.Add(listBox);
            dialog.Content = grid;

            searchBtn.Click += async (s, ev) =>
            {
                    searchBtn.IsEnabled = false;
                    searchBox.IsEnabled = false;
                    typeCombo.IsEnabled = false;
                    listBox.Items.Clear();

                try
                {
                    // 去 Modrinth 搜索，限制返回 10 个结果，过滤当前 MC 版本和加载器
                    string query = Uri.EscapeDataString(searchBox.Text.Trim());
                    string loader = version.Contains("fabric") ? "fabric" : version.Contains("quilt") ? "quilt" : version.Contains("neoforge") ? "neoforge" : "minecraft";
                        string selectedType = typeCombo.SelectedItem?.ToString() ?? "Mod";
                    string projectType = selectedType == "Mod" ? "mod" : (selectedType == "光影" ? "shader" : "resourcepack");
                    string facets = $"[\"versions:{mcVersion}\"],[\"project_type:{projectType}\"]";
                    if (projectType == "mod") facets += $",[\"loaders:{loader}\"]";
                    string url = $"https://api.modrinth.com/v2/search?query={query}&limit=20&index=relevance&facets=[{facets}]";

                    var json = await _ctx.HttpClient.GetStringAsync(url);
                    var result = JsonSerializer.Deserialize<ModrinthSearchResult>(json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });

                    if (result?.hits != null)
                    {
                        foreach (var mod in result.hits)
                        {
                            listBox.Items.Add(mod);
                        }
                    }
                }
                catch (Exception ex)
                {
                    MacMessageBox.Show($"搜索失败：{ex.Message}");
                }
                finally
                {
                    searchBtn.IsEnabled = true;
                    searchBox.IsEnabled = true;
                    typeCombo.IsEnabled = true;
                }
            };

            // 双击下载 Mod
            listBox.MouseDoubleClick += async (s, ev) =>
            {
                if (listBox.SelectedItem is ModrinthProject selectedMod)
                {
                    try
                    {
                        AppendLog($"正在获取 {selectedMod.title} 的历史版本...\r\n");

                    string selectedType = typeCombo.SelectedItem?.ToString() ?? "Mod";
                        string projectType = selectedType == "Mod" ? "mod" : (selectedType == "光影" ? "shader" : "resourcepack");

                        // 获取所有版本（不过滤，在内存中过滤）
                        string versionUrl = $"https://api.modrinth.com/v2/project/{selectedMod.project_id}/version";
                        var versionJson = await _ctx.HttpClient.GetStringAsync(versionUrl);
                        var versions = JsonSerializer.Deserialize<List<ModrinthVersion>>(versionJson, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });

                        // 过滤：光影和资源包兼容多版本，Mod 必须匹配当前游戏版本
                        var validVersions = versions?.Where(v => v.game_versions == null || v.game_versions.Contains(mcVersion) || projectType != "mod").ToList();

                        if (validVersions == null || validVersions.Count == 0)
                        {
                            MacMessageBox.Show("该资源没有找到适配当前游戏版本的下载文件。");
                            return;
                        }

                        // ==========================================
                        // 2. 弹出窗口让玩家选版本
                        // ==========================================
                        var versionDialog = new Window
                        {
                            Title = "选择版本",
                            Width = 500,
                            Height = 400,
                            WindowStartupLocation = WindowStartupLocation.CenterOwner,
                            Owner = Window.GetWindow(this),
                            ResizeMode = ResizeMode.NoResize
                        };

                        var vGrid = new Grid { Margin = new Thickness(15) };
                        vGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
                        vGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

                        var vListBox = new ListBox { DisplayMemberPath = "name", Margin = new Thickness(0, 0, 0, 10) };
                        foreach (var v in validVersions) vListBox.Items.Add(v);
                        vListBox.SelectedIndex = 0;

                        var vBtnPanel = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
                        var vOkBtn = new Button { Content = "下载", Width = 100, Height = 30, Margin = new Thickness(0, 0, 10, 0), IsDefault = true };
                        var vCancelBtn = new Button { Content = "取消", Width = 70, Height = 30, IsCancel = true };
                        vBtnPanel.Children.Add(vOkBtn);
                        vBtnPanel.Children.Add(vCancelBtn);

                        Grid.SetRow(vListBox, 0);
                        Grid.SetRow(vBtnPanel, 1);
                        vGrid.Children.Add(vListBox);
                        vGrid.Children.Add(vBtnPanel);
                        versionDialog.Content = vGrid;

                        ModrinthVersion? selectedVersionInfo = null;

                        vOkBtn.Click += (s2, e2) =>
                        {
                            if (vListBox.SelectedItem is ModrinthVersion v)
                            {
                                selectedVersionInfo = v;
                                versionDialog.Close();
                            }
                        };

                        versionDialog.ShowDialog();

                        if (selectedVersionInfo == null) return; // 用户取消了

                        var targetFile = selectedVersionInfo.files[0];

                        // 自动定位到正确的文件夹
                        string minecraftDir = Path.Combine(Path.GetDirectoryName(Environment.ProcessPath)!, ".minecraft");
                        string gameDir = Path.Combine(minecraftDir, "versions", version, "game");
                        if (!Directory.Exists(gameDir)) gameDir = minecraftDir;

                        string targetFolder = "";
                        if (projectType == "mod") targetFolder = Path.Combine(gameDir, "mods");
                        else if (projectType == "shader") targetFolder = Path.Combine(gameDir, "shaderpacks");
                        else if (projectType == "resourcepack") targetFolder = Path.Combine(gameDir, "resourcepacks");

                        Directory.CreateDirectory(targetFolder);
                        string savePath = Path.Combine(targetFolder, targetFile.filename);

                        AppendLog($"开始下载 {selectedMod.title} (文件大小: {targetFile.size / 1024 / 1024} MB)...\r\n");
                        AppendLog("[提示] 下载速度受网络环境限制，请耐心等待...\r\n");
                        // 国内镜像加速
                        string downloadUrl = targetFile.url.Contains("cdn.modrinth.com") ? targetFile.url.Replace("cdn.modrinth.com", "mod.mcimirror.top") : targetFile.url;

                        await _ctx.DownloadService.DownloadFileWithRetryAsync(downloadUrl, savePath);
                        AppendLog($"【成功】已下载到：{savePath}\r\n");

                        if (!_ctx.IsLaunching)
                        {
                            MacMessageBox.Show($"【{selectedMod.title}】下载完成！\n\n已自动保存到对应文件夹。", "下载成功", MessageBoxButton.OK, MessageBoxImage.Information);
                        }

                        dialog.Close();
                    }
                    catch (Exception ex)
                    {
                        MacMessageBox.Show($"下载失败：{ex.Message}");
                        AppendLog($"下载失败：{ex.Message}\r\n");
                    }
                }
            };

            dialog.ShowDialog();
        }

        #endregion

        #region 启动游戏

        private async void StartBtn_Click(object sender, RoutedEventArgs e)
        {
            if (_ctx.IsLaunching) return;
            _ctx.IsLaunching = true;

            // 切换按钮状态
            StartBtn.IsEnabled = false;
            StartBtn.Content = "正在启动...";
            CancelLaunchBtn.Visibility = Visibility.Visible;

            try
            {
                // 暂停背景视频，把 CPU/显卡性能留给游戏
                if (Window.GetWindow(this) is MainWindow mw) mw.PauseBackgroundVideo();
                await LaunchGame();
            }
            catch (Exception ex)
            {
                // 如果是因为取消抛出的异常，不弹错误
                if (ex is TaskCanceledException || ex.Message.Contains("取消"))
                {
                    AppendLog("[提示] 启动流程已终止。\r\n");
                }
                else
                {
                    AppendLog($"启动游戏时发生异常：{ex.Message}\r\n");
                }
            }
            finally
            {
                _ctx.IsLaunching = false;
                StartBtn.IsEnabled = true;
                StartBtn.Content = "启动游戏";
                CancelLaunchBtn.Visibility = Visibility.Collapsed;
            }
        }

        private void CancelLaunchBtn_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                // 1. 取消正在进行的下载（防止还在下 Assets 的时候点取消）
                _ctx.DownloadService.CancelAllDownloads();

                // 2. 如果游戏进程已经拉起来了，直接强杀
                if (_currentGameProcess != null && !_currentGameProcess.HasExited)
                {
                    _currentGameProcess.Kill();
                    AppendLog("[提示] 游戏进程已被强制终止。\r\n");
                }

                // 3. 取消启动状态
                _ctx.IsLaunching = false;

                // 4. UI 恢复
                CancelLaunchBtn.Visibility = Visibility.Collapsed;
                StartBtn.IsEnabled = true;
                StartBtn.Content = "启动游戏";

                AppendLog("[提示] 启动已取消。\r\n");
            }
            catch (Exception ex)
            {
                AppendLog($"[错误] 取消启动失败：{ex.Message}\r\n");
            }
        }

        private async Task LaunchGame()
        {
            if (_ctx.IsDownloading)
            {
                AppendLog("下载正在进行中，请等待下载完成后再启动游戏。\r\n");
                return;
            }

            // 启动前，清空之前的满屏日志
            Dispatcher.Invoke(() => LogBox.Clear());
            AppendLog($"[{DateTime.Now:HH:mm:ss}] 准备启动新进程...\r\n");

            try
            {
                SaveSettings(); // 保存全局最后选择

                string version = LaunchVersionCombo.SelectedItem?.ToString() ?? "";
                if (string.IsNullOrEmpty(version) || version == "暂无已下载版本")
                {
                    AppendLog("请先在下方版本下拉框中选择一个已下载的版本，或者去「下载游戏」页面下载一个版本。\r\n");
                    return;
                }

                // 保存当前版本的实例配置
                SaveInstanceConfig(version);

                string minecraftDir = Path.Combine(Path.GetDirectoryName(Environment.ProcessPath)!, ".minecraft");
                string versionDir = Path.Combine(minecraftDir, "versions", version);
                string versionJsonPath = Path.Combine(versionDir, $"{version}.json");

                // 直接使用界面选中的 Java，彻底抛弃自动匹配
                string java = _ctx.SelectedJava;

                if (string.IsNullOrWhiteSpace(java) || java.StartsWith("未找到"))
                {
                    // 只有在完全没选的情况下，才去自动匹配
                    java = _ctx.JavaScanner.GetAutoSelectedJava(version);
                }

                if (string.IsNullOrEmpty(java) || string.IsNullOrWhiteSpace(java) || java.StartsWith("未找到"))
                {
                    AppendLog("未找到可用的 Java。\r\n");

                    // 获取当前版本需要哪个 Java
                    int requiredMajor = _ctx.JavaScanner.GetRequiredJavaMajor(version);
                    string recommendJava = requiredMajor <= 8 ? "Java 8" : (requiredMajor >= 25 ? "Java 25" : "Java 21");

                    var result = MacMessageBox.Confirm(
                        $"启动 Minecraft {version} 需要 {recommendJava}，但你的电脑上似乎没有安装。\n\n是否立即前往「Java 设置」页面一键下载并安装 {recommendJava}？",
                        "缺少 Java 环境");

                    if (result)
                    {
                        MacMessageBox.Show($"请点击左侧导航栏的「Java 设置」，然后点击「一键下载并安装 {recommendJava}」按钮。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
                    }
                    return;
                }

                var javawExe = Path.Combine(Path.GetDirectoryName(java) ?? "", "javaw.exe");
                if (!File.Exists(javawExe))
                {
                    AppendLog($"[{DateTime.Now:HH:mm:ss}] 未找到 javaw.exe（{javawExe}），请选择包含 javaw.exe 的 Java 安装目录。\r\n");
                    return;
                }

                if (!File.Exists(versionJsonPath))
                {
                    AppendLog($"[{DateTime.Now:HH:mm:ss}] 未找到 {version}.json，请先在「下载游戏」页面下载。\r\n");
                    return;
                }

                AppendLog($"[{DateTime.Now:HH:mm:ss}] 开始启动 Minecraft {version}...\r\n");

                AppendLog("检查并下载缺失的 libraries...\r\n");
                await DownloadMissingLibraries(versionJsonPath, minecraftDir);

                // 检查点 1
                if (!_ctx.IsLaunching) return;

                AppendLog("解压 natives...\r\n");
                _ctx.LaunchService.ExtractNatives(versionJsonPath, minecraftDir, version);

                // 检查点 2
                if (!_ctx.IsLaunching) return;

                // ==========================================
                // 【新增】应用游戏语言
                // ==========================================
                string gameDir = Path.Combine(minecraftDir, "versions", version, "game");
                Directory.CreateDirectory(gameDir); // 确保目录存在，与 LaunchService 的 --gameDir 一致

                // 获取下拉框里选的 Tag（比如 zh_cn）
                if (LanguageCombo.SelectedItem is ComboBoxItem langItem && langItem.Tag is string langCode)
                {
                    ApplyGameLanguage(gameDir, langCode);
                    AppendLog($"[提示] 游戏语言已自动设置为: {langCode}\r\n");
                }

                AppendLog("检查并下载 Assets 资源...\r\n");
                await DownloadAssets(versionJsonPath, minecraftDir);

                // 检查点 3
                if (!_ctx.IsLaunching) return;

                string playerName = string.IsNullOrWhiteSpace(UsernameBox.Text) ? "Player" : UsernameBox.Text.Trim();
                int memoryMb = 4096;
                if (int.TryParse(MemoryBox.Text.Trim(), out int memoryGb) && memoryGb > 0)
                {
                    memoryMb = memoryGb * 1024;
                }
                string customJvmArgs = CustomJvmBox.Text.Trim();
                var (classpath, arguments, javaLibraryPath) = _ctx.LaunchService.ParseLaunchArguments(versionJsonPath, version, minecraftDir, playerName, memoryMb, customJvmArgs);

                var psi = new ProcessStartInfo
                {
                    FileName = javawExe,
                    WorkingDirectory = minecraftDir,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    // 使用系统的默认编码（自适应 GBK 或 UTF-8），防止游戏输出乱码
                    StandardOutputEncoding = System.Text.Encoding.Default,
                    StandardErrorEncoding = System.Text.Encoding.Default
                };

                psi.ArgumentList.Clear();
                foreach (var arg in Services.LaunchService.SplitArguments(arguments))
                {
                    psi.ArgumentList.Add(arg);
                }

                AppendLog($"Java 路径：{javawExe}\r\n工作目录：{minecraftDir}\r\nClasspath：{classpath}\r\nNatives 路径：{javaLibraryPath}\r\n启动参数：{arguments}\r\n");

                var proc = new Process { StartInfo = psi };
                _currentGameProcess = proc;
                proc.OutputDataReceived += (s, ev) => { if (ev.Data != null) AppendLog(ev.Data + "\r\n"); };
                proc.ErrorDataReceived += (s, ev) => { if (ev.Data != null) AppendLog(ev.Data + "\r\n"); };

                proc.Start();
                proc.BeginOutputReadLine();
                proc.BeginErrorReadLine();

                // 记录启动次数和开始时间
                _ctx.UserStats.LaunchCount++;
                _ctx.UserStats.LastPlayTime = DateTime.Now;
                _ctx.SaveStats();

                // 只保留 WaitForExitAsync，等游戏退出后直接打印结果
                await proc.WaitForExitAsync();

                // 游戏正常退出，清理进程变量
                _currentGameProcess = null;

                // 游戏退出后，计算游玩时长
                if (_ctx.UserStats.LastPlayTime != DateTime.MinValue)
                {
                    var duration = DateTime.Now - _ctx.UserStats.LastPlayTime;
                    _ctx.UserStats.TotalPlayTimeMin += (long)duration.TotalMinutes;
                    _ctx.UserStats.LastPlayTime = DateTime.MinValue;
                    _ctx.SaveStats();
                }

                // 此时进程已退出，await 回 UI 上下文
                if (proc.ExitCode != 0)
                {
                    // 【核心修复】如果是主动取消导致的强杀，不进入诊断
                    if (!_ctx.IsLaunching)
                    {
                        AppendLog("\r\n[提示] 游戏已被手动终止，跳过崩溃诊断。\r\n");
                        return;
                    }

                    AppendLog($"\r\n[警告] 游戏异常退出！退出代码：{proc.ExitCode}\r\n");

                    // ===== 自动诊断模块 =====
                    string crashGameDir = Path.Combine(minecraftDir, "versions", version, "game");
                    string latestLogPath = Path.Combine(crashGameDir, "logs", "latest.log");

                    // 如果隔离目录里没有日志，去根目录找（兼容某些不带隔离的老版本）
                    if (!File.Exists(latestLogPath))
                    {
                        latestLogPath = Path.Combine(minecraftDir, "logs", "latest.log");
                    }

                    if (File.Exists(latestLogPath))
                    {
                        AppendLog("正在分析崩溃日志，请稍候...\r\n");
                        // 给个轻微的延迟，让 UI 渲染出"正在分析"的字样
                        await Task.Delay(500);
                        string? suggestion = _ctx.CrashAnalyzer.AnalyzeLog(latestLogPath);

                        if (!string.IsNullOrEmpty(suggestion))
                        {
                            AppendLog("\r\n========================================\r\n");
                            AppendLog("【诊断报告】\r\n");
                            AppendLog(suggestion + "\r\n");
                            AppendLog("========================================\r\n");
                            AppendLog("如果以上建议未能解决，请点击下方【复制报错日志发给 AI 排错】。\r\n");
                        }
                        else
                        {
                            AppendLog("未自动识别出明显的崩溃原因，请点击下方按钮复制日志发给 AI。\r\n");
                        }
                    }
                    else
                    {
                        AppendLog("未找到 latest.log，无法进行自动诊断。\r\n");
                    }
                }
                else
                {
                    AppendLog($"\r\n游戏已正常退出。\r\n");
                }
            }
            catch (Exception ex)
            {
                AppendLog($"启动失败：{ex.Message}\r\n");
            }
        }

        /// <summary>下载单个文件（走 DownloadService，带镜像降级和重试）</summary>
        private async Task DownloadFileWithProgress(string url, string savePath)
        {
            await _ctx.DownloadService.DownloadFileWithRetryAsync(url, savePath);
            _ctx.ProgressCallback?.Invoke(100);
        }

        /// <summary>下载版本 JSON 中缺失的 libraries</summary>
        private async Task DownloadMissingLibraries(string versionJsonPath, string minecraftDir)
        {
            var jsonText = File.ReadAllText(versionJsonPath);
            var versionJson = JsonSerializer.Deserialize<VersionJson>(jsonText,
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true });

            var downloadTasks = new List<(string Url, string Path, string Sha1, long Size)>();
            var libsToDownload = versionJson?.libraries?.Where(lib => !_ctx.LaunchService.ShouldSkipLibrary(lib)).ToList() ?? new List<LibraryInfo>();

            foreach (var lib in libsToDownload)
            {
                var parts = lib.name.Split(':');
                if (parts.Length < 3) continue;

                var localPath = _ctx.LaunchService.GetLibraryLocalPath(lib.name, minecraftDir);
                if (string.IsNullOrEmpty(localPath)) continue;

                // 1. 如果 JSON 里自带了下载直链（原版库），直接用
                if (!string.IsNullOrEmpty(lib.downloads?.artifact?.url))
                {
                    downloadTasks.Add((lib.downloads.artifact.url, localPath, lib.downloads.artifact.sha1, lib.downloads.artifact.size));
                }
                else
                {
                    // 2. 如果没有直链，构建兜底 URL（NeoForge/ASM 等）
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

                // 3. 处理 classifier（natives-windows 等）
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

            // 交给下载引擎统一处理
            await _ctx.DownloadService.DownloadAllAsync(downloadTasks, "下载 libraries");
        }

        /// <summary>多线程检查并下载 assets 资源（带失败补下）</summary>
        private async Task DownloadAssets(string versionJsonPath, string minecraftDir)
        {
            var jsonText = File.ReadAllText(versionJsonPath);
            var versionJson = JsonSerializer.Deserialize<VersionJson>(jsonText,
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true });

            if (versionJson?.assetIndex == null || string.IsNullOrEmpty(versionJson.assetIndex.url))
                return;

            var assetsDir = Path.Combine(minecraftDir, "assets");
            var indexesDir = Path.Combine(assetsDir, "indexes");
            Directory.CreateDirectory(indexesDir);
            Directory.CreateDirectory(Path.Combine(assetsDir, "objects"));

            var indexFilePath = Path.Combine(indexesDir, $"{versionJson.assetIndex.id}.json");

            if (!File.Exists(indexFilePath))
            {
                AppendLog("  下载资源索引文件...\r\n");
                var indexJson = await _ctx.HttpClient.GetStringAsync(versionJson.assetIndex.url);
                await File.WriteAllTextAsync(indexFilePath, indexJson);
            }

            var indexText = await File.ReadAllTextAsync(indexFilePath);
            var assetIndex = JsonSerializer.Deserialize<AssetIndexInfo>(indexText);

            if (assetIndex?.objects == null) return;

            AppendLog($"  共需检查 {assetIndex.objects.Count} 个资源文件（多线程加速下载）...\r\n");

            int count = 0;
            int total = assetIndex.objects.Count;
            var parallelOptions = new ParallelOptions { MaxDegreeOfParallelism = _ctx.DownloadService.DownloadThreads };

            var failedAssets = new System.Collections.Concurrent.ConcurrentBag<(string prefix, string hash)>();
            await Parallel.ForEachAsync(assetIndex.objects.Values, parallelOptions, async (obj, token) =>
            {
                var hash = obj.hash;
                var prefix = hash.Substring(0, 2);
                var filePath = Path.Combine(assetsDir, "objects", prefix, hash);
                var fileDir = Path.GetDirectoryName(filePath);
                if (!string.IsNullOrEmpty(fileDir) && !Directory.Exists(fileDir))
                    Directory.CreateDirectory(fileDir);

                // 先增加计数（无论文件是否已存在，都要算进度）
                int current = Interlocked.Increment(ref count);
                if (current % 50 == 0 || current == total)
                {
                    _ctx.ProgressCallback?.Invoke((int)((double)current / total * 100));
                    _ctx.StatusCallback?.Invoke($"正在检查资源 {current}/{total}...");
                    if (current % 200 == 0) AppendLog($"  已检查/下载 {current}/{total} 个资源...\r\n");
                }

                var url = $"https://resources.download.minecraft.net/{prefix}/{hash}";

                try
                {
                    // 传 hash 做 SHA1 校验：已存在但损坏的半成品会被自动重下
                    await _ctx.DownloadService.DownloadFileWithRetryAsync(url, filePath, hash);
                }
                catch
                {
                    failedAssets.Add((prefix, hash));
                }
            });

            // 补下失败的资源（串行，每文件最多重试 3 次，带延迟）
            if (!failedAssets.IsEmpty)
            {
                AppendLog($"  有 {failedAssets.Count} 个资源下载失败，开始补下...\r\n");
                int stillFailed = 0;

                foreach (var (prefix, hash) in failedAssets)
                {
                    var filePath = Path.Combine(assetsDir, "objects", prefix, hash);
                    if (File.Exists(filePath)) continue;

                    var fileDir = Path.GetDirectoryName(filePath);
                    if (!string.IsNullOrEmpty(fileDir)) Directory.CreateDirectory(fileDir);

                    var url = $"https://resources.download.minecraft.net/{prefix}/{hash}";

                    try
                    {
                        await _ctx.DownloadService.DownloadFileWithRetryAsync(url, filePath, hash);
                    }
                    catch (Exception ex)
                    {
                        stillFailed++;
                        AppendLog($"  [放弃] {hash[..8]}... {ex.Message}\r\n");
                    }
                }

                if (stillFailed == 0)
                    AppendLog("  补下完成，全部成功。\r\n");
                else
                    AppendLog($"  补下结束，仍有 {stillFailed} 个文件失败。可以稍后再试，或检查网络。\r\n");
            }

            AppendLog("  资源下载完成！\r\n");
        }

        #endregion

        #region 输入框自动保存

        private void UsernameBox_LostFocus(object sender, RoutedEventArgs e)
        {
            // 鼠标离开输入框时自动保存玩家名字
            _ctx.Settings.Username = UsernameBox.Text;
            SaveSettings();
        }

        private void MemoryBox_LostFocus(object sender, RoutedEventArgs e)
        {
            // 鼠标离开输入框时自动保存内存设置
            _ctx.Settings.Memory = MemoryBox.Text;
            SaveSettings();
        }

        #endregion

        #region 设置读写

        private string GetSettingsPath() => Path.Combine(Path.GetDirectoryName(Environment.ProcessPath)!, "settings.json");

        private AppSettings LoadSettings()
        {
            string path = GetSettingsPath();
            try
            {
                if (File.Exists(path))
                {
                    string json = File.ReadAllText(path);
                    var settings = JsonSerializer.Deserialize<AppSettings>(json);
                    if (settings == null)
                    {
                        AppendLog($"[警告] 配置文件 {path} 反序列化为空，使用默认配置。\r\n");
                        return new AppSettings();
                    }
                    return settings;
                }
            }
            catch (Exception ex)
            {
                AppendLog($"[警告] 读取配置文件失败：{ex.Message}\r\n");
                // 尝试把损坏的配置文件重命名，防止下次继续崩溃
                try
                {
                    if (File.Exists(path))
                    {
                        string bakPath = path + ".bak";
                        if (File.Exists(bakPath)) File.Delete(bakPath);
                        File.Move(path, bakPath);
                        AppendLog($"[提示] 已将损坏的配置备份为 {bakPath}，下次启动将使用默认配置。\r\n");
                    }
                }
                catch { /* 备份失败也不影响主流程 */ }
            }
            return new AppSettings();
        }

        public void SaveSettings(AppSettings? preloadedSettings = null)
        {
            try
            {
                // 如果有预加载的设置（如带 LastModDownloadPath），用它；否则从磁盘读取
                var settings = preloadedSettings ?? LoadSettings();
                settings.LastVersion = LaunchVersionCombo?.SelectedItem?.ToString() ?? "";
                settings.LastJava = _ctx.SelectedJava ?? "";
                settings.Username = UsernameBox?.Text?.Trim() ?? "Player";
                settings.Memory = MemoryBox?.Text?.Trim() ?? "4";
                string json = JsonSerializer.Serialize(settings, new JsonSerializerOptions { WriteIndented = true });
                File.WriteAllText(GetSettingsPath(), json);
            }
            catch (Exception ex)
            {
                AppendLog($"[警告] 保存配置失败：{ex.Message}\r\n");
            }
        }

        #region 实例配置（每个版本独立）

        private string GetInstanceConfigPath(string version)
            => Path.Combine(Path.GetDirectoryName(Environment.ProcessPath)!, ".minecraft", "versions", version, "instance.json");

        private InstanceConfig LoadInstanceConfig(string version)
        {
            string path = GetInstanceConfigPath(version);
            if (File.Exists(path))
            {
                try
                {
                    var json = File.ReadAllText(path);
                    return JsonSerializer.Deserialize<InstanceConfig>(json) ?? new InstanceConfig();
                }
                catch { }
            }
            return new InstanceConfig { VersionName = version };
        }

        private void SaveInstanceConfig(string version)
        {
            try
            {
                string langCode = "zh_cn";
                if (LanguageCombo.SelectedItem is ComboBoxItem langItem && langItem.Tag is string tag)
                {
                    langCode = tag;
                }

                var config = new InstanceConfig
                {
                    VersionName = version,
                    JavaPath = _ctx.SelectedJava,
                    MaxMemory = MemoryBox.Text.Trim(),
                    PlayerName = UsernameBox.Text.Trim(),
                    CustomJvmArgs = CustomJvmBox.Text.Trim(),
                    Language = langCode // 保存当前选中的语言
                };
                string path = GetInstanceConfigPath(version);
                string json = JsonSerializer.Serialize(config, new JsonSerializerOptions { WriteIndented = true });
                File.WriteAllText(path, json);
            }
            catch (Exception ex)
            {
                AppendLog($"[警告] 保存实例配置失败：{ex.Message}\r\n");
            }
        }

        #endregion

        #endregion
    }
}
