using System;

namespace WpfJavaLauncher
{
    public class StatsConfig
    {
        public int LaunchCount { get; set; } = 0;
        public long TotalPlayTimeMin { get; set; } = 0;
        public DateTime FirstLaunchDate { get; set; } = DateTime.Now;
        public DateTime LastPlayTime { get; set; } = DateTime.MinValue;

        public DateTime LastSignInDate { get; set; } = DateTime.MinValue;
        public int ContinuousSignInDays { get; set; } = 0;
        public int MaxSignInDays { get; set; } = 0;
    }
}
