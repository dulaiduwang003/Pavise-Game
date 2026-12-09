using System;
using System.Collections.Generic;

namespace PaviseApp
{
    internal sealed partial class SuppressionCore
    {

        private bool ThrottleMatches(IntPtr h, SuppressionLevel level, uint[] originalCpuSets, ulong desiredAffinity, bool affinityOwned)
        {
            int ioPriority = DesiredIoPriority(level);
            int pagePriority = DesiredPagePriority(level);
            if (Native.QueryIoPriority(h) != ioPriority || Native.QueryPagePriority(h) != pagePriority)
            {
                return false;
            }
            int controlMask;
            int stateMask;
            if (Native.PowerThrottlingSupported && (!Native.TryQueryPowerThrottling(h, out controlMask, out stateMask) || !BackgroundEcoMatches(controlMask, stateMask)))
            {
                return false;
            }
            uint[] expected = originalCpuSets ?? new uint[0];
            if (!affinityOwned && !Native.CpuSetsMatch(h, expected))
            {
                return false;
            }
            if (!CpuTopology.MultiGroup && !affinityOwned && Native.QueryAffinity(h) != desiredAffinity)
            {
                return false;
            }
            return true;
        }

        internal static uint DesiredPriority(SuppressionLevel level, uint originalPriority)
        {
            uint result = ((originalPriority == 0 || originalPriority == uint.MaxValue) ? 32u : originalPriority);
            if (level >= SuppressionLevel.Restrained)
            {
                result = level >= SuppressionLevel.Isolated ? 64u : 16384u;
            }
            return result;
        }

        internal static int DesiredIoPriority(SuppressionLevel level)
        {
            if (level < SuppressionLevel.Isolated)
            {
                return 1;
            }
            return 0;
        }

        internal static int DesiredPagePriority(SuppressionLevel level)
        {
            if (level < SuppressionLevel.Isolated)
            {
                return 3;
            }
            return 1;
        }

        private ulong DesiredAffinityOf(Entry e)
        {
            return SuppressionAffinityPolicy.DesiredAffinity(e.Reasons, e.BackgroundRestorePending ? 0 : e.SqueezeAff, e.OrigAff, allMask);
        }

        // 后台治理不调低显卡优先级 旧日志里留下的显卡租约只走恢复
        private static bool GpuPolicyNeedsRelease(Entry entry)
        { return entry.GpuLease.PendingCheckpoint || entry.GpuLease.Phase != 'N' && entry.GpuLease.Phase != 'S'; }

        private static int PositiveMod(int value, int modulo)
        {
            int valueOffset = value % modulo;
            if (valueOffset >= 0)
            {
                return valueOffset;
            }
            return valueOffset + modulo;
        }

        private static bool SameCpuSets(uint[] a, uint[] b)
        {
            if (a == null || b == null || a.Length == 0 || a.Length != b.Length)
            {
                return false;
            }
            HashSet<uint> expectedSets = new HashSet<uint>(b);
            foreach (uint item in a)
            {
                if (!expectedSets.Contains(item))
                {
                    return false;
                }
            }
            return true;
        }

        private static void SetReasonLevel(Entry e, SuppressReason reason, SuppressionLevel level)
        {
            if ((reason & SuppressReason.Background) != 0)
            {
                e.BackgroundLevel = level;
            }
            e.Level = EffectiveLevel(e);
        }

        private static SuppressionLevel EffectiveLevel(Entry e)
        {
            return e.BackgroundLevel;
        }

    }
}
