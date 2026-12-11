using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Threading.Tasks;
namespace WpfJavaLauncher.Views
{
    public partial class FloatingDownloadBall : UserControl
    {
        private LauncherContext? _ctx;

        public FloatingDownloadBall()
        {
            InitializeComponent();
        }

        /// <summary>由 MainWindow 在加载时调用，注入上下文</summary>
        public void Initialize(LauncherContext ctx)
        {
            _ctx = ctx;
            _ctx.DownloadStateChanged += UpdateFloatingBall;
        }

        private async void UpdateFloatingBall()
        {
            if (_ctx == null) return;

            // 【核心修复】必须切回主线程更新 UI
            await Dispatcher.InvokeAsync(async () =>
            {
                if (_ctx.HasActiveDownload)
                {
                    Container.Visibility = Visibility.Visible;
                    DownloadPercentText.Text = $"{_ctx.GlobalDownloadProgress}%";
                    DownloadProgressBar.Value = _ctx.GlobalDownloadProgress;
                    DownloadStatusText.Text = $"已下载 {_ctx.GlobalDownloadProgress}%";
                    DownloadTaskName.Text = _ctx.CurrentDownloadTaskName;

                    // 持续旋转动画
                    var rotateAnim = new DoubleAnimation(0, 360, TimeSpan.FromSeconds(1.5))
                    {
                        RepeatBehavior = RepeatBehavior.Forever
                    };
                    BallRotateTransform.BeginAnimation(RotateTransform.AngleProperty, rotateAnim);
                }
                else
                {
                    // 延迟 800ms，防止下载太快导致悬浮球闪烁
                    await Task.Delay(800);

                    if (!_ctx.HasActiveDownload)
                    {
                        Container.Visibility = Visibility.Collapsed;
                        DownloadPanel.Visibility = Visibility.Collapsed;
                        BallRotateTransform.BeginAnimation(RotateTransform.AngleProperty, null);
                    }
                }
            });
        }
        private void DownloadFloatingBall_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            DownloadPanel.Visibility = DownloadPanel.Visibility == Visibility.Visible 
                ? Visibility.Collapsed 
                : Visibility.Visible;
        }

        private void CancelGlobalDownloadBtn_Click(object sender, RoutedEventArgs e)
        {
            // 【核心修复】调用全局请求取消
            _ctx?.RequestCancelAll();
            DownloadPanel.Visibility = Visibility.Collapsed;
        }
    }
}