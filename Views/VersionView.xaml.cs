using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Input;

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
            ManageModsBtn.Click += ManageModsBtn_Click;
            ImportModBtn.Click += ImportModBtn_Click;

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
                MacMessageBox.Show("请先在列表中选中一个版本。", "提示");
                return;
            }

            // Mac 风弹窗（复用 MacDialog 样式 + 缩放淡入动画）
            var contentStack = new StackPanel();
            contentStack.Children.Add(new TextBlock { Text = "请输入新名字：", Margin = new Thickness(0, 0, 0, 10) });
            var textBox = new TextBox { Text = selected.VersionName, Height = 30, Padding = new Thickness(5) };
            contentStack.Children.Add(textBox);

            var dlg = MacMessageBox.ShowCustom("重命名版本", contentStack);
            string? newName = dlg.Result ? textBox.Text.Trim() : null;

            if (string.IsNullOrEmpty(newName) || newName == selected.VersionName) return;
            if (newName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            {
                MacMessageBox.Show("名字包含非法字符！", "错误"); return;
            }

            string minecraftDir = Path.Combine(Path.GetDirectoryName(Environment.ProcessPath)!, ".minecraft");
            string oldDir = Path.Combine(minecraftDir, "versions", selected.VersionName);
            string newDir = Path.Combine(minecraftDir, "versions", newName);

            if (Directory.Exists(newDir)) { MacMessageBox.Show("该名字的版本已存在！", "错误"); return; }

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
            catch (Exception ex) { MacMessageBox.Show($"重命名失败：{ex.Message}"); }
        }

        private void DeleteBtn_Click(object sender, RoutedEventArgs e)
        {
            if (VersionListBox.SelectedItem is not VersionItem selected)
            {
                MacMessageBox.Show("请先在列表中选中一个版本。", "提示");
                return;
            }

            // 【核心修复】安装或下载进行中，禁止删除版本，避免把正在安装的文件删掉导致崩溃
            if (_ctx.IsDownloading || _ctx.IsLaunching)
            {
                MacMessageBox.Show("当前有安装或下载任务正在进行，请等待完成后再删除版本。", "请稍候");
                return;
            }

            if (!MacMessageBox.Confirm($"确定要彻底删除【{selected.VersionName}】吗？\n警告：该版本下的所有存档和 Mod 都会消失！", "危险操作"))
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
            catch (Exception ex) { MacMessageBox.Show($"删除失败，可能游戏正在运行：{ex.Message}"); }
        }

        private void ManageModsBtn_Click(object sender, RoutedEventArgs e)
        {
            if (VersionListBox.SelectedItem is not VersionItem selected)
            {
                MacMessageBox.Show("请先在列表中选中一个版本。", "提示");
                return;
            }

            string minecraftDir = Path.Combine(Path.GetDirectoryName(Environment.ProcessPath)!, ".minecraft");
            string gameDir = Path.Combine(minecraftDir, "versions", selected.VersionName, "game");
            if (!Directory.Exists(gameDir)) gameDir = minecraftDir;
            string modsDir = Path.Combine(gameDir, "mods");

            if (!Directory.Exists(modsDir))
            {
                MacMessageBox.Show("当前版本没有 mods 文件夹，可能是纯净版。", "提示");
                return;
            }

            var dialog = new Window
            {
                Title = $"Mod 管理器 - {selected.VersionName}",
                Width = 550, Height = 500,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Owner = Window.GetWindow(this),
                WindowStyle = WindowStyle.None,
                ResizeMode = ResizeMode.NoResize,
                AllowsTransparency = true,
                Background = Brushes.Transparent
            };

            var mainBorder = new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(0xF5, 0xFF, 0xFF, 0xFF)),
                CornerRadius = new CornerRadius(14),
                Effect = new System.Windows.Media.Effects.DropShadowEffect
                {
                    Color = Colors.Black, BlurRadius = 25, ShadowDepth = 5, Opacity = 0.15
                }
            };

            var grid = new Grid { Margin = new Thickness(25) };
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var headerPanel = new StackPanel { Margin = new Thickness(0, 0, 0, 15) };
            headerPanel.Children.Add(new TextBlock { Text = $"Mod 管理器 - {selected.VersionName}", FontSize = 18, FontWeight = FontWeights.Bold, Foreground = new SolidColorBrush(Color.FromRgb(28, 28, 30)) });
            headerPanel.Children.Add(new TextBlock { Text = "勾选 = 启用，取消勾选 = 禁用", Foreground = new SolidColorBrush(Color.FromRgb(142, 142, 147)), Margin = new Thickness(0, 5, 0, 0) });
            Grid.SetRow(headerPanel, 0);
            grid.Children.Add(headerPanel);

            var listBorder = new Border { Background = Brushes.White, CornerRadius = new CornerRadius(8), BorderBrush = new SolidColorBrush(Color.FromRgb(229, 229, 234)), BorderThickness = new Thickness(1), Padding = new Thickness(5) };
            var listBox = new ListBox
            {
                BorderThickness = new Thickness(0),
                Background = Brushes.Transparent
            };
            ScrollViewer.SetHorizontalScrollBarVisibility(listBox, ScrollBarVisibility.Disabled);

            // 【核心增强】Mac 风格的 ListBoxItem（悬停变灰，选中变蓝，带弹性缩放）
            var listBoxItemStyle = new Style(typeof(ListBoxItem));
            listBoxItemStyle.Setters.Add(new Setter(ListBoxItem.MarginProperty, new Thickness(0, 2, 0, 2)));
            listBoxItemStyle.Setters.Add(new Setter(ListBoxItem.CursorProperty, Cursors.Hand));
            listBoxItemStyle.Setters.Add(new Setter(ListBoxItem.RenderTransformOriginProperty, new Point(0.5, 0.5)));
            listBoxItemStyle.Setters.Add(new Setter(ListBoxItem.RenderTransformProperty, new ScaleTransform(1, 1)));
            listBoxItemStyle.Setters.Add(new Setter(ListBoxItem.TemplateProperty, CreateListItemTemplate()));
            listBox.ItemContainerStyle = listBoxItemStyle;

            listBorder.Child = listBox;
            Grid.SetRow(listBorder, 1);
            grid.Children.Add(listBorder);

            var bottomPanel = new Grid { Margin = new Thickness(0, 20, 0, 0) };
            bottomPanel.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            bottomPanel.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            // 左侧：次要按钮（打开文件夹）
            var openFolderBtn = new Button
            {
                Content = "📂 打开文件夹", Height = 36, Padding = new Thickness(15, 0, 15, 0),
                Background = new SolidColorBrush(Color.FromRgb(242, 242, 247)),
                Foreground = new SolidColorBrush(Color.FromRgb(71, 85, 105)),
                BorderThickness = new Thickness(0), Cursor = Cursors.Hand
            };
            openFolderBtn.Template = CreateMacButtonTemplate();

            // 右侧：取消 + 保存
            var rightBtns = new StackPanel { Orientation = Orientation.Horizontal };
            var cancelBtn = new Button { Content = "取消", Width = 80, Height = 36, Margin = new Thickness(0, 0, 10, 0), Background = new SolidColorBrush(Color.FromRgb(229, 229, 234)), Foreground = new SolidColorBrush(Color.FromRgb(28, 28, 30)), BorderThickness = new Thickness(0), Cursor = Cursors.Hand };
            var saveBtn = new Button { Content = "保存并应用", Width = 100, Height = 36, Background = new SolidColorBrush(Color.FromRgb(0, 122, 255)), Foreground = Brushes.White, BorderThickness = new Thickness(0), Cursor = Cursors.Hand };

            cancelBtn.Template = CreateMacButtonTemplate();
            saveBtn.Template = CreateMacButtonTemplate();

            rightBtns.Children.Add(cancelBtn);
            rightBtns.Children.Add(saveBtn);
            Grid.SetColumn(rightBtns, 1);

            bottomPanel.Children.Add(openFolderBtn);
            bottomPanel.Children.Add(rightBtns);
            Grid.SetRow(bottomPanel, 2);
            grid.Children.Add(bottomPanel);

            mainBorder.Child = grid;
            dialog.Content = mainBorder;

            // 加载数据
            var modItems = new List<ModItem>();
            foreach (var file in Directory.GetFiles(modsDir, "*.jar")) modItems.Add(new ModItem { FilePath = file, IsEnabled = true, DisplayName = GetModDisplayName(file) });
            foreach (var file in Directory.GetFiles(modsDir, "*.jar.disabled")) modItems.Add(new ModItem { FilePath = file, IsEnabled = false, DisplayName = GetModDisplayName(file) });
            modItems = modItems.OrderByDescending(m => m.IsEnabled).ThenBy(m => m.DisplayName).ToList();

            foreach (var item in modItems)
            {
                var checkBox = new CheckBox
                {
                    Content = item.DisplayName, IsChecked = item.IsEnabled, Tag = item, FontSize = 14,
                    Margin = new Thickness(5, 8, 5, 8), Cursor = Cursors.Hand
                };
                checkBox.Checked += (s, ev) => { checkBox.Foreground = Brushes.Black; };
                checkBox.Unchecked += (s, ev) => { checkBox.Foreground = Brushes.Gray; };
                if (!item.IsEnabled) checkBox.Foreground = Brushes.Gray;
                listBox.Items.Add(checkBox);
            }

            if (listBox.Items.Count == 0)
                listBox.Items.Add(new TextBlock { Text = "当前没有任何 Mod", Foreground = Brushes.Gray, Margin = new Thickness(10), HorizontalAlignment = HorizontalAlignment.Center });

            // 事件绑定
            openFolderBtn.Click += (s, ev) => System.Diagnostics.Process.Start("explorer.exe", modsDir);
            cancelBtn.Click += (s, ev) => { dialog.Visibility = Visibility.Collapsed; Window.GetWindow(this)?.Activate(); dialog.Close(); };
            saveBtn.Click += (s, ev) =>
            {
                try
                {
                    foreach (CheckBox cb in listBox.Items.OfType<CheckBox>())
                    {
                        var item = (ModItem)cb.Tag;
                        bool shouldBeEnabled = cb.IsChecked == true;
                        if (shouldBeEnabled && !item.IsEnabled)
                            File.Move(item.FilePath, item.FilePath.Substring(0, item.FilePath.Length - ".disabled".Length));
                        else if (!shouldBeEnabled && item.IsEnabled)
                            File.Move(item.FilePath, item.FilePath + ".disabled");
                    }
                    MacMessageBox.Show("Mod 状态已更新！", "成功");
                    dialog.Visibility = Visibility.Collapsed;
                    Window.GetWindow(this)?.Activate();
                    dialog.Close();
                }
                catch (Exception ex) { MacMessageBox.Show($"应用失败：\n{ex.Message}", "错误"); }
            };

            grid.MouseLeftButtonDown += (s, ev) => { if (ev.ButtonState == MouseButtonState.Pressed) dialog.DragMove(); };

            // 弹窗入场动画
            mainBorder.RenderTransformOrigin = new Point(0.5, 0.5);
            mainBorder.RenderTransform = new ScaleTransform(1, 1);
            dialog.Loaded += (s, e) =>
            {
                dialog.Opacity = 0;
                if (mainBorder.RenderTransform is ScaleTransform scale)
                {
                    scale.ScaleX = 0.9; scale.ScaleY = 0.9;
                    dialog.BeginAnimation(Window.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(200)));
                    var zoomIn = new DoubleAnimation(0.9, 1.0, TimeSpan.FromMilliseconds(200)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
                    scale.BeginAnimation(ScaleTransform.ScaleXProperty, zoomIn);
                    scale.BeginAnimation(ScaleTransform.ScaleYProperty, zoomIn);
                }
            };

            dialog.ShowDialog();
        }

        // 辅助方法：生成带有"按下缩放到 0.96"动画的 Mac 按钮模板
        private ControlTemplate CreateMacButtonTemplate()
        {
            var template = new ControlTemplate(typeof(Button));
            var border = new FrameworkElementFactory(typeof(Border));
            border.Name = "bd";
            border.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Button.BackgroundProperty));
            border.SetValue(Border.CornerRadiusProperty, new CornerRadius(8));
            border.SetValue(Border.RenderTransformOriginProperty, new Point(0.5, 0.5));
            border.SetValue(Border.RenderTransformProperty, new ScaleTransform(1, 1));

            var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
            presenter.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            presenter.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);

            border.AppendChild(presenter);
            template.VisualTree = border;

            // 悬停变暗
            var hoverTrigger = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
            hoverTrigger.Setters.Add(new Setter(Border.OpacityProperty, 0.9, "bd"));
            template.Triggers.Add(hoverTrigger);

            // 【核心交互】按下缩小 + 变暗
            var pressedTrigger = new Trigger { Property = ButtonBase.IsPressedProperty, Value = true };
            pressedTrigger.Setters.Add(new Setter(Border.OpacityProperty, 0.8, "bd"));
            pressedTrigger.Setters.Add(new Setter(Border.RenderTransformProperty, new ScaleTransform(0.96, 0.96), "bd"));
            template.Triggers.Add(pressedTrigger);

            return template;
        }

        // 辅助方法：生成 ListBoxItem 模板（原生圆角 + 悬停/选中效果）
        private ControlTemplate CreateListItemTemplate()
        {
            var template = new ControlTemplate(typeof(ListBoxItem));
            var border = new FrameworkElementFactory(typeof(Border));
            border.Name = "bd";
            border.SetValue(Border.BackgroundProperty, Brushes.Transparent);
            border.SetValue(Border.CornerRadiusProperty, new CornerRadius(6));

            var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
            border.AppendChild(presenter);
            template.VisualTree = border;

            var hoverTrigger = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
            hoverTrigger.Setters.Add(new Setter(Border.BackgroundProperty, new SolidColorBrush(Color.FromRgb(242, 242, 247)), "bd"));
            template.Triggers.Add(hoverTrigger);

            var selectedTrigger = new Trigger { Property = ListBoxItem.IsSelectedProperty, Value = true };
            selectedTrigger.Setters.Add(new Setter(Border.BackgroundProperty, new SolidColorBrush(Color.FromRgb(229, 240, 255)), "bd"));
            template.Triggers.Add(selectedTrigger);

            return template;
        }

        private void ImportModBtn_Click(object sender, RoutedEventArgs e)
        {
            if (VersionListBox.SelectedItem is not VersionItem selected)
            {
                MacMessageBox.Show("请先在列表中选中一个版本。", "提示");
                return;
            }

            var openFileDialog = new Microsoft.Win32.OpenFileDialog
            {
                Filter = "Minecraft 模组文件 (*.jar)|*.jar|所有文件 (*.*)|*.*",
                Title = "选择要导入的 Mod 文件 (可按住 Ctrl 多选)",
                Multiselect = true // 允许一次性选多个 Mod
            };

            if (openFileDialog.ShowDialog() != true) return;

            string minecraftDir = Path.Combine(Path.GetDirectoryName(Environment.ProcessPath)!, ".minecraft");
            string gameDir = Path.Combine(minecraftDir, "versions", selected.VersionName, "game");
            if (!Directory.Exists(gameDir)) gameDir = minecraftDir; // 兼容未隔离的老版本

            string modsDir = Path.Combine(gameDir, "mods");

            // 如果没有 mods 文件夹，自动创建一个
            if (!Directory.Exists(modsDir))
            {
                Directory.CreateDirectory(modsDir);
            }

            int successCount = 0;
            int failCount = 0;

            foreach (var file in openFileDialog.FileNames)
            {
                try
                {
                    string fileName = Path.GetFileName(file);
                    string destPath = Path.Combine(modsDir, fileName);

                    // File.Copy 第三个参数 true 表示覆盖同名文件（相当于更新 Mod）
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
                MacMessageBox.Show($"成功导入 {successCount} 个 Mod 到【{selected.VersionName}】版本！\n" +
                                (failCount > 0 ? $"有 {failCount} 个文件失败，请查看日志。" : "去启动游戏试试吧！"),
                                "导入完成", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            else if (failCount > 0)
            {
                MacMessageBox.Show("导入失败，可能文件被占用或没有权限。", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        // Mod 条目数据
        public class ModItem
        {
            public string FilePath { get; set; } = "";
            public string DisplayName { get; set; } = "";
            public bool IsEnabled { get; set; }
        }

        // 从 jar 文件名提取 Mod 名称（去掉版本号后缀）
        private string GetModDisplayName(string filePath)
        {
            string fileName = Path.GetFileName(filePath);
            if (fileName.EndsWith(".disabled"))
                fileName = fileName.Substring(0, fileName.Length - ".disabled".Length);

            if (fileName.EndsWith(".jar"))
                fileName = fileName.Substring(0, fileName.Length - ".jar".Length);

            // 切掉 "-1.20.1" 这类版本后缀
            var match = System.Text.RegularExpressions.Regex.Match(fileName, @"^(.*?)(?=-?\d+\.\d+)");
            if (match.Success && match.Groups[1].Value.Length > 2)
            {
                return match.Groups[1].Value.TrimEnd('-', '_');
            }

            return fileName;
        }
    }
}
