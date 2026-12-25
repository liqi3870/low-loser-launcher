using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace WpfJavaLauncher.ViewModels
{
    public partial class FortuneViewModel : ViewModelBase
    {
        [ObservableProperty]
        private string fortuneTitleText = "?";

        [ObservableProperty]
        private string fortuneDescText = "点击下方按钮，测测今日运势";

        [ObservableProperty]
        private Brush fortuneTitleForeground = Brushes.DodgerBlue;

        [ObservableProperty]
        private string rpScoreText = "?";

        [ObservableProperty]
        private string rpDescText = "点击下方按钮，测试你的今日欧气";

        [ObservableProperty]
        private Brush rpScoreForeground = Brushes.LimeGreen;

        [ObservableProperty]
        private double rpProgress;

        [ObservableProperty]
        private bool isTestRpEnabled = true;

        [RelayCommand]
        private void DrawFortune()
        {
            var rand = new Random();
            int index = rand.Next(0, 8);

            var fortunes = new List<(string Title, string Desc, Brush Color)>
            {
                ("🌟 大吉", "今日欧气爆棚！建议立刻去开宝箱，或者去下界挖远古残骸，必出极品！", Brushes.Gold),
                ("✨ 中吉", "平稳的一天。适合建房子、种田。遇到苦力怕也能化险为夷。", Brushes.LimeGreen),
                ("🌿 小吉", "适合和群友联机。如果有人在游戏里找你要东西，给ta吧，会积攒人品。", Brushes.LightGreen),
                ("🌤 末吉", "有点小波折。建议今天不要挑战末影龙，可能会因为掉虚空而红温。", Brushes.Gray),
                ("⚠️ 凶", "不宜下矿。如果非要去，请带好不死图腾，并确保周围没有岩浆。", Brushes.OrangeRed),
                ("💀 大凶", "运气极差！建议直接关电脑睡觉。如果强行启动，可能会遇到「未找到前置 Mod」的报错。", Brushes.DarkRed),
                ("💻 程序员特供", "今天你的网络延迟会飙升至 999ms。建议单机游玩，或者重启路由器。", Brushes.DodgerBlue),
                ("🍟 摸鱼签", "宜摸鱼，忌卷。今天适合在启动器里把 Mod 下载好，然后去玩别的游戏。", Brushes.MediumPurple)
            };

            if (DateTime.Now.DayOfWeek == DayOfWeek.Saturday || DateTime.Now.DayOfWeek == DayOfWeek.Sunday)
            {
                if (rand.Next(0, 2) == 0)
                {
                    FortuneTitleText = "🎉 周末特供·大吉";
                    FortuneDescText = "今天是周末！祝你把把超神，队友不坑，光影不崩。";
                    FortuneTitleForeground = Brushes.Crimson;
                    return;
                }
            }

            var result = fortunes[index];
            FortuneTitleText = result.Title;
            FortuneDescText = result.Desc;
            FortuneTitleForeground = result.Color;
        }

        [RelayCommand]
        private async Task TestRpAsync()
        {
            IsTestRpEnabled = false;
            RpScoreText = "?";
            RpDescText = "正在连接量子服务器...";
            RpScoreForeground = Brushes.Gray;
            RpProgress = 0;

            var rand = new Random();
            for (int i = 0; i < 15; i++)
            {
                RpProgress = rand.Next(0, 100);
                RpDescText = $"正在进行第 {i + 1} 次人品采样...";
                await Task.Delay(80);
            }

            int finalScore = new Random(DateTime.Now.Millisecond).Next(1, 101);
            RpProgress = finalScore;
            RpScoreText = finalScore.ToString();

            if (finalScore <= 20)
            {
                RpScoreForeground = Brushes.DarkRed;
                RpDescText = "非酋降临！今天千万别去挖钻石，可能会被岩浆烧死。";
            }
            else if (finalScore <= 50)
            {
                RpScoreForeground = Brushes.Orange;
                RpDescText = "运气平平。适合在家种田，不要尝试任何危险动作。";
            }
            else if (finalScore <= 80)
            {
                RpScoreForeground = Brushes.DodgerBlue;
                RpDescText = "运气不错！今天打怪掉落概率似乎变高了。";
            }
            else if (finalScore <= 95)
            {
                RpScoreForeground = Brushes.LimeGreen;
                RpDescText = "欧皇附体！去附魔台来一发 30 级附魔吧！";
            }
            else
            {
                RpScoreForeground = Brushes.Purple;
                RpDescText = "🌟 究极无敌大欧皇！今天你就是全服最靓的仔，随便合成都出极品！";
            }

            IsTestRpEnabled = true;
        }
    }
}