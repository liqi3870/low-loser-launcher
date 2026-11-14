using System;
using System.Globalization;
using System.Windows.Data;
using System.Windows.Media.Imaging;

namespace WpfJavaLauncher.Converters
{
    /// <summary>
    /// URL → BitmapImage 转换器。
    /// 注意：本转换器只返回 null 作为占位，真正的图片加载由后台异步代码
    /// 通过 FindVisualChild 找到 "ModIcon" 控件后手动赋值 img.Source 完成。
    /// 这样避免了在 UI 线程同步发起网络请求导致的卡顿。
    /// </summary>
    public class UrlToImageConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            // 返回 null 占位，实际图片由后台下载后手动赋值
            return null!;
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            throw new NotImplementedException();
        }
    }
}
