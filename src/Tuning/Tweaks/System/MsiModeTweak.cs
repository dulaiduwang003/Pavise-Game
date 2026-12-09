using System;
using System.Collections.Generic;
using Microsoft.Win32;

namespace PaviseApp
{
    internal static class MsiModeTweak
    {
        internal struct Candidate
        {
            public string InstanceId;

            public string Description;

            public bool HasKey;

            public int? Value;
        }


        private const string MsiLeaf = "Device Parameters\\Interrupt Management\\MessageSignaledInterruptProperties";

        private const string ListKey = "MsiList";

        private const string FlagKey = "MsiOnByPavise";

        private static readonly object lk = new object();

        public static bool EnabledByPavise
        {
            get
            {
                return Settings.Load(FlagKey, false);
            }
        }

        internal static int? ParseMsiSupportedValue(object raw)
        {
            if (raw == null)
            {
                return null;
            }
            if (raw is int)
            {
                return new int?((int)raw);
            }
            if (raw is uint)
            {
                uint unsigned = (uint)raw;
                return unsigned <= (uint)int.MaxValue ? new int?((int)unsigned) : null;
            }
            if (raw is long)
            {
                long wide = (long)raw;
                return (wide >= int.MinValue && wide <= int.MaxValue) ? new int?((int)wide) : null;
            }
            return null;
        }

        internal static string CleanDescription(string deviceDesc, string friendlyName, string instanceId)
        {
            string raw = !string.IsNullOrEmpty(friendlyName) ? friendlyName : deviceDesc;
            if (!string.IsNullOrEmpty(raw))
            {
                raw = raw.Trim().TrimEnd(';').Trim();
                int matchIndex = raw.LastIndexOf(';');
                if (matchIndex >= 0 && matchIndex + 1 < raw.Length)
                {
                    raw = raw.Substring(matchIndex + 1).Trim();
                }
            }
            return string.IsNullOrEmpty(raw) ? instanceId : raw;
        }

        internal static Candidate BuildCandidate(string instanceId, string deviceDesc, string friendlyName, bool hasMsiKey, object msiSupportedRaw)
        {
            Candidate candidate = default(Candidate);
            candidate.InstanceId = instanceId;
            candidate.Description = CleanDescription(deviceDesc, friendlyName, instanceId);
            candidate.HasKey = hasMsiKey;
            candidate.Value = ParseMsiSupportedValue(msiSupportedRaw);
            return candidate;
        }

        internal static bool IsDisabledCandidate(Candidate candidate)
        {
            return candidate.HasKey && candidate.Value.HasValue && candidate.Value.Value == 0;
        }

        internal static List<Candidate> DisabledFrom(IEnumerable<Candidate> candidates)
        {
            List<Candidate> list = new List<Candidate>();
            if (candidates == null)
            {
                return list;
            }
            foreach (Candidate item in candidates)
            {
                if (IsDisabledCandidate(item))
                {
                    list.Add(item);
                }
            }
            return list;
        }

