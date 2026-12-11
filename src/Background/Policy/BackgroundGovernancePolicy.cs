namespace PaviseApp
{
    // Isolated 后台共用资源 Job 限额
    internal static class BackgroundGovernancePolicy
    {
        // 每卷每秒 10 MiB
        internal const long IoBandwidth = 10L * 1024 * 1024;
        internal const int BackgroundLogicalProcessors = 3;
        // 逻辑核不超过 4 个时不收核 和 3.3.1.6 一样
        internal const int MinimumLogicalProcessors = 5;

        // 避开游戏与渲染预留的整颗物理核 混合架构优先选编号靠后的能效核
        internal static ulong BackgroundCores(ulong all, ulong allowed, ulong efficiency, bool hybrid, bool multiGroup,
            ulong reserved, ulong game, ulong[] physical, out bool insufficientSafeCores)
        {
            insufficientSafeCores = false;
            if (multiGroup) return 0;
            ulong candidates = SuppressionAffinityPolicy.SafeBackgroundCores(all & allowed, game, reserved, physical);
            if (CountBits(candidates) < BackgroundLogicalProcessors)
            {
                insufficientSafeCores = true;
                return 0;
            }
            if (CountBits(all) < MinimumLogicalProcessors) return 0;
            ulong chosen = TakeHighest(hybrid ? candidates & efficiency : 0, BackgroundLogicalProcessors);
            return chosen | TakeHighest(candidates & ~chosen, BackgroundLogicalProcessors - CountBits(chosen));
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
