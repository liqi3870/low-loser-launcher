using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace WpfJavaLauncher.Views
{
    public partial class FortuneView : UserControl
    {
        public FortuneView()
        {
            InitializeComponent();
            DrawBtn.Click += DrawBtn_Click;
            TestRpBtn.Click += TestRpBtn_Click;
        }

        private void DrawBtn_Click(object sender, RoutedEventArgs e)
        {
            var rand = new Random();
            int index = rand.Next(0, 8); // 0 到 7 的随机数

            // 定义一个签文池：标题，内容，颜色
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

            // 如果是周末，强制改成超吉
            if (DateTime.Now.DayOfWeek == DayOfWeek.Saturday || DateTime.Now.DayOfWeek == DayOfWeek.Sunday)
            {
                if (rand.Next(0, 2) == 0)
                {
                    FortuneTitleText.Text = "🎉 周末特供·大吉";
                    FortuneDescText.Text = "今天是周末！祝你把把超神，队友不坑，光影不崩。";
                    FortuneTitleText.Foreground = Brushes.Crimson;
                    return;
                }
            }

            var result = fortunes[index];
            FortuneTitleText.Text = result.Title;
            FortuneDescText.Text = result.Desc;
            FortuneTitleText.Foreground = result.Color;
        }

        private async void TestRpBtn_Click(object sender, RoutedEventArgs e)
        {
            TestRpBtn.IsEnabled = false;
            RpScoreText.Text = "?";
            RpDescText.Text = "正在连接量子服务器...";
            RpScoreText.Foreground = Brushes.Gray;
            RpProgress.Value = 0;

            // 模拟抽奖动画
            var rand = new Random();
            for (int i = 0; i < 15; i++)
            {
                RpProgress.Value = rand.Next(0, 100);
                RpDescText.Text = $"正在进行第 {i + 1} 次人品采样...";
                await Task.Delay(80); // 每次延迟 80 毫秒
            }

            // 最终得分（用当前时间的毫秒数做种子，保证每次都不一样）
            int finalScore = new Random(DateTime.Now.Millisecond).Next(1, 101);
            RpProgress.Value = finalScore;
            RpScoreText.Text = finalScore.ToString();

            // 根据分数给出评价
            if (finalScore <= 20)
            {
                RpScoreText.Foreground = Brushes.DarkRed;
                RpDescText.Text = "非酋降临！今天千万别去挖钻石，可能会被岩浆烧死。";
            }
            else if (finalScore <= 50)
            {
                RpScoreText.Foreground = Brushes.Orange;
                RpDescText.Text = "运气平平。适合在家种田，不要尝试任何危险动作。";
            }
            else if (finalScore <= 80)
            {
                RpScoreText.Foreground = Brushes.DodgerBlue;
                RpDescText.Text = "运气不错！今天打怪掉落概率似乎变高了。";
            }
            else if (finalScore <= 95)
            {
                RpScoreText.Foreground = Brushes.LimeGreen;
                RpDescText.Text = "欧皇附体！去附魔台来一发 30 级附魔吧！";
            }
            else
            {
                RpScoreText.Foreground = Brushes.Purple;
                RpDescText.Text = "🌟 究极无敌大欧皇！今天你就是全服最靓的仔，随便合成都出极品！";
            }

            TestRpBtn.IsEnabled = true;
        }
    }
}
