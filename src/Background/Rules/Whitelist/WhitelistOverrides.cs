using System;
using System.Collections.Generic;
using System.Threading;

namespace PaviseApp
{
    // 白名单内置豁免的按组停用位 只存停用 缺省即启用
    internal static class WhitelistOverrides
    {
        internal const string Prefix = "WlGroupOff_";

        private static readonly object sync = new object();

        private static int disabledGeneration = int.MinValue;

        private static volatile int disabledMask;

        // 停用位按登记表顺序压成位掩码 判定层每进程调用一次 只在设置写入代次变化时重读注册表
        // 家族判定缓存把它放进键里 开关切换后旧结论不会留下
        internal static int DisabledMask
        {
            get
            {
                int generation = Settings.MutationGeneration;
                if (generation != Volatile.Read(ref disabledGeneration))
                {
                    lock (sync)
                    {
                        if (generation != disabledGeneration)
                        {
                            int mask = 0, bit = 0;
                            foreach (BuiltinProtectionGroup group in BuiltinProtectionCatalog.Groups)
                            {
                                if (group.Editable && string.Equals(Settings.LoadStr(Prefix + group.Id, ""), "1", StringComparison.Ordinal))
                                {
                                    mask |= 1 << bit;
                                }
                                bit++;
                            }
                            disabledMask = mask;
                            Volatile.Write(ref disabledGeneration, generation);
                        }
                    }
                }
                return disabledMask;
            }
        }

        internal static bool IsDisabled(string groupId)
        {
            int bit = 0;
            foreach (BuiltinProtectionGroup group in BuiltinProtectionCatalog.Groups)
            {
                if (string.Equals(group.Id, groupId, StringComparison.Ordinal))
                {
                    return group.Editable && (DisabledMask & (1 << bit)) != 0;
                }
                bit++;
            }
            return false;
        }

        internal static bool SetEnabled(string groupId, bool enabled)
        {
            if (!BuiltinProtectionCatalog.IsGroupEditable(groupId)) return false;
            string name = Prefix + groupId;
            return enabled ? Settings.TryRemove(name, true) : Settings.SaveStr(name, "1");
        }

        internal static void ResetAll()
        {
            foreach (BuiltinProtectionGroup group in BuiltinProtectionCatalog.Groups)
            {
                if (!group.Editable) continue;
                Settings.TryRemove(Prefix + group.Id, true);
            }
        }

        internal static string[] DisabledIds()
        {
            List<string> list = new List<string>();
            foreach (BuiltinProtectionGroup group in BuiltinProtectionCatalog.Groups)
            {
                if (group.Editable && IsDisabled(group.Id)) list.Add(group.Id);
            }
            return list.ToArray();
        }
    }
}
