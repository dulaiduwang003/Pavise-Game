using System;
using System.Collections.Generic;
using System.IO;
using System.Security;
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

        public static List<Candidate> Scan()
        {
            var candidates = new List<Candidate>();
            List<string> present;
            try { present = PresentDevices.ByClass(new Guid("4d36e968-e325-11ce-bfc1-08002be10318")); }
            catch { return candidates; }

            // 已由 SetupAPI 按 Display 类 GUID 核验 不依赖枚举项中的 Class 文本
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string id in present)
            {
                if (string.IsNullOrEmpty(id) || !id.StartsWith("PCI\\", StringComparison.OrdinalIgnoreCase) || !seen.Add(id))
                    continue;
                try
                {
                    using (RegistryKey device = Registry.LocalMachine.OpenSubKey("SYSTEM\\CurrentControlSet\\Enum\\" + id))
                    {
                        if (device == null) continue;
                        string description = device.GetValue("FriendlyName") as string;
                        if (string.IsNullOrWhiteSpace(description)) description = device.GetValue("DeviceDesc") as string;
                        if (!string.IsNullOrEmpty(description)) description = description.Substring(description.LastIndexOf(';') + 1).Trim();
                        using (RegistryKey msi = device.OpenSubKey(MsiLeaf))
                        {
                            object value = msi == null ? null : msi.GetValue("MSISupported");
                            candidates.Add(new Candidate
                            {
                                InstanceId = id,
                                Description = string.IsNullOrWhiteSpace(description) ? id : description,
                                HasKey = msi != null,
                                Value = value as int?
                            });
                        }
                    }
                }
                catch (UnauthorizedAccessException) { }
                catch (SecurityException) { }
                catch (IOException) { }
            }
            return candidates;
        }

        public static List<Candidate> Disabled()
        {
            List<Candidate> list = new List<Candidate>();
            foreach (Candidate item in Scan())
            {
                if (!item.HasKey)
                {
                    continue;
                }
                int? value = item.Value;
                if (value.HasValue)
                {
                    int? value2 = item.Value;
                    if (value2.Value == 0)
                    {
                        list.Add(item);
                    }
                }
            }
            return list;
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
                // 重启显卡驱动让 MSI 立即生效 无法立即重启的显卡恢复原值
                foreach (string id in list2.ToArray())
                {
                    string detail;
                    IrqRestartResult restart;
                    try { restart = IrqDeviceRestart.Restart(id, out detail); }
                    catch (Exception e) { restart = IrqRestartResult.Failed; detail = e.Message; }
                    if (restart == IrqRestartResult.Restarted) continue;
                    Reg(id).Restore();
                    list2.Remove(id);
                    Logger.Warn(Logger.Format("MSI 修复 {0} | 显卡驱动无法立即重启，已恢复原值 {1}", "MSI fix {0} | The display driver could not restart now; original value restored {1}", id, detail));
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
                    bool restored = Reg(instanceId).Restore();
                    restoreSucceeded &= restored;
                    // 原设置立即生效 显卡驱动无法立即重启时在它下次启动时生效
                    string detail;
                    if (restored) { try { IrqDeviceRestart.Restart(instanceId, out detail); } catch { } }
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
