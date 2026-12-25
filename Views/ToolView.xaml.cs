using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using WpfJavaLauncher.Services;
using WpfJavaLauncher.ViewModels;

namespace WpfJavaLauncher.Views
{
    public partial class ToolView : UserControl
    {
        public ToolViewModel ViewModel { get; }

        public ToolView(LauncherContext ctx)
        {
            InitializeComponent();
            ViewModel = new ToolViewModel(ctx, new DialogService());
            DataContext = ViewModel;

            this.Unloaded += (s, e) => ViewModel.CloseLink();
        }

        private void BrowseBtn_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFolderDialog { Title = "选择保存目录" };
            if (dialog.ShowDialog() == true)
            {
                ViewModel.SavePath = dialog.FolderName;
            }
        }
    }
}