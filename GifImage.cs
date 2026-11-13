using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace WpfJavaLauncher
{
    /// <summary>
    /// GIF 逐帧动画控件：用 GifBitmapDecoder 拆解 GIF，DispatcherTimer 定时切帧。
    /// 不依赖任何第三方库，纯 WPF 原生实现。
    /// </summary>
    public class GifImage : Image
    {
        private GifBitmapDecoder? _decoder;
        private int _currentFrame = 0;
        private DispatcherTimer? _timer;

        public GifImage()
        {
            // 控件卸载时释放资源，防止反复加载导致内存泄漏
            Unloaded += OnUnloaded;
        }

        // 依赖属性，用来绑定 GIF 的路径
        public static readonly DependencyProperty GifSourceProperty = DependencyProperty.Register(
            "GifSource", typeof(string), typeof(GifImage),
            new PropertyMetadata(null, OnGifSourceChanged));

        public string? GifSource
        {
            get => (string?)GetValue(GifSourceProperty);
            set => SetValue(GifSourceProperty, value);
        }

        private static void OnGifSourceChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (d is GifImage gifImage)
            {
                gifImage.LoadGif(e.NewValue as string);
            }
        }

        private void LoadGif(string? path)
        {
            _timer?.Stop();

            if (string.IsNullOrEmpty(path) || !System.IO.File.Exists(path)) return;

            try
            {
                _decoder = new GifBitmapDecoder(
                    new Uri(path),
                    BitmapCreateOptions.PreservePixelFormat,
                    BitmapCacheOption.OnLoad);

                _currentFrame = 0;
                Source = _decoder.Frames[_currentFrame];
                Stretch = Stretch.UniformToFill; // 铺满窗口

                _timer = new DispatcherTimer();
                // 默认 60ms 一帧，兼顾流畅度和内存
                _timer.Interval = TimeSpan.FromMilliseconds(60);
                _timer.Tick += (s, e) =>
                {
                    if (_decoder == null || _decoder.Frames.Count == 0) return;
                    _currentFrame = (_currentFrame + 1) % _decoder.Frames.Count;
                    Source = _decoder.Frames[_currentFrame];
                };
                _timer.Start();
            }
            catch { /* 解析失败就静默处理，不影响启动 */ }
        }

        /// <summary>
        /// 控件卸载时停止定时器并释放解码器和源引用，
        /// 防止 GIF 在反复加载/切换场景下导致内存泄漏。
        /// </summary>
        private void OnUnloaded(object sender, RoutedEventArgs e)
        {
            _timer?.Stop();
            _timer = null;
            _decoder = null;
            Source = null;
        }
    }
}
