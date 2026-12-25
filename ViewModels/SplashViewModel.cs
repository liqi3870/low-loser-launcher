using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;

namespace WpfJavaLauncher.ViewModels
{
    public partial class SplashViewModel : ViewModelBase
    {
        [ObservableProperty]
        private string title = "Low Loser Launcher";

        [ObservableProperty]
        private string subTitle = "正在启动...";

        [ObservableProperty]
        private double progress;

        [ObservableProperty]
        private Brush progressBrush = Brushes.DeepSkyBlue;

        public void SetTitle(string value) => Title = value;
        public void SetSubTitle(string value) => SubTitle = value;
        public void SetProgress(double value) => Progress = value;
        public void SetColor(Brush brush) => ProgressBrush = brush;

        public void SetColor(string colorHex)
        {
            ProgressBrush = (Brush)new BrushConverter().ConvertFromString(colorHex)!;
        }
    }
}