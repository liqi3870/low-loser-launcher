using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Threading;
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
        private Point _dragStartMouse;      // 按下时鼠标相对 LayoutCanvas 的坐标
        private double _dragStartBallLeft;
        private double _dragStartBallTop;
        private const double DragThreshold = 3;

        // ========== 常量 ==========
        private const double BallSize = 50;
        private const double PanelW = 280;
        private const double PanelH = 120;
        private const double Spacing = 10;
        private const double EdgeMargin = 15;   // 球离窗口边缘的最小距离

        private BallDockSide _currentDockSide = BallDockSide.Bottom;
        private bool _positionInitialized;

        public FloatingDownloadBall()
        {
            InitializeComponent();
        }

        public void Initialize(LauncherContext ctx)
        {
            _ctx = ctx;
            _ctx.DownloadStateChanged += UpdateFloatingBall;
            UpdateFloatingBall();
        }

        // ========== 初始定位 / 尺寸变化 ==========

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            if (!_positionInitialized
                && LayoutCanvas.ActualWidth > 0
                && LayoutCanvas.ActualHeight > 0)
            {
                double left = LayoutCanvas.ActualWidth - BallSize - EdgeMargin;
                double top = LayoutCanvas.ActualHeight - BallSize - EdgeMargin;
                Canvas.SetLeft(DownloadFloatingBall, left);
                Canvas.SetTop(DownloadFloatingBall, top);
                _positionInitialized = true;
                UpdateDockSide(left, top);
                UpdatePanelPosition();
            }
        }

        private void OnSizeChanged(object sender, SizeChangedEventArgs e)
        {
            if (LayoutCanvas.ActualWidth <= 0 || LayoutCanvas.ActualHeight <= 0) return;

            if (!_positionInitialized)
            {
                double left = LayoutCanvas.ActualWidth - BallSize - EdgeMargin;
                double top = LayoutCanvas.ActualHeight - BallSize - EdgeMargin;
                Canvas.SetLeft(DownloadFloatingBall, left);
                Canvas.SetTop(DownloadFloatingBall, top);
                _positionInitialized = true;
            }
            else
            {
                double left = Canvas.GetLeft(DownloadFloatingBall);
                double top = Canvas.GetTop(DownloadFloatingBall);
                if (double.IsNaN(left)) left = 0;
                if (double.IsNaN(top)) top = 0;

                left = Math.Max(EdgeMargin, Math.Min(left, LayoutCanvas.ActualWidth - BallSize - EdgeMargin));
                top = Math.Max(EdgeMargin, Math.Min(top, LayoutCanvas.ActualHeight - BallSize - EdgeMargin));
                Canvas.SetLeft(DownloadFloatingBall, left);
                Canvas.SetTop(DownloadFloatingBall, top);
            }

            UpdateDockSide(Canvas.GetLeft(DownloadFloatingBall), Canvas.GetTop(DownloadFloatingBall));
            if (DownloadPanel.Visibility == Visibility.Visible) UpdatePanelPosition();
        }

        // ========== 下载状态刷新 ==========

        private CancellationTokenSource? _hideDelayCts;

        private void UpdateFloatingBall()
        {
            if (_ctx == null) return;
            Dispatcher.Invoke(() =>
            {
                // 每次状态变化，先取消上一个正在等待的隐藏延迟
                _hideDelayCts?.Cancel();
                _hideDelayCts?.Dispose();
                _hideDelayCts = null;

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

                    if (!_positionInitialized && LayoutCanvas.ActualWidth > 0)
                        OnLoaded(this, new RoutedEventArgs());

                    UpdatePanelPosition();
                }
                else
                {
                    // 延迟 800ms 再隐藏，用 CTS 支持取消
                    var cts = new CancellationTokenSource();
                    _hideDelayCts = cts;
                    _ = HideAfterDelayAsync(cts.Token);
                }
            });
        }

        private async Task HideAfterDelayAsync(CancellationToken token)
        {
            try
            {
                await Task.Delay(800, token);
            }
            catch (OperationCanceledException)
            {
                return; // 期间又有新下载，取消隐藏
            }

            if (_ctx != null && !_ctx.HasActiveDownload)
            {
                Dispatcher.Invoke(() =>
                {
                    // 下载结束了，不管面板是否展开，都收起球和面板
                    Visibility = Visibility.Collapsed;
                    DownloadPanel.Visibility = Visibility.Collapsed;
                    BallRotateTransform.BeginAnimation(RotateTransform.AngleProperty, null);
                });
            }
        }

        // ========== 拖动（全程 Canvas 坐标） ==========

        private void DownloadFloatingBall_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            _isDragging = false;
            _dragStartMouse = e.GetPosition(LayoutCanvas);
            _dragStartBallLeft = Canvas.GetLeft(DownloadFloatingBall);
            _dragStartBallTop = Canvas.GetTop(DownloadFloatingBall);
            if (double.IsNaN(_dragStartBallLeft)) _dragStartBallLeft = 0;
            if (double.IsNaN(_dragStartBallTop)) _dragStartBallTop = 0;

            DownloadFloatingBall.CaptureMouse();
            e.Handled = true;
        }

        private void DownloadFloatingBall_MouseMove(object sender, MouseEventArgs e)
        {
            if (e.LeftButton != MouseButtonState.Pressed || !DownloadFloatingBall.IsMouseCaptured)
                return;

            Point cur = e.GetPosition(LayoutCanvas);
            double dx = cur.X - _dragStartMouse.X;
            double dy = cur.Y - _dragStartMouse.Y;

            if (!_isDragging && (Math.Abs(dx) > DragThreshold || Math.Abs(dy) > DragThreshold))
                _isDragging = true;

            if (!_isDragging) return;

            double newLeft = _dragStartBallLeft + dx;
            double newTop = _dragStartBallTop + dy;

            double maxLeft = Math.Max(EdgeMargin, LayoutCanvas.ActualWidth - BallSize - EdgeMargin);
            double maxTop = Math.Max(EdgeMargin, LayoutCanvas.ActualHeight - BallSize - EdgeMargin);
            newLeft = Math.Clamp(newLeft, EdgeMargin, maxLeft);
            newTop = Math.Clamp(newTop, EdgeMargin, maxTop);

            Canvas.SetLeft(DownloadFloatingBall, newLeft);
            Canvas.SetTop(DownloadFloatingBall, newTop);

            UpdateDockSide(newLeft, newTop);
            if (DownloadPanel.Visibility == Visibility.Visible) UpdatePanelPosition();

            e.Handled = true;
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
            e.Handled = true;
        }

        private void DownloadFloatingBall_LostMouseCapture(object sender, MouseEventArgs e)
        {
            _isDragging = false;
        }

        // ========== 停靠方向（用球的实时坐标） ==========

        private void UpdateDockSide(double ballLeft, double ballTop)
        {
            if (LayoutCanvas.ActualWidth <= 0 || LayoutCanvas.ActualHeight <= 0) return;

            double ballRight = ballLeft + BallSize;
            double ballBottom = ballTop + BallSize;

            double distLeft = ballLeft;
            double distRight = LayoutCanvas.ActualWidth - ballRight;
            double distTop = ballTop;
            double distBottom = LayoutCanvas.ActualHeight - ballBottom;

            double minH = Math.Min(distLeft, distRight);
            double minV = Math.Min(distTop, distBottom);

            _currentDockSide = minH < minV
                ? (distLeft < distRight ? BallDockSide.Left : BallDockSide.Right)
                : (distTop < distBottom ? BallDockSide.Top : BallDockSide.Bottom);
        }

        // ========== 面板位置（用球实时坐标，并夹在画布内） ==========

        private void UpdatePanelPosition()
        {
            if (LayoutCanvas.ActualWidth <= 0 || LayoutCanvas.ActualHeight <= 0) return;

            double ballLeft = Canvas.GetLeft(DownloadFloatingBall);
            double ballTop = Canvas.GetTop(DownloadFloatingBall);
            if (double.IsNaN(ballLeft)) ballLeft = 0;
            if (double.IsNaN(ballTop)) ballTop = 0;

            double ballRight = ballLeft + BallSize;
            double ballBottom = ballTop + BallSize;

            double panelLeft, panelTop;
            switch (_currentDockSide)
            {
                case BallDockSide.Bottom:
                    panelLeft = ballRight - PanelW;
                    panelTop = ballTop - PanelH - Spacing;
                    break;
                case BallDockSide.Top:
                    panelLeft = ballRight - PanelW;
                    panelTop = ballBottom + Spacing;
                    break;
                case BallDockSide.Right:
                    panelLeft = ballLeft - PanelW - Spacing;
                    panelTop = ballBottom - PanelH;
                    break;
                case BallDockSide.Left:
                default:
                    panelLeft = ballRight + Spacing;
                    panelTop = ballBottom - PanelH;
                    break;
            }

            double maxPanelLeft = LayoutCanvas.ActualWidth - PanelW;
            double maxPanelTop = LayoutCanvas.ActualHeight - PanelH;
            panelLeft = Math.Clamp(panelLeft, 0, Math.Max(0, maxPanelLeft));
            panelTop = Math.Clamp(panelTop, 0, Math.Max(0, maxPanelTop));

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