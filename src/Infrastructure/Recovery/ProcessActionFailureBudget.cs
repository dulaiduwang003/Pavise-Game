using System;
using System.Collections.Generic;

namespace PaviseApp
{
    // 采样或写入失败与正常未命中分别计预算 缓存淘汰不能退还写入次数
    internal sealed class ProcessActionFailureBudget
    {
        private readonly object gate = new object();
        private readonly Dictionary<string, int> failures = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, long> retryAt = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        internal static Func<long> NowForTest;
        private static long Now() { return NowForTest != null ? NowForTest() : DateTime.UtcNow.Ticks; }
        // 用尽三次后按 30 秒 1 分钟 2 分钟 5 分钟退避 之后一直 5 分钟 采集恢复后仍能入场 开销有上限
        internal static TimeSpan Backoff(int failures)
        {
            int extra = Math.Max(0, failures - 3);
            return TimeSpan.FromSeconds(extra == 0 ? 30 : extra == 1 ? 60 : extra == 2 ? 120 : 300);
        }
        private static string Key(int pid, long birth, string path, string stage)
        { return pid + ":" + birth + "|" + path + "|" + stage; }
        internal bool Allowed(int pid, long birth, string path, string stage)
        {
            lock (gate)
            {
                string key = Key(pid, birth, path, stage); int count; long at;
                return !failures.TryGetValue(key, out count) || count < 3 || retryAt.TryGetValue(key, out at) && Now() >= at;
            }
        }
        internal int Failed(int pid, long birth, string path, string stage)
        {
            lock (gate)
            {
                string key = Key(pid, birth, path, stage); int count;
                failures.TryGetValue(key, out count);
                failures[key] = count = Math.Min(16, count + 1);
                if (count >= 3) retryAt[key] = Now() + Backoff(count).Ticks;
                return count;
            }
        }
        internal void Succeeded(int pid, long birth, string path, string stage)
        { lock (gate) { string key = Key(pid, birth, path, stage); failures.Remove(key); retryAt.Remove(key); } }
    }
}
