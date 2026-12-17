using System;
using System.Globalization;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace PaviseApp
{
    internal interface ICheckupRegistryStore
    {
        bool SubKeyExists(RegistryHive hive, string subKey);
        bool TryReadValue(RegistryHive hive, string subKey, string name, out object value);
        // True + null means absent. False means an unknown value and must not authorize a change.
        bool TrySnapshot(RegistryHive hive, string subKey, string name, out object value);
        bool WriteDword(RegistryHive hive, string subKey, string name, int value);
        bool WriteString(RegistryHive hive, string subKey, string name, string value);
        bool WriteMultiString(RegistryHive hive, string subKey, string name, string[] values);
        bool DeleteValue(RegistryHive hive, string subKey, string name);
    }

    internal sealed class Win32CheckupRegistryStore : ICheckupRegistryStore
    {
        public bool SubKeyExists(RegistryHive hive, string subKey)
        {
            try
            {
                using (RegistryKey root = RegistryKey.OpenBaseKey(hive, RegistryView.Default))
                using (RegistryKey key = root.OpenSubKey(subKey, false))
                {
                    return key != null;
                }
            }
            catch
            {
                return false;
            }
        }

        public bool TryReadValue(RegistryHive hive, string subKey, string name, out object value)
        {
            return TrySnapshot(hive, subKey, name, out value) && value != null;
        }

        public bool TrySnapshot(RegistryHive hive, string subKey, string name, out object value)
        {
            value = null;
            try
            {
                using (RegistryKey root = RegistryKey.OpenBaseKey(hive, RegistryView.Default))
                using (RegistryKey key = root.OpenSubKey(subKey, false))
                {
                    if (key == null) return true;
                    value = key.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
                    return value != null || !Array.Exists(key.GetValueNames(), n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase));
                }
            }
            catch
            {
                return false;
            }
        }

        public bool WriteDword(RegistryHive hive, string subKey, string name, int value)
        {
            try
            {
                using (RegistryKey root = RegistryKey.OpenBaseKey(hive, RegistryView.Default))
                using (RegistryKey key = root.CreateSubKey(subKey))
                {
                    if (key == null) return false;
                    key.SetValue(name, value, RegistryValueKind.DWord);
                    key.Flush();
                    object check = key.GetValue(name);
                    return check is int && (int)check == value;
                }
            }
            catch
            {
                return false;
            }
        }

        public bool WriteString(RegistryHive hive, string subKey, string name, string value)
        {
            try
            {
                string expected = value ?? "";
                using (RegistryKey root = RegistryKey.OpenBaseKey(hive, RegistryView.Default))
                using (RegistryKey key = root.CreateSubKey(subKey))
                {
                    if (key == null) return false;
                    key.SetValue(name, expected, RegistryValueKind.String);
                    key.Flush();
                    return string.Equals(key.GetValue(name) as string, expected, StringComparison.Ordinal);
                }
            }
            catch
            {
                return false;
            }
        }

        public bool WriteMultiString(RegistryHive hive, string subKey, string name, string[] values)
        {
            try
            {
                string[] expected = values ?? new string[0];
                using (RegistryKey root = RegistryKey.OpenBaseKey(hive, RegistryView.Default))
                using (RegistryKey key = root.CreateSubKey(subKey))
                {
                    if (key == null) return false;
                    key.SetValue(name, expected, RegistryValueKind.MultiString);
                    key.Flush();
                    string[] actual = key.GetValue(name) as string[];
                    return actual != null && System.Linq.Enumerable.SequenceEqual(expected, actual, StringComparer.Ordinal);
                }
            }
            catch
            {
                return false;
            }
        }

        public bool DeleteValue(RegistryHive hive, string subKey, string name)
        {
            try
            {
                using (RegistryKey root = RegistryKey.OpenBaseKey(hive, RegistryView.Default))
                using (RegistryKey key = root.OpenSubKey(subKey, true))
                {
                    if (key == null) return true;
                    if (key.GetValue(name) != null)
                    {
                        key.DeleteValue(name, false);
                        key.Flush();
                    }
                    return key.GetValue(name) == null;
                }
            }
            catch
            {
                return false;
            }
        }
    }

    internal static class CheckupRegistryAccess
    {
        private static readonly ICheckupRegistryStore DefaultStore = new Win32CheckupRegistryStore();
        internal static ICheckupRegistryStore StoreForTest;

        internal static ICheckupRegistryStore Store
        {
            get { return StoreForTest ?? DefaultStore; }
        }
    }

    internal static class AccessibilityTweak
    {
        internal const string BackupKey = "PrevCheckupAccessFlags";
        private static readonly object Lk = new object();

        [StructLayout(LayoutKind.Sequential)]
        private struct FILTERKEYS
        {
            public uint cbSize;
            public uint dwFlags;
            public uint iWaitMSec;
            public uint iDelayMSec;
            public uint iRepeatMSec;
            public uint iBounceMSec;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct STICKYKEYS
        {
            public uint cbSize;
            public uint dwFlags;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct TOGGLEKEYS
        {
            public uint cbSize;
            public uint dwFlags;
        }

        private const uint SPI_GETFILTERKEYS = 0x0032;
        private const uint SPI_SETFILTERKEYS = 0x0033;
        private const uint SPI_GETTOGGLEKEYS = 0x0034;
        private const uint SPI_SETTOGGLEKEYS = 0x0035;
        private const uint SPI_GETSTICKYKEYS = 0x003A;
        private const uint SPI_SETSTICKYKEYS = 0x003B;
        private const uint SPIF_UPDATEINIFILE = 0x0001;
        private const uint SPIF_SENDCHANGE = 0x0002;

        // Valid Win32 kernel dwFlags bitmasks accepted by win32kfull!xxxSystemParametersInfo
        private const uint FKF_VALID = 0x0000007Fu;
        private const uint SKF_VALID = 0x000001FFu;
        private const uint TKF_VALID = 0x0000003Fu;

        internal static Func<uint, uint, bool> ApplyRuntimeFlagsForTest;

        internal static bool RepairedByPavise
        {
            get { return Settings.LoadStr(BackupKey, "").Length > 0; }
        }

        internal static bool NeedsRepair()
        {
            if (CheckupRegistryAccess.StoreForTest != null)
            {
                return NeedsFix(InputChainProbe.FilterKeysPath)
                    || NeedsFix(InputChainProbe.StickyKeysPath)
                    || NeedsFix(InputChainProbe.ToggleKeysPath);
            }
            return InputChainProbe.ReadAccessibility().AnyNeedsFix;
        }

        private static bool NeedsFix(string path)
        {
            int flags;
            return TryReadRegFlags(path, out flags) && AccessibilityFlags.NeedsFix(flags);
        }

        private static bool TryReadRegFlags(string path, out int flags)
        {
            flags = 0;
            object raw;
            if (!CheckupRegistryAccess.Store.TryReadValue(RegistryHive.CurrentUser, path, "Flags", out raw)) return false;
            return AccessibilityFlags.TryParse(raw as string, out flags);
        }

        internal static bool Repair()
        {
            lock (Lk)
            {
                if (!NeedsRepair()) return true;
                int fk, sk, tk;
                bool hasFk = TryReadRegFlags(InputChainProbe.FilterKeysPath, out fk);
                bool hasSk = TryReadRegFlags(InputChainProbe.StickyKeysPath, out sk);
                bool hasTk = TryReadRegFlags(InputChainProbe.ToggleKeysPath, out tk);
                bool fixFk = hasFk && AccessibilityFlags.NeedsFix(fk);
                bool fixSk = hasSk && AccessibilityFlags.NeedsFix(sk);
                bool fixTk = hasTk && AccessibilityFlags.NeedsFix(tk);
                if (!fixFk && !fixSk && !fixTk) return false;

                const int clearMask = ~(AccessibilityFlags.On | AccessibilityFlags.HotkeyActive);
                string previousBackup = Settings.LoadStr(BackupKey, "");
                string[] existingSlots = previousBackup.Length > 0 ? previousBackup.Split('|') : new string[0];

                string slot0 = fixFk ? EncodeSlot(fk, fk & clearMask) : (existingSlots.Length > 0 ? existingSlots[0] : "");
                string slot1 = fixSk ? EncodeSlot(sk, sk & clearMask) : (existingSlots.Length > 1 ? existingSlots[1] : "");
                string slot2 = fixTk ? EncodeSlot(tk, tk & clearMask) : (existingSlots.Length > 2 ? existingSlots[2] : "");
                string encoded = slot0 + "|" + slot1 + "|" + slot2;
                if (!Settings.SaveStrDurable(BackupKey, encoded)) return false;

                bool ok = !fixFk || WriteFlags(SPI_SETFILTERKEYS, InputChainProbe.FilterKeysPath, (uint)(fk & clearMask));
                bool triedSk = ok && fixSk;
                if (triedSk) ok = WriteFlags(SPI_SETSTICKYKEYS, InputChainProbe.StickyKeysPath, (uint)(sk & clearMask));
                bool triedTk = ok && fixTk;
                if (triedTk) ok = WriteFlags(SPI_SETTOGGLEKEYS, InputChainProbe.ToggleKeysPath, (uint)(tk & clearMask));
                if (ok && !NeedsRepair()) return true;

                // SPI may have updated the stored flags even when the separate verification failed.
                // Undo only this attempt. Keep the new receipt until all changes have been accounted for.
                bool reverted = !triedTk || RestoreSlot(slot2, SPI_SETTOGGLEKEYS, InputChainProbe.ToggleKeysPath);
                if (triedSk) reverted &= RestoreSlot(slot1, SPI_SETSTICKYKEYS, InputChainProbe.StickyKeysPath);
                if (fixFk) reverted &= RestoreSlot(slot0, SPI_SETFILTERKEYS, InputChainProbe.FilterKeysPath);
                if (reverted) Settings.SaveStrDurable(BackupKey, previousBackup);
                return false;
            }
        }

        private static string EncodeSlot(int original, int applied)
        {
            return original.ToString(CultureInfo.InvariantCulture) + ">" + applied.ToString(CultureInfo.InvariantCulture);
        }

        internal static bool Restore()
        {
            lock (Lk)
            {
                string encoded = Settings.LoadStr(BackupKey, "");
                if (encoded.Length == 0) return true;
                string[] parts = encoded.Split('|');
                bool ok = true;
                if (parts.Length >= 1) ok &= RestoreSlot(parts[0], SPI_SETFILTERKEYS, InputChainProbe.FilterKeysPath);
                if (parts.Length >= 2) ok &= RestoreSlot(parts[1], SPI_SETSTICKYKEYS, InputChainProbe.StickyKeysPath);
                if (parts.Length >= 3) ok &= RestoreSlot(parts[2], SPI_SETTOGGLEKEYS, InputChainProbe.ToggleKeysPath);

                if (ok) ok = Settings.SaveStrDurable(BackupKey, "");
                return ok && !RepairedByPavise;
            }
        }

        private static bool RestoreSlot(string token, uint setSpi, string regPath)
        {
            if (string.IsNullOrEmpty(token)) return true;
            int sep = token.IndexOf('>');
            int original, applied;
            if (sep > 0)
            {
                if (!int.TryParse(token.Substring(0, sep), NumberStyles.Integer, CultureInfo.InvariantCulture, out original))
                    return false;
                if (!int.TryParse(token.Substring(sep + 1), NumberStyles.Integer, CultureInfo.InvariantCulture, out applied))
                    return false;
                int current;
                if (!TryReadRegFlags(regPath, out current)) return false;
                if (current != applied) return true;
                return WriteFlags(setSpi, regPath, (uint)original);
            }
            if (int.TryParse(token, NumberStyles.Integer, CultureInfo.InvariantCulture, out original))
                return WriteFlags(setSpi, regPath, (uint)original);
            return false;
        }

        private static bool WriteFlags(uint setSpi, string regPath, uint newFlags)
        {
            bool spiOk = ApplyRuntimeFlagsForTest != null
                ? ApplyRuntimeFlagsForTest(setSpi, newFlags)
                : (CheckupRegistryAccess.StoreForTest != null || ApplySpiFlags(setSpi, newFlags));
            if (!spiOk) return false;
            return CheckupRegistryAccess.Store.WriteString(
                RegistryHive.CurrentUser, regPath, "Flags", ((int)newFlags).ToString(CultureInfo.InvariantCulture));
        }

        private static bool ApplySpiFlags(uint setSpi, uint newFlags)
        {
            try
            {
                if (setSpi == SPI_SETFILTERKEYS)
                {
                    FILTERKEYS fk = new FILTERKEYS { cbSize = (uint)Marshal.SizeOf(typeof(FILTERKEYS)) };
                    if (SystemParametersInfoFilter(SPI_GETFILTERKEYS, fk.cbSize, ref fk, 0))
                    {
                        uint masked = newFlags & FKF_VALID;
                        fk.dwFlags = masked;
                        // The receipt owns flags only. Never silently change the user's timing values.
                        return SystemParametersInfoFilter(SPI_SETFILTERKEYS, fk.cbSize, ref fk, SPIF_UPDATEINIFILE | SPIF_SENDCHANGE);
                    }
                }
                else if (setSpi == SPI_SETSTICKYKEYS)
                {
                    STICKYKEYS sk = new STICKYKEYS { cbSize = (uint)Marshal.SizeOf(typeof(STICKYKEYS)) };
                    if (SystemParametersInfoSticky(SPI_GETSTICKYKEYS, sk.cbSize, ref sk, 0))
                    {
                        sk.dwFlags = newFlags & SKF_VALID;
                        return SystemParametersInfoSticky(SPI_SETSTICKYKEYS, sk.cbSize, ref sk, SPIF_UPDATEINIFILE | SPIF_SENDCHANGE);
                    }
                }
                else if (setSpi == SPI_SETTOGGLEKEYS)
                {
                    TOGGLEKEYS tk = new TOGGLEKEYS { cbSize = (uint)Marshal.SizeOf(typeof(TOGGLEKEYS)) };
                    if (SystemParametersInfoToggle(SPI_GETTOGGLEKEYS, tk.cbSize, ref tk, 0))
                    {
                        tk.dwFlags = newFlags & TKF_VALID;
                        return SystemParametersInfoToggle(SPI_SETTOGGLEKEYS, tk.cbSize, ref tk, SPIF_UPDATEINIFILE | SPIF_SENDCHANGE);
                    }
                }
            }
            catch
            {
            }
            return false;
        }

        [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW", SetLastError = true)]
        private static extern bool SystemParametersInfoFilter(uint uiAction, uint uiParam, ref FILTERKEYS pvParam, uint fWinIni);

        [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW", SetLastError = true)]
        private static extern bool SystemParametersInfoSticky(uint uiAction, uint uiParam, ref STICKYKEYS pvParam, uint fWinIni);

        [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW", SetLastError = true)]
        private static extern bool SystemParametersInfoToggle(uint uiAction, uint uiParam, ref TOGGLEKEYS pvParam, uint fWinIni);
    }

    internal static class CheckupGameDvrTweak
    {
        private const string StoreKey = "System\\GameConfigStore";
        private const string CapKey = "SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\GameDVR";
        internal const string BackupDvrKey = "PrevCheckupGameDvr";
        internal const string BackupCapKey = "PrevCheckupGameDvrCap";
        private const string AbsentToken = "__absent__";
        private static readonly object Lk = new object();

        internal static bool RepairedByPavise
        {
            get { return Settings.LoadStr(BackupDvrKey, "").Length > 0 || Settings.LoadStr(BackupCapKey, "").Length > 0; }
        }

        internal static bool NeedsRepair()
        {
            if (!CheckupRegistryAccess.Store.SubKeyExists(RegistryHive.CurrentUser, StoreKey))
                return false;
            object raw;
            return CheckupRegistryAccess.Store.TrySnapshot(RegistryHive.CurrentUser, StoreKey, "GameDVR_Enabled", out raw)
                && (raw == null || (raw is int && (int)raw != 0));
        }

        internal static bool Repair()
        {
            lock (Lk)
            {
                if (!NeedsRepair()) return true;
                string prevDvrReceipt = Settings.LoadStr(BackupDvrKey, "");
                string prevCapReceipt = Settings.LoadStr(BackupCapKey, "");
                object dvrRaw, capRaw;
                if (!CheckupRegistryAccess.Store.TrySnapshot(RegistryHive.CurrentUser, StoreKey, "GameDVR_Enabled", out dvrRaw)
                    || !CheckupRegistryAccess.Store.TrySnapshot(RegistryHive.CurrentUser, CapKey, "AppCaptureEnabled", out capRaw)) return false;
                bool hasDvr = dvrRaw != null, hasCap = capRaw != null;
                if ((hasDvr && (!(dvrRaw is int) || (int)dvrRaw == 0)) || (hasCap && !(capRaw is int))) return false;
                string dvrEnc = hasDvr ? ((int)dvrRaw).ToString(CultureInfo.InvariantCulture) : AbsentToken;
                bool capAlreadyZero = hasCap && (int)capRaw == 0;
                // Keep prior AppCaptureEnabled backup only if Pavise already set it to 0 earlier; otherwise snapshot live state.
                string capEnc = (capAlreadyZero && prevCapReceipt.Length > 0)
                    ? prevCapReceipt
                    : (hasCap ? ((int)capRaw).ToString(CultureInfo.InvariantCulture) : AbsentToken);

                if (!Settings.SaveStrDurable(BackupDvrKey, dvrEnc) || !Settings.SaveStrDurable(BackupCapKey, capEnc))
                {
                    Settings.SaveStrDurable(BackupDvrKey, prevDvrReceipt);
                    Settings.SaveStrDurable(BackupCapKey, prevCapReceipt);
                    return false;
                }
                bool ok = CheckupRegistryAccess.Store.WriteDword(RegistryHive.CurrentUser, StoreKey, "GameDVR_Enabled", 0);
                bool triedCap = ok && !capAlreadyZero;
                if (triedCap) ok = CheckupRegistryAccess.Store.WriteDword(RegistryHive.CurrentUser, CapKey, "AppCaptureEnabled", 0);
                if (ok && IsZero(StoreKey, "GameDVR_Enabled") && IsZero(CapKey, "AppCaptureEnabled")) return true;

                bool reverted = !triedCap || RestoreDwordIfStillZero(CapKey, "AppCaptureEnabled", BackupCapKey);
                reverted &= RestoreDwordIfStillZero(StoreKey, "GameDVR_Enabled", BackupDvrKey);
                if (reverted)
                {
                    Settings.SaveStrDurable(BackupDvrKey, prevDvrReceipt);
                    Settings.SaveStrDurable(BackupCapKey, prevCapReceipt);
                }
                return false;
            }
        }

        private static bool IsZero(string key, string name)
        {
            object live;
            return CheckupRegistryAccess.Store.TryReadValue(RegistryHive.CurrentUser, key, name, out live)
                && live is int && (int)live == 0;
        }

        internal static bool Restore()
        {
            lock (Lk)
            {
                if (!RepairedByPavise) return true;
                bool ok = RestoreDwordIfStillZero(StoreKey, "GameDVR_Enabled", BackupDvrKey)
                    & RestoreDwordIfStillZero(CapKey, "AppCaptureEnabled", BackupCapKey);
                if (ok)
                {
                    ok = Settings.SaveStrDurable(BackupDvrKey, "") & Settings.SaveStrDurable(BackupCapKey, "");
                }
                return ok && !RepairedByPavise;
            }
        }

        private static bool RestoreDwordIfStillZero(string subKey, string valueName, string backupKey)
        {
            string raw = Settings.LoadStr(backupKey, "");
            if (raw.Length == 0) return true;
            object live;
            // Preserve external subsequent modifications if current value is no longer Pavise's applied DWORD 0.
            if (!CheckupRegistryAccess.Store.TrySnapshot(RegistryHive.CurrentUser, subKey, valueName, out live)) return false;
            if (!(live is int) || (int)live != 0) return true;
            if (raw == AbsentToken) return CheckupRegistryAccess.Store.DeleteValue(RegistryHive.CurrentUser, subKey, valueName);
            int val;
            if (int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out val))
                return CheckupRegistryAccess.Store.WriteDword(RegistryHive.CurrentUser, subKey, valueName, val);
            return false;
        }
    }

    internal static class CheckupMpoTweak
    {
        private const string DwmKey = "SOFTWARE\\Microsoft\\Windows\\Dwm";
        private const string ValueName = "OverlayTestMode";
        private const int DisableValue = 5;
        internal const string BackupKey = "PrevCheckupMpoOverlay";
        private static readonly object Lk = new object();

        internal static bool RepairedByPavise
        {
            get { return Settings.LoadStr(BackupKey, "").Length > 0; }
        }

        internal static bool NeedsRepair()
        {
            object raw;
            if (!CheckupRegistryAccess.Store.TryReadValue(RegistryHive.LocalMachine, DwmKey, ValueName, out raw))
                return false;
            return raw is int && (int)raw == DisableValue;
        }

        internal static bool Repair()
        {
            lock (Lk)
            {
                if (!NeedsRepair()) return true;
                object raw;
                if (!CheckupRegistryAccess.Store.TrySnapshot(RegistryHive.LocalMachine, DwmKey, ValueName, out raw)
                    || !(raw is int) || (int)raw != DisableValue) return false;
                if (!Settings.SaveStrDurable(BackupKey, DisableValue.ToString(CultureInfo.InvariantCulture))) return false;
                bool ok = CheckupRegistryAccess.Store.DeleteValue(RegistryHive.LocalMachine, DwmKey, ValueName);
                return ok && CheckupRegistryAccess.Store.TrySnapshot(RegistryHive.LocalMachine, DwmKey, ValueName, out raw) && raw == null;
            }
        }

        internal static bool Restore()
        {
            lock (Lk)
            {
                string raw = Settings.LoadStr(BackupKey, "");
                if (raw.Length == 0) return true;
                object existing;
                // Pavise's applied state is OverlayTestMode deleted; if externally recreated, preserve external value.
                if (!CheckupRegistryAccess.Store.TrySnapshot(RegistryHive.LocalMachine, DwmKey, ValueName, out existing)) return false;
                if (existing != null)
                {
                    return Settings.SaveStrDurable(BackupKey, "") && !RepairedByPavise;
                }
                int val;
                if (!int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out val) || val != DisableValue) return false;
                bool ok = CheckupRegistryAccess.Store.WriteDword(RegistryHive.LocalMachine, DwmKey, ValueName, val);
                if (ok) ok = Settings.SaveStrDurable(BackupKey, "");
                return ok && !RepairedByPavise;
            }
        }
    }

    internal static class ThreadDpcTweak
    {
        private const string KernelKey = "SYSTEM\\CurrentControlSet\\Control\\Session Manager\\kernel";
        private const string ValueName = "ThreadDpcEnable";
        internal const string BackupKey = "PrevThreadDpcEnable";
        private static readonly object Lk = new object();

        internal static Func<string> BootForTest;

        private static string ReadBoot()
        {
            return BootForTest != null ? BootForTest() : BootSessionIdentity.Read();
        }

        internal static bool RepairedByPavise
        {
            get { return Settings.LoadStr(BackupKey, "").Length > 0; }
        }

        internal static bool PendingReboot
        {
            get
            {
                if (Current().HasValue) return false;
                string raw = Settings.LoadStr(BackupKey, "");
                if (raw.Length == 0) return false;
                int sep = raw.IndexOf('|');
                if (sep < 0) return true;
                string savedBoot = raw.Substring(sep + 1);
                return BootSessionIdentity.Compare(savedBoot, ReadBoot()) != IrqRebootState.Rebooted;
            }
        }

        internal static int? Current()
        {
            object raw;
            if (!CheckupRegistryAccess.Store.TryReadValue(RegistryHive.LocalMachine, KernelKey, ValueName, out raw))
                return null;
            return raw is int ? (int?)raw : null;
        }

        internal static bool NeedsRepair()
        {
            return Current().HasValue;
        }

        internal static bool Repair()
        {
            lock (Lk)
            {
                int? current = Current();
                if (!current.HasValue) return true;
                string boot = ReadBoot() ?? "";
                string receipt = current.Value.ToString(CultureInfo.InvariantCulture)
                    + (boot.Length > 0 ? "|" + boot : "");
                if (!Settings.SaveStrDurable(BackupKey, receipt))
                    return false;
                bool ok = CheckupRegistryAccess.Store.DeleteValue(RegistryHive.LocalMachine, KernelKey, ValueName);
                object live;
                return ok && CheckupRegistryAccess.Store.TrySnapshot(RegistryHive.LocalMachine, KernelKey, ValueName, out live) && live == null;
            }
        }

        internal static bool Restore()
        {
            lock (Lk)
            {
                string raw = Settings.LoadStr(BackupKey, "");
                if (raw.Length == 0) return true;
                // Pavise's applied state is value absent; if externally recreated, preserve external value.
                object existing;
                if (!CheckupRegistryAccess.Store.TrySnapshot(RegistryHive.LocalMachine, KernelKey, ValueName, out existing)) return false;
                if (existing != null)
                {
                    return Settings.SaveStrDurable(BackupKey, "") && !RepairedByPavise;
                }
                int sep = raw.IndexOf('|');
                string numPart = sep >= 0 ? raw.Substring(0, sep) : raw;
                int val;
                if (!int.TryParse(numPart, NumberStyles.Integer, CultureInfo.InvariantCulture, out val)) return false;
                bool ok = CheckupRegistryAccess.Store.WriteDword(RegistryHive.LocalMachine, KernelKey, ValueName, val);
                if (ok) ok = Settings.SaveStrDurable(BackupKey, "");
                return ok && !RepairedByPavise;
            }
        }
    }

    internal static class PageFileTweak
    {
        private const string MemMgmtKey = "SYSTEM\\CurrentControlSet\\Control\\Session Manager\\Memory Management";
        private const string ValueName = "PagingFiles";
        internal const string BackupKey = "PrevPageFileConfig";
        private const string SystemManagedEntry = "?:\\pagefile.sys";
        private const string AbsentToken = "__absent__";
        private const string EmptyToken = "__empty__";
        private const char EntrySep = '\u001e';
        private static readonly object Lk = new object();

        internal static Func<double?> PageFileSizeGbForTest;

        internal static bool RepairedByPavise
        {
            get { return Settings.LoadStr(BackupKey, "").Length > 0; }
        }

        internal static bool IsRegistryExplicitlyEmpty()
        {
            object raw;
            if (!CheckupRegistryAccess.Store.TryReadValue(RegistryHive.LocalMachine, MemMgmtKey, ValueName, out raw))
                return false;
            string[] lines = raw as string[];
            if (lines == null) return false;
            foreach (string line in lines)
            {
                if (!string.IsNullOrWhiteSpace(line)) return false;
            }
            return true;
        }

        internal static bool IsSystemManagedConfigured()
        {
            object raw;
            if (!CheckupRegistryAccess.Store.TryReadValue(RegistryHive.LocalMachine, MemMgmtKey, ValueName, out raw))
                return false;
            string[] lines = raw as string[];
            if (lines == null) return false;
            foreach (string line in lines)
            {
                if (IsSystemManagedLine(line)) return true;
            }
            return false;
        }

        private static bool MatchesPaviseApplied(object raw)
        {
            string[] lines = raw as string[];
            if (lines == null) return false;
            int nonEmpty = 0;
            bool matched = false;
            foreach (string line in lines)
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                nonEmpty++;
                if (string.Equals(line.Trim(), SystemManagedEntry, StringComparison.OrdinalIgnoreCase))
                    matched = true;
            }
            return nonEmpty == 1 && matched;
        }

        private static bool IsSystemManagedLine(string line)
        {
            if (string.IsNullOrWhiteSpace(line)) return false;
            string trimmed = line.Trim();
            if (string.Equals(trimmed, SystemManagedEntry, StringComparison.OrdinalIgnoreCase)) return true;
            string[] parts = trimmed.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 1) return parts[0].EndsWith("pagefile.sys", StringComparison.OrdinalIgnoreCase);
            int initialMb, maxMb;
            return parts.Length >= 3
                && parts[0].EndsWith("pagefile.sys", StringComparison.OrdinalIgnoreCase)
                && int.TryParse(parts[parts.Length - 2], NumberStyles.Integer, CultureInfo.InvariantCulture, out initialMb)
                && int.TryParse(parts[parts.Length - 1], NumberStyles.Integer, CultureInfo.InvariantCulture, out maxMb)
                && initialMb == 0 && maxMb == 0;
        }

        internal static bool NeedsRepair()
        {
            if (IsRegistryExplicitlyEmpty()) return true;
            double sizeGb;
            if (PageFileSizeGbForTest != null)
            {
                double? mocked = PageFileSizeGbForTest();
                if (!mocked.HasValue) return false;
                sizeGb = mocked.Value;
            }
            else if (!SystemAudit.TryPageFile(out sizeGb))
            {
                return false;
            }
            return SystemAudit.PageFileLooksDisabled(sizeGb) && !IsSystemManagedConfigured();
        }

        internal static bool PendingReboot(bool currentLooksDisabled)
        {
            return currentLooksDisabled && RepairedByPavise && IsSystemManagedConfigured();
        }

        internal static bool Repair()
        {
            lock (Lk)
            {
                if (!NeedsRepair()) return true;
                object raw;
                string encoded = AbsentToken;
                if (!CheckupRegistryAccess.Store.TrySnapshot(RegistryHive.LocalMachine, MemMgmtKey, ValueName, out raw)) return false;
                if (raw != null)
                {
                    string[] lines = raw as string[];
                    if (lines == null) return false;
                    if (Array.Exists(lines, line => line == null || line.IndexOf(EntrySep) >= 0)) return false;
                    encoded = (lines.Length == 0 || IsAllWhitespace(lines))
                        ? EmptyToken
                        : string.Join(EntrySep.ToString(), lines);
                }
                if (!Settings.SaveStrDurable(BackupKey, encoded)) return false;

                bool ok = CheckupRegistryAccess.Store.WriteMultiString(
                    RegistryHive.LocalMachine, MemMgmtKey, ValueName, new[] { SystemManagedEntry });
                return ok && CheckupRegistryAccess.Store.TrySnapshot(RegistryHive.LocalMachine, MemMgmtKey, ValueName, out raw)
                    && MatchesPaviseApplied(raw);
            }
        }

        private static bool IsAllWhitespace(string[] lines)
        {
            foreach (string line in lines)
            {
                if (!string.IsNullOrWhiteSpace(line)) return false;
            }
            return true;
        }

        internal static bool Restore()
        {
            lock (Lk)
            {
                string raw = Settings.LoadStr(BackupKey, "");
                if (raw.Length == 0) return true;

                // Preserve user's custom pagefile if they changed PagingFiles after Pavise repaired it.
                object live;
                if (!CheckupRegistryAccess.Store.TrySnapshot(RegistryHive.LocalMachine, MemMgmtKey, ValueName, out live)) return false;
                if (!MatchesPaviseApplied(live))
                {
                    return Settings.SaveStrDurable(BackupKey, "") && !RepairedByPavise;
                }

                bool ok;
                if (raw == AbsentToken)
                {
                    ok = CheckupRegistryAccess.Store.DeleteValue(RegistryHive.LocalMachine, MemMgmtKey, ValueName);
                }
                else if (raw == EmptyToken)
                {
                    ok = CheckupRegistryAccess.Store.WriteMultiString(RegistryHive.LocalMachine, MemMgmtKey, ValueName, new string[0]);
                }
                else
                {
                    ok = CheckupRegistryAccess.Store.WriteMultiString(RegistryHive.LocalMachine, MemMgmtKey, ValueName, raw.Split(EntrySep));
                }

                if (ok) ok = Settings.SaveStrDurable(BackupKey, "");
                return ok && !RepairedByPavise;
            }
        }
    }

    internal static class WindowsGameModeTweak
    {
        private const string GameBarKey = "Software\\Microsoft\\GameBar";
        private const string ValueName = "AutoGameModeEnabled";
        internal const string BackupKey = "PrevCheckupGameMode";
        private const string AbsentToken = "__absent__";
        private static readonly object Lk = new object();

        internal static Func<bool> X3dPresentForTest;

        internal static bool RepairedByPavise
        {
            get { return Settings.LoadStr(BackupKey, "").Length > 0; }
        }

        internal static bool NeedsRepair()
        {
            bool x3d = X3dPresentForTest != null
                ? X3dPresentForTest()
                : (CpuTopology.AsymCache && SystemAudit.X3dOptimizerPresent());
            if (!x3d) return false;
            object raw;
            if (!CheckupRegistryAccess.Store.TryReadValue(RegistryHive.CurrentUser, GameBarKey, ValueName, out raw))
                return false;
            return raw is int && (int)raw == 0;
        }

        internal static bool Repair()
        {
            lock (Lk)
            {
                if (!NeedsRepair()) return true;
                object raw;
                if (!CheckupRegistryAccess.Store.TrySnapshot(RegistryHive.CurrentUser, GameBarKey, ValueName, out raw)
                    || !(raw is int) || (int)raw != 0) return false;
                if (!Settings.SaveStrDurable(BackupKey, "0")) return false;
                bool ok = CheckupRegistryAccess.Store.WriteDword(RegistryHive.CurrentUser, GameBarKey, ValueName, 1);
                return ok && CheckupRegistryAccess.Store.TrySnapshot(RegistryHive.CurrentUser, GameBarKey, ValueName, out raw)
                    && raw is int && (int)raw == 1;
            }
        }

        internal static bool Restore()
        {
            lock (Lk)
            {
                string raw = Settings.LoadStr(BackupKey, "");
                if (raw.Length == 0) return true;
                object live;
                // Preserve external subsequent modifications if AutoGameModeEnabled is no longer Pavise's applied 1.
                if (!CheckupRegistryAccess.Store.TrySnapshot(RegistryHive.CurrentUser, GameBarKey, ValueName, out live)) return false;
                if (!(live is int) || (int)live != 1)
                {
                    return Settings.SaveStrDurable(BackupKey, "") && !RepairedByPavise;
                }
                bool ok;
                if (raw == AbsentToken) ok = CheckupRegistryAccess.Store.DeleteValue(RegistryHive.CurrentUser, GameBarKey, ValueName);
                else
                {
                    int val;
                    ok = int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out val)
                        && CheckupRegistryAccess.Store.WriteDword(RegistryHive.CurrentUser, GameBarKey, ValueName, val);
                }
                if (ok) ok = Settings.SaveStrDurable(BackupKey, "");
                return ok && !RepairedByPavise;
            }
        }
    }
}
