using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;

namespace WpfJavaLauncher.Services
{
    /// <summary>
    /// TCP 同时打开（TCP Simultaneous Open）打洞器。
    /// 双方各自 Start() 得到本地端口，交换 IP:端口 后几乎同时调 PunchAsync。
    /// 成功返回 true 并持有 _peerConnection；失败返回 false。
    /// </summary>
    public class TcpHolePuncher : IDisposable
    {
        private TcpListener? _listener;
        private TcpClient? _peerConnection;
        private int _localPort;

        /// <summary>启动本地监听，返回绑定的端口。preferredPort 传 0 由系统分配。</summary>
        public int Start(int preferredPort = 0)
        {
            _listener = new TcpListener(IPAddress.Any, preferredPort);
            // 关键：允许地址复用，否则 ConnectAsync 绑定同一端口会失败
            _listener.Server.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
            _listener.Start();
            _localPort = ((IPEndPoint)_listener.LocalEndpoint).Port;
            return _localPort;
        }

        /// <summary>
        /// 同时打洞：一边 Accept 对方入站连接，一边主动 Connect 对方。
        /// 双方必须在几乎同一时间调用。超时返回 false。
        /// </summary>
        public async Task<bool> PunchAsync(string peerIp, int peerPort, int timeoutSeconds = 15, CancellationToken externalToken = default)
        {
            if (_listener == null)
                throw new InvalidOperationException("请先调用 Start()");

            // 外部取消（用户点「断开」）与超时取消链接在一起
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(externalToken);
            cts.CancelAfter(TimeSpan.FromSeconds(timeoutSeconds));

            var acceptTask = AcceptAsync(cts.Token);
            var connectTask = ConnectAsync(peerIp, peerPort, cts.Token);

            try
            {
                // 谁先成功就用谁；先完成的那条若失败（例如对方 RST），
                // 继续等另一条——对方可能正在主动连进来，这才是 TCP 同时打开的关键。
                var pending = new List<Task<TcpClient>> { acceptTask, connectTask };
                while (pending.Count > 0)
                {
                    var done = await Task.WhenAny(pending).ConfigureAwait(false);
                    pending.Remove(done);

                    if (done.Status == TaskStatus.RanToCompletion)
                    {
                        _peerConnection = done.Result;
                        return true;
                    }

                    _ = done.Exception; // 观察异常，避免未观察任务异常
                }

                return false;
            }
            catch
            {
                // 连接被拒绝、IP 格式错误、超时等
                return false;
            }
            finally
            {
                cts.Cancel(); // 取消另一条还在飞的连接

                // 清理没被采用的连接，避免句柄泄漏
                foreach (var t in new[] { acceptTask, connectTask })
                {
                    if (t.Status == TaskStatus.RanToCompletion && !ReferenceEquals(t.Result, _peerConnection))
                    {
                        try { t.Result.Close(); } catch { }
                    }
                }
            }
        }

        private async Task<TcpClient> AcceptAsync(CancellationToken token)
        {
            var client = await _listener!.AcceptTcpClientAsync(token);
            client.NoDelay = true;
            return client;
        }

        private async Task<TcpClient> ConnectAsync(string ip, int port, CancellationToken token)
        {
            var client = new TcpClient();
            // 绑定到和监听相同的本地端口，这是 TCP 同时打开的必要条件
            client.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
            client.Client.Bind(new IPEndPoint(IPAddress.Any, _localPort));
            client.NoDelay = true;

            // 监听只绑了 IPv4（IPAddress.Any），对方给的是 IPv6 字面量时直接连必然失败，这里强转 IPv4
            var addr = IPAddress.Parse(ip);
            if (addr.AddressFamily == AddressFamily.InterNetworkV6)
            {
                addr = addr.MapToIPv4();
            }

            await client.ConnectAsync(addr, port, token);
            return client;
        }

        /// <summary>打洞成功后的连接，供 GameBridge 使用。</summary>
        public TcpClient? GetPeerConnection() => _peerConnection;

        public void Dispose()
        {
            try { _peerConnection?.Close(); } catch { }
            try { _listener?.Stop(); } catch { }
        }
    }
}
