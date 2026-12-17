using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.Win32;

namespace PaviseApp
{
    // 映像劫持选项的读写 测试换成内存实现 正式版走 64 位注册表视图
    internal interface IIfeoStore
    {
        // 映像键不存在时返回 null
        string[] SubKeyNames(string image);

        // subKey 为 null 表示映像键本身
        object Read(string image, string subKey, string name);

        void Write(string image, string subKey, string name, object value, RegistryValueKind kind);

        void Delete(string image, string subKey, string name);

        void DeleteSubKey(string image, string subKey);

        // 映像键下既没有值也没有子键时把它删掉
        void PruneImage(string image);
    }

    // 逐游戏关闭控制流防护 CFG
    // 写在映像劫持选项里并按完整路径过滤 只影响这一个 exe 下次启动游戏生效
    // 只增删 Pavise 自己的过滤子键 别人按路径做的程序设置一律不改
    internal static class CfgTweak
    {
        internal const string ListKey = "CfgExeList";

        internal const string CetListKey = "CetExeList";

        internal const string FilterPrefix = "PaviseCfg-";

        internal const string UseFilterOriginal = "PaviseCfgUseFilterOriginal";

        private const char ListSep = '\u001f';

        // MitigationOptions 第一个 QWORD 的第 40 和 41 位 1 是强制开 2 是强制关 0 跟随系统
        internal const ulong CfgMask = 3UL << 40;

        internal const ulong CfgAlwaysOff = 2UL << 40;

        // MitigationOptions 第二个 QWORD 的第 28 和 29 位 控制用户态硬件强制影子栈（Intel CET / AMD Shadow Stack）
        internal const ulong CetMask = 3UL << 28;

        internal const ulong CetAlwaysOff = 2UL << 28;

        // 新系统按 16 字节读取 名字级已有更长的值时保留原长度
        private const int MinimumOptionsLength = 16;

        private static readonly object sync = new object();

        // 外部设置每分钟复查一次 同一路径只提示一次 外部设置撤掉后重新计
        private static readonly HashSet<string> foreignNoted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

#if PAVISE_SELFTEST
        internal static IIfeoStore StoreForTest;

        private static IIfeoStore Store
        {
            get
            {
                if (StoreForTest == null) throw new InvalidOperationException("Missing in-memory IFEO store");
                return StoreForTest;
            }
        }
#else
        private static readonly IIfeoStore Store = new RegistryIfeoStore();
#endif

        internal static string[] TrackedExes()
        {
            return TrackedInList(ListKey, "Cannot read the CFG recovery ledger");
        }

        internal static string[] TrackedCetExes()
        {
            return TrackedInList(CetListKey, "Cannot read the CET recovery ledger");
        }

        private static string[] TrackedInList(string listKey, string errorMessage)
        {
            lock (sync)
            {
                string value;
                if (!Settings.TryLoadStr(listKey, out value))
                {
                    throw new InvalidOperationException(errorMessage);
                }
                return value.Split(new char[1] { ListSep }, StringSplitOptions.RemoveEmptyEntries);
            }
        }

        public static bool HasResidue()
        {
            try
            {
                return TrackedExes().Length > 0 || TrackedCetExes().Length > 0;
            }
            catch
            {
                return true;
            }
        }

        public static bool RestoreAll()
        {
            lock (sync)
            {
                try
                {
                    bool allRestored = true;
                    foreach (string exePath in TrackedExes())
                    {
                        allRestored &= SetForExe(exePath, false);
                    }
                    foreach (string exePath in TrackedCetExes())
                    {
                        allRestored &= SetCetForExe(exePath, false);
                    }
                    return allRestored && TrackedExes().Length == 0 && TrackedCetExes().Length == 0;
                }
                catch
                {
                    return false;
                }
            }
        }

        public static bool SetForExe(string exePath, bool disableCfg)
        {
            return ApplyForExe(exePath, disableCfg, false);
        }

        public static bool SetCetForExe(string exePath, bool disableCet)
        {
            return ApplyForExe(exePath, disableCet, true);
        }

