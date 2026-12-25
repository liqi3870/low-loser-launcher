using System.Windows.Controls;
using WpfJavaLauncher.Services;
using WpfJavaLauncher.ViewModels;

namespace WpfJavaLauncher.Views
{
    public partial class StatsView : UserControl
    {
        public StatsView(LauncherContext ctx)
        {
            InitializeComponent();
            DataContext = new StatsViewModel(ctx, new DialogService());
        }
    }
}