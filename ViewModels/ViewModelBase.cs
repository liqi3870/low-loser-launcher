using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;

namespace WpfJavaLauncher.ViewModels
{
    /// <summary>
    /// MVVM 基类：继承 CommunityToolkit 的 ObservableObject，
    /// 保留 Set / OnPropertyChanged / OnPropertiesChanged 兼容旧代码。
    /// </summary>
    public abstract class ViewModelBase : ObservableObject
    {
        /// <summary>
        /// 设置属性值，值变化时自动触发 PropertyChanged 通知。
        /// </summary>
        protected bool Set<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
        {
            return SetProperty(ref field, value, propertyName);
        }

        /// <summary>触发一组属性的通知（用于批量刷新）。</summary>
        protected void OnPropertiesChanged(params string[] propertyNames)
        {
            foreach (var name in propertyNames)
                OnPropertyChanged(name);
        }
    }

    /// <summary>
    /// 轻量级命令实现：把任意 Action / Func&lt;bool&gt; 包装成 ICommand，
    /// 供 XAML 里 Command="{Binding XXXCommand}" 绑定。
    /// 暂时保留，兼容现有 LaunchViewModel 等老代码。
    /// </summary>
    public class RelayCommand : ICommand
    {
        private readonly Action<object?> _execute;
        private readonly Func<object?, bool>? _canExecute;

        public RelayCommand(Action<object?> execute, Func<object?, bool>? canExecute = null)
        {
            _execute = execute ?? throw new ArgumentNullException(nameof(execute));
            _canExecute = canExecute;
        }

        public RelayCommand(Action execute, Func<bool>? canExecute = null)
            : this(_ => execute(), canExecute is null ? null : (_ => canExecute()))
        {
        }

        public event EventHandler? CanExecuteChanged;

        public bool CanExecute(object? parameter) => _canExecute?.Invoke(parameter) ?? true;

        public void Execute(object? parameter) => _execute(parameter);

        public void RaiseCanExecuteChanged() => CanExecuteChanged?.Invoke(this, EventArgs.Empty);
    }
}