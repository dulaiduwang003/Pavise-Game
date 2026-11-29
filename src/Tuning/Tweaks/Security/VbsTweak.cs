using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Management;
using System.Text;
using Microsoft.Win32;

namespace PaviseApp
{
    [Flags]
    internal enum VbsParts
    {
        None = 0,
        MemoryIntegrity = 1,
        VirtualizationSecurity = 2,
        Hypervisor = 4,
        All = MemoryIntegrity | VirtualizationSecurity | Hypervisor
    }

    internal static class VbsTweak
    {
        public struct State
        {
            public bool WmiOk;

            public bool VbsRunning;
        }

        private const string DgKey = "SYSTEM\\CurrentControlSet\\Control\\DeviceGuard";

        private const string HvciKey = DgKey + "\\Scenarios\\HypervisorEnforcedCodeIntegrity";

        private const string VbsValue = "EnableVirtualizationBasedSecurity";
        private const string HypervisorReceiptKey = "PrevHvLaunch";
        private const string LegacyDisabledKey = "VbsDisabledByPavise";
        private const string LegacyPartsKey = "PrevVbsLegacyPartsV1";

        private static readonly ReversibleReg Vbs = new ReversibleReg(Registry.LocalMachine, DgKey, VbsValue, RegistryValueKind.DWord, "PrevVbsEnable");

        private static readonly ReversibleReg Hvci = new ReversibleReg(Registry.LocalMachine, HvciKey, "Enabled", RegistryValueKind.DWord, "PrevVbsHvci");

        private static readonly object lk = new object();

        public static bool DisabledByPavise
        {
            get
            {
                return Settings.Load(LegacyDisabledKey, false);
            }
        }

        internal static bool OwnsState
        {
            get { return OwnedParts != VbsParts.None; }
        }

        internal static VbsParts OwnedParts
        {
            get
            {
                VbsParts receipts = BackedParts();
                VbsParts legacy;
                bool initialized;
                if (!ReadLegacyParts(out legacy, out initialized)) return VbsParts.All;
                if (!initialized && (DisabledByPavise || receipts != VbsParts.None)) return VbsParts.All;
                return legacy | receipts;
            }
        }

        private static VbsParts BackedParts()
        {
            VbsParts parts = VbsParts.None;
            if (Hvci.HasBackup) parts |= VbsParts.MemoryIntegrity;
            if (Vbs.HasBackup) parts |= VbsParts.VirtualizationSecurity;
            if (Settings.LoadStr(HypervisorReceiptKey, "").Length != 0) parts |= VbsParts.Hypervisor;
            return parts;
        }

        private static bool ReadLegacyParts(out VbsParts parts, out bool initialized)
        {
            parts = VbsParts.None;
            initialized = false;
            string stored;
            if (!Settings.TryLoadStr(LegacyPartsKey, out stored)) return false;
            if (stored.Length == 0) return true;
            int mask;
            if (!int.TryParse(stored, NumberStyles.None, CultureInfo.InvariantCulture, out mask) || (mask & ~(int)VbsParts.All) != 0)
                return false;
            initialized = true;
            parts = (VbsParts)mask;
            return true;
        }

        private static bool SaveLegacyParts(VbsParts parts)
        {
            return Settings.SaveStrDurable(LegacyPartsKey, ((int)parts).ToString(CultureInfo.InvariantCulture));
        }

        private static bool InitializePartReceipts(out VbsParts legacy)
        {
            bool initialized;
            if (!ReadLegacyParts(out legacy, out initialized)) return false;
            bool disabled = DisabledByPavise;
            if (!initialized)
            {
                VbsParts backed = BackedParts();
                legacy = disabled || backed != VbsParts.None ? VbsParts.All : VbsParts.None;
                if (disabled && (backed & VbsParts.Hypervisor) == 0 && !Settings.SaveStrDurable(HypervisorReceiptKey, "auto"))
                    return false;
                if (!SaveLegacyParts(legacy)) return false;
            }
            return !disabled || Settings.SaveDurable(LegacyDisabledKey, false);
        }

        internal static bool CurrentlyConfiguredOff()
        {
            return CurrentlyConfiguredOff(VbsParts.All);
        }

