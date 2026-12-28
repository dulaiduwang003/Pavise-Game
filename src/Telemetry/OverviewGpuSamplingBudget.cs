using System;
using System.Diagnostics;

namespace PaviseApp
{
    // 概况读者共用重试状态，调用方持有 Sync。
    internal sealed class OverviewGpuSamplingBudget
    {
        private const int FailureLimit = 3;
        private const int BackoffSeconds = 30;
        private const int TransientLogInterval = 30000;

        internal static readonly OverviewGpuSamplingBudget Shared = new OverviewGpuSamplingBudget(
            delegate { return PerformanceTuning.RecoveryCycleSerial; },
            delegate { return Stopwatch.GetTimestamp() * (1000.0 / Stopwatch.Frequency); }, Logger.Info);

        internal readonly object Sync = new object();
        private readonly Func<long> readCycle;
        private readonly Func<double> clockMilliseconds;
        private readonly Action<string> log;
        private long cycle = -1;
        private int consecutiveFailures;
        private double nextAttempt;
        private double nextTransientLog;

        private bool InBackoff { get { return consecutiveFailures >= FailureLimit; } }
        internal double? LastKnownPercent { get; private set; }
        internal string LastError { get; private set; }

        internal OverviewGpuSamplingBudget(Func<long> readCycle, Func<double> clockMilliseconds, Action<string> log)
        { this.readCycle = readCycle; this.clockMilliseconds = clockMilliseconds; this.log = log; }

        internal bool CanSample()
        {
            long current = readCycle();
            if (current > cycle)
            {
                cycle = current;
                ResetFailures();
                nextTransientLog = 0;
            }
            if (clockMilliseconds() < nextAttempt) return false;
            if (InBackoff) consecutiveFailures = 0;
            return true;
        }

        internal void Succeeded(double value)
        {
            ResetFailures();
            LastKnownPercent = value;
        }

        internal void Failed(string stage, string error, bool deterministic)
        {
            double now = clockMilliseconds();
            string detail = stage + " " + error;
            if (!deterministic)
            {
                ResetFailures();
                LastError = detail;
                if (now >= nextTransientLog)
                {
                    nextTransientLog = now + TransientLogInterval;
                    if (log != null) log(Logger.Format("概览 GPU 占用暂不可用，阶段={0} 错误={1}，下次采样重试",
                        "Overview GPU usage temporarily unavailable, phase={0} error={1}, retrying on the next sample", stage, error));
                }
                return;
            }

            consecutiveFailures = LastError == detail ? consecutiveFailures + 1 : 1;
            LastError = detail;
            nextAttempt = now + (InBackoff ? BackoffSeconds * 1000 : consecutiveFailures == 1 ? 2000 : 4000);
            if (log != null) log(InBackoff
                ? Logger.Format("概览 GPU 占用连续读取失败，阶段={0} 错误={1} 次数={2}/{3}，暂停 {4} 秒后自动重试",
                    "Overview GPU usage repeatedly failed, phase={0} error={1} failures={2}/{3}, retrying after a {4}-second pause",
                    stage, error, consecutiveFailures, FailureLimit, BackoffSeconds)
                : Logger.Format("概览 GPU 占用读取失败，阶段={0} 错误={1} 次数={2}/{3}，等待后续采样重试",
                    "Overview GPU usage read failed, phase={0} error={1} failures={2}/{3}, waiting for a later sampling retry",
                    stage, error, consecutiveFailures, FailureLimit));
        }

        internal void ResetFailures()
        {
            consecutiveFailures = 0;
            nextAttempt = 0;
            LastError = null;
        }
    }
}
