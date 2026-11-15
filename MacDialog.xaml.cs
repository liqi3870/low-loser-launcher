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

        /// <summary>点击"好/确定"时触发的自定义回调（在关闭前执行）</summary>
        public Action? OnOk { get; set; }

        public MacDialog(string title, string message, bool isConfirm = false, List<string>? options = null, bool useListBox = false)
        {
            InitializeComponent();
            TitleText.Text = title;
            MessageText.Text = message;

            if (isConfirm)
            {
                CancelBtn.Visibility = Visibility.Visible; // 显示取消按钮
            }

            // 如果传入了选项列表，按 useListBox 决定用下拉框还是长列表
            if (options != null && options.Count > 0)
            {
                if (useListBox)
                {
                    SelectionListBox.Visibility = Visibility.Visible;
                    SelectionListBox.ItemsSource = options;
                    SelectionListBox.SelectedIndex = 0;
                }
                else
                {
                    SelectionCombo.Visibility = Visibility.Visible;
                    SelectionCombo.ItemsSource = options;
                    SelectionCombo.SelectedIndex = 0;
                }
            }

            // 允许用户按 ESC 键关闭
            this.KeyDown += (s, e) => { if (e.Key == Key.Escape) { Result = false; CloseSafe(); } };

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
            // 记录选择值：下拉框或列表
            if (SelectionCombo.Visibility == Visibility.Visible)
            {
                SelectedValue = SelectionCombo.SelectedItem?.ToString() ?? "";
            }
            else if (SelectionListBox.Visibility == Visibility.Visible)
            {
                SelectedValue = SelectionListBox.SelectedItem?.ToString() ?? "";
            }
            OnOk?.Invoke(); // 执行自定义确定回调

            CloseSafe();
        }

        private void CancelBtn_Click(object sender, RoutedEventArgs e)
        {
            Result = false;
            CloseSafe();
        }

        /// <summary>
        /// 安全关闭：先隐藏弹窗，再把焦点还给主窗口，最后才真正关闭。
        /// 避免 WindowStyle=None + AllowsTransparency 的弹窗关闭时焦点错乱，
        /// 导致主窗口被意外最小化。
        /// </summary>
        private void CloseSafe()
        {
            this.Visibility = Visibility.Collapsed;
            var owner = this.Owner;
            if (owner != null)
            {
                owner.Activate(); // 强制把主窗口拉回前台
            }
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

        /// <summary>
        /// 显示带自定义内容的 Mac 风弹窗（复用半透明白底、大圆角、200ms 缩放淡入、可拖动）。
        /// 用于版本选择、重命名、Mod 管理等需要 ListBox/TextBox 的弹窗，样式与 MacDialog 完全一致。
        /// 返回弹窗实例，调用方通过 Result 判断确定/取消，并读取传入的自定义内容。
        /// onOk 在点击确定时执行（关闭前）。
        /// </summary>
        public static MacDialog ShowCustom(string title, FrameworkElement content, Action? onOk = null)
        {
            var dlg = new MacDialog(title, "", false);
            dlg.OnOk = onOk;
            // 隐藏默认消息与下拉框，改用自定义内容
            dlg.MessageText.Visibility = Visibility.Collapsed;
            dlg.SelectionCombo.Visibility = Visibility.Collapsed;
            dlg.ContentPanel.Children.Add(content);
            if (Application.Current?.MainWindow is { IsVisible: true } mw)
                dlg.Owner = mw;
            dlg.ShowDialog();
            return dlg;
        }
    }
}
