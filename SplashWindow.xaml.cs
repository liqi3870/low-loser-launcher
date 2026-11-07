using System.Windows;
using System.Windows.Media;

namespace WpfJavaLauncher
{
    public partial class SplashWindow : Window
    {
        public SplashWindow(string title, string subTitle, string colorHex)
        {
            InitializeComponent();

            MainTitleText.Text = title;
            SubTitleText.Text = subTitle;

            try
            {
                // 动态设置进度条颜色
                SplashProgress.Foreground = (SolidColorBrush)new BrushConverter().ConvertFromString(colorHex)!;
            }
            catch { }
        }
    }
}
