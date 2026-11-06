using System;
using System.Collections.Concurrent;

namespace WpfJavaLauncher.Services
{
    /// <summary>
    /// 下载主机健康追踪器。
    /// 连续失败 3 次的源进入 45 秒冷却，冷却期间直接跳过，避免反复浪费时间。
    /// 任何一次成功立即清除该主机的冷却记录。
    /// </summary>
    public class DownloadHostHealthTracker
    {
        // 记录每个 Host 的失败次数和冷却结束时间
        private record HostState(int FailureCount, DateTime CooldownUntil);

        private readonly ConcurrentDictionary<string, HostState> _states = new();

        private const int MaxFailures = 3;
        private static readonly TimeSpan CooldownDuration = TimeSpan.FromSeconds(45);

        /// <summary>
        /// 检查主机是否可用（不在冷却中）。
        /// </summary>
        public bool IsHostAvailable(string host)
        {
            if (_states.TryGetValue(host, out var state))
            {
                if (state.CooldownUntil > DateTime.UtcNow)
                    return false; // 还在冷却中

                // 冷却已过，自动清除
                _states.TryRemove(host, out _);
            }
            return true;
        }

        /// <summary>
        /// 报告主机成功——直接洗白，清除冷却记录。
        /// </summary>
        public void ReportSuccess(string host)
        {
            _states.TryRemove(host, out _);
        }

        /// <summary>
        /// 报告主机失败——累加失败计数，达到阈值后触发冷却。
        /// </summary>
        public void ReportFailure(string host)
        {
            _states.AddOrUpdate(
                host,
                _ => new HostState(1, DateTime.UtcNow),
                (_, oldState) =>
                {
                    int newCount = oldState.FailureCount + 1;
                    if (newCount >= MaxFailures)
                    {
                        // 触发冷却：重置计数为 0，设置冷却结束时间
                        return new HostState(0, DateTime.UtcNow.Add(CooldownDuration));
                    }
                    return new HostState(newCount, DateTime.UtcNow);
                });
        }
    }
}
