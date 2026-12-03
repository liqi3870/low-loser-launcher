using System;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;

namespace WpfJavaLauncher.Services
{
    /// <summary>
    /// 获取本机在互联网上的出口 IP。失败返回 null。
    /// 注意：若挂代理/VPN，拿到的是代理 IP，联机前需关闭。
    /// </summary>
    public static class PublicIpHelper
    {
        private static readonly string[] IpApis =
        {
            "https://api.ipify.org?format=json",
            "https://ifconfig.me/ip",
            "https://checkip.amazonaws.com"
        };

        public static async Task<string?> GetPublicIpAsync()
        {
            using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
            foreach (var apiUrl in IpApis)
            {
                try
                {
                    var content = await client.GetStringAsync(apiUrl);
                    if (apiUrl.Contains("json"))
                    {
                        using var doc = JsonDocument.Parse(content);
                        return doc.RootElement.GetProperty("ip").GetString();
                    }
                    return content.Trim();
                }
                catch
                {
                    // 换下一个 API
                }
            }
            return null;
        }
    }
}
