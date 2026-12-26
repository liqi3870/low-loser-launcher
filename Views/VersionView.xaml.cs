using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using WpfJavaLauncher.Services;
using WpfJavaLauncher.ViewModels;

namespace WpfJavaLauncher.Views
{
    public partial class VersionView : UserControl
    {
        private readonly LauncherContext _ctx;
        public VersionViewModel ViewModel { get; }

        public VersionView(LauncherContext ctx)
        {
            _ctx = ctx;
            InitializeComponent();

            ViewModel = new VersionViewModel(ctx, new DialogService());
            DataContext = ViewModel;

            ViewModel.RenameRequested += OnRenameRequested;
        }

        private void OnRenameRequested(string oldName)
        {
            var contentStack = new StackPanel();
            contentStack.Children.Add(new TextBlock { Text = "请输入新名字：", Margin = new Thickness(0, 0, 0, 10) });
            var textBox = new TextBox { Text = oldName, Height = 30, Padding = new Thickness(5) };
            contentStack.Children.Add(textBox);

            var dlg = MacMessageBox.ShowCustom("重命名版本", contentStack);
            if (!dlg.Result) return;
            ViewModel.RenameTo(oldName, textBox.Text.Trim());
        }

        private void ManageModsBtn_Click(object sender, RoutedEventArgs e)
        {
            var selected = ViewModel.SelectedVersion;
            if (selected == null)
            {
                MacMessageBox.Show("请先在列表中选中一个版本。", "提示");
                return;
            }

            string minecraftDir = Path.Combine(Path.GetDirectoryName(Environment.ProcessPath)!, ".minecraft");
            string gameDir = Path.Combine(minecraftDir, "versions", selected.VersionName);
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

            var openFolderBtn = new Button
            {
                Content = "📂 打开文件夹", Height = 36, Padding = new Thickness(15, 0, 15, 0),
                Background = new SolidColorBrush(Color.FromRgb(242, 242, 247)),
                Foreground = new SolidColorBrush(Color.FromRgb(71, 85, 105)),
                BorderThickness = new Thickness(0), Cursor = Cursors.Hand
            };
            openFolderBtn.Template = CreateMacButtonTemplate();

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

            var hoverTrigger = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
            hoverTrigger.Setters.Add(new Setter(Border.OpacityProperty, 0.9, "bd"));
            template.Triggers.Add(hoverTrigger);

            var pressedTrigger = new Trigger { Property = ButtonBase.IsPressedProperty, Value = true };
            pressedTrigger.Setters.Add(new Setter(Border.OpacityProperty, 0.8, "bd"));
            pressedTrigger.Setters.Add(new Setter(Border.RenderTransformProperty, new ScaleTransform(0.96, 0.96), "bd"));
            template.Triggers.Add(pressedTrigger);

            return template;
        }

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

        public class ModItem
        {
            public string FilePath { get; set; } = "";
            public string DisplayName { get; set; } = "";
            public bool IsEnabled { get; set; }
        }

        private string GetModDisplayName(string filePath)
        {
            string fileName = Path.GetFileName(filePath);
            if (fileName.EndsWith(".disabled"))
                fileName = fileName.Substring(0, fileName.Length - ".disabled".Length);

            if (fileName.EndsWith(".jar"))
                fileName = fileName.Substring(0, fileName.Length - ".jar".Length);

            var match = System.Text.RegularExpressions.Regex.Match(fileName, @"^(.*?)(?=-?\d+\.\d+)");
            if (match.Success && match.Groups[1].Value.Length > 2)
            {
                return match.Groups[1].Value.TrimEnd('-', '_');
            }

            return fileName;
        }
    }
}