        private static bool ApplyForExe(string exePath, bool disableTarget, bool cet)
        {
            string image = ImageName(exePath);
            if (image == null)
            {
                return false;
            }
            string activeListKey = cet ? CetListKey : ListKey;
            string siblingListKey = cet ? ListKey : CetListKey;
            lock (sync)
            {
                bool applying = false;
                bool siblingActive = false;
                bool tracked = false;
                string sharedKey = null;
                byte[] beforeShared = null, attempted = null;
                try
                {
                    IIfeoStore store = Store;
                    tracked = IsTrackedInList(activeListKey, exePath);
                    siblingActive = IsTrackedInList(siblingListKey, exePath);
                    bool wantCfg = cet ? siblingActive : disableTarget;
                    bool wantCet = cet ? disableTarget : siblingActive;
                    string ours = FindFilter(store, image, exePath, true);
                    string foreign = FindFilter(store, image, exePath, false);
                    if (foreign == null)
                    {
                        foreignNoted.Remove(exePath);
                    }
                    if (!wantCfg && !wantCet)
                    {
                        if (ours != null)
                        {
                            RemoveFilter(store, image, ours);
                            Logger.Success(() => Lang.T("log.cfg.restored") + " " + exePath);
                        }
                        return !tracked || TrackInList(activeListKey, exePath, false);
                    }
                    if (foreign != null)
                    {
                        // 这个 exe 已经有别人按路径做的程序设置 两条过滤谁先生效说不准 不叠加
                        if (ours != null)
                        {
                            RemoveFilter(store, image, ours);
                        }
                        if (tracked)
                        {
                            TrackInList(activeListKey, exePath, false);
                        }
                        if (!disableTarget)
                        {
                            return true;
                        }
                        object foreignOptions = store.Read(image, foreign, "MitigationOptions");
                        bool alreadyOff = cet ? CetOff(foreignOptions) : CfgOff(foreignOptions);
                        NoteForeignConflict(exePath, !alreadyOff);
                        return alreadyOff;
                    }
                    if (ours != null && FilterReady(store, image, ours, wantCfg, wantCet))
                    {
                        return disableTarget == tracked || TrackInList(activeListKey, exePath, disableTarget);
                    }
                    // 同一过滤键由两项共用。后续写入失败时，先还原原来的字节，再撤销新回执。
                    if (siblingActive && ours != null)
                    {
                        sharedKey = ours;
                        beforeShared = store.Read(image, ours, "MitigationOptions") as byte[];
                        if (beforeShared == null) return false;
                    }
                    attempted = MergeOptions(store.Read(image, null, "MitigationOptions"), wantCfg, wantCet);
                    // 先记账再写 写到一半退出 下次启动也能按记录撤销
                    if (disableTarget && !tracked && !TrackInList(activeListKey, exePath, true))
                    {
                        return false;
                    }
                    applying = true;
                    string subKey = ours ?? FilterName(exePath);
                    store.Write(image, subKey, "FilterFullPath", exePath, RegistryValueKind.String);
                    store.Write(image, subKey, "MitigationOptions", attempted, RegistryValueKind.Binary);
                    // 完整记录原 UseFilter 状态 -1 表示原本不存在 >=0 表示原有值含 0/1 最后一个本方过滤撤销时精确还原
                    object useFilter = store.Read(image, null, "UseFilter");
                    if (store.Read(image, null, UseFilterOriginal) == null)
                    {
                        int originalMarker = (useFilter is int) ? (int)useFilter : -1;
                        store.Write(image, null, UseFilterOriginal, originalMarker, RegistryValueKind.DWord);
                    }
                    store.Write(image, null, "UseFilter", 1, RegistryValueKind.DWord);
                    if (!FilterReady(store, image, subKey, wantCfg, wantCet) || FindFilter(store, image, exePath, false) != null)
                    {
                        throw new InvalidOperationException("CFG/CET program setting verification failed");
                    }
                    if (disableTarget)
                    {
                        if (!IsTrackedInList(activeListKey, exePath))
                        {
                            throw new InvalidOperationException("CFG/CET recovery ledger changed during apply");
                        }
                    }
                    else if (tracked && !TrackInList(activeListKey, exePath, false))
                    {
                        throw new InvalidOperationException("CFG/CET recovery ledger update failed");
                    }
                    Logger.Info(() => Lang.T(disableTarget ? "log.cfg.disabled" : "log.cfg.restored") + " " + exePath);
                    return true;
                }
                catch (Exception ex)
                {
                    if (applying && !siblingActive)
                    {
                        Rollback(image, exePath, activeListKey);
                    }
                    else if (applying && sharedKey != null)
                    {
                        try
                        {
                            IIfeoStore store = Store;
                            if (string.Equals(FindFilter(store, image, exePath, true), sharedKey, StringComparison.OrdinalIgnoreCase))
                            {
                                var current = store.Read(image, sharedKey, "MitigationOptions") as byte[];
                                if (current != null && System.Linq.Enumerable.SequenceEqual(current, attempted))
                                {
                                    store.Write(image, sharedKey, "MitigationOptions", beforeShared, RegistryValueKind.Binary);
                                    current = store.Read(image, sharedKey, "MitigationOptions") as byte[];
                                }
                                if (disableTarget && !tracked && current != null && System.Linq.Enumerable.SequenceEqual(current, beforeShared))
                                    TrackInList(activeListKey, exePath, false);
                            }
                        }
                        catch { /* 无法确认原值时保留两条回执。 */ }
                    }
                    Logger.Info(() => Lang.T("log.cfg.failed") + " " + exePath + " " + ex.Message);
                    return false;
                }
            }
        }

