using System;
using System.Collections.Generic;
using System.Text.Json;

namespace WpfJavaLauncher
{
    // ===== Minecraft 版本清单（version_manifest.json） =====

    internal class VersionManifest
    {
        public LatestVersion latest { get; set; } = new();
        public List<VersionEntry> versions { get; set; } = new();
    }

    internal class LatestVersion
    {
        public string release { get; set; } = string.Empty;
        public string snapshot { get; set; } = string.Empty;
    }

    internal class VersionEntry
    {
        public string id { get; set; } = string.Empty;
        public string type { get; set; } = string.Empty;
        public string url { get; set; } = string.Empty;
        public DateTime releaseTime { get; set; }
    }

    // ===== 版本 JSON（versions/xxx/xxx.json） =====

    internal class VersionJson
    {
        public string id { get; set; } = string.Empty;
        public string mainClass { get; set; } = string.Empty;
        public string minecraftArguments { get; set; } = string.Empty;
        public string jar { get; set; } = string.Empty;
        public string inheritsFrom { get; set; } = string.Empty;
        public string tweakClass { get; set; } = string.Empty;
        public string assets { get; set; } = string.Empty;
        public DownloadsInfo downloads { get; set; } = new();
        public List<LibraryInfo> libraries { get; set; } = new();
        public AssetIndex assetIndex { get; set; } = new();
        public ArgumentsInfo arguments { get; set; } = new();
    }

    internal class AssetIndex
    {
        public string id { get; set; } = string.Empty;
        public string url { get; set; } = string.Empty;
    }

    // ===== 依赖库结构 =====

    internal class LibraryInfo
    {
        public LibraryDownloadInfo downloads { get; set; } = new();
        public string name { get; set; } = string.Empty;
        public List<LibraryRuleInfo> rules { get; set; } = new();
    }

    internal class LibraryDownloadInfo
    {
        public ArtifactInfo artifact { get; set; } = new();
        public Dictionary<string, ArtifactInfo> classifiers { get; set; } = new();
    }

    internal class LibraryRuleInfo
    {
        public string action { get; set; } = string.Empty;
        public RuleOs os { get; set; } = new();
    }

    internal class DownloadsInfo
    {
        public ArtifactInfo client { get; set; } = new();
    }

    internal class ArtifactInfo
    {
        public string sha1 { get; set; } = string.Empty;
        public long size { get; set; }
        public string url { get; set; } = string.Empty;
        public string path { get; set; } = string.Empty;
    }

    internal class RuleOs
    {
        public string name { get; set; } = string.Empty;
        public string version { get; set; } = string.Empty;
        public string arch { get; set; } = string.Empty;
    }

    // ===== 资源索引（assets/indexes/xxx.json） =====

    internal class AssetIndexInfo
    {
        public Dictionary<string, AssetObject> objects { get; set; } = new();
    }

    internal class AssetObject
    {
        public string hash { get; set; } = string.Empty;
    }

    // ===== 高版本 arguments 格式（1.13+） =====

    internal class ArgumentsInfo
    {
        [System.Text.Json.Serialization.JsonConverter(typeof(ArgumentListConverter))]
        public List<ArgumentEntry> game { get; set; } = new();

        [System.Text.Json.Serialization.JsonConverter(typeof(ArgumentListConverter))]
        public List<ArgumentEntry> jvm { get; set; } = new();
    }

    internal class ArgumentEntry
    {
        public List<ArgumentRuleInfo> rules { get; set; } = new();
        public string value { get; set; } = string.Empty;
    }

    // 专门处理 List<ArgumentEntry> 的转换器（完美兼容纯字符串和对象）
    internal class ArgumentListConverter : System.Text.Json.Serialization.JsonConverter<List<ArgumentEntry>>
    {
        public override List<ArgumentEntry> Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            var list = new List<ArgumentEntry>();
            if (reader.TokenType != JsonTokenType.StartArray) return list;

            using var doc = JsonDocument.ParseValue(ref reader);
            foreach (var element in doc.RootElement.EnumerateArray())
            {
                if (element.ValueKind == JsonValueKind.String)
                {
                    list.Add(new ArgumentEntry { value = element.GetString()! });
                }
                else if (element.ValueKind == JsonValueKind.Object)
                {
                    var entry = new ArgumentEntry();
                    if (element.TryGetProperty("value", out var val))
                    {
                        if (val.ValueKind == JsonValueKind.String)
                        {
                            entry.value = val.GetString()!;
                        }
                        else if (val.ValueKind == JsonValueKind.Array)
                        {
                            var arr = new List<string>();
                            foreach (var item in val.EnumerateArray())
                            {
                                if (item.ValueKind == JsonValueKind.String) arr.Add(item.GetString()!);
                            }
                            entry.value = string.Join(" ", arr);
                        }
                    }
                    if (element.TryGetProperty("rules", out var rules))
                    {
                        entry.rules = JsonSerializer.Deserialize<List<ArgumentRuleInfo>>(rules.GetRawText(), options)!;
                    }
                    list.Add(entry);
                }
            }
            return list;
        }

        public override void Write(Utf8JsonWriter writer, List<ArgumentEntry> value, JsonSerializerOptions options)
        {
            writer.WriteStartArray();
            foreach (var item in value) writer.WriteStringValue(item.value);
            writer.WriteEndArray();
        }
    }

    internal class ArgumentRuleInfo
    {
        public string action { get; set; } = string.Empty;
        public ArgumentOsInfo? os { get; set; }
    }

    internal class ArgumentOsInfo
    {
        public string name { get; set; } = string.Empty;
        public string arch { get; set; } = string.Empty; // 建议补上
        public string version { get; set; } = string.Empty;
    }
}
