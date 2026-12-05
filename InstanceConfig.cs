using System.Text.Json.Serialization;

namespace WpfJavaLauncher
{
    /// <summary>
    /// 每个游戏版本独立的实例配置。
    /// 替代全局共用的 settings.json，实现版本间配置隔离。
    /// </summary>
    public class InstanceConfig
    {
        public string VersionName { get; set; } = "";
        public string JavaPath { get; set; } = "";
        public string MaxMemory { get; set; } = "4"; // 存字符串，因为绑定在 TextBox
        public string PlayerName { get; set; } = ""; // 空 = 跟随全局设置，避免新版本把玩家名字重置成默认值
        public string CustomJvmArgs { get; set; } = ""; // 高级 JVM 参数
        public string Language { get; set; } = "zh_cn"; // 游戏语言
    }
}
