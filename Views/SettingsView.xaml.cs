using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;

namespace WpfJavaLauncher.Views
{
    public partial class SettingsView : UserControl
    {
        private readonly LauncherContext _ctx;

        public SettingsView(LauncherContext ctx)
        {
            _ctx = ctx;
            InitializeComponent();

            BgPathBox.Text = _ctx.Settings.BackgroundImagePath;

            BrowseBtn.Click += BrowseBtn_Click;
            ClearBtn.Click += ClearBtn_Click;

            // 初始化动画设置
            SplashTitleBox.Text = _ctx.Settings.SplashText;
            SplashSubBox.Text = _ctx.Settings.SplashSubText;
            // 初始化动画时长滑动条
            double duration = _ctx.Settings.SplashDuration;
            if (duration < 0 || duration > 6) duration = 2.5; // 兜底限制在 0-6
            SplashDurationSlider.Value = duration;
            SplashDurationText.Text = $"{duration:0.0} 秒";

            // 拖动时实时更新文字
            SplashDurationSlider.ValueChanged += (s, e) =>
            {
                SplashDurationText.Text = $"{SplashDurationSlider.Value:0.0} 秒";
            };

            foreach (ComboBoxItem item in SplashColorCombo.Items)
            {
                if (item.Tag?.ToString() == _ctx.Settings.SplashColor)
                {
                    SplashColorCombo.SelectedItem = item;
                    break;
                }
            }

            SaveSplashBtn.Click += SaveSplashBtn_Click;

            // 初始化音乐设置
            MusicPathBox.Text = _ctx.Settings.MusicPath;
            EnableMusicCheck.IsChecked = _ctx.Settings.EnableMusic;

            BrowseMusicBtn.Click += BrowseMusicBtn_Click;
            EnableMusicCheck.Checked += EnableMusicCheck_Changed;
            EnableMusicCheck.Unchecked += EnableMusicCheck_Changed;
        }

        private void BrowseBtn_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFileDialog
            {
                Filter = "背景文件 (*.jpg;*.jpeg;*.png;*.gif;*.mp4;*.wmv)|*.jpg;*.jpeg;*.png;*.gif;*.mp4;*.wmv|所有文件 (*.*)|*.*",
                Title = "选择背景图片或视频"
            };

            if (dialog.ShowDialog() == true)
            {
                BgPathBox.Text = dialog.FileName;
                _ctx.Settings.BackgroundImagePath = dialog.FileName;
                _ctx.SaveSettings();
                _ctx.ApplyBackground();

                ShowSuccess();
            }
        }

        private void ClearBtn_Click(object sender, RoutedEventArgs e)
        {
            BgPathBox.Text = "";
            _ctx.Settings.BackgroundImagePath = "";
            _ctx.SaveSettings();
            _ctx.ApplyBackground();

            ShowSuccess();
        }

        private void ShowSuccess()
        {
            StatusText.Visibility = Visibility.Visible;
            var timer = new System.Windows.Threading.DispatcherTimer();
            timer.Interval = TimeSpan.FromSeconds(2);
            timer.Tick += (s, e) => { StatusText.Visibility = Visibility.Collapsed; timer.Stop(); };
            timer.Start();
        }

        private void SaveSplashBtn_Click(object sender, RoutedEventArgs e)
        {
            _ctx.Settings.SplashText = string.IsNullOrWhiteSpace(SplashTitleBox.Text) ? "LLL 启动器" : SplashTitleBox.Text.Trim();
            _ctx.Settings.SplashSubText = string.IsNullOrWhiteSpace(SplashSubBox.Text) ? "正在准备..." : SplashSubBox.Text.Trim();

            // 从滑动条读取数值，并限制在 0 - 6 秒
            _ctx.Settings.SplashDuration = SplashDurationSlider.Value;

            if (SplashColorCombo.SelectedItem is ComboBoxItem colorItem && colorItem.Tag is string color)
            {
                _ctx.Settings.SplashColor = color;
            }

            _ctx.SaveSettings();
            MacMessageBox.Show("动画设置已保存！下次启动生效。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        private void BrowseMusicBtn_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFileDialog
            {
                Filter = "音频文件 (*.mp3;*.wav)|*.mp3;*.wav",
                Title = "选择背景音乐"
            };

            if (dialog.ShowDialog() == true)
            {
                MusicPathBox.Text = dialog.FileName;
                _ctx.Settings.MusicPath = dialog.FileName;
                _ctx.SaveSettings();
                ApplyMusic();
            }
        }

        private void EnableMusicCheck_Changed(object sender, RoutedEventArgs e)
        {
            _ctx.Settings.EnableMusic = EnableMusicCheck.IsChecked == true;
            _ctx.SaveSettings();
            ApplyMusic();
        }

        // 让主窗口应用音乐设置
        private void ApplyMusic()
        {
            if (Window.GetWindow(this) is MainWindow mw)
            {
                mw.PlayBackgroundMusic(_ctx.Settings.MusicPath, _ctx.Settings.EnableMusic);
            }
        }

        // 主题色换肤
        private void ThemeColor_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is string colorHex)
            {
                try
                {
                    // 1. 把颜色转成 WPF 的 Color 对象
                    var color = (Color)ColorConverter.ConvertFromString(colorHex);
                    var newBrush = new SolidColorBrush(color);
                    newBrush.Freeze(); // 冻结资源，提升性能并防止跨线程报错

                    // 2. 【核心】强制覆盖 Application 的全局资源字典
                    Application.Current.Resources["ThemePrimary"] = newBrush;

                    // 3. 保存配置
                    _ctx.Settings.ThemeColor = colorHex;
                    _ctx.SaveSettings();

                    // 4. 日志提示（去启动页看看有没有打印这句）
                    _ctx.LogCallback($"[提示] 主题色已切换为：{colorHex}\r\n");
                }
                catch (Exception ex)
                {
                    MessageBox.Show($"换肤失败：{ex.Message}");
                }
            }
        }
    }
}
