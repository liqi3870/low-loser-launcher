using System;
using System.Windows;
using System.Windows.Threading;
using System.Windows.Media;

namespace WpfJavaLauncher;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // 读取主题颜色（直接读 settings.json，避免创建完整 LauncherContext）
        try
        {
            string path = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(Environment.ProcessPath)!, "setting", "settings.json");
            if (System.IO.File.Exists(path))
            {
                var settings = System.Text.Json.JsonSerializer.Deserialize<AppSettings>(System.IO.File.ReadAllText(path));
                if (settings != null && !string.IsNullOrEmpty(settings.ThemeColor))
                {
                    var color = (Color)ColorConverter.ConvertFromString(settings.ThemeColor);
                    Application.Current.Resources["ThemePrimary"] = new SolidColorBrush(color);
                }
            }
        }
        catch { }

        // 捕获 UI 线程异常：先落盘完整堆栈，再安全弹窗
        this.DispatcherUnhandledException += (s, args) =>
        {
            try
            {
                string logPath = System.IO.Path.Combine(AppContext.BaseDirectory, "crash_ui.log");
                System.IO.File.WriteAllText(logPath, $"[{DateTime.Now}] UI 线程异常\n{args.Exception}\n");
            }
            catch { }
            try
            {
                MacMessageBox.Show($"程序发生错误：\n{args.Exception.Message}\n\n堆栈：\n{args.Exception.StackTrace}", "崩溃了", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            catch { }
            args.Handled = true; // 阻止程序直接闪退，保持运行
        };

        // 捕获后台线程异常
        AppDomain.CurrentDomain.UnhandledException += (s, args) =>
        {
            var ex = args.ExceptionObject as Exception;
            try
            {
                string logPath = System.IO.Path.Combine(AppContext.BaseDirectory, "crash_bg.log");
                System.IO.File.WriteAllText(logPath, $"[{DateTime.Now}] 后台异常\n{ex}\n");
            }
            catch { }
            try
            {
                MacMessageBox.Show($"后台发生致命错误：\n{ex?.Message}", "崩溃了", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            catch { }
        };
    }
}
