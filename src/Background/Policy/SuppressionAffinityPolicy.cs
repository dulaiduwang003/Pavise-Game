namespace PaviseApp
{
    internal static class SuppressionAffinityPolicy
    {
        // 避开游戏和渲染占用的整颗物理核
        internal static ulong SafeBackgroundCores(ulong allowed, ulong gameScope, ulong reserved, ulong[] physicalCores)
        {
            ulong excluded = gameScope | reserved;
            if (excluded == 0) return allowed;
            if (physicalCores == null) return 0;
            ulong covered = 0;
            foreach (ulong core in physicalCores)
            {
                covered |= core;
                if ((core & excluded) != 0) allowed &= ~core;
            }
            return (excluded & ~covered) == 0 ? allowed & covered : 0;
        }

        public static ulong SqueezeTarget(ulong squeezeMask, ulong originalAffinity, uint[] originalCpuSets, ulong allMask, bool multiGroup)
        {
            if (multiGroup || squeezeMask == 0 || allMask == 0)
            {
                return 0uL;
            }
            if ((squeezeMask & allMask) != squeezeMask)
            {
                return 0uL;
            }
            if (originalCpuSets != null && originalCpuSets.Length > 0)
            {
                return 0uL;
            }
            ulong originalAffinitySnapshot = ((originalAffinity != 0) ? originalAffinity : allMask);
            if ((squeezeMask & originalAffinitySnapshot) != squeezeMask || squeezeMask == originalAffinitySnapshot)
            {
                return 0uL;
            }
            return squeezeMask;
        }

        public static ulong DesiredAffinity(SuppressReason reasons, ulong squeezeAffinity, ulong originalAffinity, ulong allMask)
        {
            ulong result = ((originalAffinity != 0) ? originalAffinity : allMask);
            if (squeezeAffinity == 0)
            {
                return result;
            }
            if ((reasons & SuppressReason.Background) == 0)
            {
                return result;
            }
            return squeezeAffinity;
        }
    }
}
