using System;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using WpfJavaLauncher.Services;
using WpfJavaLauncher.ViewModels;

namespace WpfJavaLauncher.Views
{
    public static class NativeMethods
    {
        [System.Runtime.InteropServices.DllImport("psapi.dll")]
        private static extern int EmptyWorkingSet(IntPtr hProcess);

        [System.Runtime.InteropServices.DllImport("kernel32.dll")]
        private static extern IntPtr OpenProcess(uint processAccess, bool bInheritHandle, int processId);

        [System.Runtime.InteropServices.DllImport("kernel32.dll")]
        private static extern bool CloseHandle(IntPtr hObject);

        private const uint PROCESS_ACCESS = 0x0400 | 0x0100;

        public static void EmptyAllWorkingSets()
        {
            var processes = System.Diagnostics.Process.GetProcesses();
            foreach (var p in processes)
            {
                try
                {
                    if (p.Id <= 4 || p.ProcessName.Contains("System") || p.ProcessName.Contains("Idle"))
                        continue;

                    IntPtr hProcess = OpenProcess(PROCESS_ACCESS, false, p.Id);
                    if (hProcess != IntPtr.Zero)
                    {
                        EmptyWorkingSet(hProcess);
                        CloseHandle(hProcess);
                    }
                }
                catch { }
            }
        }
    }

    public partial class SettingsView : UserControl
    {
        private readonly LauncherContext _ctx;
        public SettingsViewModel ViewModel { get; }

        public SettingsView(LauncherContext ctx)
        {
            _ctx = ctx;
            InitializeComponent();

            ViewModel = new SettingsViewModel(ctx, new DialogService());
            DataContext = ViewModel;

            ViewModel.PickBackgroundRequested += PickBackground;
            ViewModel.PickMusicRequested += PickMusic;
            ViewModel.ApplyMusicRequested += ApplyMusic;
        }

        private void PickBackground()
        {
            var dialog = new OpenFileDialog
            {
                Filter = "背景文件 (*.jpg;*.jpeg;*.png;*.gif;*.mp4;*.wmv)|*.jpg;*.jpeg;*.png;*.gif;*.mp4;*.wmv|所有文件 (*.*)|*.*",
                Title = "选择背景图片或视频"
            };

            if (dialog.ShowDialog() == true)
            {
                ViewModel.SetBackgroundPath(dialog.FileName);
            }
        }

        private void PickMusic()
        {
            var dialog = new OpenFileDialog
            {
                Filter = "音频文件 (*.mp3;*.wav)|*.mp3;*.wav",
                Title = "选择背景音乐"
            };

            if (dialog.ShowDialog() == true)
            {
                ViewModel.SetMusicPath(dialog.FileName);
            }
        }

        private void ApplyMusic()
        {
            if (Window.GetWindow(this) is MainWindow mw)
            {
                mw.PlayBackgroundMusic(_ctx.Settings.MusicPath, _ctx.Settings.EnableMusic);
            }
        }
    }
}