using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using WpfJavaLauncher.ViewModels;
using WpfJavaLauncher.Services;
namespace WpfJavaLauncher.Views
{
    /// <summary>
    /// 启动页：纯视图层，所有逻辑在 LaunchViewModel 里，这里只负责 DataContext 绑定
    /// 与跨层桥接（AppendLog / SaveSettings 供 LauncherContext 和 MainWindow 调用）。
    /// </summary>
    public partial class LaunchView : UserControl
    {
        private LaunchViewModel? ViewModel => DataContext as LaunchViewModel;

        public LaunchView(LauncherContext ctx)
        {
            InitializeComponent();
            DataContext = new LaunchViewModel(ctx, new DialogService());
        }

        /// <summary>日志写入桥：供 LauncherContext.LogCallback 路由到 ViewModel 日志属性。</summary>
        public void AppendLog(string msg) => ViewModel?.AppendLog(msg);

        /// <summary>保存配置桥：供 MainWindow 关闭时调用。</summary>
        public void SaveSettings(AppSettings? preloadedSettings = null) => ViewModel?.SaveSettings(preloadedSettings);

        /// <summary>
        /// 日志框滚轮拦截：外层 ScrollViewer 和 MainWindow 的全局 PreviewMouseWheel 会抢走滚轮，
        /// 导致日志框内部滚不动。这里手动滚日志框自己的 ScrollViewer，并 Handled 阻止冒泡。
        /// </summary>
        private void LogBox_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
        {
            if (sender is TextBox tb)
            {
                var sv = FindVisualChild<ScrollViewer>(tb);
                if (sv != null)
                {
                    // Delta 通常 120，除以 3 约 40 像素/格，接近系统默认手感
                    sv.ScrollToVerticalOffset(sv.VerticalOffset - e.Delta / 3.0);
                    e.Handled = true; // 阻止冒泡到外层 ScrollViewer / MainWindow
                }
            }
        }

        /// <summary>在可视化树里递归查找指定类型的子元素。</summary>
        private static T? FindVisualChild<T>(DependencyObject parent) where T : DependencyObject
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
            {
                var child = VisualTreeHelper.GetChild(parent, i);
                if (child is T t) return t;
                var result = FindVisualChild<T>(child);
                if (result != null) return result;
            }
            return null;
        }
    }
}
