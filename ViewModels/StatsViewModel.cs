using System;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfJavaLauncher.Services;

namespace WpfJavaLauncher.ViewModels
{
    public partial class StatsViewModel : ViewModelBase
    {
        private readonly LauncherContext _ctx;
        private readonly IDialogService _dialogService;

        [ObservableProperty]
        private string statsText = "加载中...";

        [ObservableProperty]
        private string signInButtonText = "📅 每日签到";

        [ObservableProperty]
        private bool isSignInEnabled = true;

        [ObservableProperty]
        private Brush signInButtonBackground = Brushes.Orange;

        public StatsViewModel(LauncherContext ctx, IDialogService dialogService)
        {
            _ctx = ctx;
            _dialogService = dialogService;
            LoadStats();
        }

        public void LoadStats()
        {
            var stats = _ctx.UserStats;

            if (stats.LastSignInDate != DateTime.MinValue)
            {
                TimeSpan timeSinceLastSignIn = DateTime.Now.Date - stats.LastSignInDate.Date;
                if (timeSinceLastSignIn.TotalDays > 1)
                {
                    int lostDays = stats.ContinuousSignInDays;
                    stats.ContinuousSignInDays = 0;
                    _ctx.SaveStats();

                    if (lostDays > 0)
                    {
                        _dialogService.ShowError(
                            $"💔 你已断签 {(int)timeSinceLastSignIn.TotalDays - 1} 天！\n你的连续签到天数（{lostDays} 天）已惨遭清零。\n明天记得早点来！",
                            "断签惩罚");
                    }
                }
            }

            int daysSinceFirst = (DateTime.Now - stats.FirstLaunchDate).Days + 1;

            StatsText = $"首次使用：{stats.FirstLaunchDate:yyyy年MM月dd日} (已陪伴 {daysSinceFirst} 天)\n" +
                        $"启动游戏：{stats.LaunchCount} 次\n" +
                        $"累计时长：{(stats.TotalPlayTimeMin / 60)} 小时 {(stats.TotalPlayTimeMin % 60)} 分钟\n" +
                        $"连续签到：{stats.ContinuousSignInDays} 天 (最高记录: {stats.MaxSignInDays} 天)";

            if (stats.LastSignInDate.Date == DateTime.Now.Date)
            {
                SignInButtonText = "✅ 今日已签到";
                IsSignInEnabled = false;
                SignInButtonBackground = Brushes.Gray;
            }
            else
            {
                SignInButtonText = "📅 每日签到";
                IsSignInEnabled = true;
                SignInButtonBackground = Brushes.Orange;
            }
        }

        [RelayCommand]
        private void SignIn()
        {
            var stats = _ctx.UserStats;
            if (stats.LastSignInDate.Date == DateTime.Now.Date) return;

            stats.ContinuousSignInDays++;
            stats.LastSignInDate = DateTime.Now;

            if (stats.ContinuousSignInDays > stats.MaxSignInDays)
                stats.MaxSignInDays = stats.ContinuousSignInDays;

            _ctx.SaveStats();

            _dialogService.ShowInfo(
                $"签到成功！\n当前连续签到：{stats.ContinuousSignInDays} 天。\n明天记得再来哦！",
                "打卡");

            LoadStats();
        }
    }
}