        // 别人按路径做的程序设置还开着 CFG 时为真 这时 Pavise 不叠加 由用户在安全中心处理
        internal static bool HeldByForeignSetting(string exePath)
        {
            return HeldByForeignSettingCore(exePath, false);
        }

        internal static bool CetHeldByForeignSetting(string exePath)
        {
            return HeldByForeignSettingCore(exePath, true);
        }

        private static bool HeldByForeignSettingCore(string exePath, bool cet)
        {
            string image = ImageName(exePath);
            if (image == null)
            {
                return false;
            }
            lock (sync)
            {
                try
                {
                    IIfeoStore store = Store;
                    string foreign = FindFilter(store, image, exePath, false);
                    object options = foreign == null ? null : store.Read(image, foreign, "MitigationOptions");
                    bool held = foreign != null && !(cet ? CetOff(options) : CfgOff(options));
                    NoteForeignConflict(exePath, held);
                    return held;
                }
                catch
                {
                    return false;
                }
            }
        }

        private static void NoteForeignConflict(string exePath, bool held)
        {
            if (!held)
            {
                foreignNoted.Remove(exePath);
            }
            else if (foreignNoted.Add(exePath))
            {
                Logger.Warn(() => Lang.T("log.cfg.foreign") + " " + exePath);
            }
        }

