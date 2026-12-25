using System.Windows.Controls;
using WpfJavaLauncher.ViewModels;

namespace WpfJavaLauncher.Views
{
    public partial class FortuneView : UserControl
    {
        public FortuneView()
        {
            InitializeComponent();
            DataContext = new FortuneViewModel();
        }
    }
}