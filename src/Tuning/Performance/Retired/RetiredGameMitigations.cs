using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.Win32;

namespace PaviseApp
{
    internal interface IIfeoStore
    {
        string[] SubKeyNames(string image);

        object Read(string image, string subKey, string name);

        void Write(string image, string subKey, string name, object value, RegistryValueKind kind);

        void Delete(string image, string subKey, string name);

        void DeleteSubKey(string image, string subKey);

        void PruneImage(string image);
    }

    internal sealed class RetiredGameMitigations : RetiredAction
    {
        internal const string CfgListKey = "CfgExeList";
        internal const string CetListKey = "CetExeList";
        internal const string FilterPrefix = "PaviseCfg-";
        internal const string UseFilterOriginal = "PaviseCfgUseFilterOriginal";
        private const char ListSep = '\u001f';

        internal static readonly RetiredGameMitigations Instance = new RetiredGameMitigations();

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

        private RetiredGameMitigations() : base("GameMitigationsOffV1", "逐游戏关闭 CFG / 硬件影子栈 (CET)", "Per-game CFG / CET Shadow Stack off") { }

        internal override bool HasOwnRecord
        {
            get { return HasRecord(CfgListKey) || HasRecord(CetListKey); }
        }

        private static bool HasRecord(string listKey)
        {
            string raw;
            return !Settings.TryLoadStr(listKey, out raw) || !string.IsNullOrEmpty(raw);
        }

        internal override bool AcceptsTarget(string target)
        {
            return false;
        }

        internal override string Read(string target)
        {
            throw new NotSupportedException("the program setting records are restored as a whole");
        }

        internal override bool Write(string target, string value)
        {
            throw new NotSupportedException("the program setting records are restored as a whole");
        }

        internal override bool DiscardOwnRecord()
        {
            bool cfgCleared = Settings.SaveStrDurable(CfgListKey, "");
            return Settings.SaveStrDurable(CetListKey, "") && cfgCleared;
        }

        internal override RetiredActionRestore.Outcome RestoreOwnRecord(out string reason)
        {
            reason = null;
            bool wrote = false, pending = false;
            var failed = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var settled = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string listKey in new[] { CfgListKey, CetListKey })
            {
                string raw;
                if (!Settings.TryLoadStr(listKey, out raw))
                {
                    reason = Logger.Text("回执暂时读不到", "receipt could not be read");
                    pending = true;
                    continue;
                }
                if (string.IsNullOrEmpty(raw)) continue;
                var left = new List<string>();
                foreach (string exePath in raw.Split(new[] { ListSep }, StringSplitOptions.RemoveEmptyEntries))
                {
                    if (settled.Contains(exePath)) continue;
                    if (!failed.ContainsKey(exePath))
                    {
                        try
                        {
                            wrote |= RemoveSetting(Store, exePath);
                            settled.Add(exePath);
                            continue;
                        }
                        catch (Exception error)
                        {
                            failed[exePath] = error.Message;
                        }
                    }
                    left.Add(exePath);
                    reason = failed[exePath];
                    pending = true;
                }
                if (!Settings.SaveStrDurable(listKey, string.Join(ListSep.ToString(), left.ToArray())))
                {
                    reason = Logger.Text("回执未能清除", "receipt could not be cleared");
                    pending = true;
                }
            }
            if (pending) return RetiredActionRestore.Outcome.Pending;
            return wrote ? RetiredActionRestore.Outcome.Restored : RetiredActionRestore.Outcome.AlreadyOriginal;
        }

        private static bool RemoveSetting(IIfeoStore store, string exePath)
        {
            string image = ImageName(exePath);
            if (image == null || store.SubKeyNames(image) == null) return false;
            string ours = FindFilter(store, image, exePath);
            if (ours != null)
            {
                store.DeleteSubKey(image, ours);
                if (FindFilter(store, image, exePath) != null) throw new InvalidOperationException("the program setting was not removed");
            }
            RestoreUseFilter(store, image, ours != null);
            store.PruneImage(image);
            return ours != null;
        }

        private static void RestoreUseFilter(IIfeoStore store, string image, bool removed)
        {
            bool foreignFilters = false;
            foreach (string name in store.SubKeyNames(image))
            {
                if (!(store.Read(image, name, "FilterFullPath") is string)) continue;
                if (name.StartsWith(FilterPrefix, StringComparison.OrdinalIgnoreCase)) return;
                foreignFilters = true;
            }
            object original = store.Read(image, null, UseFilterOriginal);
            if (original is int)
            {
                if ((int)original >= 0) store.Write(image, null, "UseFilter", (int)original, RegistryValueKind.DWord);
                else if (!foreignFilters) store.Delete(image, null, "UseFilter");
                store.Delete(image, null, UseFilterOriginal);
            }
            else if (removed && !foreignFilters)
            {
                store.Delete(image, null, "UseFilter");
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

        private static string FindFilter(IIfeoStore store, string image, string exePath)
        {
            string[] names = store.SubKeyNames(image);
            if (names == null)
            {
                return null;
            }
            foreach (string name in names)
            {
                if (!name.StartsWith(FilterPrefix, StringComparison.OrdinalIgnoreCase))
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
