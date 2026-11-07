using System.Collections.Generic;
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
        // 搜索下载用
        public string filename { get; set; } = string.Empty;
        public string url { get; set; } = string.Empty;
        public long size { get; set; }
    }

    // Modrinth 搜索结果
    public class ModrinthSearchResult
    {
        public List<ModrinthProject> hits { get; set; } = new();
    }

    // 单个 Mod 项目
    public class ModrinthProject
    {
        public string project_id { get; set; } = "";
        public string title { get; set; } = "";
        public string description { get; set; } = "";
        public string icon_url { get; set; } = "";
        public string slug { get; set; } = "";
    }

    // Mod 版本下载链接响应
    public class ModrinthVersion
    {
        public string id { get; set; } = "";
        public string name { get; set; } = "";
        public List<string> game_versions { get; set; } = new();
        public List<ModrinthFile> files { get; set; } = new();
    }
}
