namespace WpfJavaLauncher
{
    internal class FabricLoaderEntry
    {
        public FabricLoaderInfo loader { get; set; } = new();
    }

    internal class FabricLoaderInfo
    {
        public string version { get; set; } = string.Empty;
    }
}
