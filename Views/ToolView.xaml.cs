using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using WpfJavaLauncher.Services;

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

            // ================== 高速下载器 ==================
            BrowseBtn.Click += BrowseBtn_Click;
            DownloadBtn.Click += DownloadBtn_Click;
            SavePathBox.Text = Environment.GetFolderPath(Environment.SpecialFolder.Desktop);

            // ================== 邀请码联机 ==================
            CreateRoomBtn.Click += CreateRoomBtn_Click;
            JoinRoomBtn.Click += JoinRoomBtn_Click;
            StopRoomBtn.Click += StopRoomBtn_Click;
            CopyCodeBtn.Click += CopyCodeBtn_Click;

            // 页面卸载时，自动清理联机隧道
            this.Unloaded += (s, e) => CloseLink();
        }

        // ==================================================
        // 联机：创建房间
        // ==================================================
        private async void CreateRoomBtn_Click(object sender, RoutedEventArgs e)
        {
            // 【新增】没装 EasyTier 核心就引导去设置页安装
            if (!EnsureEasyTierInstalled()) return;

            CreateRoomBtn.IsEnabled = false;
            SetLinkStatus("正在启动 EasyTier 核心...");
            
            try
            {
                if (_ctx.TunnelService == null)
                {
                    SetLinkStatus("❌ 异常：TunnelService 为空，请检查 LauncherContext 是否实例化。");
                    CreateRoomBtn.IsEnabled = true;
                    return;
                }

                string code = _ctx.TunnelService.GenerateInviteCode();
                bool ok = await _ctx.TunnelService.StartTunnelAsync(code, isHost: true);
                if (ok)
                {
                    InviteCodeBox.Text = code;
                    CopyCodeBtn.IsEnabled = true;
                    StopRoomBtn.IsEnabled = true;
                    JoinRoomBtn.IsEnabled = false;

                    SetLinkStatus($"✅ 房间已创建！请把邀请码发给朋友。\n\n等待朋友加入后，游戏内开启「对局域网开放」，朋友将自动看到你的房间（或者让他连接 10.144.144.1）。");
                    GameIpText.Text = "你的虚拟 IP：10.144.144.1";
                    GameIpText.Visibility = Visibility.Visible;
                }
                else
                {
                    SetLinkStatus("❌ 房间创建失败，请检查是否以管理员身份运行，且 easytier-core.exe 存在。");
                    CreateRoomBtn.IsEnabled = true;
                }
            }
            catch (Exception ex)
            {
                // 【关键】把真正的死因打在 UI 上
                SetLinkStatus($"💥 崩溃原因：{ex.Message}\n\n详细堆栈：\n{ex.StackTrace}");
                _ctx.LogCallback($"[联机崩溃] {ex}\r\n");
            }
        }

        // ==================================================
        // 联机：加入房间
        // ==================================================
        private async void JoinRoomBtn_Click(object sender, RoutedEventArgs e)
        {
            string code = InviteCodeBox.Text.Trim().ToUpperInvariant().Replace(" ", "");
            if (code.Length == 8 && !code.Contains("-"))
                code = $"{code.Substring(0, 4)}-{code.Substring(4, 4)}";

            if (code == "XXXX-XXXX" || string.IsNullOrWhiteSpace(code))
            {
                MacMessageBox.Show("请先输入朋友的邀请码。", "提示");
                return;
            }

            JoinRoomBtn.IsEnabled = false;
            SetLinkStatus("正在加入 EasyTier 网络...");
            try
            {
                bool ok = await _ctx.TunnelService.StartTunnelAsync(code, isHost: false);
                if (ok)
                {
                    StopRoomBtn.IsEnabled = true;
                    CreateRoomBtn.IsEnabled = false;

                    SetLinkStatus($"✅ 已加入房间！\n\n请在游戏里打开多人游戏，直接连接服务器地址：\n10.144.144.1:25565\n（如果房主开放了局域网，也可以直接刷新看到房间）");
                    GameIpText.Text = "请连接：10.144.144.1:25565";
                    GameIpText.Visibility = Visibility.Visible;
                }
                else
                {
                    SetLinkStatus("❌ 加入失败，请检查邀请码是否正确。");
                    JoinRoomBtn.IsEnabled = true;
                }
            }
            catch (Exception ex)
            {
                SetLinkStatus($"❌ 异常：{ex.Message}");
                JoinRoomBtn.IsEnabled = true;
            }
        }

        // ==================================================
        // 联机：断开
        // ==================================================

        /// <summary>
        /// 检查 EasyTier 核心是否已安装；未安装则弹窗询问是否跳去「设置」页安装。
        /// 返回 false 表示调用方应立即中止。
        /// </summary>
        private bool EnsureEasyTierInstalled()
        {
            if (_ctx.TunnelService.IsInstalled()) return true;

            bool goSettings = MacMessageBox.Confirm(
                "未检测到 EasyTier 联机核心，是否前往「设置」页面进行一键安装？",
                "缺少联机组件");

            if (goSettings)
            {
                // 切到设置页（由 MainWindow 的导航 RadioButton 触发页面切换与动画）
                if (Window.GetWindow(this) is MainWindow mw && mw.NavSettings != null)
                    mw.NavSettings.IsChecked = true;
            }

            return false;
        }
        private void StopRoomBtn_Click(object sender, RoutedEventArgs e)
        {
            CloseLink();
            SetLinkStatus("⏹ 联机已断开。");
        }

        // ==================================================
        // 联机：复制邀请码
        // ==================================================
        private void CopyCodeBtn_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                Clipboard.SetText(InviteCodeBox.Text);
                SetLinkStatus("📋 邀请码已复制到剪贴板。");
            }
            catch
            {
                MacMessageBox.Show("复制失败，请手动选择复制。", "提示");
            }
        }

        /// <summary>清理联机状态，重置 UI</summary>
        private void CloseLink()
        {
            _ctx.TunnelService.StopTunnel();

            InviteCodeBox.Text = "XXXX-XXXX";
            CopyCodeBtn.IsEnabled = false;
            CreateRoomBtn.IsEnabled = true;
            JoinRoomBtn.IsEnabled = true;
            StopRoomBtn.IsEnabled = false;
            GameIpText.Visibility = Visibility.Collapsed;
        }

        /// <summary>状态栏文本（异步安全）</summary>
        private void SetLinkStatus(string text)
        {
            if (!Dispatcher.CheckAccess())
            {
                Dispatcher.BeginInvoke(new Action(() => LinkStatusText.Text = text));
                return;
            }
            LinkStatusText.Text = text;
        }

        // ==================================================
        // 高速下载器
        // ==================================================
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
                MacMessageBox.Show("请输入有效的 http/https 下载链接！", "提示");
                return;
            }

            if (!Directory.Exists(saveDir))
            {
                MacMessageBox.Show("保存目录不存在！", "提示");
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
                var result = MacMessageBox.Confirm($"文件 {fileName} 已存在，是否覆盖？\n(如果选择否，将自动添加时间戳后缀)", "文件已存在");
                if (!result)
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

                // 走智能分块入口，让「线程数」设置与源站 Range 支持真正生效（小文件自动回退单线程）
                await _ctx.DownloadService.DownloadFileSmartAsync(url, savePath, progress: progressHandler);

                DownloadProgress.Value = 100;
                StatusText.Text = "✅ 下载完成！";
                MacMessageBox.Show($"下载完成！\n已保存至：{savePath}", "成功", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                StatusText.Text = "❌ 下载失败";
                MacMessageBox.Show($"下载失败：{ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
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