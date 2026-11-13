using System;
using System.Windows;
using System.Windows.Threading;

namespace WpfJavaLauncher;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // 捕获 UI 线程异常
        this.DispatcherUnhandledException += (s, args) =>
        {
            MacMessageBox.Show($"程序发生错误：\n{args.Exception.Message}\n\n堆栈：\n{args.Exception.StackTrace}", "崩溃了", MessageBoxButton.OK, MessageBoxImage.Error);
            args.Handled = true; // 阻止程序直接闪退，保持运行
        };

        // 捕获后台线程异常
        AppDomain.CurrentDomain.UnhandledException += (s, args) =>
        {
            var ex = args.ExceptionObject as Exception;
            MacMessageBox.Show($"后台发生致命错误：\n{ex?.Message}", "崩溃了", MessageBoxButton.OK, MessageBoxImage.Error);
        };
    }
}