        public static List<Candidate> Scan()
        {
            List<Candidate> list = new List<Candidate>();
            HashSet<string> hashSet;
            try
            {
                hashSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (string item2 in PresentDevices.ByClass(new Guid("4d36e968-e325-11ce-bfc1-08002be10318")))
                {
                    if (!string.IsNullOrEmpty(item2))
                    {
                        hashSet.Add(item2);
                    }
                }
            }
            catch
            {
                return list;
            }
            if (hashSet.Count == 0)
            {
                return list;
            }
            try
            {
                using (RegistryKey registryKey = Registry.LocalMachine.OpenSubKey("SYSTEM\\CurrentControlSet\\Enum\\PCI"))
                {
                    if (registryKey == null)
                    {
                        return list;
                    }
                    string[] subKeyNames = registryKey.GetSubKeyNames();
                    foreach (string entryKey in subKeyNames)
                    {
                        try
                        {
                            using (RegistryKey registryKey2 = registryKey.OpenSubKey(entryKey))
                            {
                                if (registryKey2 == null)
                                {
                                    continue;
                                }
                                string[] subKeyNames2 = registryKey2.GetSubKeyNames();
                                foreach (string entryKey2 in subKeyNames2)
                                {
                                    try
                                    {
                                        using (RegistryKey registryKey3 = registryKey2.OpenSubKey(entryKey2))
                                        {
                                            if (registryKey3 == null)
                                            {
                                                continue;
                                            }
                                            string deviceClass = registryKey3.GetValue("Class") as string;
                                            string classGuid = registryKey3.GetValue("ClassGUID") as string;
                                            if (!string.Equals(deviceClass, "Display", StringComparison.OrdinalIgnoreCase)
                                                && !string.Equals(classGuid, "{4d36e968-e325-11ce-bfc1-08002be10318}", StringComparison.OrdinalIgnoreCase))
                                            {
                                                continue;
                                            }
                                            string instanceIdValue = "PCI\\" + entryKey + "\\" + entryKey2;
                                            if (!hashSet.Contains(instanceIdValue))
                                            {
                                                continue;
                                            }
                                            string deviceDesc = registryKey3.GetValue("DeviceDesc") as string;
                                            string friendlyName = registryKey3.GetValue("FriendlyName") as string;
                                            bool hasMsiKey = false;
                                            object msiValue = null;
                                            try
                                            {
                                                using (RegistryKey registryKey4 = registryKey3.OpenSubKey(MsiLeaf))
                                                {
                                                    if (registryKey4 != null)
                                                    {
                                                        hasMsiKey = true;
                                                        msiValue = registryKey4.GetValue("MSISupported");
                                                    }
                                                }
                                            }
                                            catch
                                            {
                                            }
                                            list.Add(BuildCandidate(instanceIdValue, deviceDesc, friendlyName, hasMsiKey, msiValue));
                                        }
                                    }
                                    catch
                                    {
                                    }
                                }
                            }
                        }
                        catch
                        {
                        }
                    }
                }
            }
            catch
            {
            }
            return list;
        }

        public static List<Candidate> Disabled()
        {
            return DisabledFrom(Scan());
        }

        public static bool Enable()
        {
            lock (lk)
            {
                List<Candidate> list = Disabled();
                if (list.Count == 0)
                {
                    Logger.Log(() => Lang.T("log.msimodetweak.1"));
                    return true;
                }
                List<string> list2 = new List<string>();
                foreach (Candidate item in list)
                {
                    if (Reg(item.InstanceId).Apply(1) || Reg(item.InstanceId).HasBackup)
                    {
                        list2.Add(item.InstanceId);
                    }
                    else
                    {
                        Logger.Info(() => Lang.T("log.msimodetweak.2") + item.Description);
                    }
                }
                if (list2.Count == 0)
                {
                    Logger.Error("显卡 MSI 修复未生效", "GPU MSI repair did not take effect");
                    return false;
                }
                if (!Settings.SaveStr("MsiList", string.Join(";", list2.ToArray())))
                {
                    foreach (string item2 in list2)
                    {
                        Reg(item2).Restore();
                    }
                    Logger.Error(() => Lang.T("log.msimodetweak.3"));
                    return false;
                }
                Settings.Save(FlagKey, true);
                Logger.Warn(() => Lang.T("log.msimodetweak.4") + list2.Count + Lang.T("log.msimodetweak.5"));
                return true;
            }
        }

        public static bool HasResidue()
        {
            if (!Settings.Load(FlagKey, false))
            {
                return ParseList(Settings.LoadStr("MsiList", "")).Length > 0;
            }
            return true;
        }

        public static bool Restore()
        {
            lock (lk)
            {
                bool restoreSucceeded = true;
                string[] list = ParseList(Settings.LoadStr("MsiList", ""));
                foreach (string instanceId in list)
                {
                    restoreSucceeded &= Reg(instanceId).Restore();
                }
                if (restoreSucceeded)
                {
                    Settings.SaveStr("MsiList", "");
                    Settings.Save(FlagKey, false);
                }
                return restoreSucceeded;
            }
        }

        private static ReversibleReg Reg(string instanceId)
        {
            return new ReversibleReg(Registry.LocalMachine, "SYSTEM\\CurrentControlSet\\Enum\\" + instanceId + "\\Device Parameters\\Interrupt Management\\MessageSignaledInterruptProperties", "MSISupported", RegistryValueKind.DWord, "Msi_" + instanceId.Replace('\\', '_'));
        }

        internal static string[] ParseList(string raw)
        {
            return (raw ?? "").Split(new char[1] { ';' }, StringSplitOptions.RemoveEmptyEntries);
        }
    }
}
