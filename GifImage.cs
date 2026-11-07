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
    }
}
