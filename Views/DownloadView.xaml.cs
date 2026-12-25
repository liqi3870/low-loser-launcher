using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using WpfJavaLauncher.Services;
using WpfJavaLauncher.ViewModels;

namespace WpfJavaLauncher.Views
{
    public partial class DownloadView : UserControl
    {
        private readonly LauncherContext _ctx;
        public DownloadViewModel ViewModel { get; }

        public DownloadView(LauncherContext ctx)
        {
            _ctx = ctx;
            InitializeComponent();

            ViewModel = new DownloadViewModel(ctx, new DialogService());
            DataContext = ViewModel;

            ViewModel.RequestPickModpack += PickModpack;


            Loaded += async (s, e) => await ViewModel.OnLoadedAsync();
        }

        public void SetDownloadProgress(int value) => ViewModel.SetDownloadProgress(value);
        public void SetDownloadStatus(string text) => ViewModel.SetDownloadStatus(text);

        private void PickModpack()
        {
            var openFileDialog = new Microsoft.Win32.OpenFileDialog
            {
                Filter = "Minecraft 整合包 (*.mrpack)|*.mrpack",
                Title = "选择要导入的 Modrinth 整合包"
            };

            if (openFileDialog.ShowDialog() == true)
            {
                _ = ViewModel.ImportModpackAsync(openFileDialog.FileName);
            }
        }



        private void VersionList_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (sender is not ListBox listBox || listBox.SelectedItem is not VersionDisplayItem item)
                return;

            if (listBox == ReleaseListBox) SnapshotListBox.SelectedItem = null;
            if (listBox == ReleaseListBox) OldListBox.SelectedItem = null;
            if (listBox == SnapshotListBox) ReleaseListBox.SelectedItem = null;
            if (listBox == SnapshotListBox) OldListBox.SelectedItem = null;
            if (listBox == OldListBox) ReleaseListBox.SelectedItem = null;
            if (listBox == OldListBox) SnapshotListBox.SelectedItem = null;

            ViewModel.SelectVersion(item.Id);
        }

        private void LatestPanel_Click(object sender, MouseButtonEventArgs e)
        {
            if (sender is FrameworkElement fe && fe.Tag is string versionId && !string.IsNullOrEmpty(versionId))
            {
                ReleaseListBox.SelectedItem = null;
                SnapshotListBox.SelectedItem = null;
                OldListBox.SelectedItem = null;
                ViewModel.SelectVersion(versionId);
            }
        }
    }
}