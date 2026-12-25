using System.Windows;
using System.Windows.Media;
using WpfJavaLauncher.ViewModels;

namespace WpfJavaLauncher.Views
{
    public partial class SplashWindow : Window
    {
        public SplashViewModel ViewModel { get; }

        public SplashWindow()
        {
            InitializeComponent();
            ViewModel = new SplashViewModel();
            DataContext = ViewModel;
        }

        public SplashWindow(string title, string subTitle, string colorHex) : this()
        {
            ViewModel.SetTitle(title);
            ViewModel.SetSubTitle(subTitle);
            ViewModel.SetColor(colorHex);
        }

        public void SetTitle(string title) => ViewModel.SetTitle(title);
        public void SetSubTitle(string subTitle) => ViewModel.SetSubTitle(subTitle);
        public void SetProgress(double progress) => ViewModel.SetProgress(progress);
        public void SetColor(Brush brush) => ViewModel.SetColor(brush);
        public void SetColor(string colorHex) => ViewModel.SetColor(colorHex);
    }
}