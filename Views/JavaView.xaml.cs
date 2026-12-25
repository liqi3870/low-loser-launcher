using System.Windows.Controls;
using WpfJavaLauncher.Services;
using WpfJavaLauncher.ViewModels;

namespace WpfJavaLauncher.Views
{
    public partial class JavaView : UserControl
    {
        public JavaView(LauncherContext ctx)
        {
            InitializeComponent();
            DataContext = new JavaViewModel(ctx, new DialogService());
        }
    }
}