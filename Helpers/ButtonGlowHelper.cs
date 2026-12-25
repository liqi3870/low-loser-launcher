using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace WpfJavaLauncher
{
    public static class ButtonGlowHelper
    {
        public static readonly DependencyProperty EnableGlowProperty =
            DependencyProperty.RegisterAttached("EnableGlow", typeof(bool), typeof(ButtonGlowHelper),
                new PropertyMetadata(false, OnEnableGlowChanged));

        public static bool GetEnableGlow(DependencyObject obj) => (bool)obj.GetValue(EnableGlowProperty);
        public static void SetEnableGlow(DependencyObject obj, bool value) => obj.SetValue(EnableGlowProperty, value);

        private static void OnEnableGlowChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (d is Button button && (bool)e.NewValue)
            {
                button.MouseMove += Button_MouseMove;
                button.MouseLeave += Button_MouseLeave;
                button.Background = new SolidColorBrush(Color.FromRgb(37, 99, 235)); // 默认背景色（蓝色）
            }
        }

        private static void Button_MouseMove(object sender, MouseEventArgs e)
        {
            if (sender is Button button)
            {
                // 获取鼠标在按钮内部的相对位置
                Point pos = e.GetPosition(button);

                // 计算相对比例（0.0 到 1.0）
                double x = pos.X / button.ActualWidth;
                double y = pos.Y / button.ActualHeight;

                // 【核心修复】更精细的径向渐变
                var brush = new RadialGradientBrush
                {
                    Center = new Point(x, y),
                    GradientOrigin = new Point(x, y),
                    RadiusX = 0.2, // 把光晕范围缩小，别让它那么大
                    RadiusY = 0.2
                };

                // 【核心修复】降低白色的透明度，让光显得非常微弱，像反光
                brush.GradientStops.Add(new GradientStop(Color.FromArgb(0x3A, 0xFF, 0xFF, 0xFF), 0)); // 22%透明度的白
                brush.GradientStops.Add(new GradientStop(Color.FromArgb(0x00, 0xFF, 0xFF, 0xFF), 1));

                // 混合原本的蓝色，作为渐变底色
                brush.GradientStops.Add(new GradientStop(Color.FromRgb(37, 99, 235), 1));

                button.Background = brush;
            }
        }

        private static void Button_MouseLeave(object sender, MouseEventArgs e)
        {
            if (sender is Button button)
            {
                // 鼠标离开，恢复原本的纯色背景
                button.Background = new SolidColorBrush(Color.FromRgb(37, 99, 235));
            }
        }
    }
}
