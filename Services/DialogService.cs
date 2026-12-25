using System.Collections.Generic;
using System.Linq;

namespace WpfJavaLauncher.Services
{
    public class DialogService : IDialogService
    {
        public void ShowInfo(string message, string title = "提示")
        {
            MacMessageBox.Show(message, title, System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Information);
        }

        public void ShowError(string message, string title = "错误")
        {
            MacMessageBox.Show(message, title, System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Error);
        }

        public bool Confirm(string message, string title = "确认")
        {
            return MacMessageBox.Confirm(message, title);
        }

        public string? Select(string title, IEnumerable<string> options, bool useCombo = false)
        {
            return options?.FirstOrDefault();
        }
    }
}