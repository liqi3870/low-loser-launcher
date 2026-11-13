using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace WpfJavaLauncher.Views
{
    public partial class StatsView : UserControl
    {
        private readonly LauncherContext _ctx;

        public StatsView(LauncherContext ctx)
        {
            _ctx = ctx;
            InitializeComponent();

            SignInBtn.Click += SignInBtn_Click;
            LoadStatsUI();
        }

        private void LoadStatsUI()
        {
            var stats = _ctx.UserStats;

            // 【核心逻辑】检查是否断签
            if (stats.LastSignInDate != DateTime.MinValue)
            {
                TimeSpan timeSinceLastSignIn = DateTime.Now.Date - stats.LastSignInDate.Date;

                if (timeSinceLastSignIn.TotalDays > 1)
                {
                    int lostDays = stats.ContinuousSignInDays;
                    stats.ContinuousSignInDays = 0; // 无情清零！
                    _ctx.SaveStats();

                    if (lostDays > 0)
                    {
                        MacMessageBox.Show($"💔 你已断签 {(int)timeSinceLastSignIn.TotalDays - 1} 天！\n你的连续签到天数（{lostDays} 天）已惨遭清零。\n明天记得早点来！",
                            "断签惩罚", MessageBoxButton.OK, MessageBoxImage.Error);
                    }
                }
            }

            int daysSinceFirst = (DateTime.Now - stats.FirstLaunchDate).Days + 1;

            StatsText.Text = $"首次使用：{stats.FirstLaunchDate:yyyy年MM月dd日} (已陪伴 {daysSinceFirst} 天)\n" +
                             $"启动游戏：{stats.LaunchCount} 次\n" +
                             $"累计时长：{(stats.TotalPlayTimeMin / 60)} 小时 {(stats.TotalPlayTimeMin % 60)} 分钟\n" +
                             $"连续签到：{stats.ContinuousSignInDays} 天 (最高记录: {stats.MaxSignInDays} 天)";

            if (stats.LastSignInDate.Date == DateTime.Now.Date)
            {
                SignInBtn.Content = "✅ 今日已签到";
                SignInBtn.IsEnabled = false;
                SignInBtn.Background = Brushes.Gray;
            }
            else
            {
                SignInBtn.Content = "📅 每日签到";
                SignInBtn.IsEnabled = true;
                SignInBtn.Background = Brushes.Orange;
            }
        }

        private void SignInBtn_Click(object sender, RoutedEventArgs e)
        {
            var stats = _ctx.UserStats;
            if (stats.LastSignInDate.Date == DateTime.Now.Date) return;

            stats.ContinuousSignInDays++;
            stats.LastSignInDate = DateTime.Now;

            if (stats.ContinuousSignInDays > stats.MaxSignInDays)
            {
                stats.MaxSignInDays = stats.ContinuousSignInDays;
            }

            _ctx.SaveStats();

            MacMessageBox.Show($"签到成功！\n当前连续签到：{stats.ContinuousSignInDays} 天。\n明天记得再来哦！",
                "打卡", MessageBoxButton.OK, MessageBoxImage.Information);

            LoadStatsUI();
        }
    }
}
