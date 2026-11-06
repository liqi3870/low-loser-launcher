using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace WpfJavaLauncher.Views
{
    public partial class VersionView : UserControl
    {
        private readonly LauncherContext _ctx;

        // 用一个内部类来存放列表数据
        public class VersionItem
        {
            public string VersionName { get; set; } = "";
            public string LoaderType { get; set; } = "";
            public bool IsModded { get; set; }
        }

        public VersionView(LauncherContext ctx)
        {
            _ctx = ctx;
            InitializeComponent();

            RefreshBtn.Click += (s, e) => RefreshList();
            RenameBtn.Click += RenameBtn_Click;
            DeleteBtn.Click += DeleteBtn_Click;

            // 如果启动页下载了新版本，这里自动刷新
            _ctx.VersionsChanged += () => Dispatcher.BeginInvoke(new Action(RefreshList));

            RefreshList();
        }

        public void RefreshList()
        {
            VersionListBox.Items.Clear();
            string minecraftDir = Path.Combine(Path.GetDirectoryName(Environment.ProcessPath)!, ".minecraft");
            string versionsDir = Path.Combine(minecraftDir, "versions");

            if (!Directory.Exists(versionsDir)) return;

            foreach (var dir in Directory.GetDirectories(versionsDir))
            {
                string versionName = Path.GetFileName(dir);
                string jsonPath = Path.Combine(dir, $"{versionName}.json");
                if (!File.Exists(jsonPath)) continue;

                bool isModded = false;
                string loaderType = "原版";

                try
                {
                    var text = File.ReadAllText(jsonPath);
                    using var doc = System.Text.Json.JsonDocument.Parse(text);
                    var root = doc.RootElement;

                    // 判断是否是模组端
                    if (root.TryGetProperty("inheritsFrom", out _) || root.TryGetProperty("jar", out _))
                        isModded = true;

                    // 解析加载器类型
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

                if (isModded || versionName.StartsWith("neoforge") || versionName.StartsWith("fabric") || versionName.StartsWith("quilt") || File.Exists(Path.Combine(dir, $"{versionName}.jar")))
                {
                    VersionListBox.Items.Add(new VersionItem
                    {
                        VersionName = versionName,
                        LoaderType = loaderType,
                        IsModded = isModded
                    });
                }
            }
        }

        private void RenameBtn_Click(object sender, RoutedEventArgs e)
        {
            if (VersionListBox.SelectedItem is not VersionItem selected)
            {
                MessageBox.Show("请先在列表中选中一个版本。", "提示");
                return;
            }

            // 简单弹窗
            var dialog = new Window { Title = "重命名版本", Width = 300, Height = 150, WindowStartupLocation = WindowStartupLocation.CenterOwner, Owner = Window.GetWindow(this) };
            var stack = new StackPanel { Margin = new Thickness(15) };
            stack.Children.Add(new TextBlock { Text = "请输入新名字：", Margin = new Thickness(0, 0, 0, 10) });
            var textBox = new TextBox { Text = selected.VersionName, Height = 30, Padding = new Thickness(5) };
            stack.Children.Add(textBox);
            var btnPanel = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 15, 0, 0) };
            var ok = new Button { Content = "确定", Width = 60, Margin = new Thickness(0, 0, 10, 0), IsDefault = true };
            var cancel = new Button { Content = "取消", Width = 60, IsCancel = true };
            btnPanel.Children.Add(ok); btnPanel.Children.Add(cancel);
            stack.Children.Add(btnPanel);
            dialog.Content = stack;

            string? newName = null;
            ok.Click += (s, ev) => { newName = textBox.Text.Trim(); dialog.Close(); };
            dialog.ShowDialog();

            if (string.IsNullOrEmpty(newName) || newName == selected.VersionName) return;
            if (newName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            {
                MessageBox.Show("名字包含非法字符！", "错误"); return;
            }

            string minecraftDir = Path.Combine(Path.GetDirectoryName(Environment.ProcessPath)!, ".minecraft");
            string oldDir = Path.Combine(minecraftDir, "versions", selected.VersionName);
            string newDir = Path.Combine(minecraftDir, "versions", newName);

            if (Directory.Exists(newDir)) { MessageBox.Show("该名字的版本已存在！", "错误"); return; }

            try
            {
                Directory.Move(oldDir, newDir);
                string oldJson = Path.Combine(newDir, $"{selected.VersionName}.json");
                string newJson = Path.Combine(newDir, $"{newName}.json");
                if (File.Exists(oldJson))
                {
                    var node = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(oldJson));
                    if (node != null) { node["id"] = newName; File.WriteAllText(oldJson, node.ToJsonString()); }
                    File.Move(oldJson, newJson);
                }
                string oldJar = Path.Combine(newDir, $"{selected.VersionName}.jar");
                string newJar = Path.Combine(newDir, $"{newName}.jar");
                if (File.Exists(oldJar)) File.Move(oldJar, newJar);

                _ctx.LogCallback($"[版本管理] 已将 {selected.VersionName} 重命名为 {newName}\r\n");
                _ctx.NotifyVersionsChanged(); // 通知启动页刷新
                RefreshList();
            }
            catch (Exception ex) { MessageBox.Show($"重命名失败：{ex.Message}"); }
        }

        private void DeleteBtn_Click(object sender, RoutedEventArgs e)
        {
            if (VersionListBox.SelectedItem is not VersionItem selected)
            {
                MessageBox.Show("请先在列表中选中一个版本。", "提示");
                return;
            }

            if (MessageBox.Show($"确定要彻底删除【{selected.VersionName}】吗？\n警告：该版本下的所有存档和 Mod 都会消失！", "危险操作", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
                return;

            string minecraftDir = Path.Combine(Path.GetDirectoryName(Environment.ProcessPath)!, ".minecraft");
            string targetDir = Path.Combine(minecraftDir, "versions", selected.VersionName);

            try
            {
                if (Directory.Exists(targetDir)) Directory.Delete(targetDir, true);
                _ctx.LogCallback($"[版本管理] 已删除版本 {selected.VersionName}\r\n");
                _ctx.NotifyVersionsChanged();
                RefreshList();
            }
            catch (Exception ex) { MessageBox.Show($"删除失败，可能游戏正在运行：{ex.Message}"); }
        }
    }
}
