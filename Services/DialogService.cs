using System.Collections.Generic;
using System.Linq;
using System.Windows;

namespace WpfJavaLauncher.Services
{
    public class DialogService : IDialogService
    {
        public void ShowInfo(string message, string title = "提示")
        {
            MessageBox.Show(message, title, MessageBoxButton.OK, MessageBoxImage.Information);
        }

        public void ShowError(string message, string title = "错误")
        {
            MessageBox.Show(message, title, MessageBoxButton.OK, MessageBoxImage.Error);
        }

        public bool Confirm(string message, string title = "确认")
        {
            return MessageBox.Show(message, title, MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;
        }

        public string? Select(string title, IEnumerable<string> options, bool useCombo = false)
        {
            return options?.FirstOrDefault();
        }
    }
}