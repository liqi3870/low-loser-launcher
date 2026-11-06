using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace WpfJavaLauncher.Views
{
    public partial class ToolView : UserControl
    {
        private readonly LauncherContext _ctx;
        private bool _isDownloading = false;

        public ToolView(LauncherContext ctx)
        {
            _ctx = ctx;
            InitializeComponent();

            BrowseBtn.Click += BrowseBtn_Click;
            DownloadBtn.Click += DownloadBtn_Click;

            // 默认保存路径设为桌面
            SavePathBox.Text = Environment.GetFolderPath(Environment.SpecialFolder.Desktop);
        }

        private void BrowseBtn_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFolderDialog { Title = "选择保存目录" };
            if (dialog.ShowDialog() == true)
            {
                SavePathBox.Text = dialog.FolderName;
            }
        }

        private async void DownloadBtn_Click(object sender, RoutedEventArgs e)
        {
            if (_isDownloading) return;

            string url = UrlBox.Text.Trim();
            string saveDir = SavePathBox.Text.Trim();

            if (string.IsNullOrEmpty(url) || !url.StartsWith("http"))
            {
                MessageBox.Show("请输入有效的 http/https 下载链接！", "提示");
                return;
            }

            if (!Directory.Exists(saveDir))
            {
                MessageBox.Show("保存目录不存在！", "提示");
                return;
            }

            if (!int.TryParse(ThreadBox.Text, out int threads) || threads <= 0)
            {
                threads = 15;
            }

            // 尝试从 URL 里提取文件名
            string fileName = Path.GetFileName(new Uri(url).LocalPath);
            if (string.IsNullOrEmpty(fileName)) fileName = "downloaded_file_" + DateTime.Now.ToString("yyyyMMddHHmmss");

            string savePath = Path.Combine(saveDir, fileName);

            // 检查是否已存在
            if (File.Exists(savePath))
            {
                var result = MessageBox.Show($"文件 {fileName} 已存在，是否覆盖？\n(如果选择否，将自动添加时间戳后缀)", "文件已存在", MessageBoxButton.YesNo, MessageBoxImage.Question);
                if (result == MessageBoxResult.No)
                {
                    savePath = Path.Combine(saveDir, $"{Path.GetFileNameWithoutExtension(fileName)}_{DateTime.Now:HHmmss}{Path.GetExtension(fileName)}");
                }
            }

            _isDownloading = true;
            DownloadBtn.IsEnabled = false;
            DownloadBtn.Content = "正在下载...";
            DownloadProgress.Value = 0;
            StatusText.Text = "正在连接服务器...";

            try
            {
                // 借用现有的 DownloadService (把线程数设置进去)
                _ctx.DownloadService.DownloadThreads = threads;

                // 挂载进度的回调
                var progressHandler = new Progress<int>(p =>
                {
                    Dispatcher.BeginInvoke(() => DownloadProgress.Value = p);
                });

                StatusText.Text = "下载中... 请查看进度条";

                // 直接调用，传入进度回调
                await _ctx.DownloadService.DownloadFileWithRetryAsync(url, savePath, progress: progressHandler);

                DownloadProgress.Value = 100;
                StatusText.Text = "✅ 下载完成！";
                MessageBox.Show($"下载完成！\n已保存至：{savePath}", "成功", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                StatusText.Text = "❌ 下载失败";
                MessageBox.Show($"下载失败：{ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                _isDownloading = false;
                DownloadBtn.IsEnabled = true;
                DownloadBtn.Content = "🚀 开始高速下载";
            }
        }
    }
}
