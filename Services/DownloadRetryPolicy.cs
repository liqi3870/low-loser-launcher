using System;

namespace WpfJavaLauncher.Services
{
    /// <summary>
    /// 下载失败原因分类。区分"可以重试当前源"和"必须换源"的失败类型。
    /// </summary>
    public enum DownloadFailureReason
    {
        NetworkError,       // 网络波动，重试当前源
        Timeout,            // 超时，重试当前源
        NotFound,           // 404，直接换源
        ServerError,        // 5xx，换源
        Unknown             // 其他（如 SHA1 校验失败），换源
    }

    /// <summary>
    /// 下载尝试异常：携带失败原因，供重试逻辑判断是重试当前源还是切换源。
    /// </summary>
    public class DownloadAttemptException : Exception
    {
        public DownloadFailureReason Reason { get; }

        /// <summary>
        /// 是否需要重试当前源。网络错误和超时可以重试；404、5xx、校验失败应直接换源。
        /// </summary>
        public bool ShouldRetryCurrentSource =>
            Reason == DownloadFailureReason.NetworkError || Reason == DownloadFailureReason.Timeout;

        public DownloadAttemptException(DownloadFailureReason reason, string message, Exception? inner = null)
            : base(message, inner)
        {
            Reason = reason;
        }
    }
}
