using System;
using System.Collections.Generic;

namespace PaviseApp
{
    // 只从完整 Windows 快照发布拓扑 不根据型号或 SMT 猜测核心类型
    internal sealed class CpuTopologyEvidence
    {
        internal bool Valid, MultiGroup;
        internal string Reason = "unavailable";
        internal ulong LogicalMask;
        internal ulong[] CoreMasks = new ulong[0];
        private ulong[] dataL2 = new ulong[0];
        internal int[] Classes;

        // 核心类别经 CPU Sets 交叉核验后才提取 E 核的共享 L2。
        // 同一物理核的 SMT 线程不能当作多个 E 核。缓存证据缺失不影响原有核心识别。
        internal ulong[] EfficiencyL2Groups(ulong efficiency)
        {
            if (!Valid || MultiGroup || efficiency == 0 || (efficiency & ~LogicalMask) != 0)
                return new ulong[0];
            foreach (ulong core in CoreMasks)
                if ((core & efficiency) != 0 && (core & (core - 1)) != 0) return new ulong[0];

            ulong covered = 0;
            var groups = new List<ulong>();
            foreach (ulong mask in dataL2)
            {
                if ((mask & efficiency) == 0) continue;
                if ((mask & ~efficiency) != 0 || (mask & covered) != 0) return new ulong[0];
                covered |= mask;
                groups.Add(mask);
            }
            return covered == efficiency ? groups.ToArray() : new ulong[0];
        }

        private static int[] UnknownClasses()
        {
            int[] values = new int[64];
            for (int i = 0; i < values.Length; i++) values[i] = -1;
            return values;
        }

        private static CpuTopologyEvidence Invalid(string reason, bool multiGroup)
        {
            return new CpuTopologyEvidence { Reason = reason, MultiGroup = multiGroup };
        }

        internal static CpuTopologyEvidence FromTopology(byte[] bytes)
        {
            if (bytes == null || bytes.Length == 0) return Invalid("topology-unavailable", false);
            List<ulong> cores = new List<ulong>();
            var l2 = new List<ulong>();
            bool cacheValid = true;
            int[] classes = UnknownClasses();
            ulong union = 0, active = 0;
            bool groupsSeen = false, multi = false;
            for (int at = 0; at < bytes.Length; )
            {
                if (bytes.Length - at < 8) return Invalid("truncated-topology", multi);
                int type = BitConverter.ToInt32(bytes, at);
                uint sizeValue = BitConverter.ToUInt32(bytes, at + 4);
                if (sizeValue < 8 || sizeValue > bytes.Length - at) return Invalid("invalid-topology-record", multi);
                int size = (int)sizeValue;
                if (type == 0)
                {
                    if (size < 48 || BitConverter.ToUInt16(bytes, at + 30) != 1)
                        return Invalid("invalid-core-record", multi);
                    ushort group = BitConverter.ToUInt16(bytes, at + 40);
                    ulong mask = BitConverter.ToUInt64(bytes, at + 32);
                    if (mask == 0) return Invalid("empty-core", multi);
                    if (group != 0) multi = true;
                    else
                    {
                        if ((mask & union) != 0) return Invalid("overlapping-cores", multi);
                        union |= mask;
                        cores.Add(mask);
                        for (int logical = 0; logical < 64; logical++)
                            if ((mask & (1UL << logical)) != 0) classes[logical] = bytes[at + 9];
                    }
                }
                else if (type == 2)
                {
                    // x64 CACHE_RELATIONSHIP。旧版的单组记录在 GroupCount 处为零。
                    if (size < 9) cacheValid = false;
                    else if (bytes[at + 8] == 2)
                    {
                        if (size < 56 || BitConverter.ToUInt16(bytes, at + 38) > 1
                            || BitConverter.ToUInt16(bytes, at + 48) != 0)
                            cacheValid = false;
                        else
                        {
                            int kind = BitConverter.ToInt32(bytes, at + 16);
                            if (kind == 0 || kind == 2) // Unified 或 Data，忽略指令缓存
                            {
                                ulong mask = BitConverter.ToUInt64(bytes, at + 40);
                                if (mask == 0 || BitConverter.ToUInt32(bytes, at + 12) == 0) cacheValid = false;
                                else l2.Add(mask);
                            }
                        }
                    }
                }
                else if (type == 4)
                {
                    if (groupsSeen || size < 80) return Invalid("invalid-processor-groups", multi);
                    groupsSeen = true;
                    int count = BitConverter.ToUInt16(bytes, at + 10);
                    int maximum = BitConverter.ToUInt16(bytes, at + 8);
                    if (count < 1 || count > maximum || count > (size - 32) / 48)
                        return Invalid("invalid-group-count", multi);
                    if (count > 1) multi = true;
                    for (int group = 0; group < count; group++)
                    {
                        int offset = at + 32 + group * 48;
                        ulong mask = BitConverter.ToUInt64(bytes, offset + 40);
                        int bits = 0;
                        for (ulong remaining = mask; remaining != 0; remaining &= remaining - 1) bits++;
                        if (bits == 0 || bits != bytes[offset + 1] || bits > bytes[offset] || bytes[offset] > 64)
                            return Invalid("invalid-active-mask", multi);
                        if (group == 0) active = mask;
                    }
                }
                at += size;
            }
            if (multi) return Invalid("multiple-processor-groups", true);
            if (!groupsSeen || active == 0 || union != active) return Invalid("incomplete-core-coverage", false);
            return new CpuTopologyEvidence { Valid = true, Reason = "ok", LogicalMask = union, CoreMasks = cores.ToArray(),
                Classes = classes, dataL2 = cacheValid ? l2.ToArray() : new ulong[0] };
        }

