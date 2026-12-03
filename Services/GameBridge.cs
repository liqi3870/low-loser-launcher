using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;

namespace WpfJavaLauncher.Services
{
    /// <summary>
    /// 把 Minecraft 的 TCP 流量桥接到打洞成功的 P2P 通道上（一对一）。
    ///
    /// 房主侧：把打洞通道接到本机已开放的局域网游戏端口（127.0.0.1:gamePort）。
    /// 加入者侧：本地监听 forwardPort，Minecraft 直连 127.0.0.1:forwardPort，再转到打洞通道。
    /// </summary>
    public static class GameBridge
    {
        /// <summary>
        /// 房主侧：把已打通的通道连接到本地 Minecraft 服务端口（游戏「对局域网开放」显示的那个端口）。
        /// </summary>
        public static async Task HostAsync(TcpClient peer, int gamePort, CancellationToken ct)
        {
            using var local = new TcpClient { NoDelay = true };
            await local.ConnectAsync(IPAddress.Loopback, gamePort, ct).ConfigureAwait(false);
            await PumpAsync(peer, local, ct).ConfigureAwait(false);
        }

        /// <summary>
        /// 加入者侧：本地监听 forwardPort，Minecraft 连 127.0.0.1:forwardPort，
        /// LLL 把流量转发到打洞通道。
        /// </summary>
        public static async Task JoinAsync(TcpClient peer, int forwardPort, CancellationToken ct)
        {
            var forwardListener = new TcpListener(IPAddress.Loopback, forwardPort);
            forwardListener.Start();

            try
            {
                var mcClient = await forwardListener.AcceptTcpClientAsync(ct).ConfigureAwait(false);
                mcClient.NoDelay = true;
                await PumpAsync(peer, mcClient, ct).ConfigureAwait(false);
            }
            finally
            {
                forwardListener.Stop();
            }
        }

        /// <summary>双向泵送：任一方向结束或取消，就关闭这对连接。</summary>
        private static async Task PumpAsync(TcpClient a, TcpClient b, CancellationToken ct)
        {
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct);
            try
            {
                var up = a.GetStream().CopyToAsync(b.GetStream(), linked.Token);
                var down = b.GetStream().CopyToAsync(a.GetStream(), linked.Token);

                await Task.WhenAny(up, down).ConfigureAwait(false);
                linked.Cancel();

                try { await Task.WhenAll(up, down).ConfigureAwait(false); }
                catch { /* 取消/对端关闭，正常结束 */ }
            }
            finally
            {
                try { a.Close(); } catch { }
                try { b.Close(); } catch { }
            }
        }
    }
}
