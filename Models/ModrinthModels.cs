using System.Collections.Generic;
using System.ComponentModel;
using System.Text.Json.Serialization;

namespace WpfJavaLauncher
{
    
    internal class ModrinthManifest
    {
        public Dictionary<string, string> dependencies { get; set; } = new();
        public List<ModrinthFile> files { get; set; } = new();
    }

    public class ModrinthFile
    {
        // 整合包清单用
        public string path { get; set; } = string.Empty;
        public List<string> downloads { get; set; } = new();
        public Dictionary<string, string>? hashes { get; set; }
        public long fileSize { get; set; }
        public ModrinthFileEnv? env { get; set; }
        // 搜索下载用
        public string filename { get; set; } = string.Empty;
        public string url { get; set; } = string.Empty;
        public long size { get; set; }
        // 是否为主文件（Modrinth API 返回 primary: true）
        public bool primary { get; set; }
    }

    public class ModrinthFileEnv
    {
        public string client { get; set; } = "";
        public string server { get; set; } = "";
    }

    // Modrinth 搜索结果
    public class ModrinthSearchResult
    {
        public List<ModrinthProject> hits { get; set; } = new();
        public int total_hits { get; set; }
    }

    // 单个 Mod 项目
    public enum ModDownloadState
    {
        Idle,
        Fetching,
        Downloading
    }
    public class ModrinthProject : INotifyPropertyChanged
    {
        public string project_id { get; set; } = "";
        public string title { get; set; } = "";
        public string description { get; set; } = "";
        public string icon_url { get; set; } = "";
        public string slug { get; set; } = "";
        public string project_type { get; set; } = "";
        public long downloads { get; set; }
        public long page_views { get; set; }
        public List<string> categories { get; set; } = new();
        public List<string> versions { get; set; } = new();
        public string client_side { get; set; } = "";
        public string server_side { get; set; } = "";
        public string license { get; set; } = "";

        // 下载好的图片数据：赋值后自动通知 UI 刷新，无需手动 FindVisualChild 塞图
        [JsonIgnore]
        private System.Windows.Media.Imaging.BitmapImage? _cachedIcon;
        public System.Windows.Media.Imaging.BitmapImage? CachedIcon
        {
            get => _cachedIcon;
            set
            {
                if (_cachedIcon != value)
                {
                    _cachedIcon = value;
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CachedIcon)));
                }
            }
        }
        [JsonIgnore]
        private ModDownloadState _downloadState = ModDownloadState.Idle;

        [JsonIgnore]
        public ModDownloadState DownloadState
        {
            get => _downloadState;
            set
            {
                if (_downloadState != value)
                {
                    _downloadState = value;
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(DownloadState)));
                }
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;
    }

    // Mod 版本下载链接响应
    public class ModrinthVersion
    {
        public string id { get; set; } = "";
        public string name { get; set; } = "";
        public List<string> game_versions { get; set; } = new();
        public List<ModrinthFile> files { get; set; } = new();
        // 依赖信息
        public List<ModrinthDependency> dependencies { get; set; } = new();
    }

    // Mod 前置依赖
    public class ModrinthDependency
    {
        public string version_id { get; set; } = "";
        public string project_id { get; set; } = "";
        public string dependency_type { get; set; } = ""; // "required", "optional", "incompatible", "embedded"
    }
    public class CurseForgeMod
    {
        public int id { get; set; }
        public string name { get; set; } = "";
        public string summary { get; set; } = "";
        public long downloadCount { get; set; }
        public string? websiteUrl { get; set; }
        public CurseForgeLogo? logo { get; set; }
    }

    public class CurseForgeLogo
    {
        public string? thumbnailUrl { get; set; }
        public string? url { get; set; }
    }

    public class CurseForgeSearchResponse
    {
        public List<CurseForgeMod> data { get; set; } = new();
        public CurseForgePagination? pagination { get; set; }
    }

    public class CurseForgePagination
    {
        public int index { get; set; }
        public int pageSize { get; set; }
        public int resultCount { get; set; }
        public int totalCount { get; set; }
    }
    
}
