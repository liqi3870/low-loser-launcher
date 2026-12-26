using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using WpfJavaLauncher.Services;
using WpfJavaLauncher.ViewModels;

namespace WpfJavaLauncher.Views
{
    public partial class ResourceCenterView : UserControl
    {
        public ResourceCenterViewModel ViewModel { get; }

        public ResourceCenterView(LauncherContext ctx)
        {
            InitializeComponent();
            ViewModel = new ResourceCenterViewModel(ctx, new DialogService());
            DataContext = ViewModel;
            ViewModel.PickFolder = initialPath =>
            {
                var dialog = new Microsoft.Win32.OpenFolderDialog
                {
                    Title = "选择保存目录",
                    InitialDirectory = initialPath
                };
                return dialog.ShowDialog(Window.GetWindow(this)) == true ? dialog.FolderName : null;
            };
            ViewModel.PickVersion = (title, versions) =>
            {
                var dialog = new MacDialog(title, "请选择要下载的版本（默认展示最新版）：", true, versions, useListBox: true);
                dialog.Owner = Window.GetWindow(this);
                dialog.ShowDialog();
                return dialog.Result && !string.IsNullOrEmpty(dialog.SelectedValue) ? dialog.SelectedValue : null;
            };
            ViewModel.PropertyChanged += (s, e) =>
            {
                if (e.PropertyName == nameof(ResourceCenterViewModel.SelectedVersion))
                    ViewModel.SetCurrentVersion(ViewModel.SelectedVersion);
            };

            this.PreviewMouseWheel += (s, e) =>
            {
                if (e.Delta > 0)
                    MainScrollViewer.ScrollToVerticalOffset(MainScrollViewer.VerticalOffset - 50);
                else
                    MainScrollViewer.ScrollToVerticalOffset(MainScrollViewer.VerticalOffset + 50);
                e.Handled = true;
            };
        }

        private static T? FindVisualChild<T>(DependencyObject parent, string name) where T : FrameworkElement
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
            {
                var child = VisualTreeHelper.GetChild(parent, i);
                if (child is T t && t.Name == name)
                    return t;
                var result = FindVisualChild<T>(child, name);
                if (result != null) return result;
            }
            return null;
        }

        private void ModCard_MouseMove(object sender, MouseEventArgs e)
        {
            if (sender is not Border border) return;

            var glow = FindVisualChild<Border>(border, "HoverGlow");
            if (glow == null) return;

            Point mousePos = e.GetPosition(border);
            double xPercent = Math.Max(0, Math.Min(1, mousePos.X / border.ActualWidth));
            double yPercent = Math.Max(0, Math.Min(1, mousePos.Y / border.ActualHeight));

            var newBrush = new RadialGradientBrush
            {
                Center = new Point(xPercent, yPercent),
                GradientOrigin = new Point(xPercent, yPercent),
                RadiusX = 0.6,
                RadiusY = 0.6
            };
            newBrush.GradientStops.Add(new GradientStop(Color.FromArgb(0x55, 0x3B, 0x82, 0xF6), 0));
            newBrush.GradientStops.Add(new GradientStop(Color.FromArgb(0x00, 0x3B, 0x82, 0xF6), 1));

            glow.Background = newBrush;
            glow.Opacity = 1;
        }

        private void ModCard_MouseLeave(object sender, MouseEventArgs e)
        {
            if (sender is Border border)
            {
                var glow = FindVisualChild<Border>(border, "HoverGlow");
                if (glow != null) glow.Opacity = 0;
            }
        }
    }
}