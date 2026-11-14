using System.Windows.Controls;
using WpfJavaLauncher.ViewModels;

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
            DataContext = new LaunchViewModel(ctx);
        }

        /// <summary>日志写入桥：供 LauncherContext.LogCallback 路由到 ViewModel 日志属性。</summary>
        public void AppendLog(string msg) => ViewModel?.AppendLog(msg);

        /// <summary>保存配置桥：供 MainWindow 关闭时调用。</summary>
        public void SaveSettings(AppSettings? preloadedSettings = null) => ViewModel?.SaveSettings(preloadedSettings);
    }
}