        internal static bool CurrentlyConfiguredOff(VbsParts parts)
        {
            if ((parts & VbsParts.MemoryIntegrity) != 0 && !RegistryForPart(VbsParts.MemoryIntegrity).Matches(0, true)) return false;
            if ((parts & VbsParts.VirtualizationSecurity) != 0 && !RegistryForPart(VbsParts.VirtualizationSecurity).Matches(0, true)) return false;
            if ((parts & VbsParts.Hypervisor) == 0) return true;
            bool ok;
            return ReadHvLaunch(out ok) == "off" && ok;
        }

        public static bool BlockedReason(out string reasonKey)
        {
            return BlockedReason(VbsParts.All, out reasonKey);
        }

        private static bool BlockedReason(VbsParts parts, out string reasonKey)
        {
#if PAVISE_SELFTEST
            if (BlockedReasonForTest == null) throw new InvalidOperationException("Unmocked VBS policy query");
            reasonKey = BlockedReasonForTest(parts);
            return reasonKey != null;
#else
            reasonKey = null;
            bool changesVbs = (parts & (VbsParts.VirtualizationSecurity | VbsParts.Hypervisor)) != 0;
            if (changesVbs && ReadDword("SOFTWARE\\Policies\\Microsoft\\Windows\\DeviceGuard", VbsValue) == 1)
            {
                reasonKey = "vbs.blocked.policy";
                return true;
            }
            if ((changesVbs && ReadDword(DgKey, "Locked") == 1) || ReadDword(HvciKey, "Locked") == 1)
            {
                reasonKey = "vbs.blocked.lock";
                return true;
            }
            return false;
#endif
        }

        private static int ReadDword(string path, string name)
        {
            try
            {
                using (RegistryKey registryKey = Registry.LocalMachine.OpenSubKey(path))
                {
                    if (registryKey == null)
                    {
                        return -1;
                    }
                    object value = registryKey.GetValue(name);
                    return (value is int) ? ((int)value) : (-1);
                }
            }
            catch
            {
                return -1;
            }
        }

        public static State Query()
        {
            State result = default(State);
            try
            {
                using (ManagementObjectSearcher managementObjectSearcher = new ManagementObjectSearcher("root\\Microsoft\\Windows\\DeviceGuard", "SELECT VirtualizationBasedSecurityStatus FROM Win32_DeviceGuard"))
                {
                    using (ManagementObjectCollection managementObjectCollection = managementObjectSearcher.Get())
                    {
                        using (ManagementObjectCollection.ManagementObjectEnumerator managementObjectEnumerator = managementObjectCollection.GetEnumerator())
                        {
                            if (managementObjectEnumerator.MoveNext())
                            {
                                ManagementObject managementObject = (ManagementObject)managementObjectEnumerator.Current;
                                using (managementObject)
                                {
                                    result.WmiOk = true;
                                    object instance = managementObject["VirtualizationBasedSecurityStatus"];
                                    if (instance != null)
                                    {
                                        result.VbsRunning = Convert.ToInt32(instance) == 2;
                                    }
                                }
                            }
                        }
                    }
                }
            }
            catch
            {
                result.WmiOk = false;
            }
            return result;
        }

#if PAVISE_SELFTEST
        internal delegate string BcdCall(string args, out int code);
        // 自检构建里关闭和恢复 VBS 整个交给替身 没注入就当场拒绝 HKLM 的设备防护键和启动配置都碰不到
        internal static Func<bool> DisableForTest = null;
        internal static Func<bool> RestoreForTest = null;
        internal static Func<VbsParts, ReversibleReg> RegistryForTest;
        internal static Func<VbsParts, string> BlockedReasonForTest;
        // bcdedit 调用交给替身 没注入同样拒绝 本该交给 bcdedit.exe 的参数只会交到启动进程的接缝 接缝没注入也拒绝
        internal static BcdCall BcdForTest = null;
        internal static BcdCall BcdStartForTest = null;
#endif

