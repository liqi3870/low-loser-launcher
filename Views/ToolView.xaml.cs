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

        // ===== P2P 联机状态 =====
        private TcpHolePuncher? _puncher;
        private CancellationTokenSource? _bridgeCts;
        private string _myIp = "";
        private int _myPort;
        private bool _isPunching;
        private bool _bridgeRunning;

        public ToolView(LauncherContext ctx)
        {
            _ctx = ctx;
            InitializeComponent();

            // ---------- 高速下载器 ----------
            BrowseBtn.Click += BrowseBtn_Click;
            DownloadBtn.Click += DownloadBtn_Click;
            SavePathBox.Text = Environment.GetFolderPath(Environment.SpecialFolder.Desktop);

            // ---------- P2P 联机 ----------
            PrepareBtn.Click += PrepareBtn_Click;
            CopyAddrBtn.Click += CopyAddrBtn_Click;
            PunchBtn.Click += PunchBtn_Click;
            StopLinkBtn.Click += StopLinkBtn_Click;
            HostModeRadio.Checked += ModeRadio_Checked;
            JoinModeRadio.Checked += ModeRadio_Checked;
            ModeRadio_Checked(this, new RoutedEventArgs()); // 初始化时同步一次按钮文案与字段可见性

            // 当页面被销毁（切到别的页面 / 关窗口）时自动清理网络连接，避免端口与后台任务残留
            this.Unloaded += (s, e) => CloseLink();
        }

        // ==================================================
        // 联机：模式切换
        // ==================================================
        private void ModeRadio_Checked(object sender, RoutedEventArgs e)
        {
            if (HostPortPanel == null || JoinPortPanel == null) return; // InitializeComponent 期间可能为空

            bool isHost = HostModeRadio.IsChecked == true;
            HostPortPanel.Visibility = isHost ? Visibility.Visible : Visibility.Collapsed;
            JoinPortPanel.Visibility = isHost ? Visibility.Collapsed : Visibility.Visible;
            PunchBtn.Content = isHost ? "🚀 开始打洞（房主）" : "🚀 开始打洞（加入）";
        }

        // ==================================================
        // 联机：第 1 步 - 开启监听并获取公网 IP
        // ==================================================
        private async void PrepareBtn_Click(object sender, RoutedEventArgs e)
        {
            CloseLink();

            PrepareBtn.IsEnabled = false;
            PrepareBtn.Content = "⏳ 准备中…";
            MyIpText.Text = "获取中…";
            MyPortText.Text = "—";
            CopyAddrBtn.IsEnabled = false;

            try
            {
                _puncher = new TcpHolePuncher();
                _myPort = _puncher.Start(0);
                MyPortText.Text = _myPort.ToString();

                _myIp = await PublicIpHelper.GetPublicIpAsync() ?? "";
                if (string.IsNullOrEmpty(_myIp))
                {
                    MyIpText.Text = "获取失败";
                    SetLinkStatus("⚠ 无法获取公网 IP（网络受限或被拦截）。可让同学帮你查，或稍后点「重新准备」再试。");
                }
                else
                {
                    MyIpText.Text = _myIp;
                    CopyAddrBtn.IsEnabled = true;
                    SetLinkStatus($"✅ 已在 {_myPort} 端口开启监听。\n请把「{_myIp}:{_myPort}」发给同学。");
                }
            }
            catch (Exception ex)
            {
                MyIpText.Text = "失败";
                MyPortText.Text = "—";
                SetLinkStatus("❌ 开启监听失败：" + ex.Message);
            }
            finally
            {
                PrepareBtn.IsEnabled = true;
                PrepareBtn.Content = "🔄 重新准备";
            }
        }

        // ==================================================
        // 联机：复制我的地址
        // ==================================================
        private void CopyAddrBtn_Click(object sender, RoutedEventArgs e)
        {
            if (string.IsNullOrEmpty(_myIp) || _myPort <= 0)
            {
                MacMessageBox.Show("请先「开启监听并获取 IP」。", "提示");
                return;
            }

            string addr = $"{_myIp}:{_myPort}";
            // 剪贴板偶尔被其他程序占用，重试两次
            for (int i = 0; i < 2; i++)
            {
                try
                {
                    Clipboard.SetText(addr);
                    SetLinkStatus($"📋 已复制：{addr}");
                    return;
                }
                catch
                {
                    Thread.Sleep(80);
                }
            }

            SetLinkStatus($"⚠ 剪贴板被占用，请手动复制：{addr}");
            MacMessageBox.Show($"请手动复制：\n{addr}", "剪贴板占用");
        }

        // ==================================================
        // 联机：第 2 步 - 打洞并桥接
        // ==================================================
        private async void PunchBtn_Click(object sender, RoutedEventArgs e)
        {
            if (_isPunching || _bridgeRunning) return;

            if (_puncher == null)
            {
                MacMessageBox.Show("请先点「开启监听并获取 IP」准备自己的地址。", "提示");
                return;
            }

            string peerIp = PeerIpBox.Text.Trim();
            if (string.IsNullOrEmpty(peerIp))
            {
                MacMessageBox.Show("请填写对方的公网 IP。", "提示");
                return;
            }

            if (!int.TryParse(PeerPortBox.Text.Trim(), out int peerPort) || peerPort <= 0 || peerPort > 65535)
            {
                MacMessageBox.Show("请填写对方正确的端口（1-65535）。", "提示");
                return;
            }

            bool isHost = HostModeRadio.IsChecked == true;
            int localPort;
            if (isHost)
            {
                if (!int.TryParse(GamePortBox.Text.Trim(), out localPort) || localPort <= 0 || localPort > 65535)
                {
                    MacMessageBox.Show("请填写游戏「对局域网开放」后显示的端口。", "提示");
                    return;
                }
            }
            else
            {
                if (!int.TryParse(ForwardPortBox.Text.Trim(), out localPort) || localPort <= 0 || localPort > 65535)
                {
                    MacMessageBox.Show("请填写本地转发端口（1-65535，建议 25566）。", "提示");
                    return;
                }
            }

            _isPunching = true;
            PunchBtn.IsEnabled = false;
            PrepareBtn.IsEnabled = false;
            SetLinkStatus($"⏳ 正在与 {peerIp}:{peerPort} 打洞（最多 15 秒，请同学同时点）…");

            try
            {
                // 提前创建取消令牌：点「断开」时能瞬间中断 15 秒的打洞过程
                _bridgeCts = new CancellationTokenSource();

                bool ok = await _puncher.PunchAsync(peerIp, peerPort, 15, _bridgeCts.Token);
                if (!ok)
                {
                    bool cancelled = _bridgeCts?.IsCancellationRequested ?? false;

                    // 只清写取消令牌；监听器保留，方便用户不重新准备直接再点一次
                    try { _bridgeCts?.Dispose(); } catch { }
                    _bridgeCts = null;

                    if (cancelled)
                    {
                        CloseLink();
                        SetLinkStatus("⏹ 已取消打洞。");
                        return;
                    }

                    SetLinkStatus("❌ 打洞失败：15 秒内没能建立连接。\n可能原因：对方没同时点、双方都在对称 NAT / CGNAT、或有一方挂着代理。可让同学先「重新准备」拿新端口再试。");
                    return;
                }

                var peer = _puncher.GetPeerConnection();
                if (peer == null)
                {
                    SetLinkStatus("❌ 打洞返回成功但连接已丢失，请重新准备后再试。");
                    return;
                }

                // _bridgeCts 已在打洞前创建，这里只复用同一个令牌
                _bridgeRunning = true;
                StopLinkBtn.IsEnabled = true;
                PunchBtn.IsEnabled = false;

                if (isHost)
                {
                    SetLinkStatus($"✅ 已和同学打通！正在把通道接到本地游戏端口 {localPort}…\n同学稍等在游戏里加入即可。");
                    _ = RunBridgeAsync(() => GameBridge.HostAsync(peer, localPort, _bridgeCts.Token),
                        "通道已关闭（同学离开或网络中断）");
                }
                else
                {
                    SetLinkStatus($"✅ 已和房主打通！\n在 Minecraft → 多人游戏 → 直接连接，输入：127.0.0.1:{localPort}");
                    _ = RunBridgeAsync(() => GameBridge.JoinAsync(peer, localPort, _bridgeCts.Token),
                        "通道已关闭（游戏退出或网络中断）");
                }
            }
            catch (Exception ex)
            {
                SetLinkStatus("❌ 打洞异常：" + ex.Message);
            }
            finally
            {
                _isPunching = false;
                if (!_bridgeRunning)
                {
                    PunchBtn.IsEnabled = true;
                    PrepareBtn.IsEnabled = true;
                }
            }
        }

        /// <summary>后台跑桥接，结束后清理 UI 状态。</summary>
        private async Task RunBridgeAsync(Func<Task> bridge, string closedMessage)
        {
            try
            {
                await bridge();
            }
            catch (OperationCanceledException)
            {
                // 用户主动断开，无需提示
            }
            catch (Exception ex)
            {
                CloseLink();
                SetLinkStatus("❌ 桥接中断：" + ex.Message);
                return;
            }

            CloseLink();
            SetLinkStatus("ℹ " + closedMessage);
        }

        // ==================================================
        // 联机：断开
        // ==================================================
        private void StopLinkBtn_Click(object sender, RoutedEventArgs e)
        {
            CloseLink();
            SetLinkStatus("⏹ 已断开连接。");
        }

        /// <summary>清理打洞器与桥接，UI 恢复到初始可操作状态。</summary>
        private void CloseLink()
        {
            try { _bridgeCts?.Cancel(); } catch { }
            try { _bridgeCts?.Dispose(); } catch { }
            _bridgeCts = null;

            try { _puncher?.Dispose(); } catch { }
            _puncher = null;

            _bridgeRunning = false;
            _isPunching = false;
            _myIp = "";
            _myPort = 0;

            if (MyIpText != null) MyIpText.Text = "未获取";
            if (MyPortText != null) MyPortText.Text = "—";
            if (CopyAddrBtn != null) CopyAddrBtn.IsEnabled = false;
            if (PunchBtn != null) PunchBtn.IsEnabled = true;
            if (StopLinkBtn != null) StopLinkBtn.IsEnabled = false;
            if (PrepareBtn != null)
            {
                PrepareBtn.IsEnabled = true;
                PrepareBtn.Content = "🔄 开启监听并获取 IP";
            }
        }

        /// <summary>状态栏文本（可能被后台线程调用）。</summary>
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
