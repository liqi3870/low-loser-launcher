using System;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfJavaLauncher.Services;

namespace WpfJavaLauncher.ViewModels
{
    public class VersionItem
    {
        public string VersionName { get; set; } = "";
        public string LoaderType { get; set; } = "";
        public bool IsModded { get; set; }
    }

    public partial class VersionViewModel : ViewModelBase
    {
        private readonly LauncherContext _ctx;
        private readonly IDialogService _dialogService;

        public ObservableCollection<VersionItem> Versions { get; } = new();

        [ObservableProperty]
        private VersionItem? selectedVersion;

        public event Action<string>? RenameRequested;

        private string MinecraftDir => Path.Combine(Path.GetDirectoryName(Environment.ProcessPath)!, ".minecraft");
        private string VersionsDir => Path.Combine(MinecraftDir, "versions");

        public VersionViewModel(LauncherContext ctx, IDialogService dialogService)
        {
            _ctx = ctx;
            _dialogService = dialogService;

            _ctx.VersionsChanged += RefreshList;
            RefreshList();
        }

        [RelayCommand]
        public void RefreshList()
        {
            if (Application.Current?.Dispatcher.CheckAccess() != true)
            {
                Application.Current?.Dispatcher.Invoke(RefreshList);
                return;
            }

            string? selectedName = SelectedVersion?.VersionName;
            Versions.Clear();

            if (!Directory.Exists(VersionsDir)) return;

            foreach (var dir in Directory.GetDirectories(VersionsDir))
            {
                string versionName = Path.GetFileName(dir);
                string jsonPath = Path.Combine(dir, $"{versionName}.json");
                if (!File.Exists(jsonPath)) continue;

                bool isModded = false;
                string loaderType = "原版";

                try
                {
                    var text = File.ReadAllText(jsonPath);
                    using var doc = JsonDocument.Parse(text);
                    var root = doc.RootElement;

                    if (root.TryGetProperty("inheritsFrom", out _) || root.TryGetProperty("jar", out _))
                        isModded = true;

                    string mainClass = root.TryGetProperty("mainClass", out var mc) ? mc.GetString() ?? "" : "";
                    if (versionName.StartsWith("fabric") || mainClass.Contains("fabric"))
                        loaderType = "Fabric";
                    else if (versionName.StartsWith("neoforge") || mainClass.Contains("neoforge"))
                        loaderType = "NeoForge";
                    else if (versionName.StartsWith("quilt") || mainClass.Contains("quilt"))
                        loaderType = "Quilt";
                    else if (versionName.StartsWith("forge") || mainClass.Contains("launchwrapper"))
                        loaderType = "Forge";

                    if (loaderType != "原版") isModded = true;
                }
                catch { }

                if (isModded || versionName.StartsWith("neoforge") || versionName.StartsWith("fabric")
                    || versionName.StartsWith("quilt") || File.Exists(Path.Combine(dir, $"{versionName}.jar")))
                {
                    Versions.Add(new VersionItem
                    {
                        VersionName = versionName,
                        LoaderType = loaderType,
                        IsModded = isModded
                    });
                }
            }

            if (!string.IsNullOrEmpty(selectedName))
                SelectedVersion = Versions.FirstOrDefault(v => v.VersionName == selectedName);
        }

        [RelayCommand]
        private void Rename()
        {
            if (SelectedVersion is not VersionItem selected)
            {
                _dialogService.ShowInfo("请先在列表中选中一个版本。", "提示");
                return;
            }

            RenameRequested?.Invoke(selected.VersionName);
        }

