using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Threading.Tasks;

namespace WpfJavaLauncher.Views
{
    public enum BallDockSide
    {
        Left,
        Right,
        Top,
        Bottom
    }

    public partial class FloatingDownloadBall : UserControl
    {
        private LauncherContext? _ctx;

        // ========== 拖动状态 ==========
        private bool _isDragging;
        private bool _dragModeActivated;
        private Point _dragStartMouse;
        private double _dragStartLeft;
        private double _dragStartTop;
        private const double DragThreshold = 3;

        // ========== 常量 ==========
        private const double BallSize = 50;      // 球直径
        private const double BallX = 290;        // 球在控件内的 X 坐标
        private const double BallY = 130;        // 球在控件内的 Y 坐标
        private const double PanelW = 280;       // 面板宽
        private const double PanelH = 120;       // 面板高
        private const double Spacing = 10;       // 球与面板间距
        private const double EdgeMargin = 45;    // 球距离窗口边缘的最小边距：45px

        private BallDockSide _currentDockSide = BallDockSide.Bottom;

        public FloatingDownloadBall()
        {
            InitializeComponent();
            UpdatePanelPosition();
        }

        public void Initialize(LauncherContext ctx)
        {
            _ctx = ctx;
            _ctx.DownloadStateChanged += UpdateFloatingBall;
            UpdateFloatingBall();
        }

        private async void UpdateFloatingBall()
        {
            if (_ctx == null) return;
            await Dispatcher.InvokeAsync(async () =>
            {
                if (_ctx.HasActiveDownload)
                {
                    Visibility = Visibility.Visible;
                    DownloadPercentText.Text = $"{_ctx.GlobalDownloadProgress}%";
                    DownloadProgressBar.Value = _ctx.GlobalDownloadProgress;
                    DownloadStatusText.Text = $"已下载 {_ctx.GlobalDownloadProgress}%";
                    DownloadTaskName.Text = _ctx.CurrentDownloadTaskName;

                    var rotateAnim = new DoubleAnimation(0, 360, TimeSpan.FromSeconds(1.5))
                    {
                        RepeatBehavior = RepeatBehavior.Forever
                    };
                    BallRotateTransform.BeginAnimation(RotateTransform.AngleProperty, rotateAnim);

                    UpdatePanelPosition();
                }
                else
                {
                    await Task.Delay(800);
                    if (_ctx != null && !_ctx.HasActiveDownload)
                    {
                        Visibility = Visibility.Collapsed;
                        DownloadPanel.Visibility = Visibility.Collapsed;
                        BallRotateTransform.BeginAnimation(RotateTransform.AngleProperty, null);
                    }
                }
            });
        }

        // ========== 拖动核心 ==========

        private void DownloadFloatingBall_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            _isDragging = false;
            Window window = Window.GetWindow(this);
            if (window == null) return;

            if (!_dragModeActivated)
            {
                SwitchToDragMode(window);
            }

            _dragStartMouse = e.GetPosition(window);
            _dragStartLeft = Margin.Left;
            _dragStartTop = Margin.Top;

            DownloadFloatingBall.CaptureMouse();
            e.Handled = true;
        }

        private void DownloadFloatingBall_MouseMove(object sender, MouseEventArgs e)
        {
            if (e.LeftButton == MouseButtonState.Pressed && DownloadFloatingBall.IsMouseCaptured)
            {
                Window window = Window.GetWindow(this);
                if (window == null) return;

                Point cur = e.GetPosition(window);
                double dx = cur.X - _dragStartMouse.X;
                double dy = cur.Y - _dragStartMouse.Y;

                if (!_isDragging && (Math.Abs(dx) > DragThreshold || Math.Abs(dy) > DragThreshold))
                {
                    _isDragging = true;
                }

                if (_isDragging)
                {
                    double newLeft = _dragStartLeft + dx;
                    double newTop = _dragStartTop + dy;

                    // ==============================================
                    // 【关键修复】以球的边缘为边界，不再以控件左上角为边界
                    // 球可以贴到窗口边缘，控件本体可以大部分在窗外
                    // ==============================================
                    // 球的左边缘 = 控件Left + BallX
                    // 球的右边缘 = 控件Left + BallX + BallSize
                    // 球的上边缘 = 控件Top + BallY
                    // 球的下边缘 = 控件Top + BallY + BallSize

                    double minLeft = EdgeMargin - BallX;               // 球左边缘 = 15
                    double maxLeft = window.ActualWidth - EdgeMargin - BallX - BallSize; // 球右边缘 = 窗口宽-15
                    double minTop = EdgeMargin - BallY;                // 球上边缘 = 15
                    double maxTop = window.ActualHeight - EdgeMargin - BallY - BallSize; // 球下边缘 = 窗口高-15

                    newLeft = Math.Clamp(newLeft, minLeft, maxLeft);
                    newTop = Math.Clamp(newTop, minTop, maxTop);

                    Margin = new Thickness(newLeft, newTop, 0, 0);

                    // 基于球的位置判断停靠方向
                    UpdateDockSide(newLeft, newTop, window.ActualWidth, window.ActualHeight);

                    if (DownloadPanel.Visibility == Visibility.Visible)
                    {
                        UpdatePanelPosition();
                    }
                }
            }
        }

