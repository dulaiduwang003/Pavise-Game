namespace PaviseApp
{
    // 普通后台的各个进程独立持有 Job，可分别解除并恢复。
    internal static class BackgroundGovernancePolicy
    {
        // 每卷每秒 10 MiB
        internal const long IoBandwidth = 10L * 1024 * 1024;
        internal const int BackgroundLogicalProcessors = 3;
        // 逻辑核不超过 4 个时不收核 和 3.3.1.6 一样
        internal const int MinimumLogicalProcessors = 5;
        internal const int UnrestrictedLogicalProcessors = 12;

        // 先避开整颗物理核。只有原选核会与游戏共用 L2 时才尝试换簇。
        internal static ulong BackgroundCores(ulong all, ulong allowed, ulong efficiency, bool hybrid, bool multiGroup,
            ulong reserved, ulong game, ulong[] physical, out bool diskOnly,
            System.Collections.Generic.IList<ulong> efficiencyL2 = null, ulong fallback = 0, bool handheld = false)
        {
            diskOnly = false;
            if (multiGroup) return 0;
            int logical = CountBits(all);
            if (!hybrid && (game | reserved) == 0 && logical >= MinimumLogicalProcessors
                && (handheld || logical <= UnrestrictedLogicalProcessors))
            {
                diskOnly = true;
                return 0;
            }
            ulong candidates = SuppressionAffinityPolicy.SafeBackgroundCores(all & allowed, game, reserved, physical);
            if (CountBits(candidates) < BackgroundLogicalProcessors)
            {
                ulong spare = fallback == 0 ? 0
                    : SuppressionAffinityPolicy.SafeBackgroundCores(all & fallback, game | reserved, 0, physical) & ~candidates;
                if (CountBits(candidates | spare) < BackgroundLogicalProcessors)
                {
                    diskOnly = true;
                    return 0;
                }
                if (CountBits(all) < MinimumLogicalProcessors) return 0;
                ulong filled = candidates;
                filled |= TakeHighest(hybrid ? spare & efficiency : 0, BackgroundLogicalProcessors - CountBits(filled));
                return filled | TakeHighest(spare & ~filled, BackgroundLogicalProcessors - CountBits(filled));
            }
            if (CountBits(all) < MinimumLogicalProcessors) return 0;
            ulong chosen = TakeHighest(hybrid ? candidates & efficiency : 0, BackgroundLogicalProcessors);
            ulong protectedE = (game | reserved) & efficiency;
            if (protectedE != 0 && efficiencyL2 != null && CountBits(chosen) == BackgroundLogicalProcessors)
            {
                ulong best = 0;
                bool shares = false;
                for (int i = 0; i < efficiencyL2.Count; i++)
                {
                    ulong group = efficiencyL2[i];
                    if ((group & protectedE) != 0)
                    {
                        if ((group & chosen) != 0) shares = true;
                        continue;
                    }
                    ulong available = group & candidates & efficiency;
                    if (available > best && CountBits(available) >= BackgroundLogicalProcessors)
                        best = available;
                }
                if (shares && best != 0) return TakeHighest(best, BackgroundLogicalProcessors);
            }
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
