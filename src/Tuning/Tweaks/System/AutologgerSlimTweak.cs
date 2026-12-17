using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Microsoft.Win32;

namespace PaviseApp
{
    internal interface IAutologgerStore
    {
        bool TryReadStart(string sessionName, out int startValue);
        bool WriteStart(string sessionName, int startValue);
    }

    // 内核常驻冗余 ETW 追踪会话（WMI\Autologger）瘦身：仅关闭已存在且 Start=1 的 9 个纯诊断/电源研究/SSD 冗余会话
    // 严格不碰 EventLog-System/Application/Security、网络/Wi-Fi 追踪以及任何 Pavise 依赖通道
    internal static class AutologgerSlimTweak
    {
        internal const string PreferenceKey = "EnvKernelAutologgersV1";
        internal const string ReceiptKey = "AutologgerSlimReceiptV1";
        internal const string AutologgerRootPath = @"SYSTEM\CurrentControlSet\Control\WMI\Autologger";

        internal static readonly string[] TargetSessions = new string[]
        {
            "DiagTrack-Listener",
            "AutoLogger-Diagtrack-Listener",
            "DiagLog",
            "ReadyBoot",
            "CloudFilesDiagnosticEventListener",
            "WdiContextLog",
            "SQMLogger",
            "ScreenOnPowerStudyTraceSession",
            "SleepStudy"
        };

        private static readonly object sync = new object();

#if PAVISE_SELFTEST
        internal static IAutologgerStore StoreForTest;
#endif
        private static readonly IAutologgerStore DefaultStore = new WindowsAutologgerStore();

        private static IAutologgerStore Store
        {
            get
            {
#if PAVISE_SELFTEST
                if (StoreForTest == null) throw new InvalidOperationException("Unmocked autologger store");
                return StoreForTest;
#else
                return DefaultStore;
#endif
            }
        }

        internal sealed class ReceiptItem
        {
            internal string SessionName;
            internal int OriginalStart;
        }

        internal static bool HasResidue
        {
            get
            {
                string raw;
                return !Settings.TryLoadStr(ReceiptKey, out raw) || !string.IsNullOrEmpty(raw);
            }
        }

        internal static bool Apply(Func<bool> prepare, out bool changed)
        {
            changed = false;
            lock (sync)
            {
                string existingRaw;
                if (!Settings.TryLoadStr(ReceiptKey, out existingRaw)) return false;

                var receiptByName = new Dictionary<string, ReceiptItem>(StringComparer.OrdinalIgnoreCase);
                if (!string.IsNullOrEmpty(existingRaw))
                {
                    List<ReceiptItem> parsed;
                    if (!TryDecodeReceipt(existingRaw, out parsed)) return false;
                    foreach (ReceiptItem item in parsed) receiptByName[item.SessionName] = item;
                }

                IAutologgerStore store = Store;
                var toDisable = new List<string>();
                foreach (string session in TargetSessions)
                {
                    int current;
                    if (!store.TryReadStart(session, out current)) continue;
                    if (current == 1)
                    {
                        toDisable.Add(session);
                        if (!receiptByName.ContainsKey(session))
                        {
                            receiptByName[session] = new ReceiptItem { SessionName = session, OriginalStart = current };
                        }
                    }
                }

                if (toDisable.Count == 0)
                {
                    return true;
                }

                if (prepare != null && !prepare()) return false;

                // 先持久化原值回执，再写入注册表 Start=0，确保异常中断后仍可按原值精确还原
                if (!Settings.SaveStrDurable(ReceiptKey, EncodeReceipt(receiptByName.Values))) return false;

                int disabledNow = 0;
                bool allSucceeded = true;
                foreach (string session in toDisable)
                {
                    if (store.WriteStart(session, 0))
                    {
                        disabledNow++;
                        changed = true;
                    }
                    else
                    {
                        allSucceeded = false;
                    }
                }

                if (disabledNow > 0)
                {
                    Logger.Info(Logger.Format("内核常驻追踪瘦身：已停用冗余 Autologger={0}（重启后生效）",
                        "Kernel autologger slimming: disabled redundant Autologger sessions={0} (effective after restart)", disabledNow));
                }
                return allSucceeded;
            }
        }

        internal static bool Restore()
        {
            bool ignored;
            return Restore(null, out ignored);
        }

