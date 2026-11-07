using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace WpfJavaLauncher.Views
{
    /// <summary>
    /// URL 字符串 → ImageSource 转换器，用于绑定图标 URL。
    /// </summary>
    public class UrlToImageSourceConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (value is string url && !string.IsNullOrEmpty(url))
            {
                try
                {
                    var bitmap = new BitmapImage();
                    bitmap.BeginInit();
                    bitmap.CacheOption = BitmapCacheOption.OnLoad;
                    bitmap.UriSource = new Uri(url, UriKind.Absolute);
                    bitmap.EndInit();
                    return bitmap;
                }
                catch { }
            }
            // 加载失败返回透明占位图
            return new BitmapImage(new Uri("pack://application:,,,/app.ico"));
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
            => throw new NotImplementedException();
    }

    /// <summary>
    /// 资源中心：在 Modrinth 上搜索模组 / 光影 / 资源包，一键下载到本地。
    /// </summary>
    public partial class ResourceCenterView : UserControl
    {
        private readonly LauncherContext _ctx;
        private string _currentType = "mod";
        private string _currentLoader = "fabric";
        private bool _isDownloading;
        private int _currentPage = 0;
        private const int PAGE_SIZE = 20;
        private string _lastQuery = "";
        private bool _hasNextPage = false;

        public ResourceCenterView(LauncherContext ctx)
        {
            _ctx = ctx;
            InitializeComponent();

            // 绑定过滤栏事件
            TypeCombo.SelectionChanged += TypeCombo_SelectionChanged;
            LoaderCombo.SelectionChanged += LoaderCombo_SelectionChanged;
            SearchBtn.Click += SearchBtn_Click;
            PrevPageBtn.Click += PrevPageBtn_Click;
            NextPageBtn.Click += NextPageBtn_Click;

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

        #region 过滤条件更新

        private void TypeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            _currentType = (TypeCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "mod";
            // 非模组类型不需要加载器过滤
            LoaderCombo.IsEnabled = _currentType == "mod";
        }

        private void LoaderCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            _currentLoader = (LoaderCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "fabric";
        }

        #endregion

        #region 搜索 & 分页

        private async void SearchBtn_Click(object sender, RoutedEventArgs e)
        {
            _lastQuery = SearchBox.Text.Trim();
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
                await LoadDataAsync();
            }
        }

        /// <summary>
        /// 核心数据加载方法：构建带 offset 的请求，绑定数据，更新分页 UI。
        /// </summary>
        private async Task LoadDataAsync()
        {
            int offset = _currentPage * PAGE_SIZE;

            // 构建 facets 查询条件
            // 格式：[["条件1"], ["条件2"]]
            var facetsList = new List<string>();

            // 1. 类型过滤
            facetsList.Add($"[\"project_type:{_currentType}\"]");

            // 2. 版本过滤
            string mcVersion = VersionBox.Text.Trim();
            if (!string.IsNullOrEmpty(mcVersion))
            {
                facetsList.Add($"[\"versions:{mcVersion}\"]");
            }

            // 3. 加载器过滤（只有模组才需要加载器，光影/资源包不需要）
            if (_currentType == "mod" && !string.IsNullOrEmpty(_currentLoader))
            {
                facetsList.Add($"[\"categories:{_currentLoader}\"]");
            }

            string facetsParam = Uri.EscapeDataString($"[{string.Join(",", facetsList)}]");

            // 获取排序参数
            string sort = (SortCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "relevance";

            // 构建带分页的 URL
            string url = $"https://api.modrinth.com/v2/search?query={Uri.EscapeDataString(_lastQuery)}&limit={PAGE_SIZE}&offset={offset}&index={sort}&facets={facetsParam}";

            // 防连点：请求期间禁用翻页和搜索按钮
            SearchBtn.IsEnabled = false;
            PrevPageBtn.IsEnabled = false;
            NextPageBtn.IsEnabled = false;

            SetStatus("正在加载...");

            try
            {
                // 加 User-Agent，Modrinth 官方推荐，避免限流
                var request = new HttpRequestMessage(HttpMethod.Get, url);
                request.Headers.Add("User-Agent", "LLL_Launcher/1.0");

                var response = await _ctx.HttpClient.SendAsync(request);
                response.EnsureSuccessStatusCode();

                string json = await response.Content.ReadAsStringAsync();
                var result = JsonSerializer.Deserialize<ModrinthSearchResult>(json,
                    new JsonSerializerOptions { PropertyNameCaseInsensitive = true });

                // 绑定数据到列表
                ResultListBox.ItemsSource = result?.hits;

                // 滚动条归位到顶部
                if (result?.hits != null && result.hits.Count > 0)
                {
                    ResultListBox.ScrollIntoView(ResultListBox.Items[0]);
                }

                // 更新分页 UI
                PageInfoText.Text = $"第 {_currentPage + 1} 页";
                PrevPageBtn.IsEnabled = _currentPage > 0;
                _hasNextPage = result?.hits != null && result.hits.Count == PAGE_SIZE;
                NextPageBtn.IsEnabled = _hasNextPage;

                // 状态文本
                if (result?.total_hits > 0)
                {
                    SetStatus($"搜索完成，共找到 {result.total_hits} 个结果，当前第 {_currentPage + 1} 页（{result.hits?.Count ?? 0} 个）。");
                }
                else
                {
                    SetStatus("没有找到匹配的资源，换个关键词试试？");
                }
            }
            catch (Exception ex)
            {
                SetStatus($"加载失败：{ex.Message}");
                ResultListBox.ItemsSource = null;
            }
            finally
            {
                SearchBtn.IsEnabled = true;
            }
        }

        #endregion

        #region 下载

        private async void DownloadModBtn_Click(object sender, RoutedEventArgs e)
        {
            if (_isDownloading) return;

            if (sender is not Button btn || btn.Tag is not ModrinthProject selectedMod) return;

            // 防止连点
            btn.IsEnabled = false;
            string originalContent = btn.Content?.ToString() ?? "下载";
            btn.Content = "获取中...";
            _isDownloading = true;

            try
            {
                // 1. 获取该资源的所有版本（不传 game_versions，让玩家自己选兼容版本）
                string url = $"https://api.modrinth.com/v2/project/{selectedMod.project_id}/version";
                var request = new HttpRequestMessage(HttpMethod.Get, url);
                request.Headers.Add("User-Agent", "LLL_Launcher/1.0");

                var response = await _ctx.HttpClient.SendAsync(request);
                response.EnsureSuccessStatusCode();

                string json = await response.Content.ReadAsStringAsync();
                var allVersions = JsonSerializer.Deserialize<List<ModrinthVersion>>(json,
                    new JsonSerializerOptions { PropertyNameCaseInsensitive = true });

                if (allVersions == null || allVersions.Count == 0)
                {
                    MessageBox.Show("该资源没有可用的下载版本。", "提示");
                    return;
                }

                // 2. 弹出版本选择窗口
                var versionDialog = new Window
                {
                    Title = $"选择 {selectedMod.title} 的版本",
                    Width = 550,
                    Height = 450,
                    WindowStartupLocation = WindowStartupLocation.CenterOwner,
                    Owner = Window.GetWindow(this),
                    ResizeMode = ResizeMode.NoResize
                };

                var grid = new Grid { Margin = new Thickness(15) };
                grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
                grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

                var tipText = new TextBlock { Text = "请选择要下载的版本（默认展示最新版）：", Margin = new Thickness(0, 0, 0, 10) };
                Grid.SetRow(tipText, 0);
                grid.Children.Add(tipText);

                var listBox = new ListBox { DisplayMemberPath = "name", Margin = new Thickness(0, 0, 0, 10) };
                foreach (var v in allVersions) listBox.Items.Add(v);
                listBox.SelectedIndex = 0; // 默认选中最新的
                Grid.SetRow(listBox, 1);
                grid.Children.Add(listBox);

                var btnPanel = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
                var okBtn = new Button { Content = "确认下载", Width = 100, Height = 30, Margin = new Thickness(0, 0, 10, 0), IsDefault = true };
                var cancelBtn = new Button { Content = "取消", Width = 80, Height = 30, IsCancel = true };
                btnPanel.Children.Add(okBtn);
                btnPanel.Children.Add(cancelBtn);
                Grid.SetRow(btnPanel, 2);
                grid.Children.Add(btnPanel);
                versionDialog.Content = grid;

                ModrinthVersion? selectedVersion = null;
                okBtn.Click += (s, ev) => { selectedVersion = listBox.SelectedItem as ModrinthVersion; versionDialog.Close(); };
                versionDialog.ShowDialog();

                if (selectedVersion == null) return; // 用户取消

                // 3. 找到主文件（primary=true），没有则取第一个
                var targetFile = selectedVersion.files.FirstOrDefault(f => f.primary) ?? selectedVersion.files[0];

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
                    return; // 用户取消
                }

                string targetFolder = folderDialog.FolderName;
                Directory.CreateDirectory(targetFolder);

                // 记住上次选择的路径，下次默认打开
                _ctx.Settings.LastModDownloadPath = targetFolder;
                _ctx.SaveSettings();

                string savePath = Path.Combine(targetFolder, targetFile.filename);

                // 5. 下载（国内镜像加速）
                btn.Content = "下载中...";
                SetStatus($"正在下载 {selectedMod.title} ({targetFile.size / 1024 / 1024} MB)...");
                string downloadUrl = targetFile.url.Contains("cdn.modrinth.com")
                    ? targetFile.url.Replace("cdn.modrinth.com", "mod.mcimirror.top")
                    : targetFile.url;

                await _ctx.DownloadService.DownloadFileWithRetryAsync(downloadUrl, savePath);

                SetStatus($"【{selectedMod.title}】下载完成！已保存到：{savePath}");
                MessageBox.Show($"【{selectedMod.title}】下载完成！\n已保存至：{savePath}", "成功", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                SetStatus($"下载失败：{ex.Message}");
                MessageBox.Show($"下载失败：{ex.Message}", "错误");
            }
            finally
            {
                btn.IsEnabled = true;
                btn.Content = originalContent;
                _isDownloading = false;
            }
        }

        #endregion

        #region 工具

        private void SetStatus(string text)
            => Dispatcher.BeginInvoke(() => StatusText.Text = text);

        #endregion
    }
}
