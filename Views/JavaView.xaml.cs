using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace WpfJavaLauncher.Views
{
    /// <summary>
    /// Java 设置页：下拉框展示扫描到的 Java，支持重新扫描、查看版本号、应用到启动页。
    /// </summary>
    public partial class JavaView : UserControl
    {
        private readonly LauncherContext _ctx;

        public JavaView(LauncherContext ctx)
        {
            _ctx = ctx;
            InitializeComponent();

            JavaCombo.SelectionChanged += JavaCombo_SelectionChanged;
            RefreshBtn.Click += RefreshBtn_Click;
            ApplyBtn.Click += ApplyBtn_Click;
            DownloadJavaBtn.Click += DownloadJavaBtn_Click;
            DownloadJava25Btn.Click += DownloadJava25Btn_Click;
            DownloadJava8Btn.Click += DownloadJava8Btn_Click;

            // Java 列表变化时（启动扫描/重扫）刷新本页下拉框
            _ctx.JavaPathsChanged += RefreshJavaCombo;

            RefreshJavaCombo();
        }

        private async void JavaCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            try
            {
                var selected = JavaCombo.SelectedItem?.ToString();
                if (string.IsNullOrEmpty(selected) || !File.Exists(selected))
                {
                    JavaVersionText.Text = "";
                    return;
                }

                JavaVersionText.Text = "正在读取版本...";

                string expectedPath = selected;
                string version = await _ctx.JavaScanner.GetJavaVersion(expectedPath);

                // 防止快速切换选中项时旧结果覆盖新结果
                if (JavaCombo.SelectedItem?.ToString() == expectedPath)
                {
                    JavaVersionText.Text = $"当前 JDK 版本：{version}";
                }
            }
            catch (Exception ex)
            {
                _ctx.LogCallback($"[Java 版本检测失败] {ex.Message}\r\n");
                JavaVersionText.Text = "读取失败";
            }
        }

        private void RefreshJavaCombo()
        {
            JavaCombo.ItemsSource = _ctx.JavaScanner.JavaPaths;
            if (_ctx.JavaScanner.JavaPaths.Count > 0)
            {
                JavaCombo.SelectedIndex = 0;
            }

            var selected = JavaCombo.SelectedItem?.ToString() ?? "(无)";
            StatusText.Text = $"共找到 {_ctx.JavaScanner.JavaPaths.Count} 个 Java。当前选中：{selected}";
        }

        private async void RefreshBtn_Click(object sender, RoutedEventArgs e)
        {
            await _ctx.JavaScanner.ScanJavaPathsAsync();
            _ctx.LogCallback($"[{DateTime.Now:HH:mm:ss}] 已重新扫描，共找到 {_ctx.JavaScanner.JavaPaths.Count} 个 Java。\r\n");
            // 广播给启动页同步刷新 Java 下拉框
            _ctx.NotifyJavaPathsChanged();
        }

        private void ApplyBtn_Click(object sender, RoutedEventArgs e)
        {
            object? item = JavaCombo.SelectedItem;
            if (item != null)
            {
                _ctx.SelectedJava = item.ToString() ?? string.Empty;
                _ctx.LogCallback($"[{DateTime.Now:HH:mm:ss}] 已将 Java 应用到启动页：{_ctx.SelectedJava}\r\n");
                _ctx.NotifyJavaApplied(_ctx.SelectedJava);
                MacMessageBox.Show("已应用到启动页，点击左侧「启动游戏」可使用。", "提示",
                    MessageBoxButton.OK, MessageBoxImage.Information);
            }
        }

        private async void DownloadJavaBtn_Click(object sender, RoutedEventArgs e)
            => await DownloadJavaAsync("21", sender as Button);

        private async void DownloadJava25Btn_Click(object sender, RoutedEventArgs e)
            => await DownloadJavaAsync("25", sender as Button);

        private async void DownloadJava8Btn_Click(object sender, RoutedEventArgs e)
            => await DownloadJavaAsync("8", sender as Button);

        private async Task DownloadJavaAsync(string javaVersion, Button? btn)
        {
            if (btn != null) btn.IsEnabled = false;
            JavaVersionText.Text = $"正在准备下载 Java {javaVersion}...";

            try
            {
                string minecraftDir = Path.Combine(Path.GetDirectoryName(Environment.ProcessPath)!, ".minecraft");

                // 构造进度回调
                var progress = new Progress<(string status, int progress)>(p =>
                {
                    Dispatcher.BeginInvoke(() =>
                    {
                        JavaVersionText.Text = p.status;
                    });
                });

                // 调用 JavaScanner 的下载方法
                string newJavaPath = await _ctx.JavaScanner.DownloadAndInstallJavaAsync(minecraftDir, javaVersion, progress);

                // 下载完成后，把新 Java 加入列表并刷新下拉框
                _ctx.JavaScanner.JavaPaths.Add(newJavaPath);
                _ctx.NotifyJavaPathsChanged();

                // 自动选中它
                JavaCombo.SelectedItem = newJavaPath;

                MacMessageBox.Show($"Java {javaVersion} 下载并安装成功！\n已自动为你选中，点击「应用到启动页」即可使用。", "安装成功",
                    MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                MacMessageBox.Show($"下载失败：{ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
                JavaVersionText.Text = "下载失败";
            }
            finally
            {
                if (btn != null) btn.IsEnabled = true;
            }
        }
    }
}