        public void RenameTo(string oldName, string newName)
        {
            if (string.IsNullOrEmpty(newName) || newName == oldName) return;

            if (newName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            {
                _dialogService.ShowError("名字包含非法字符！", "错误");
                return;
            }

            string oldDir = Path.Combine(VersionsDir, oldName);
            string newDir = Path.Combine(VersionsDir, newName);

            if (Directory.Exists(newDir))
            {
                _dialogService.ShowError("该名字的版本已存在！", "错误");
                return;
            }

            try
            {
                Directory.Move(oldDir, newDir);
                string oldJson = Path.Combine(newDir, $"{oldName}.json");
                string newJson = Path.Combine(newDir, $"{newName}.json");
                if (File.Exists(oldJson))
                {
                    var node = JsonNode.Parse(File.ReadAllText(oldJson));
                    if (node != null)
                    {
                        node["id"] = newName;
                        File.WriteAllText(oldJson, node.ToJsonString());
                    }
                    File.Move(oldJson, newJson);
                }
                string oldJar = Path.Combine(newDir, $"{oldName}.jar");
                string newJar = Path.Combine(newDir, $"{newName}.jar");
                if (File.Exists(oldJar)) File.Move(oldJar, newJar);

                _ctx.LogCallback($"[版本管理] 已将 {oldName} 重命名为 {newName}\r\n");
                _ctx.NotifyVersionsChanged();
                RefreshList();
            }
            catch (Exception ex)
            {
                _dialogService.ShowError($"重命名失败：{ex.Message}", "错误");
            }
        }

        [RelayCommand]
        private void Delete()
        {
            if (SelectedVersion is not VersionItem selected)
            {
                _dialogService.ShowInfo("请先在列表中选中一个版本。", "提示");
                return;
            }

            if (_ctx.IsDownloading || _ctx.IsLaunching)
            {
                _dialogService.ShowInfo("当前有安装或下载任务正在进行，请等待完成后再删除版本。", "请稍候");
                return;
            }

            if (!_dialogService.Confirm($"确定要彻底删除【{selected.VersionName}】吗？\n警告：该版本下的所有存档和 Mod 都会消失！", "危险操作"))
                return;

            string targetDir = Path.Combine(VersionsDir, selected.VersionName);

            try
            {
                if (Directory.Exists(targetDir)) Directory.Delete(targetDir, true);
                _ctx.LogCallback($"[版本管理] 已删除版本 {selected.VersionName}\r\n");
                _ctx.NotifyVersionsChanged();
                RefreshList();
            }
            catch (Exception ex)
            {
                _dialogService.ShowError($"删除失败，可能游戏正在运行：{ex.Message}", "错误");
            }
        }

        [RelayCommand]
        private void ImportMod()
        {
            if (SelectedVersion is not VersionItem selected)
            {
                _dialogService.ShowInfo("请先在列表中选中一个版本。", "提示");
                return;
            }

            var openFileDialog = new Microsoft.Win32.OpenFileDialog
            {
                Filter = "Minecraft 模组文件 (*.jar)|*.jar|所有文件 (*.*)|*.*",
                Title = "选择要导入的 Mod 文件 (可按住 Ctrl 多选)",
                Multiselect = true
            };

            if (openFileDialog.ShowDialog() != true) return;

            string gameDir = Path.Combine(MinecraftDir, "versions", selected.VersionName, "game");
            if (!Directory.Exists(gameDir)) gameDir = MinecraftDir;
            string modsDir = Path.Combine(gameDir, "mods");

            if (!Directory.Exists(modsDir))
                Directory.CreateDirectory(modsDir);

            int successCount = 0;
            int failCount = 0;

            foreach (var file in openFileDialog.FileNames)
            {
                try
                {
                    string fileName = Path.GetFileName(file);
                    string destPath = Path.Combine(modsDir, fileName);
                    File.Copy(file, destPath, true);
                    successCount++;
                }
                catch (Exception ex)
                {
                    failCount++;
                    _ctx.LogCallback($"[错误] 导入 {Path.GetFileName(file)} 失败：{ex.Message}\r\n");
                }
            }

            if (successCount > 0)
            {
                _dialogService.ShowInfo(
                    $"成功导入 {successCount} 个 Mod 到【{selected.VersionName}】版本！\n" +
                    (failCount > 0 ? $"有 {failCount} 个文件失败，请查看日志。" : "去启动游戏试试吧！"),
                    "导入完成");
            }
            else if (failCount > 0)
            {
                _dialogService.ShowError("导入失败，可能文件被占用或没有权限。", "错误");
            }
        }
    }
}