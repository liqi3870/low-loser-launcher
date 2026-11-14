using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Markup;
using System.Windows.Media;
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

            // 无边框圆角卡片弹窗（高度自适应内容，避免底部空白）
            var dialog = new Window
            {
                Title = "重命名版本",
                Width = 320,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Owner = Window.GetWindow(this),
                WindowStyle = WindowStyle.None, // 干掉系统标题栏
                ResizeMode = ResizeMode.NoResize, // 禁止拉伸
                SizeToContent = SizeToContent.Height, // 高度自适应内容，消除底部空白
                AllowsTransparency = true, // 允许透明
                Background = Brushes.Transparent // 背景透明
            };
            // 创建半透明圆角卡片背景
            var cardBorder = new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(0xF5, 0xFF, 0xFF, 0xFF)), // 半透明白底
                CornerRadius = new CornerRadius(14),
                BorderBrush = new SolidColorBrush(Color.FromArgb(0x66, 0xFF, 0xFF, 0xFF)), // 半透明白边框
                BorderThickness = new Thickness(1),
                Effect = new System.Windows.Media.Effects.DropShadowEffect
                {
                    Color = Color.FromRgb(0, 0, 0),
                    BlurRadius = 25,
                    ShadowDepth = 5,
                    Opacity = 0.15
                }
            };
            // 无边框窗口无法拖拽，给卡片加鼠标拖动支持
            cardBorder.MouseLeftButtonDown += (s, e) =>
            {
                if (e.ButtonState == MouseButtonState.Pressed) dialog.DragMove();
            };
            var stack = new StackPanel { Margin = new Thickness(15) };
            stack.Children.Add(new TextBlock { Text = "请输入新名字：", Margin = new Thickness(0, 0, 0, 10) });
            var textBox = new TextBox { Text = selected.VersionName, Height = 30, Padding = new Thickness(5) };
            stack.Children.Add(textBox);
            var btnPanel = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 15, 0, 0) };

            // --- 定义圆角按钮模板 ---
            var btnTemplate = new ControlTemplate(typeof(Button));
            var border = new FrameworkElementFactory(typeof(Border));
            border.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Button.BackgroundProperty));
            border.SetValue(Border.CornerRadiusProperty, new CornerRadius(6)); // 圆角 6
            border.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Button.BorderBrushProperty));
            border.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(Button.BorderThicknessProperty));

            var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
            presenter.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            presenter.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
            border.AppendChild(presenter);
            btnTemplate.VisualTree = border;

            // --- 确定按钮（主题蓝） ---
            var ok = new Button
            {
                Content = "确定",
                Width = 80,
                Height = 32,
                Margin = new Thickness(0, 0, 10, 0),
                IsDefault = true,
                Background = new SolidColorBrush(Color.FromRgb(37, 99, 235)), // 主题蓝
                Foreground = Brushes.White,
                BorderThickness = new Thickness(0),
                Cursor = Cursors.Hand,
                Template = btnTemplate
            };

            // --- 取消按钮（浅灰） ---
            var cancel = new Button
            {
                Content = "取消",
                Width = 80,
                Height = 32,
                IsCancel = true,
                Background = new SolidColorBrush(Color.FromRgb(241, 245, 249)), // 浅灰
                Foreground = new SolidColorBrush(Color.FromRgb(71, 85, 105)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(203, 213, 225)),
                BorderThickness = new Thickness(1),
                Cursor = Cursors.Hand,
                Template = btnTemplate
            };

            btnPanel.Children.Add(ok); btnPanel.Children.Add(cancel);
            stack.Children.Add(btnPanel);
            cardBorder.Child = stack;
            dialog.Content = cardBorder;

            string? newName = null;
            ok.Click += (s, ev) => { newName = textBox.Text.Trim(); dialog.Close(); };

            // 【新增】弹窗中心放大动画（只缩放内部卡片，不缩放 Window）
            cardBorder.RenderTransformOrigin = new Point(0.5, 0.5);
            cardBorder.RenderTransform = new System.Windows.Media.ScaleTransform(1, 1);
            dialog.Loaded += (s, e) =>
            {
                dialog.Opacity = 0;
                if (cardBorder.RenderTransform is System.Windows.Media.ScaleTransform scale)
                {
                    scale.ScaleX = 0.9;
                    scale.ScaleY = 0.9;

                    var fadeIn = new System.Windows.Media.Animation.DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(200));
                    dialog.BeginAnimation(Window.OpacityProperty, fadeIn);

                    var zoomIn = new System.Windows.Media.Animation.DoubleAnimation(0.9, 1.0, TimeSpan.FromMilliseconds(200))
                    {
                        EasingFunction = new System.Windows.Media.Animation.CubicEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut }
                    };
                    scale.BeginAnimation(System.Windows.Media.ScaleTransform.ScaleXProperty, zoomIn);
                    scale.BeginAnimation(System.Windows.Media.ScaleTransform.ScaleYProperty, zoomIn);
                }
            };

            dialog.ShowDialog();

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
            if (!Directory.Exists(gameDir)) gameDir = minecraftDir; // 兼容未隔离的版本

            string modsDir = Path.Combine(gameDir, "mods");

            if (!Directory.Exists(modsDir))
            {
                MacMessageBox.Show("当前版本没有 mods 文件夹，可能是纯净版。", "提示");
                return;
            }

            // 创建 Mod 管理窗口（无边框圆角卡片）
            var dialog = new Window
            {
                Title = $"Mod 管理器 - {selected.VersionName}",
                Width = 650, Height = 550,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Owner = Window.GetWindow(this),
                WindowStyle = WindowStyle.None, // 去掉系统边框
                ResizeMode = ResizeMode.NoResize, // 禁止拉伸
                AllowsTransparency = true, // 允许透明
                Background = Brushes.Transparent // 背景透明
            };

            var grid = new Grid { Margin = new Thickness(15) };
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            // 顶部提示
            var header = new TextBlock
            {
                Text = "勾选 = 启用，取消勾选 = 禁用（相当于修改后缀为 .disabled）",
                Foreground = System.Windows.Media.Brushes.Gray,
                Margin = new Thickness(0, 0, 0, 10)
            };
            Grid.SetRow(header, 0);
            grid.Children.Add(header);

            // 列表
            var listBox = new ListBox { BorderThickness = new Thickness(0), Padding = new Thickness(5) };
            Grid.SetRow(listBox, 1);
            grid.Children.Add(listBox);

            // 底部操作栏
            var bottomPanel = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0) };

            // --- 定义圆角按钮模板 ---
            var btnTemplate = new ControlTemplate(typeof(Button));
            var border = new FrameworkElementFactory(typeof(Border));
            border.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Button.BackgroundProperty));
            border.SetValue(Border.CornerRadiusProperty, new CornerRadius(8));
            border.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Button.BorderBrushProperty));
            border.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(Button.BorderThicknessProperty));
            var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
            presenter.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            presenter.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
            border.AppendChild(presenter);
            btnTemplate.VisualTree = border;

            // 打开文件夹按钮（次按钮）
            var openFolderBtn = new Button
            {
                Content = "📂 打开文件夹",
                Width = 120,
                Height = 36,
                Margin = new Thickness(0, 0, 10, 0),
                Background = new SolidColorBrush(Color.FromRgb(241, 245, 249)),
                Foreground = new SolidColorBrush(Color.FromRgb(71, 85, 105)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(203, 213, 225)),
                BorderThickness = new Thickness(1),
                Cursor = Cursors.Hand,
                Template = btnTemplate
            };

            // 保存并应用按钮（主按钮）
            var saveBtn = new Button
            {
                Content = "保存并应用",
                Width = 120,
                Height = 36,
                IsDefault = true,
                Background = new SolidColorBrush(Color.FromRgb(37, 99, 235)), // 主题蓝
                Foreground = Brushes.White,
                BorderThickness = new Thickness(0),
                Cursor = Cursors.Hand,
                Template = btnTemplate
            };

            openFolderBtn.Click += (s, ev) => System.Diagnostics.Process.Start("explorer.exe", modsDir);
            bottomPanel.Children.Add(openFolderBtn);
            bottomPanel.Children.Add(saveBtn);
            Grid.SetRow(bottomPanel, 2);
            grid.Children.Add(bottomPanel);

            // 用 Border 包裹整个内容，实现大圆角和阴影
            var mainBorder = new Border
            {
                Background = Brushes.White,
                CornerRadius = new CornerRadius(12),
                Padding = new Thickness(5),
                Effect = new System.Windows.Media.Effects.DropShadowEffect
                {
                    Color = Colors.Black,
                    BlurRadius = 20,
                    ShadowDepth = 2,
                    Opacity = 0.15
                }
            };
            mainBorder.Child = grid;
            dialog.Content = mainBorder;

            // 读取 Mod 列表
            var modItems = new List<ModItem>();

            foreach (var file in Directory.GetFiles(modsDir, "*.jar"))
            {
                modItems.Add(new ModItem
                {
                    FilePath = file,
                    IsEnabled = true,
                    DisplayName = GetModDisplayName(file)
                });
            }

            foreach (var file in Directory.GetFiles(modsDir, "*.jar.disabled"))
            {
                modItems.Add(new ModItem
                {
                    FilePath = file,
                    IsEnabled = false,
                    DisplayName = GetModDisplayName(file)
                });
            }

            // 排序：启用的排在前面，同状态按名字排
            modItems = modItems.OrderByDescending(m => m.IsEnabled).ThenBy(m => m.DisplayName).ToList();

            foreach (var item in modItems)
            {
                var checkBox = new CheckBox
                {
                    Content = item.DisplayName,
                    IsChecked = item.IsEnabled,
                    Tag = item,
                    FontSize = 14,
                    Margin = new Thickness(5, 8, 5, 8),
                    Cursor = System.Windows.Input.Cursors.Hand
                };

                checkBox.Checked += (s, ev) => { checkBox.Foreground = System.Windows.Media.Brushes.Black; };
                checkBox.Unchecked += (s, ev) => { checkBox.Foreground = System.Windows.Media.Brushes.Gray; };

                if (!item.IsEnabled)
                {
                    checkBox.Foreground = System.Windows.Media.Brushes.Gray;
                }

                listBox.Items.Add(checkBox);
            }

            if (listBox.Items.Count == 0)
            {
                listBox.Items.Add(new TextBlock { Text = "当前没有任何 Mod", Foreground = System.Windows.Media.Brushes.Gray, Margin = new Thickness(10) });
            }

            // 保存应用
            saveBtn.Click += (s, ev) =>
            {
                try
                {
                    foreach (CheckBox cb in listBox.Items.OfType<CheckBox>())
                    {
                        var item = (ModItem)cb.Tag;
                        bool shouldBeEnabled = cb.IsChecked == true;

                        if (shouldBeEnabled && !item.IsEnabled)
                        {
                            // 启用：去后缀
                            string newPath = item.FilePath.Substring(0, item.FilePath.Length - ".disabled".Length);
                            File.Move(item.FilePath, newPath);
                        }
                        else if (!shouldBeEnabled && item.IsEnabled)
                        {
                            // 禁用：加后缀
                            File.Move(item.FilePath, item.FilePath + ".disabled");
                        }
                    }

                    MacMessageBox.Show("Mod 状态已更新！", "成功");
                    dialog.Close();
                }
                catch (Exception ex)
                {
                    MacMessageBox.Show($"应用失败，可能有文件被占用：\n{ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            };

            // 允许按住弹窗空白处拖动
            grid.MouseLeftButtonDown += (s, ev) =>
            {
                if (ev.ButtonState == MouseButtonState.Pressed) dialog.DragMove();
            };

            // 【新增】弹窗中心放大动画（只缩放内部 Grid，不缩放 Window）
            grid.RenderTransformOrigin = new Point(0.5, 0.5);
            grid.RenderTransform = new System.Windows.Media.ScaleTransform(1, 1);
            dialog.Loaded += (s, e) =>
            {
                dialog.Opacity = 0;
                if (grid.RenderTransform is System.Windows.Media.ScaleTransform scale)
                {
                    scale.ScaleX = 0.9;
                    scale.ScaleY = 0.9;

                    var fadeIn = new System.Windows.Media.Animation.DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(200));
                    dialog.BeginAnimation(Window.OpacityProperty, fadeIn);

                    var zoomIn = new System.Windows.Media.Animation.DoubleAnimation(0.9, 1.0, TimeSpan.FromMilliseconds(200))
                    {
                        EasingFunction = new System.Windows.Media.Animation.CubicEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut }
                    };
                    scale.BeginAnimation(System.Windows.Media.ScaleTransform.ScaleXProperty, zoomIn);
                    scale.BeginAnimation(System.Windows.Media.ScaleTransform.ScaleYProperty, zoomIn);
                }
            };

            dialog.ShowDialog();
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
