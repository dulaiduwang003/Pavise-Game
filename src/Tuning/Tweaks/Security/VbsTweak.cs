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

        // 已经是关的就不用改 策略或锁定强制时以 VBS 实际没在运行为准
        internal static bool AlreadyOff(VbsParts parts)
        {
            return CurrentlyConfiguredOff(parts) && (BlockedState(parts) == null || !VbsRunning());
        }

        internal static string BlockedState(VbsParts parts)
        {
#if PAVISE_SELFTEST
            if (BlockedStateForTest == null) throw new InvalidOperationException("Unmocked VBS policy query");
            return BlockedStateForTest(parts);
#else
            const string policyKey = "SOFTWARE\\Policies\\Microsoft\\Windows\\DeviceGuard";
            bool changesVbs = ChangesVbs(parts);
            int? vbs = null, platform = null, vbsLock = null, hvci, hvciLock;
            if (parts == VbsParts.None) return null;
            bool known = TryReadDword(policyKey, "HypervisorEnforcedCodeIntegrity", out hvci);
            known &= TryReadDword(HvciKey, "Locked", out hvciLock);
            if (changesVbs)
            {
                known &= TryReadDword(policyKey, VbsValue, out vbs);
                known &= TryReadDword(policyKey, "RequirePlatformSecurityFeatures", out platform);
                known &= TryReadDword(DgKey, "Locked", out vbsLock);
            }
            return ClassifyBlockedState(parts, vbs, hvci, platform, vbsLock, hvciLock) ?? (known ? null : "unverified");
#endif
        }

        private static bool ChangesVbs(VbsParts parts)
        {
            return (parts & (VbsParts.VirtualizationSecurity | VbsParts.Hypervisor)) != 0;
        }

        internal static string ClassifyBlockedState(VbsParts parts, int? vbs, int? hvci, int? platform, int? vbsLock, int? hvciLock)
        {
            if (parts == VbsParts.None) return null;
            bool changesVbs = ChangesVbs(parts);
            if ((changesVbs && (vbs == 1 || (vbs != 0 && platform.GetValueOrDefault() > 0)))
                || hvci == 1 || hvci == 2)
                return "policy-forced";
            return (changesVbs && vbsLock == 1) || hvciLock == 1 ? "uefi-locked" : null;
        }

        private static bool TryReadDword(string path, string name, out int? result)
        {
            result = null;
            try
            {
                using (RegistryKey key = Registry.LocalMachine.OpenSubKey(path))
                {
                    object value = key == null ? null : key.GetValue(name);
                    result = value as int?;
                    return value == null || result.HasValue;
                }
            }
            catch
            {
                return false;
            }
        }

        // 查不到就当在运行 不放行
        private static bool VbsRunning()
        {
            bool running = true;
            try
            {
                using (var searcher = new ManagementObjectSearcher("root\\Microsoft\\Windows\\DeviceGuard", "SELECT VirtualizationBasedSecurityStatus FROM Win32_DeviceGuard"))
                using (ManagementObjectCollection found = searcher.Get())
                    foreach (ManagementObject item in found)
                        using (item)
                        {
                            object status = item["VirtualizationBasedSecurityStatus"];
                            if (status != null) running = Convert.ToInt32(status) == 2;
                        }
            }
            catch (Exception error)
            {
                Logger.Info(Logger.Format("VBS 运行状态读取失败 | {0}", "VBS running state read failed | {0}", error.Message));
            }
            return running;
        }

#if PAVISE_SELFTEST
        internal delegate string BcdCall(string args, out int code);
        // 自检构建里关闭和恢复 VBS 整个交给替身 没注入就当场拒绝 HKLM 的设备防护键和启动配置都碰不到
        internal static Func<bool> DisableForTest = null;
        internal static Func<bool> RestoreForTest = null;
        internal static Func<VbsParts, ReversibleReg> RegistryForTest;
        internal static Func<VbsParts, string> BlockedStateForTest;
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
                string blocked = BlockedState(parts);
                if (blocked != null)
                {
                    if (AlreadyOff(parts)) return true;
                    throw new NotSupportedException(blocked);
                }

                VbsParts legacy;
                if (!InitializePartReceipts(out legacy))
                {
                    Logger.Error(Lang.T("log.vbstweak.15"));
                    return false;
                }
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
            if (!Settings.TryLoadStr(HypervisorReceiptKey, out original)
                || original.Length == 0 && !Settings.SaveStrDurable(HypervisorReceiptKey, current))
            {
                Logger.Error(Lang.T("log.vbstweak.15"));
                return false;
            }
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
            string output = RunBcd(launch == ReversibleReg.Absent ? "/deletevalue hypervisorlaunchtype" : "/set hypervisorlaunchtype " + launch, out code);
            bool read = false;
            string current = code == 0 ? ReadHvLaunch(out read) : null;
            if (read && current == launch) return true;
            Logger.Error(Lang.T("log.vbstweak.3") + code + " | " + (code == 0 ? current : output.Trim()));
            return false;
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
            catch (Exception error)
            {
                Logger.Error("bcdedit " + args + " | " + error.Message);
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
