using System.Windows;
using System.Windows.Input;

namespace WpfJavaLauncher
{
    public partial class MacDialog : Window
    {
        public bool Result { get; private set; } = false;

        public MacDialog(string title, string message, bool isConfirm = false)
        {
            InitializeComponent();
            TitleText.Text = title;
            MessageText.Text = message;

            if (isConfirm)
            {
                CancelBtn.Visibility = Visibility.Visible; // 显示取消按钮
            }

            // 允许用户按 ESC 键关闭
            this.KeyDown += (s, e) => { if (e.Key == Key.Escape) { Result = false; this.Close(); } };
        }

        private void OkBtn_Click(object sender, RoutedEventArgs e)
        {
            Result = true;
            this.Close();
        }

        private void CancelBtn_Click(object sender, RoutedEventArgs e)
        {
            Result = false;
            this.Close();
        }

        // 允许拖动这个无边框窗口
        private void DragWindow(object sender, MouseButtonEventArgs e)
        {
            if (e.LeftButton == MouseButtonState.Pressed)
            {
                this.DragMove();
            }
        }
    }

    /// <summary>
    /// 全局 Mac 风弹窗工具
    /// </summary>
    public static class MacMessageBox
    {
        // 只有确定按钮的提示
        public static void Show(string message, string title = "提示")
        {
            var window = new MacDialog(title, message, false);
            if (Application.Current?.MainWindow != null) window.Owner = Application.Current.MainWindow;
            window.ShowDialog();
        }

        // 兼容重载：吃掉原 MessageBox.Show 传入的 MessageBoxButton / MessageBoxImage 参数，直接忽略
        public static void Show(string message, string title, MessageBoxButton button, MessageBoxImage image)
            => Show(message, title);

        // 兼容重载：只传 message 时调用
        public static void Show(string message)
            => Show(message, "提示");

        // 带确认和取消的弹窗，返回是否点击了确定
        public static bool Confirm(string message, string title = "确认")
        {
            var window = new MacDialog(title, message, true);
            if (Application.Current?.MainWindow != null) window.Owner = Application.Current.MainWindow;
            window.ShowDialog();
            return window.Result;
        }
    }
}
