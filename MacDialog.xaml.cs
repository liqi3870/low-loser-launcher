using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace WpfJavaLauncher
{
    public partial class MacDialog : Window
    {
        public bool Result { get; private set; } = false;

        public string SelectedValue { get; private set; } = "";

        public MacDialog(string title, string message, bool isConfirm = false, List<string>? options = null)
        {
            InitializeComponent();
            TitleText.Text = title;
            MessageText.Text = message;

            if (isConfirm)
            {
                CancelBtn.Visibility = Visibility.Visible; // 显示取消按钮
            }

            // 【核心新增】如果传入了选项列表，就显示下拉框
            if (options != null && options.Count > 0)
            {
                SelectionCombo.Visibility = Visibility.Visible;
                SelectionCombo.ItemsSource = options;
                SelectionCombo.SelectedIndex = 0;
            }

            // 允许用户按 ESC 键关闭
            this.KeyDown += (s, e) => { if (e.Key == Key.Escape) { Result = false; this.Close(); } };

            // ==========================================
            // 【核心新增】模态弹窗中心放大动画（只缩放内部 Grid，不缩放 Window）
            // ==========================================
            this.WindowStartupLocation = WindowStartupLocation.CenterOwner;
            this.Loaded += (s, e) =>
            {
                // 1. 窗口整体透明度稍低（为了配合淡入）
                this.Opacity = 0;

                // 2. 设置 RootGrid 的初始缩放状态
                if (RootGrid.RenderTransform is ScaleTransform scale)
                {
                    scale.ScaleX = 0.9;
                    scale.ScaleY = 0.9;

                    // 淡入
                    var fadeIn = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(200));
                    this.BeginAnimation(Window.OpacityProperty, fadeIn);

                    // 放大
                    var zoomIn = new DoubleAnimation(0.9, 1.0, TimeSpan.FromMilliseconds(200))
                    {
                        EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
                    };
                    scale.BeginAnimation(ScaleTransform.ScaleXProperty, zoomIn);
                    scale.BeginAnimation(ScaleTransform.ScaleYProperty, zoomIn);
                }
            };
        }

        private void OkBtn_Click(object sender, RoutedEventArgs e)
        {
            Result = true;
            // 如果下拉框可见，记录当前选择的值
            if (SelectionCombo.Visibility == Visibility.Visible)
            {
                SelectedValue = SelectionCombo.SelectedItem?.ToString() ?? "";
            }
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
            // 只有主窗口已显示时才设 Owner，避免启动早期（窗口未 Show）时抛 InvalidOperationException
            if (Application.Current?.MainWindow is { IsVisible: true } mw)
                window.Owner = mw;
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
