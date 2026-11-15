using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace WpfJavaLauncher.ViewModels
{
    /// <summary>
    /// 启动页 ViewModel：把版本/Java 选择、启动游戏、缺库与 Assets 下载、日志与配置读写
    /// 从 code-behind 迁入，UI 只负责绑定。
    /// </summary>
    public class LaunchViewModel : ViewModelBase
    {
        private readonly LauncherContext _ctx;
        private readonly string _settingsPath;
        private readonly string _minecraftDir;
        private Process? _currentGameProcess;
        private bool _isLogCollapsed;
        private readonly StringBuilder _logBuilder = new();

        public LaunchViewModel(LauncherContext ctx)
        {
            _ctx = ctx;
            _settingsPath = Path.Combine(Path.GetDirectoryName(Environment.ProcessPath)!, "settings.json");
            _minecraftDir = Path.Combine(Path.GetDirectoryName(Environment.ProcessPath)!, ".minecraft");

            JavaList = new ObservableCollection<string>();
            VersionList = new ObservableCollection<string>();

            // 跨页事件
            _ctx.JavaPathsChanged += RefreshLaunchCombo;
            _ctx.VersionsChanged += RefreshLaunchVersionCombo;
            _ctx.JavaApplied += ApplyJava;

            // 命令
            StartGameCommand = new RelayCommand(StartGame, () => !_ctx.IsLaunching);
            CancelLaunchCommand = new RelayCommand(CancelLaunch);
            CopyLogCommand = new RelayCommand(CopyLog);
            OpenGameDirCommand = new RelayCommand(OpenGameDir);
            OpenShaderDirCommand = new RelayCommand(OpenShaderDir);
            OpenScreenshotCommand = new RelayCommand(OpenScreenshot);
            OpenLogCommand = new RelayCommand(OpenLog);
            ClearLogCommand = new RelayCommand(ClearLog);
            CollapseLogCommand = new RelayCommand(CollapseLog);
            SearchModsCommand = new RelayCommand(SearchMods);

            // 填充数据 + 加载配置
            RefreshLaunchCombo();
            RefreshLaunchVersionCombo();

            var settings = LoadSettings();
            if (!string.IsNullOrEmpty(settings.Username)) Username = settings.Username;
            if (!string.IsNullOrEmpty(settings.Memory)) Memory = settings.Memory;
            if (!string.IsNullOrEmpty(settings.LastJava)) ApplyJava(settings.LastJava);
            if (!string.IsNullOrEmpty(settings.LastVersion))
            {
                var idx = VersionList.IndexOf(settings.LastVersion);
                if (idx >= 0) Version = settings.LastVersion;
            }
            // 同步到上下文
            _ctx.CurrentVersion = Version ?? "";
        }

        // ============ 可绑定集合 ============

        public ObservableCollection<string> JavaList { get; }
        public ObservableCollection<string> VersionList { get; }

        // ============ 可绑定属性 ============

        private string? _version;
        /// <summary>当前选中的游戏版本</summary>
        public string? Version
        {
            get => _version;
            set
            {
                if (Set(ref _version, value))
                {
                    OnVersionChanged(value);
                }
            }
        }

        private string? _java;
        /// <summary>当前选中的 Java 路径</summary>
        public string? Java
        {
            get => _java;
            set
            {
                if (Set(ref _java, value))
                {
                    _ctx.SelectedJava = value ?? "";
                }
            }
        }

        private string _memory = "4";
        public string Memory
        {
            get => _memory;
            set
            {
                if (Set(ref _memory, value))
                {
                    _ctx.Settings.Memory = value;
                    SaveSettings();
                }
            }
        }

        private string _username = "Player";
        public string Username
        {
            get => _username;
            set
            {
                if (Set(ref _username, value))
                {
                    _ctx.Settings.Username = value;
                    SaveSettings();
                }
            }
        }

        private string _customJvm = "";
        public string CustomJvm
        {
            get => _customJvm;
            set => Set(ref _customJvm, value);
        }

        private string _languageCode = "zh_cn";
        public string LanguageCode
        {
            get => _languageCode;
            set => Set(ref _languageCode, value);
        }

        private string _log = "";
        /// <summary>日志文本（绑定到 LogBox）</summary>
        public string Log
        {
            get => _log;
            private set => Set(ref _log, value);
        }

        private bool _isLaunching;
        public bool IsLaunching
        {
            get => _isLaunching;
            private set
            {
                if (Set(ref _isLaunching, value))
                {
                    IsStartEnabled = !value;
                    StartGameCommand.RaiseCanExecuteChanged();
                }
            }
        }

        private bool _isStartEnabled = true;
        /// <summary>启动按钮是否可用（启动中不可用）</summary>
        public bool IsStartEnabled
        {
            get => _isStartEnabled;
            private set => Set(ref _isStartEnabled, value);
        }

        private string _startButtonText = "启动游戏";
        public string StartButtonText
        {
            get => _startButtonText;
            private set => Set(ref _startButtonText, value);
        }

        private Visibility _cancelButtonVisibility = Visibility.Collapsed;
        public Visibility CancelButtonVisibility
        {
            get => _cancelButtonVisibility;
            private set => Set(ref _cancelButtonVisibility, value);
        }

        private bool _isLogCollapsedProp;
        public bool IsLogCollapsed
        {
            get => _isLogCollapsedProp;
            private set => Set(ref _isLogCollapsedProp, value);
        }

        // ============ 命令 ============

        public RelayCommand StartGameCommand { get; }
        public RelayCommand CancelLaunchCommand { get; }
        public RelayCommand CopyLogCommand { get; }
        public RelayCommand OpenGameDirCommand { get; }
        public RelayCommand OpenShaderDirCommand { get; }
        public RelayCommand OpenScreenshotCommand { get; }
        public RelayCommand OpenLogCommand { get; }
        public RelayCommand ClearLogCommand { get; }
        public RelayCommand CollapseLogCommand { get; }
        public RelayCommand SearchModsCommand { get; }

        // ============ 日志桥（供 LauncherContext.LogCallback 调用） ============

        public void AppendLog(string msg)
        {
            // 后台线程调用时切回 UI 线程，避免在非 UI 线程触发 PropertyChanged 导致绑定崩溃
            if (Application.Current?.Dispatcher.CheckAccess() != true)
            {
                Application.Current!.Dispatcher.BeginInvoke(() => AppendLog(msg));
                return;
            }
            _logBuilder.Append(msg);
            Log = _logBuilder.ToString();
        }

        // ============ 数据刷新 ============

        private void ApplyJava(string path)
        {
            var idx = JavaList.IndexOf(path);
            if (idx >= 0) Java = JavaList[idx];
        }

        private void RefreshLaunchCombo()
        {
            JavaList.Clear();
            foreach (var p in _ctx.JavaScanner.JavaPaths) JavaList.Add(p);

            if (JavaList.Count > 0)
            {
                if (!string.IsNullOrEmpty(_ctx.SelectedJava))
                {
                    var idx = JavaList.IndexOf(_ctx.SelectedJava);
                    if (idx >= 0) { Java = JavaList[idx]; return; }
                }
                Java = JavaList[0];
            }
            else
            {
                _ctx.SelectedJava = string.Empty;
            }
        }

        private void RefreshLaunchVersionCombo()
        {
            VersionList.Clear();
            string versionsDir = Path.Combine(_minecraftDir, "versions");

            if (Directory.Exists(versionsDir))
            {
                foreach (var dir in Directory.GetDirectories(versionsDir))
                {
                    string versionName = Path.GetFileName(dir);
                    string jsonPath = Path.Combine(dir, $"{versionName}.json");
                    if (File.Exists(jsonPath))
                    {
                        bool isChild = false;
                        try
                        {
                            var text = File.ReadAllText(jsonPath);
                            using var doc = JsonDocument.Parse(text);
                            if (doc.RootElement.TryGetProperty("inheritsFrom", out _) ||
                                doc.RootElement.TryGetProperty("jar", out _))
                                isChild = true;
                        }
                        catch { }

                        if (isChild ||
                            versionName.StartsWith("neoforge") ||
                            versionName.StartsWith("fabric") ||
                            versionName.StartsWith("quilt") ||
                            File.Exists(Path.Combine(dir, $"{versionName}.jar")))
                        {
                            VersionList.Add(versionName);
                        }
                    }
                }
            }

            if (VersionList.Count > 0)
            {
                if (!string.IsNullOrEmpty(Version) && VersionList.Contains(Version!)) return;
                Version = VersionList[0];
            }
            else
            {
                VersionList.Add("暂无已下载版本");
                Version = "暂无已下载版本";
            }
        }

        private void OnVersionChanged(string? version)
        {
            _ctx.CurrentVersion = version ?? "";

            if (string.IsNullOrEmpty(version) || version == "暂无已下载版本") return;

            var config = LoadInstanceConfig(version);
            Memory = config.MaxMemory;
            Username = config.PlayerName;
            CustomJvm = config.CustomJvmArgs;

            if (!string.IsNullOrEmpty(config.Language))
                LanguageCode = config.Language;

            if (!string.IsNullOrEmpty(config.JavaPath))
            {
                _ctx.SelectedJava = config.JavaPath;
                ApplyJava(config.JavaPath);
            }
        }

        // ============ 复制日志 ============

        private void CopyLog()
        {
            try
            {
                var sb = new StringBuilder();
                sb.AppendLine("=== 启动器诊断报告 ===");
                sb.AppendLine($"操作系统: {Environment.OSVersion}");
                sb.AppendLine($"CPU 架构: {Environment.GetEnvironmentVariable("PROCESSOR_ARCHITECTURE")}");
                sb.AppendLine($"逻辑处理器数: {Environment.ProcessorCount}");
                sb.AppendLine($"物理内存 (GB): {Math.Round(GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / 1024.0 / 1024.0 / 1024.0, 1)}");
                sb.AppendLine($"\n=== 当前启动配置 ===");
                sb.AppendLine($"游戏版本: {Version}");
                sb.AppendLine($"Java 路径: {_ctx.SelectedJava}");
                sb.AppendLine($"玩家名字: {Username}");
                sb.AppendLine($"分配内存: {Memory} GB");
                sb.AppendLine($"自定义 JVM 参数: {CustomJvm}");
                sb.AppendLine($"游戏语言: {LanguageCode}");
                sb.AppendLine($"启动器版本: V2.3 极客版");
                sb.AppendLine("\n=== 运行日志 ===");
                sb.AppendLine(Log);

                Clipboard.SetText(sb.ToString());
                MessageBox.Show("诊断报告已生成并复制到剪贴板！\n请直接粘贴发给 AI 排错。",
                    "复制成功", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"复制失败: {ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        // ============ 打开目录 ============

        private void OpenGameDir()
        {
            string version = Version ?? "";
            if (string.IsNullOrEmpty(version) || version == "暂无已下载版本") return;

            string gameDir = GetGameDir(version);
            Process.Start("explorer.exe", gameDir);
        }

        private void OpenShaderDir()
        {
            string version = Version ?? "";
            if (string.IsNullOrEmpty(version) || version == "暂无已下载版本") return;

            string gameDir = GetGameDir(version);
            string shaderDir = Path.Combine(gameDir, "shaderpacks");
            if (!Directory.Exists(shaderDir)) Directory.CreateDirectory(shaderDir);
            Process.Start("explorer.exe", shaderDir);
        }

        private void OpenScreenshot()
        {
            string version = Version ?? "";
            if (string.IsNullOrEmpty(version) || version == "暂无已下载版本") return;

            string gameDir = GetGameDir(version);
            string screenshotDir = Path.Combine(gameDir, "screenshots");
            if (!Directory.Exists(screenshotDir)) Directory.CreateDirectory(screenshotDir);
            Process.Start("explorer.exe", screenshotDir);
        }

        private void OpenLog()
        {
            string version = Version ?? "";
            string gameDir = GetGameDir(version);
            string logPath = Path.Combine(gameDir, "logs", "latest.log");
            if (!File.Exists(logPath)) logPath = Path.Combine(_minecraftDir, "logs", "latest.log");

            if (File.Exists(logPath))
            {
                Process.Start(new ProcessStartInfo(logPath) { UseShellExecute = true });
            }
            else
            {
                MessageBox.Show("没有找到日志文件，请先启动一次游戏。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
            }
        }

        private string GetGameDir(string version)
        {
            string gameDir = Path.Combine(_minecraftDir, "versions", version, "game");
            return Directory.Exists(gameDir) ? gameDir : _minecraftDir;
        }

        // ============ 日志折叠 ============

        private void ClearLog()
        {
            _logBuilder.Clear();
            Log = "";
            AppendLog($"[{DateTime.Now:HH:mm:ss}] 日志已清空。\r\n");
        }

        private void CollapseLog()
        {
            _isLogCollapsed = !_isLogCollapsed;
            IsLogCollapsed = _isLogCollapsed;
        }

        // ============ 应用游戏语言 ============

        private void ApplyGameLanguage(string gameDir, string langCode)
        {
            string optionsPath = Path.Combine(gameDir, "options.txt");
            try
            {
                if (File.Exists(optionsPath))
                {
                    var lines = File.ReadAllLines(optionsPath).ToList();
                    bool found = false;
                    for (int i = 0; i < lines.Count; i++)
                    {
                        if (lines[i].StartsWith("lang:"))
                        {
                            lines[i] = $"lang:{langCode}";
                            found = true;
                            break;
                        }
                    }
                    if (!found) lines.Add($"lang:{langCode}");
                    File.WriteAllLines(optionsPath, lines);
                }
                else
                {
                    File.WriteAllText(optionsPath, $"lang:{langCode}\n");
                }
            }
            catch (Exception ex)
            {
                AppendLog($"[警告] 修改游戏语言失败：{ex.Message}\r\n");
            }
        }

        // ============ 搜索 Mod（按钮已隐藏，保留逻辑） ============

        private void SearchMods()
        {
            string version = Version ?? "";
            if (version == "暂无已下载版本") return;

            string mcVersion = version;
            if (version.Contains("fabric-") || version.Contains("quilt-") || version.Contains("neoforge-"))
            {
                var match = Regex.Match(version, @"(\d+\.\d+(\.\d+)?)");
                if (match.Success) mcVersion = match.Value;
            }

            var dialog = new Window
            {
                Title = $"资源下载中心 (适配 MC {mcVersion})",
                Width = 650, Height = 550,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Owner = Application.Current.MainWindow
            };

            var grid = new Grid { Margin = new Thickness(15) };
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            var searchPanel = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
            var typeCombo = new ComboBox { Width = 100, Margin = new Thickness(0, 0, 10, 0) };
            typeCombo.Items.Add("Mod"); typeCombo.Items.Add("光影"); typeCombo.Items.Add("资源包");
            typeCombo.SelectedIndex = 0;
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
                        foreach (var mod in result.hits) listBox.Items.Add(mod);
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

            listBox.MouseDoubleClick += async (s, ev) =>
            {
                if (listBox.SelectedItem is ModrinthProject selectedMod)
                {
                    try
                    {
                        AppendLog($"正在获取 {selectedMod.title} 的历史版本...\r\n");
                        string selectedType = typeCombo.SelectedItem?.ToString() ?? "Mod";
                        string projectType = selectedType == "Mod" ? "mod" : (selectedType == "光影" ? "shader" : "resourcepack");

                        string versionUrl = $"https://api.modrinth.com/v2/project/{selectedMod.project_id}/version";
                        var versionJson = await _ctx.HttpClient.GetStringAsync(versionUrl);
                        var versions = JsonSerializer.Deserialize<List<ModrinthVersion>>(versionJson, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                        var validVersions = versions?.Where(v => v.game_versions == null || v.game_versions.Contains(mcVersion) || projectType != "mod").ToList();

                        if (validVersions == null || validVersions.Count == 0)
                        {
                            MacMessageBox.Show("该资源没有找到适配当前游戏版本的下载文件。");
                            return;
                        }

                        var versionDialog = new Window
                        {
                            Title = "选择版本", Width = 500, Height = 400,
                            WindowStartupLocation = WindowStartupLocation.CenterOwner,
                            Owner = Application.Current.MainWindow,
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
                        vBtnPanel.Children.Add(vOkBtn); vBtnPanel.Children.Add(vCancelBtn);
                        Grid.SetRow(vListBox, 0); Grid.SetRow(vBtnPanel, 1);
                        vGrid.Children.Add(vListBox); vGrid.Children.Add(vBtnPanel);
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
                        if (selectedVersionInfo == null) return;

                        var targetFile = selectedVersionInfo.files[0];
                        string gameDir = GetGameDir(version);
                        string targetFolder = "";
                        if (projectType == "mod") targetFolder = Path.Combine(gameDir, "mods");
                        else if (projectType == "shader") targetFolder = Path.Combine(gameDir, "shaderpacks");
                        else if (projectType == "resourcepack") targetFolder = Path.Combine(gameDir, "resourcepacks");

                        Directory.CreateDirectory(targetFolder);
                        string savePath = Path.Combine(targetFolder, targetFile.filename);

                        AppendLog($"开始下载 {selectedMod.title} (文件大小: {targetFile.size / 1024 / 1024} MB)...\r\n");
                        AppendLog("[提示] 下载速度受网络环境限制，请耐心等待...\r\n");
                        string downloadUrl = targetFile.url.Contains("cdn.modrinth.com") ? targetFile.url.Replace("cdn.modrinth.com", "mod.mcimirror.top") : targetFile.url;
                        await _ctx.DownloadService.DownloadFileWithRetryAsync(downloadUrl, savePath);
                        AppendLog($"【成功】已下载到：{savePath}\r\n");
                        if (!_ctx.IsLaunching)
                            MacMessageBox.Show($"【{selectedMod.title}】下载完成！\n\n已自动保存到对应文件夹。", "下载成功", MessageBoxButton.OK, MessageBoxImage.Information);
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

        // ============ 启动游戏 ============

        private async void StartGame()
        {
            if (_ctx.IsLaunching) return;
            _ctx.IsLaunching = true;

            IsLaunching = true;
            StartButtonText = "正在启动...";
            CancelButtonVisibility = Visibility.Visible;

            try
            {
                if (Application.Current.MainWindow is MainWindow mw) mw.PauseBackgroundVideo();
                await LaunchGame();
            }
            catch (Exception ex)
            {
                if (ex is TaskCanceledException || ex.Message.Contains("取消"))
                    AppendLog("[提示] 启动流程已终止。\r\n");
                else
                    AppendLog($"启动游戏时发生异常：{ex.Message}\r\n");
            }
            finally
            {
                _ctx.IsLaunching = false;
                IsLaunching = false;
                StartButtonText = "启动游戏";
                CancelButtonVisibility = Visibility.Collapsed;
                StartGameCommand.RaiseCanExecuteChanged();
                // 启动流程结束后重置下载取消令牌，确保下次启动时令牌干净
                _ctx.DownloadService.ResetCancellation();
            }
        }

        private void CancelLaunch()
        {
            try
            {
                _ctx.DownloadService.CancelAllDownloads();
                if (_currentGameProcess != null && !_currentGameProcess.HasExited)
                {
                    _currentGameProcess.Kill();
                    AppendLog("[提示] 游戏进程已被强制终止。\r\n");
                }
                _ctx.IsLaunching = false;
                CancelButtonVisibility = Visibility.Collapsed;
                StartButtonText = "启动游戏";
                IsLaunching = false;
                StartGameCommand.RaiseCanExecuteChanged();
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

            Log = "";
            AppendLog($"[{DateTime.Now:HH:mm:ss}] 准备启动新进程...\r\n");

            try
            {
                SaveSettings();

                string version = Version ?? "";
                if (string.IsNullOrEmpty(version) || version == "暂无已下载版本")
                {
                    AppendLog("请先在下方版本下拉框中选择一个已下载的版本，或者去「下载游戏」页面下载一个版本。\r\n");
                    return;
                }

                SaveInstanceConfig(version);

                string versionDir = Path.Combine(_minecraftDir, "versions", version);
                string versionJsonPath = Path.Combine(versionDir, $"{version}.json");

                string java = _ctx.SelectedJava;
                if (string.IsNullOrWhiteSpace(java) || java.StartsWith("未找到"))
                    java = _ctx.JavaScanner.GetAutoSelectedJava(version);

                if (string.IsNullOrEmpty(java) || string.IsNullOrWhiteSpace(java) || java.StartsWith("未找到"))
                {
                    AppendLog("未找到可用的 Java。\r\n");
                    int requiredMajor = _ctx.JavaScanner.GetRequiredJavaMajor(version);
                    string recommendJava = requiredMajor <= 8 ? "Java 8" : (requiredMajor >= 25 ? "Java 25" : "Java 21");
                    var result = MacMessageBox.Confirm(
                        $"启动 Minecraft {version} 需要 {recommendJava}，但你的电脑上似乎没有安装。\n\n是否立即前往「Java 设置」页面一键下载并安装 {recommendJava}？",
                        "缺少 Java 环境");
                    if (result)
                        MacMessageBox.Show($"请点击左侧导航栏的「Java 设置」，然后点击「一键下载并安装 {recommendJava}」按钮。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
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
                // 重置下载取消令牌：若用户之前点过取消下载，_globalCts 处于已取消状态，
                // 会导致 linkedCts 秒取消、缺库全部下载失败，故启动下载前必须重置
                _ctx.DownloadService.ResetCancellation();
                await DownloadMissingLibraries(versionJsonPath);

                if (!_ctx.IsLaunching) return;

                AppendLog("解压 natives...\r\n");
                _ctx.LaunchService.ExtractNatives(versionJsonPath, _minecraftDir, version);

                if (!_ctx.IsLaunching) return;

                string gameDir = Path.Combine(_minecraftDir, "versions", version, "game");
                Directory.CreateDirectory(gameDir);

                ApplyGameLanguage(gameDir, LanguageCode);
                AppendLog($"[提示] 游戏语言已自动设置为: {LanguageCode}\r\n");

                AppendLog("检查并下载 Assets 资源...\r\n");
                await DownloadAssets(versionJsonPath);

                if (!_ctx.IsLaunching) return;

                string playerName = string.IsNullOrWhiteSpace(Username) ? "Player" : Username.Trim();
                int memoryMb = 4096;
                if (int.TryParse(Memory.Trim(), out int memoryGb) && memoryGb > 0)
                    memoryMb = memoryGb * 1024;
                string customJvmArgs = CustomJvm.Trim();
                var (classpath, arguments, javaLibraryPath) = _ctx.LaunchService.ParseLaunchArguments(versionJsonPath, version, _minecraftDir, playerName, memoryMb, customJvmArgs);

                var psi = new ProcessStartInfo
                {
                    FileName = javawExe,
                    WorkingDirectory = _minecraftDir,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    StandardOutputEncoding = System.Text.Encoding.Default,
                    StandardErrorEncoding = System.Text.Encoding.Default
                };

                psi.ArgumentList.Clear();
                foreach (var arg in Services.LaunchService.SplitArguments(arguments))
                    psi.ArgumentList.Add(arg);

                AppendLog($"Java 路径：{javawExe}\r\n工作目录：{_minecraftDir}\r\nClasspath：{classpath}\r\nNatives 路径：{javaLibraryPath}\r\n启动参数：{arguments}\r\n");

                var proc = new Process { StartInfo = psi };
                _currentGameProcess = proc;
                proc.OutputDataReceived += (s, ev) => { if (ev.Data != null) AppendLog(ev.Data + "\r\n"); };
                proc.ErrorDataReceived += (s, ev) => { if (ev.Data != null) AppendLog(ev.Data + "\r\n"); };

                proc.Start();
                proc.BeginOutputReadLine();
                proc.BeginErrorReadLine();

                _ctx.UserStats.LaunchCount++;
                _ctx.UserStats.LastPlayTime = DateTime.Now;
                _ctx.SaveStats();

                await proc.WaitForExitAsync();
                _currentGameProcess = null;

                if (_ctx.UserStats.LastPlayTime != DateTime.MinValue)
                {
                    var duration = DateTime.Now - _ctx.UserStats.LastPlayTime;
                    _ctx.UserStats.TotalPlayTimeMin += (long)duration.TotalMinutes;
                    _ctx.UserStats.LastPlayTime = DateTime.MinValue;
                    _ctx.SaveStats();
                }

                if (proc.ExitCode != 0)
                {
                    if (!_ctx.IsLaunching)
                    {
                        AppendLog("\r\n[提示] 游戏已被手动终止，跳过崩溃诊断。\r\n");
                        return;
                    }

                    AppendLog($"\r\n[警告] 游戏异常退出！退出代码：{proc.ExitCode}\r\n");

                    string crashGameDir = Path.Combine(_minecraftDir, "versions", version, "game");
                    string latestLogPath = Path.Combine(crashGameDir, "logs", "latest.log");
                    if (!File.Exists(latestLogPath))
                        latestLogPath = Path.Combine(_minecraftDir, "logs", "latest.log");

                    if (File.Exists(latestLogPath))
                    {
                        AppendLog("正在分析崩溃日志，请稍候...\r\n");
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
                            AppendLog("未自动识别出明显的崩溃原因，请点击下方按钮复制日志发给 AI。\r\n");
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

        // ============ 下载缺库 ============

        private async Task DownloadMissingLibraries(string versionJsonPath)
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

                var localPath = _ctx.LaunchService.GetLibraryLocalPath(lib.name, _minecraftDir);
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
                        var classifierLocal = Path.Combine(_minecraftDir, "libraries", classifierPath.Replace('/', Path.DirectorySeparatorChar));

                        string nativeUrl = kv.Value.url;
                        if (nativeUrl != null && nativeUrl.Contains("maven.neoforged.net"))
                            nativeUrl = nativeUrl.Replace("https://maven.neoforged.net", "https://neoforged.forgecdn.net");
                        if (!string.IsNullOrEmpty(nativeUrl))
                            downloadTasks.Add((nativeUrl, classifierLocal, kv.Value.sha1, kv.Value.size));
                    }
                }
            }

            await _ctx.DownloadService.DownloadAllAsync(downloadTasks, "下载 libraries");
        }

        // ============ 下载 Assets ============

        private async Task DownloadAssets(string versionJsonPath)
        {
            var jsonText = File.ReadAllText(versionJsonPath);
            var versionJson = JsonSerializer.Deserialize<VersionJson>(jsonText,
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true });

            if (versionJson?.assetIndex == null || string.IsNullOrEmpty(versionJson.assetIndex.url))
                return;

            var assetsDir = Path.Combine(_minecraftDir, "assets");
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
                    await _ctx.DownloadService.DownloadFileWithRetryAsync(url, filePath, hash);
                }
                catch
                {
                    failedAssets.Add((prefix, hash));
                }
            });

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

        // ============ 配置读写 ============

        public void SaveSettings(AppSettings? preloadedSettings = null)
        {
            try
            {
                var settings = preloadedSettings ?? LoadSettings();
                settings.LastVersion = Version ?? "";
                settings.LastJava = _ctx.SelectedJava ?? "";
                settings.Username = Username?.Trim() ?? "Player";
                settings.Memory = Memory?.Trim() ?? "4";
                string json = JsonSerializer.Serialize(settings, new JsonSerializerOptions { WriteIndented = true });
                File.WriteAllText(_settingsPath, json);
            }
            catch (Exception ex)
            {
                AppendLog($"[警告] 保存配置失败：{ex.Message}\r\n");
            }
        }

        private AppSettings LoadSettings()
        {
            try
            {
                if (File.Exists(_settingsPath))
                {
                    string json = File.ReadAllText(_settingsPath);
                    var settings = JsonSerializer.Deserialize<AppSettings>(json);
                    if (settings == null)
                    {
                        AppendLog($"[警告] 配置文件 {_settingsPath} 反序列化为空，使用默认配置。\r\n");
                        return new AppSettings();
                    }
                    return settings;
                }
            }
            catch (Exception ex)
            {
                AppendLog($"[警告] 读取配置文件失败：{ex.Message}\r\n");
                try
                {
                    if (File.Exists(_settingsPath))
                    {
                        string bakPath = _settingsPath + ".bak";
                        if (File.Exists(bakPath)) File.Delete(bakPath);
                        File.Move(_settingsPath, bakPath);
                        AppendLog($"[提示] 已将损坏的配置备份为 {bakPath}，下次启动将使用默认配置。\r\n");
                    }
                }
                catch { }
            }
            return new AppSettings();
        }

        // ============ 实例配置 ============

        private string GetInstanceConfigPath(string version)
            => Path.Combine(_minecraftDir, "versions", version, "instance.json");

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
                var config = new InstanceConfig
                {
                    VersionName = version,
                    JavaPath = _ctx.SelectedJava,
                    MaxMemory = Memory?.Trim() ?? "",
                    PlayerName = Username?.Trim() ?? "",
                    CustomJvmArgs = CustomJvm?.Trim() ?? "",
                    Language = LanguageCode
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
    }
}
