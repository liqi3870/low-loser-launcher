using System;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;

namespace WpfJavaLauncher.Services
{
    public class UpdateService
    {
        private readonly Action<string> _log;
        private readonly string _giteeApiUrl;
        private readonly string _giteeDownloadBase;

        public UpdateService(Action<string> log, string owner, string repo)
        {
            _log = log;
            _giteeApiUrl = $"https://gitee.com/api/v5/repos/{owner}/{repo}/releases/latest";
            _giteeDownloadBase = $"https://gitee.com/{owner}/{repo}/releases/download";
        }

        /// <summary>检查是否有新版本，null 表示无更新或失败</summary>
        public async Task<UpdateInfo?> CheckForUpdateAsync(Version currentVersion)
        {
            try
            {
                using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
                client.DefaultRequestHeaders.UserAgent.ParseAdd("LLL_Launcher/1.0");

                var json = await client.GetStringAsync(_giteeApiUrl);
                var release = JsonSerializer.Deserialize<GiteeRelease>(json,
                    new JsonSerializerOptions { PropertyNameCaseInsensitive = true });

                if (release?.tag_name == null) return null;

                string versionStr = release.tag_name.TrimStart('v', 'V');
                if (!Version.TryParse(versionStr, out var latestVersion))
                {
                    _log($"[更新] 无法解析版本号：{release.tag_name}\r\n");
                    return null;
                }

                if (latestVersion <= currentVersion) return null;

                string? downloadUrl = null;
                if (release.assets != null)
                {
                    foreach (var asset in release.assets)
                    {
                        if (asset.name?.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) == true)
                        {
                            downloadUrl = asset.browser_download_url;
                            break;
                        }
                    }
                }

                downloadUrl ??= $"{_giteeDownloadBase}/{release.tag_name}/WpfJavaLauncher.exe";

                return new UpdateInfo
                {
                    LatestVersion = latestVersion,
                    DownloadUrl = downloadUrl,
                    ReleaseNotes = release.body ?? ""
                };
            }
            catch (Exception ex)
            {
                _log($"[更新] 检查失败：{ex.Message}\r\n");
                return null;
            }
        }

        /// <summary>下载新 exe 到临时目录，返回临时文件路径</summary>
        public async Task<string?> DownloadUpdateAsync(string url, Action<int> progress)
        {
            try
            {
                string tempPath = Path.Combine(Path.GetTempPath(), "WpfJavaLauncher_update.exe");

                using var client = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
                using var response = await client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead);
                response.EnsureSuccessStatusCode();

                long totalBytes = response.Content.Headers.ContentLength ?? 0;
                await using var fs = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None);
                await using var stream = await response.Content.ReadAsStreamAsync();

                byte[] buffer = new byte[81920];
                long totalRead = 0;
                int read;
                while ((read = await stream.ReadAsync(buffer, 0, buffer.Length)) > 0)
                {
                    await fs.WriteAsync(buffer, 0, read);
                    totalRead += read;
                    if (totalBytes > 0) progress((int)(totalRead * 100 / totalBytes));
                }

                return tempPath;
            }
            catch (Exception ex)
            {
                _log($"[更新] 下载失败：{ex.Message}\r\n");
                return null;
            }
        }
    }

    public class UpdateInfo
    {
        public Version LatestVersion { get; set; } = new(1, 0, 0);
        public string DownloadUrl { get; set; } = "";
        public string ReleaseNotes { get; set; } = "";
    }

    public class GiteeRelease
    {
        public string? tag_name { get; set; }
        public string? name { get; set; }
        public string? body { get; set; }
        public GiteeAsset[]? assets { get; set; }
    }

    public class GiteeAsset
    {
        public string? name { get; set; }
        public string? browser_download_url { get; set; }
    }
}