        private void DownloadFloatingBall_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            if (DownloadFloatingBall.IsMouseCaptured)
                DownloadFloatingBall.ReleaseMouseCapture();

            if (!_isDragging)
            {
                UpdatePanelPosition();
                DownloadPanel.Visibility = DownloadPanel.Visibility == Visibility.Visible
                    ? Visibility.Collapsed
                    : Visibility.Visible;
            }

            _isDragging = false;
        }

        private void DownloadFloatingBall_LostMouseCapture(object sender, MouseEventArgs e)
        {
            _isDragging = false;
        }

        // ========== 切换拖动模式（无缝切换） ==========

        private void SwitchToDragMode(Window window)
        {
            Point p = TransformToAncestor(window).Transform(new Point(0, 0));

            HorizontalAlignment = HorizontalAlignment.Left;
            VerticalAlignment = VerticalAlignment.Top;

            Margin = new Thickness(p.X, p.Y, 0, 0);

            _dragModeActivated = true;
        }

        // ========== 停靠方向判断（基于球的位置） ==========

        private void UpdateDockSide(double left, double top, double winW, double winH)
        {
            // 球的屏幕坐标
            double ballLeft = left + BallX;
            double ballRight = ballLeft + BallSize;
            double ballTop = top + BallY;
            double ballBottom = ballTop + BallSize;

            // 球到各边的距离
            double distLeft = ballLeft - EdgeMargin;
            double distRight = (winW - EdgeMargin) - ballRight;
            double distTop = ballTop - EdgeMargin;
            double distBottom = (winH - EdgeMargin) - ballBottom;

            double minH = Math.Min(distLeft, distRight);
            double minV = Math.Min(distTop, distBottom);

            _currentDockSide = minH < minV
                ? (distLeft < distRight ? BallDockSide.Left : BallDockSide.Right)
                : (distTop < distBottom ? BallDockSide.Top : BallDockSide.Bottom);
        }

        // ========== 面板弹出方向 ==========

        private void UpdatePanelPosition()
        {
            double panelLeft, panelTop;
            double ballRight = BallX + BallSize;
            double ballBottom = BallY + BallSize;

            switch (_currentDockSide)
            {
                case BallDockSide.Bottom:
                    // 球靠底部 → 面板向上弹出，右对齐球
                    panelLeft = ballRight - PanelW;
                    panelTop = BallY - PanelH - Spacing;
                    break;

                case BallDockSide.Top:
                    // 球靠顶部 → 面板向下弹出，右对齐球
                    panelLeft = ballRight - PanelW;
                    panelTop = ballBottom + Spacing;
                    break;

                case BallDockSide.Right:
                    // 球靠右侧 → 面板向左弹出，下对齐球
                    panelLeft = BallX - PanelW - Spacing;
                    panelTop = ballBottom - PanelH;
                    break;

                case BallDockSide.Left:
                default:
                    // 球靠左侧 → 面板向右弹出，下对齐球
                    panelLeft = ballRight + Spacing;
                    panelTop = ballBottom - PanelH;
                    break;
            }

            Canvas.SetLeft(DownloadPanel, panelLeft);
            Canvas.SetTop(DownloadPanel, panelTop);
        }

        private void CancelGlobalDownloadBtn_Click(object sender, RoutedEventArgs e)
        {
            _ctx?.RequestCancelAll();
            DownloadPanel.Visibility = Visibility.Collapsed;
        }
    }
}
