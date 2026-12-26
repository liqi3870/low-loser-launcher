using System.Windows;
using System.Windows.Controls;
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

            new ModManagerWindow(selected.VersionName) { Owner = Window.GetWindow(this) }.ShowDialog();
        }
    }
}