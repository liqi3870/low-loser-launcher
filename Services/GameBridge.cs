using System;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;

namespace WpfJavaLauncher.Services
{
    /// <summary>
    /// 把 Minecraft 的 TCP 流量桥接到打洞成功的 P2P 通道上。
    /// 只支持单个客户端连接（房主开服给一个同学用够用）。
    /// 多客户端需要改成循环 Accept + 每条连接独立桥接。
    /// </summary>
    public static class GameBridge
    {
        /// <summary>
        /// 房主侧：监听 gamePort（游戏对局域网开放的端口），
        /// 把连进来的 Minecraft 流量转发到打洞通道。
        /// </summary>
        public static async Task HostAsync(TcpClient peer, int gamePort, CancellationToken ct)
        {
            var gameListener = new TcpListener(IPAddress.Loopback, gamePort);
            gameListener.Start();

            try
            {
                while (!ct.IsCancellationRequested)
                {
                    var gameClient = await gameListener.AcceptTcpClientAsync(ct);
                    gameClient.NoDelay = true;

                    // 双向转发：Minecraft 客户端 &lt;-&gt; 打洞通道
                    _ = gameClient.GetStream().CopyToAsync(peer.GetStream(), ct);
                    _ = peer.GetStream().CopyToAsync(gameClient.GetStream(), ct);
                }
            }
            finally
            {
                gameListener.Stop();
            }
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
                var mcClient = await forwardListener.AcceptTcpClientAsync(ct);
                mcClient.NoDelay = true;

                // 双向转发：Minecraft &lt;-&gt; 打洞通道
                _ = mcClient.GetStream().CopyToAsync(peer.GetStream(), ct);
                _ = peer.GetStream().CopyToAsync(mcClient.GetStream(), ct);

                // 保持连接直到取消
                await Task.Delay(Timeout.Infinite, ct);
            }
            finally
            {
                forwardListener.Stop();
            }
        }
    }
}
