using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Markup;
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

        // === 把原文件里 ManageModsBtn_Click、CreateMacButtonTemplate、CreateListItemTemplate 整段粘到这里 ===

        private void ManageModsBtn_Click(object sender, RoutedEventArgs e)
        {
            if (VersionListBox.SelectedItem is not VersionItem selected)
            {
                MacMessageBox.Show("请先在列表中选中一个版本。", "提示");
                return;
            }

            // === 这里保留你原文件 ManageModsBtn_Click 的完整内容 ===
            // 包括 new Window、ListBox、按钮、保存逻辑、动画等
        }

        private ControlTemplate CreateMacButtonTemplate()
        {
            // === 保留你原文件原实现 ===
            throw new NotImplementedException();
        }

        private ControlTemplate CreateListItemTemplate()
        {
            // === 保留你原文件原实现 ===
            throw new NotImplementedException();
        }
    }
}