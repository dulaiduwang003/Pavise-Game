namespace PaviseApp
{
    // 后台治理开着时 压到 Isolated 的普通后台再进资源 Job 收到同一组 3 个逻辑核并限磁盘
    internal static class BackgroundGovernancePolicy
    {
        // 每卷每秒 10 MiB
        internal const long IoBandwidth = 10L * 1024 * 1024;
        internal const int BackgroundLogicalProcessors = 3;
        // 逻辑核不超过 4 个时不收核 和 3.3.1.6 一样
        internal const int MinimumLogicalProcessors = 5;

        // 后台共用的 3 个逻辑核 只在处理器组 0 内选
        // 混合架构先取能效核 其余按编号从高到低 游戏渲染线程占用的核和后台不许用的核都避开 凑不满 3 个就不收核
        internal static ulong BackgroundCores(ulong all, ulong allowed, ulong efficiency, bool hybrid, bool multiGroup, ulong reserved)
        {
            if (multiGroup || CountBits(all) < MinimumLogicalProcessors) return 0;
            ulong candidates = all & allowed & ~reserved;
            ulong chosen = TakeHighest(hybrid ? candidates & efficiency : 0, BackgroundLogicalProcessors);
            chosen |= TakeHighest(candidates & ~chosen, BackgroundLogicalProcessors - CountBits(chosen));
            return CountBits(chosen) == BackgroundLogicalProcessors ? chosen : 0;
        }

        private static ulong TakeHighest(ulong mask, int count)
        {
            ulong chosen = 0;
            for (int bit = 63; bit >= 0 && count > 0; bit--)
            {
                ulong cpu = 1UL << bit;
                if ((mask & cpu) == 0) continue;
                chosen |= cpu;
                count--;
            }
            return chosen;
        }

        private static int CountBits(ulong mask)
        {
            int count = 0;
            for (; mask != 0; mask &= mask - 1) count++;
            return count;
        }
    }
}
