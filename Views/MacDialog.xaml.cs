using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using WpfJavaLauncher.ViewModels;

namespace WpfJavaLauncher
{
    public partial class MacDialog : Window
    {
        public bool Result { get; private set; } = false;

        public string SelectedValue { get; private set; } = "";

        public Action? OnOk { get; set; }

        public MacDialogViewModel ViewModel { get; }

        public MacDialog(string title, string message, bool isConfirm = false, List<string>? options = null, bool useListBox = false)
        {
            InitializeComponent();

            ViewModel = new MacDialogViewModel();
            DataContext = ViewModel;

            ViewModel.OkRequested += OnViewModelOk;
            ViewModel.CancelRequested += OnViewModelCancel;

            ViewModel.Configure(title, message, isConfirm, options, useListBox);

            this.KeyDown += (s, e) => { if (e.Key == Key.Escape) { Result = false; CloseSafe(); } };

            this.WindowStartupLocation = WindowStartupLocation.CenterOwner;
            this.Loaded += (s, e) =>
            {
                this.Opacity = 0;

                if (RootGrid.RenderTransform is ScaleTransform scale)
                {
                    scale.ScaleX = 0.9;
                    scale.ScaleY = 0.9;

                    var fadeIn = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(200));
                    this.BeginAnimation(Window.OpacityProperty, fadeIn);

                    var zoomIn = new DoubleAnimation(0.9, 1.0, TimeSpan.FromMilliseconds(200))
                    {
                        EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
                    };
                    scale.BeginAnimation(ScaleTransform.ScaleXProperty, zoomIn);
                    scale.BeginAnimation(ScaleTransform.ScaleYProperty, zoomIn);
                }
            };
        }

        private void OnViewModelOk()
        {
            Result = true;
            SelectedValue = ViewModel.SelectedOption ?? "";
            OnOk?.Invoke();
            CloseSafe();
        }

        private void OnViewModelCancel()
        {
            Result = false;
            CloseSafe();
        }

        private void CloseSafe()
        {
            this.Visibility = Visibility.Collapsed;
            var owner = this.Owner;
            if (owner != null)
            {
                owner.Activate();
            }
            this.Close();
        }

        private void DragWindow(object sender, MouseButtonEventArgs e)
        {
            if (e.LeftButton == MouseButtonState.Pressed)
            {
                this.DragMove();
            }
        }
    }

    public static class MacMessageBox
    {
        public static void Show(string message, string title = "提示")
        {
            var window = new MacDialog(title, message, false);
            if (Application.Current?.MainWindow is { IsVisible: true } mw)
                window.Owner = mw;
            window.ShowDialog();
        }

        public static void Show(string message, string title, MessageBoxButton button, MessageBoxImage image)
            => Show(message, title);

        public static void Show(string message)
            => Show(message, "提示");

        public static bool Confirm(string message, string title = "确认")
        {
            var window = new MacDialog(title, message, true);
            if (Application.Current?.MainWindow != null) window.Owner = Application.Current.MainWindow;
            window.ShowDialog();
            return window.Result;
        }

        public static MacDialog ShowCustom(string title, FrameworkElement content, Action? onOk = null)
        {
            var dlg = new MacDialog(title, "", false);
            dlg.OnOk = onOk;

            dlg.ViewModel.Message = "";
            dlg.ViewModel.SelectionComboVisibility = Visibility.Collapsed;
            dlg.MessageText.Visibility = Visibility.Collapsed;
            dlg.SelectionCombo.Visibility = Visibility.Collapsed;
            dlg.ContentPanel.Children.Add(content);

            if (Application.Current?.MainWindow is { IsVisible: true } mw)
                dlg.Owner = mw;
            dlg.ShowDialog();
            return dlg;
        }
    }
}