        internal static string ImageName(string exePath)
        {
            if (string.IsNullOrEmpty(exePath) || !Path.IsPathRooted(exePath))
            {
                return null;
            }
            string name = Path.GetFileName(exePath);
            if (string.IsNullOrEmpty(name) || !string.Equals(Path.GetExtension(name), ".exe", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }
            return name;
        }

        // 子键名带路径摘要 同名 exe 装在不同目录时各占一个子键
        internal static string FilterName(string exePath)
        {
            uint hash = 2166136261;
            foreach (char c in exePath.ToUpperInvariant())
            {
                hash = (hash ^ c) * 16777619;
            }
            return FilterPrefix + hash.ToString("x8");
        }

        internal static bool CfgOff(object options)
        {
            byte[] bytes = options as byte[];
            return bytes != null && bytes.Length >= 8 && (BitConverter.ToUInt64(bytes, 0) & CfgMask) == CfgAlwaysOff;
        }

        internal static bool CetOff(object options)
        {
            byte[] bytes = options as byte[];
            return bytes != null && bytes.Length >= 16 && (BitConverter.ToUInt64(bytes, 8) & CetMask) == CetAlwaysOff;
        }

        // 照抄名字级已有的缓解设置 按需修改第一个 QWORD 的 CFG 位与第二个 QWORD 的 CET 影子栈位
        internal static byte[] MergeOptions(object nameLevel, bool disableCfg = true, bool disableCet = false)
        {
            byte[] source = null;
            if (nameLevel != null)
            {
                source = nameLevel as byte[];
                if (source == null)
                {
                    throw new InvalidOperationException("Unexpected MitigationOptions value type");
                }
            }
            int length = Math.Max(MinimumOptionsLength, source == null ? 0 : (source.Length + 7) / 8 * 8);
            byte[] result = new byte[length];
            if (source != null)
            {
                Buffer.BlockCopy(source, 0, result, 0, source.Length);
            }
            if (disableCfg)
            {
                ulong first = (BitConverter.ToUInt64(result, 0) & ~CfgMask) | CfgAlwaysOff;
                Buffer.BlockCopy(BitConverter.GetBytes(first), 0, result, 0, 8);
            }
            if (disableCet)
            {
                ulong second = (BitConverter.ToUInt64(result, 8) & ~CetMask) | CetAlwaysOff;
                Buffer.BlockCopy(BitConverter.GetBytes(second), 0, result, 8, 8);
            }
            return result;
        }

        private static bool FilterReady(IIfeoStore store, string image, string subKey, bool wantCfg, bool wantCet)
        {
            object useFilter = store.Read(image, null, "UseFilter");
            if (!(useFilter is int) || (int)useFilter == 0) return false;
            object options = store.Read(image, subKey, "MitigationOptions");
            byte[] expected = MergeOptions(store.Read(image, null, "MitigationOptions"), wantCfg, wantCet);
            byte[] actual = options as byte[];
            if (actual == null || actual.Length < MinimumOptionsLength) return false;
            bool cfgMatch = wantCfg ? CfgOff(actual) : (BitConverter.ToUInt64(actual, 0) & CfgMask) == (BitConverter.ToUInt64(expected, 0) & CfgMask);
            bool cetMatch = wantCet ? CetOff(actual) : (BitConverter.ToUInt64(actual, 8) & CetMask) == (BitConverter.ToUInt64(expected, 8) & CetMask);
            return cfgMatch && cetMatch;
        }

        // ours 为 true 找 Pavise 的过滤子键 为 false 找别人指向同一路径的过滤子键
        private static string FindFilter(IIfeoStore store, string image, string exePath, bool ours)
        {
            string[] names = store.SubKeyNames(image);
            if (names == null)
            {
                return null;
            }
            foreach (string name in names)
            {
                if (name.StartsWith(FilterPrefix, StringComparison.OrdinalIgnoreCase) != ours)
                {
                    continue;
                }
                string path = store.Read(image, name, "FilterFullPath") as string;
                if (path != null && string.Equals(path, exePath, StringComparison.OrdinalIgnoreCase))
                {
                    return name;
                }
            }
            return null;
        }

        // 删掉自己的子键 没有别的路径过滤了就收回 UseFilter 映像键空了一并删除
        private static void RemoveFilter(IIfeoStore store, string image, string subKey)
        {
            store.DeleteSubKey(image, subKey);
            bool otherFilters = false;
            bool otherOurs = false;
            string[] names = store.SubKeyNames(image);
            if (names != null)
            {
                foreach (string name in names)
                {
                    if (store.Read(image, name, "FilterFullPath") is string)
                    {
                        otherFilters = true;
                        if (name.StartsWith(FilterPrefix, StringComparison.OrdinalIgnoreCase)) otherOurs = true;
                    }
                }
            }
            object original = store.Read(image, null, UseFilterOriginal);
            if (!otherOurs)
            {
                if (original is int)
                {
                    int origVal = (int)original;
                    if (origVal < 0)
                    {
                        store.Delete(image, null, "UseFilter");
                    }
                    else
                    {
                        store.Write(image, null, "UseFilter", origVal, RegistryValueKind.DWord);
                    }
                    store.Delete(image, null, UseFilterOriginal);
                }
                else if (!otherFilters)
                {
                    store.Delete(image, null, "UseFilter");
                    store.Delete(image, null, UseFilterOriginal);
                }
            }
            store.PruneImage(image);
            string[] after = store.SubKeyNames(image);
            if (after != null && Array.IndexOf(after, subKey) >= 0)
            {
                throw new InvalidOperationException("CFG program setting was not removed");
            }
        }

        private static void Rollback(string image, string exePath, string listKey)
        {
            try
            {
                IIfeoStore store = Store;
                string ours = FindFilter(store, image, exePath, true);
                if (ours == null)
                {
                    string[] names = store.SubKeyNames(image);
                    string planned = FilterName(exePath);
                    if (names != null && Array.IndexOf(names, planned) >= 0)
                    {
                        ours = planned;
                    }
                }
                if (ours != null)
                {
                    RemoveFilter(store, image, ours);
                }
                if (FindFilter(store, image, exePath, true) == null)
                {
                    TrackInList(listKey, exePath, false);
                }
            }
            catch
            {
            }
        }

        private static bool IsTrackedInList(string listKey, string exePath)
        {
            foreach (string entry in TrackedInList(listKey, "Cannot read the IFEO recovery ledger"))
            {
                if (string.Equals(entry, exePath, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }

        private static bool TrackInList(string listKey, string exePath, bool disabled)
        {
            List<string> list = new List<string>();
            foreach (string entry in TrackedInList(listKey, "Cannot read the IFEO recovery ledger"))
            {
                if (!string.Equals(entry, exePath, StringComparison.OrdinalIgnoreCase))
                {
                    list.Add(entry);
                }
            }
            if (disabled)
            {
                list.Add(exePath);
            }
            string joined = string.Join(ListSep.ToString(), list.ToArray());
            string confirmed;
            return Settings.SaveStr(listKey, joined) && Settings.TryLoadStr(listKey, out confirmed) && confirmed == joined;
        }

        private sealed class RegistryIfeoStore : IIfeoStore
        {
            private const string IfeoKey = "SOFTWARE\\Microsoft\\Windows NT\\CurrentVersion\\Image File Execution Options";

            private static RegistryKey Machine()
            {
                return RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            }

            private static string PathOf(string image, string subKey)
            {
                return IfeoKey + "\\" + image + (subKey == null ? "" : "\\" + subKey);
            }

            public string[] SubKeyNames(string image)
            {
                using (RegistryKey machine = Machine())
                using (RegistryKey key = machine.OpenSubKey(PathOf(image, null)))
                {
                    return key == null ? null : key.GetSubKeyNames();
                }
            }

            public object Read(string image, string subKey, string name)
            {
                using (RegistryKey machine = Machine())
                using (RegistryKey key = machine.OpenSubKey(PathOf(image, subKey)))
                {
                    return key == null ? null : key.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
                }
            }

            public void Write(string image, string subKey, string name, object value, RegistryValueKind kind)
            {
                using (RegistryKey machine = Machine())
                using (RegistryKey key = machine.CreateSubKey(PathOf(image, subKey)))
                {
                    if (key == null)
                    {
                        throw new InvalidOperationException("Cannot open image file execution options");
                    }
                    key.SetValue(name, value, kind);
                }
            }

            public void Delete(string image, string subKey, string name)
            {
                using (RegistryKey machine = Machine())
                using (RegistryKey key = machine.OpenSubKey(PathOf(image, subKey), true))
                {
                    if (key != null)
                    {
                        key.DeleteValue(name, false);
                    }
                }
            }

            public void DeleteSubKey(string image, string subKey)
            {
                using (RegistryKey machine = Machine())
                using (RegistryKey key = machine.OpenSubKey(PathOf(image, null), true))
                {
                    if (key != null)
                    {
                        key.DeleteSubKeyTree(subKey, false);
                    }
                }
            }

            public void PruneImage(string image)
            {
                using (RegistryKey machine = Machine())
                using (RegistryKey parent = machine.OpenSubKey(IfeoKey, true))
                {
                    if (parent == null)
                    {
                        return;
                    }
                    using (RegistryKey key = parent.OpenSubKey(image))
                    {
                        if (key == null || key.ValueCount > 0 || key.SubKeyCount > 0)
                        {
                            return;
                        }
                    }
                    parent.DeleteSubKey(image, false);
                }
            }
        }
    }
}
