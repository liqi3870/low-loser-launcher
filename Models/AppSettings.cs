namespace WpfJavaLauncher
{
    public class AppSettings
    {
        public string LastVersion { get; set; } = "";
        public string LastJava { get; set; } = "";
        public string Username { get; set; } = "Player";
        public string Memory { get; set; } = "4";
        public string LastModDownloadPath { get; set; } = "";
        public string BackgroundImagePath { get; set; } = "";
        public string DownloadSource { get; set; } = "official"; // 默认官方源
        public string CustomClientId { get; set; } = "";
        // 启动器音乐配置
        public bool EnableMusic { get; set; } = false;
        public string MusicPath { get; set; } = "";

        // 启动动画自定义
        public string SplashText { get; set; } = "LLL 启动器";
        public string SplashSubText { get; set; } = "正在准备您的游戏环境...";
        public string SplashColor { get; set; } = "#3B82F6";
        public double SplashDuration { get; set; } = 2.5;

        // 主题色配置
        public string ThemeColor { get; set; } = "#2563EB";
        public string CustomJvmArgs { get; set; } = "";
        public string AccessToken { get; set; } = "offline";
        public string MinecraftUuid { get; set; } = "";
    }
}
