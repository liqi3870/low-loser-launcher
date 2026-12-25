using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace WpfJavaLauncher.ViewModels
{
    public partial class MacDialogViewModel : ViewModelBase
    {
        [ObservableProperty]
        private string title = "提示";

        [ObservableProperty]
        private string message = "";

        [ObservableProperty]
        private Visibility cancelVisibility = Visibility.Collapsed;

        [ObservableProperty]
        private Visibility selectionListVisibility = Visibility.Collapsed;

        [ObservableProperty]
        private Visibility selectionComboVisibility = Visibility.Collapsed;

        [ObservableProperty]
        private ObservableCollection<string> options = new();

        [ObservableProperty]
        private string? selectedOption;

        [ObservableProperty]
        private int selectedIndex;

        public event Action? OkRequested;
        public event Action? CancelRequested;

        [RelayCommand]
        private void Ok() => OkRequested?.Invoke();

        [RelayCommand]
        private void Cancel() => CancelRequested?.Invoke();

        public void Configure(string title, string message, bool isConfirm = false,
            List<string>? options = null, bool useListBox = false)
        {
            Title = title;
            Message = message;
            CancelVisibility = isConfirm ? Visibility.Visible : Visibility.Collapsed;

            var list = options ?? new List<string>();
            Options = new ObservableCollection<string>(list);

            if (list.Count > 0)
            {
                SelectionListVisibility = useListBox ? Visibility.Visible : Visibility.Collapsed;
                SelectionComboVisibility = useListBox ? Visibility.Collapsed : Visibility.Visible;
                SelectedIndex = 0;
                SelectedOption = list.FirstOrDefault();
            }
            else
            {
                SelectionListVisibility = Visibility.Collapsed;
                SelectionComboVisibility = Visibility.Collapsed;
            }
        }
    }
}