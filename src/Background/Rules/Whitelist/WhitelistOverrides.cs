using System;
using System.Collections.Generic;

namespace PaviseApp
{
    // 白名单内置豁免的按组停用位 只存停用 缺省即启用
    internal static class WhitelistOverrides
    {
        internal const string Prefix = "WlGroupOff_";

        private static readonly object sync = new object();

        private static readonly HashSet<string> disabled = new HashSet<string>(StringComparer.Ordinal);

        private static int disabledGeneration = -1;

        // 判定层每进程调用一次 复用 Settings.MutationGeneration 失效 不每次读注册表
        internal static bool IsDisabled(string groupId)
        {
            if (!BuiltinProtectionCatalog.IsGroupEditable(groupId)) return false;
            lock (sync)
            {
                int generation = Settings.MutationGeneration;
                if (generation != disabledGeneration)
                {
                    disabled.Clear();
                    foreach (BuiltinProtectionGroup group in BuiltinProtectionCatalog.Groups)
                    {
                        if (!group.Editable) continue;
                        if (string.Equals(Settings.LoadStr(Prefix + group.Id, ""), "1", StringComparison.Ordinal))
                        {
                            disabled.Add(group.Id);
                        }
                    }
                    disabledGeneration = generation;
                }
                return disabled.Contains(groupId);
            }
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