        public static bool Disable()
        {
#if PAVISE_SELFTEST
            if (DisableForTest == null) throw new InvalidOperationException("Unmocked VBS disable");
            return DisableForTest();
#else
            return Disable(VbsParts.All);
#endif
        }

        internal static bool Disable(VbsParts parts, Func<bool> prepare = null)
        {
#if PAVISE_PERFLAB
            return false;
#else
            if (parts == VbsParts.None) return true;
            lock (lk)
            {
                string reasonKey;
                if (BlockedReason(parts, out reasonKey))
                    throw new NotSupportedException(Lang.T(reasonKey));

                VbsParts legacy;
                if (!InitializePartReceipts(out legacy)) return false;
                bool applied = true;
                if ((parts & VbsParts.MemoryIntegrity) != 0)
                    applied &= DisableRegistryPart(VbsParts.MemoryIntegrity, prepare);
                if ((parts & VbsParts.VirtualizationSecurity) != 0)
                    applied &= DisableRegistryPart(VbsParts.VirtualizationSecurity, prepare);
                if ((parts & VbsParts.Hypervisor) != 0)
                    applied &= DisableHypervisor(prepare);
                return applied;
            }
#endif
        }

        private static ReversibleReg RegistryForPart(VbsParts part)
        {
#if PAVISE_SELFTEST
            if (RegistryForTest == null) throw new InvalidOperationException("Unmocked VBS registry access");
            return RegistryForTest(part);
#else
            return part == VbsParts.MemoryIntegrity ? Hvci : Vbs;
#endif
        }

        private static bool DisableRegistryPart(VbsParts part, Func<bool> prepare)
        {
            ReversibleReg registry = RegistryForPart(part);
            return registry.Matches(0, true) || ((prepare == null || prepare()) && registry.Apply(0));
        }

        private static bool DisableHypervisor(Func<bool> prepare)
        {
            bool read;
            string current = ReadHvLaunch(out read);
            if (!read)
            {
                Logger.Error(Lang.T("log.vbstweak.1"));
                return false;
            }
            if (current == "off") return true;

            string original;
            if (!Settings.TryLoadStr(HypervisorReceiptKey, out original)) return false;
            if (original.Length == 0 && !Settings.SaveStrDurable(HypervisorReceiptKey, current)) return false;
            return (prepare == null || prepare()) && WriteHvLaunch("off");
        }

        public static bool Restore()
        {
#if PAVISE_SELFTEST
            if (RestoreForTest == null) throw new InvalidOperationException("Unmocked VBS restore");
            return RestoreForTest();
#else
            try
            {
                return Restore(VbsParts.All);
            }
            catch (Exception error)
            {
                Logger.Info(() => Lang.T("log.vbstweak.13") + error.Message);
                return false;
            }
#endif
        }

        internal static bool Restore(VbsParts parts, Func<bool> prepare = null)
        {
#if PAVISE_PERFLAB
            return (OwnedParts & parts) == 0;
#else
            lock (lk)
            {
                if ((OwnedParts & parts) == 0) return true;
                VbsParts legacy;
                if (!InitializePartReceipts(out legacy)) return false;

                VbsParts restored = VbsParts.None;
                if ((parts & VbsParts.MemoryIntegrity) != 0 &&
                    (!Hvci.HasBackup || RegistryForPart(VbsParts.MemoryIntegrity).Restore(prepare, 0)))
                    restored |= VbsParts.MemoryIntegrity;
                if ((parts & VbsParts.VirtualizationSecurity) != 0 &&
                    (!Vbs.HasBackup || RegistryForPart(VbsParts.VirtualizationSecurity).Restore(prepare, 0)))
                    restored |= VbsParts.VirtualizationSecurity;
                if ((parts & VbsParts.Hypervisor) != 0 && RestoreHypervisor(prepare))
                    restored |= VbsParts.Hypervisor;

                VbsParts remaining = legacy & ~restored;
                return (remaining == legacy || SaveLegacyParts(remaining)) && restored == parts;
            }
#endif
        }