        internal static CpuTopologyEvidence FromCpuSets(byte[] bytes)
        {
            if (bytes == null || bytes.Length == 0) return Invalid("cpu-sets-unavailable", false);
            Dictionary<byte, ulong> masks = new Dictionary<byte, ulong>();
            HashSet<uint> ids = new HashSet<uint>();
            HashSet<int> processors = new HashSet<int>();
            int[] classes = UnknownClasses();
            ulong union = 0;
            bool multi = false;
            for (int at = 0; at < bytes.Length; )
            {
                if (bytes.Length - at < 8) return Invalid("truncated-cpu-sets", multi);
                uint sizeValue = BitConverter.ToUInt32(bytes, at);
                if (sizeValue < 8 || sizeValue > bytes.Length - at) return Invalid("invalid-cpu-set-record", multi);
                int size = (int)sizeValue;
                if (BitConverter.ToInt32(bytes, at + 4) == 0)
                {
                    if (size < 32 || bytes[at + 14] >= 64) return Invalid("invalid-cpu-set", multi);
                    ushort group = BitConverter.ToUInt16(bytes, at + 12);
                    int logical = bytes[at + 14];
                    if (!ids.Add(BitConverter.ToUInt32(bytes, at + 8)) || !processors.Add(group * 64 + logical))
                        return Invalid("duplicate-cpu-set", multi);
                    if (group != 0) multi = true;
                    else
                    {
                        byte core = bytes[at + 15];
                        ulong mask;
                        masks.TryGetValue(core, out mask);
                        masks[core] = mask | (1UL << logical);
                        union |= 1UL << logical;
                        classes[logical] = bytes[at + 18];
                    }
                }
                at += size;
            }
            if (multi) return Invalid("multiple-processor-groups", true);
            if (union == 0) return Invalid("empty-cpu-sets", false);
            return new CpuTopologyEvidence { Valid = true, Reason = "ok", LogicalMask = union,
                CoreMasks = new List<ulong>(masks.Values).ToArray(), Classes = classes };
        }
    }
}