        internal static bool Restore(Func<bool> prepare, out bool changed)
        {
            changed = false;
            lock (sync)
            {
                string raw;
                if (!Settings.TryLoadStr(ReceiptKey, out raw)) return false;
                if (string.IsNullOrEmpty(raw)) return true;

                List<ReceiptItem> items;
                if (!TryDecodeReceipt(raw, out items)) return false;

                IAutologgerStore store = Store;
                var remaining = new List<ReceiptItem>();
                bool prepared = false;
                int restoredNow = 0;

                foreach (ReceiptItem item in items)
                {
                    int current;
                    // 键已不存在、值已等于原值、或外部已改成非 0 的其他值时均不覆盖外部改动，直接结清归属
                    if (!store.TryReadStart(item.SessionName, out current)
                        || current == item.OriginalStart
                        || current != 0)
                    {
                        continue;
                    }

                    if (prepare != null && !prepared)
                    {
                        if (!prepare())
                        {
                            remaining.Add(item);
                            continue;
                        }
                        prepared = true;
                    }

                    if (store.WriteStart(item.SessionName, item.OriginalStart))
                    {
                        changed = true;
                        restoredNow++;
                    }
                    else
                    {
                        remaining.Add(item);
                    }
                }

                bool saved = Settings.SaveStrDurable(ReceiptKey, remaining.Count == 0 ? "" : EncodeReceipt(remaining));
                if (restoredNow > 0)
                {
                    Logger.Info(Logger.Format("内核常驻追踪恢复：已还原 Autologger={0}（重启后生效）",
                        "Kernel autologger restore: restored Autologger sessions={0} (effective after restart)", restoredNow));
                }
                return saved && remaining.Count == 0;
            }
        }

        private static string EncodeReceipt(IEnumerable<ReceiptItem> items)
        {
            var sb = new StringBuilder();
            sb.Append("v1|");
            bool first = true;
            foreach (ReceiptItem item in items)
            {
                if (!first) sb.Append(';');
                first = false;
                sb.Append(ToB64(item.SessionName)).Append(',').Append(item.OriginalStart.ToString(CultureInfo.InvariantCulture));
            }
            return sb.ToString();
        }

        private static bool IsTargetSession(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            for (int i = 0; i < TargetSessions.Length; i++)
            {
                if (string.Equals(TargetSessions[i], name, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        private static bool TryDecodeReceipt(string raw, out List<ReceiptItem> items)
        {
            items = new List<ReceiptItem>();
            if (string.IsNullOrEmpty(raw) || !raw.StartsWith("v1|", StringComparison.Ordinal) || raw.Length > 65536)
                return false;
            string body = raw.Substring(3);
            if (body.Length == 0) return true;
            foreach (string part in body.Split(';'))
            {
                string[] fields = part.Split(',');
                string name;
                int original;
                if (fields.Length != 2 || !FromB64(fields[0], out name) || !IsTargetSession(name)
                    || !int.TryParse(fields[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out original))
                    return false;
                items.Add(new ReceiptItem { SessionName = name, OriginalStart = original });
            }
            return true;
        }

        private static string ToB64(string text)
        {
            return Convert.ToBase64String(Encoding.UTF8.GetBytes(text ?? ""));
        }

        private static bool FromB64(string encoded, out string text)
        {
            text = null;
            try
            {
                text = new UTF8Encoding(false, true).GetString(Convert.FromBase64String(encoded ?? ""));
                return true;
            }
            catch
            {
                return false;
            }
        }

        private sealed class WindowsAutologgerStore : IAutologgerStore
        {
            public bool TryReadStart(string sessionName, out int startValue)
            {
                startValue = 0;
                if (string.IsNullOrEmpty(sessionName)) return false;
                try
                {
                    using (RegistryKey hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
                    using (RegistryKey key = hklm.OpenSubKey(AutologgerRootPath + "\\" + sessionName, false))
                    {
                        if (key == null) return false;
                        object raw = key.GetValue("Start", null, RegistryValueOptions.DoNotExpandEnvironmentNames);
                        if (raw == null || key.GetValueKind("Start") != RegistryValueKind.DWord || !(raw is int))
                            return false;
                        startValue = (int)raw;
                        return true;
                    }
                }
                catch
                {
                    return false;
                }
            }

            public bool WriteStart(string sessionName, int startValue)
            {
                if (string.IsNullOrEmpty(sessionName)) return false;
                try
                {
                    using (RegistryKey hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
                    using (RegistryKey key = hklm.OpenSubKey(AutologgerRootPath + "\\" + sessionName, true))
                    {
                        if (key == null) return false;
                        key.SetValue("Start", startValue, RegistryValueKind.DWord);
                        object readback = key.GetValue("Start", null, RegistryValueOptions.DoNotExpandEnvironmentNames);
                        return readback is int && (int)readback == startValue;
                    }
                }
                catch
                {
                    return false;
                }
            }
        }
    }
}