        private static bool RestoreHypervisor(Func<bool> prepare)
        {
            string receipt;
            if (!Settings.TryLoadStr(HypervisorReceiptKey, out receipt)) return false;
            if (receipt.Length == 0) return true;

            bool read;
            string current = ReadHvLaunch(out read);
            if (!read) return false;
            string original = NormHvLaunch(receipt);
            if (ShouldRestoreHvLaunch(current, original) &&
                ((prepare != null && !prepare()) || !WriteHvLaunch(original)))
                return false;
            return Settings.SaveStrDurable(HypervisorReceiptKey, "");
        }

        private static bool WriteHvLaunch(string launch)
        {
            int code;
            RunBcd(launch == ReversibleReg.Absent ? "/deletevalue hypervisorlaunchtype" : "/set hypervisorlaunchtype " + launch, out code);
            if (code != 0) return false;
            bool read;
            return ReadHvLaunch(out read) == launch && read;
        }

        internal static bool ShouldRestoreHvLaunch(string current, string original)
        {
            if (current == "off")
            {
                return current != original;
            }
            return false;
        }

        private static string ReadHvLaunch(out bool ok)
        {
            int code;
            string runBcdResult = RunBcd("/enum {current}", out code);
            ok = code == 0 && !string.IsNullOrEmpty(runBcdResult);
            if (!ok)
            {
                return null;
            }
            string[] runBcdResultParts = runBcdResult.Split('\n');
            foreach (string entryText in runBcdResultParts)
            {
                string entryTextTrimmed = entryText.Trim();
                if (entryTextTrimmed.StartsWith("hypervisorlaunchtype", StringComparison.OrdinalIgnoreCase))
                {
                    string[] entryTextTrimmedParts = entryTextTrimmed.Split(new char[2] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                    if (entryTextTrimmedParts.Length >= 2)
                    {
                        return NormHvLaunch(entryTextTrimmedParts[entryTextTrimmedParts.Length - 1]);
                    }
                }
            }
            return ReversibleReg.Absent;
        }

        private static string NormHvLaunch(string s)
        {
            if (string.IsNullOrEmpty(s))
            {
                return "auto";
            }
            if (s == ReversibleReg.Absent)
            {
                return ReversibleReg.Absent;
            }
            switch (s.Trim().ToLowerInvariant())
            {
            case "off":
                return "off";
            case "on":
                return "on";
            case "optout":
                return "optout";
            default:
                return "auto";
            }
        }

        internal static string RunBcd(string args, out int code)
        {
#if PAVISE_SELFTEST
            if (BcdForTest == null) throw new InvalidOperationException("Unmocked VBS bcdedit call");
            if (BcdForTest != null) return BcdForTest(args, out code);
            return StartBcd(args, out code);
#else
            code = -1;
            try
            {
                ProcessStartInfo processStartInfo = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "bcdedit.exe"), args);
                processStartInfo.CreateNoWindow = true;
                processStartInfo.UseShellExecute = false;
                processStartInfo.RedirectStandardOutput = true;
                processStartInfo.RedirectStandardError = true;
                using (Process process = Process.Start(processStartInfo))
                {
                    StringBuilder sb = new StringBuilder();
                    process.OutputDataReceived += delegate(object s, DataReceivedEventArgs e)
                    {
                        if (e.Data != null)
                        {
                            lock (sb)
                            {
                                sb.Append(e.Data).Append('\n');
                            }
                        }
                    };
                    process.ErrorDataReceived += delegate
                    {
                    };
                    process.BeginOutputReadLine();
                    process.BeginErrorReadLine();
                    if (!process.WaitForExit(15000))
                    {
                        try
                        {
                            process.Kill();
                        }
                        catch
                        {
                        }
                        Logger.Info(() => Lang.T("log.vbstweak.14") + args + " ");
                        return "";
                    }
                    process.WaitForExit();
                    code = process.ExitCode;
                    lock (sb)
                    {
                        return sb.ToString();
                    }
                }
            }
            catch
            {
                return "";
            }
#endif
        }
#if PAVISE_SELFTEST
        internal static string StartBcd(string args, out int code)
        {
            if (BcdStartForTest == null) throw new InvalidOperationException("Selftest builds cannot start bcdedit.exe for VBS");
            return BcdStartForTest(args, out code);
        }
#endif
    }
}
