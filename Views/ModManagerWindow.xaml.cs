using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace WpfJavaLauncher.Views
{
    public partial class ModManagerWindow : Window
    {
        private readonly string _versionName;
        private readonly string _modsDir;
                private List<ModItem> _modItems = new();

        public ModManagerWindow(string versionName)
        {
            InitializeComponent();
            _versionName = versionName;

            string minecraftDir = Path.Combine(Path.GetDirectoryName(Environment.ProcessPath)!, ".minecraft");
            string gameDir = Path.Combine(minecraftDir, "versions", versionName);
            if (!Directory.Exists(gameDir)) gameDir = minecraftDir;
            _modsDir = Path.Combine(gameDir, "mods");

            HeaderText.Text = $"Mod 管理器 - {versionName}";

            Loaded += OnLoaded;
            LoadMods();
        }

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            // 入场动画：淡入 + 缩放
            Opacity = 0;
            if (MainBorder.RenderTransform is ScaleTransform scale)
            {
                scale.ScaleX = 0.9; scale.ScaleY = 0.9;
                BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(200)));
                var zoomIn = new DoubleAnimation(0.9, 1.0, TimeSpan.FromMilliseconds(200))
                {
                    EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
                };
                scale.BeginAnimation(ScaleTransform.ScaleXProperty, zoomIn);
                scale.BeginAnimation(ScaleTransform.ScaleYProperty, zoomIn);
            }
        }

        private void LoadMods()
        {
            ModListBox.Items.Clear();
            _modItems.Clear();

            if (!Directory.Exists(_modsDir))
            {
                ModListBox.Items.Add(new TextBlock
                {
                    Text = "当前版本没有 mods 文件夹，可能是纯净版。",
                    Foreground = Brushes.Gray,
                    Margin = new Thickness(10),
                    HorizontalAlignment = HorizontalAlignment.Center
                });
                SaveBtn.IsEnabled = false;
                return;
            }

            foreach (var file in Directory.GetFiles(_modsDir, "*.jar"))
                _modItems.Add(new ModItem { FilePath = file, IsEnabled = true, DisplayName = GetModDisplayName(file) });
            foreach (var file in Directory.GetFiles(_modsDir, "*.jar.disabled"))
                _modItems.Add(new ModItem { FilePath = file, IsEnabled = false, DisplayName = GetModDisplayName(file) });

            _modItems = _modItems.OrderByDescending(m => m.IsEnabled).ThenBy(m => m.DisplayName).ToList();

            foreach (var item in _modItems)
            {
                var checkBox = new CheckBox
                {
                    Content = item.DisplayName,
                    IsChecked = item.IsEnabled,
                    Tag = item,
                    FontSize = 14,
                    Margin = new Thickness(5, 8, 5, 8),
                    Cursor = Cursors.Hand
                };
                checkBox.Checked += (s, ev) => checkBox.Foreground = Brushes.Black;
                checkBox.Unchecked += (s, ev) => checkBox.Foreground = Brushes.Gray;
                if (!item.IsEnabled) checkBox.Foreground = Brushes.Gray;
                ModListBox.Items.Add(checkBox);
            }

            if (ModListBox.Items.Count == 0)
            {
                ModListBox.Items.Add(new TextBlock
                {
                    Text = "当前没有任何 Mod",
                    Foreground = Brushes.Gray,
                    Margin = new Thickness(10),
                    HorizontalAlignment = HorizontalAlignment.Center
                });
            }

            SaveBtn.IsEnabled = _modItems.Count > 0;
        }

        private void OpenFolderBtn_Click(object sender, RoutedEventArgs e)
        {
            if (Directory.Exists(_modsDir))
                System.Diagnostics.Process.Start("explorer.exe", _modsDir);
        }

        private void CancelBtn_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }

        private void SaveBtn_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                foreach (CheckBox cb in ModListBox.Items.OfType<CheckBox>())
                {
                    var item = (ModItem)cb.Tag;
                    bool shouldBeEnabled = cb.IsChecked == true;
                    if (shouldBeEnabled && !item.IsEnabled)
                        File.Move(item.FilePath, item.FilePath.Substring(0, item.FilePath.Length - ".disabled".Length));
                    else if (!shouldBeEnabled && item.IsEnabled)
                        File.Move(item.FilePath, item.FilePath + ".disabled");
                }

                MacMessageBox.Show("Mod 状态已更新！", "成功");
                Close();
            }
            catch (Exception ex)
            {
                MacMessageBox.Show($"应用失败：\n{ex.Message}", "错误");
            }
        }

        private void Grid_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ButtonState == MouseButtonState.Pressed)
                DragMove();
        }

        private string GetModDisplayName(string filePath)
        {
            string fileName = Path.GetFileName(filePath);
            if (fileName.EndsWith(".disabled"))
                fileName = fileName.Substring(0, fileName.Length - ".disabled".Length);
            if (fileName.EndsWith(".jar"))
                fileName = fileName.Substring(0, fileName.Length - ".jar".Length);

            var match = Regex.Match(fileName, @"^(.*?)(?=-?\d+\.\d+)");
            if (match.Success && match.Groups[1].Value.Length > 2)
                return match.Groups[1].Value.TrimEnd('-', '_');

            return fileName;
        }

        public class ModItem
        {
            public string FilePath { get; set; } = "";
            public string DisplayName { get; set; } = "";
            public bool IsEnabled { get; set; }
        }
    }
}