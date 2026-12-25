using System.Collections.Generic;
namespace WpfJavaLauncher.Services
{
    public interface IDialogService
    {
        void ShowInfo(string message, string title = "提示");
        void ShowError(string message, string title = "错误");
        bool Confirm(string message, string title = "确认");
        string? Select(string title, IEnumerable<string> options, bool useCombo = false);
    }
}