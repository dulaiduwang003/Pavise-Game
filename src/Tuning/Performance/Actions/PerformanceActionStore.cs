using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace PaviseApp
{
    internal static class PerformanceActionStore
    {
        internal sealed class Receipt
        {
            internal string Id;

            internal string Target;

            internal string Original;

            internal string Expected;

            internal bool Committed;
        }

        internal const string ListKey = "PerformanceActionReceiptsV1";

        private static readonly object gate = new object();

        [ThreadStatic]
        private static string lastChangeFailure;

        internal static string LastChangeFailure
        {
            get
            {
                return lastChangeFailure;
            }
        }

        private static bool ChangeFailed(string reason)
        {
            lastChangeFailure = reason;
            return false;
        }

        internal static string Slot(string id, string target)
        {
            using (SHA256 sHA = SHA256.Create())
            {
                return "PerformanceReceipt_" + BitConverter.ToString(sHA.ComputeHash(Encoding.UTF8.GetBytes(id + "\n" + target.ToUpperInvariant()))).Replace("-", "");
            }
        }

        private static string Encode(string value)
        {
            return Convert.ToBase64String(Encoding.UTF8.GetBytes(value ?? ""));
        }

        private static string Decode(string value)
        {
            return Encoding.UTF8.GetString(Convert.FromBase64String(value));
        }

        internal static string Pack(Receipt r)
        {
            return (r.Committed ? "1" : "0") + "|" + Encode(r.Id) + "|" + Encode(r.Target) + "|" + Encode(r.Original) + "|" + Encode(r.Expected);
        }

        internal static Receipt Unpack(string text)
        {
            string[] parts = (text ?? "").Split('|');
            if (parts.Length != 5 || (parts[0] != "0" && parts[0] != "1"))
            {
                throw new FormatException("Invalid performance receipt");
            }
            Receipt receipt = new Receipt();
            receipt.Committed = parts[0] == "1";
            receipt.Id = Decode(parts[1]);
            receipt.Target = Decode(parts[2]);
            receipt.Original = Decode(parts[3]);
            receipt.Expected = Decode(parts[4]);
            return receipt;
        }

        private static string Read(string key)
        {
            string value;
            if (!Settings.TryLoadStr(key, out value))
            {
                throw new InvalidOperationException("Unreadable performance receipt");
            }
            return value ?? "";
        }

        private static bool Save(string key, string value)
        {
            if (Settings.SaveStrDurable(key, value))
            {
                return Read(key) == value;
            }
            return false;
        }

        private static List<string> Keys()
        {
            List<string> list2 = new List<string>();
            HashSet<string> hashSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            string[] readParts = Read("PerformanceActionReceiptsV1").Split(new char[1] { ';' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (string item in readParts)
            {
                if (hashSet.Add(item))
                {
                    list2.Add(item);
                }
            }
            string[] names;
            if (!Settings.TryLoadStoredNames("PerformanceReceipt_", out names))
            {
                throw new InvalidOperationException("Unreadable performance receipt names");
            }
            string[] namesSnapshot = names;
            foreach (string item2 in namesSnapshot)
            {
                if (hashSet.Add(item2))
                {
                    list2.Add(item2);
                }
            }
            foreach (string item3 in list2)
            {
                bool receiptKey = item3.StartsWith("PerformanceReceipt_", StringComparison.OrdinalIgnoreCase) && item3.Length == "PerformanceReceipt_".Length + 64;
                int processedCount = "PerformanceReceipt_".Length;
                while (receiptKey && processedCount < item3.Length)
                {
                    receiptKey = (item3[processedCount] >= '0' && item3[processedCount] <= '9') || (item3[processedCount] >= 'a' && item3[processedCount] <= 'f') || (item3[processedCount] >= 'A' && item3[processedCount] <= 'F');
                    processedCount++;
                }
                if (!receiptKey)
                {
                    throw new FormatException("Invalid performance receipt key: " + item3);
                }
            }
            return list2;
        }

        internal static List<Receipt> All()
        {
            lock (gate)
            {
                List<Receipt> list = new List<Receipt>();
                foreach (string item3 in Keys())
                {
                    string readResult = Read(item3);
                    if (readResult.Length != 0)
                    {
                        Receipt receipt = Unpack(readResult);
                        if (string.IsNullOrEmpty(receipt.Id) || string.IsNullOrEmpty(receipt.Target) || !string.Equals(item3, Slot(receipt.Id, receipt.Target), StringComparison.OrdinalIgnoreCase))
                        {
                            throw new FormatException("Invalid performance receipt ownership: " + item3);
                        }
                        list.Add(receipt);
                    }
                }
                return list;
            }
        }

        // 这几项功能已经删掉 它们的恢复记录只丢弃 不改系统里的值
        internal static readonly string[] RemovedIds = new string[13] { "AutoGameMitigationsV1", "AutoOpenGlThreadsV1", "EnvStorageIdleV1", "EnvStorageRuntimeV1", "EnvStorageD3ColdV1", "EnvPrivacyBackgroundGlobalV1",
            "AutoNtfsShortNamesV1", "EnvNtfsLastAccessV1", "EnvQuantumProfileV1", "MatchVisualEffectsV1", "AutoBackgroundFpsV1", "AutoDefenderResourcesV1", "AutoDefenderSessionV1" };

        internal static bool IsRemoved(string id)
        {
            return Array.IndexOf(RemovedIds, id) >= 0;
        }

        internal static bool Discard(Receipt r)
        {
            if (r == null || !IsRemoved(r.Id))
            {
                return false;
            }
            lock (gate)
            {
                return Clear(Slot(r.Id, r.Target), Pack(r));
            }
        }

        // 启动时扫一遍 记录读不出来就跳过 交给常规恢复流程报告
        internal static bool DiscardRemoved()
        {
            lock (gate)
            {
                bool clean = true;
                try
                {
                    foreach (string key in Keys())
                    {
                        string text = Read(key);
                        // 旧版视觉效果记录是另一种格式 解析不了 按原文直接清掉
                        if (text.StartsWith("visual", StringComparison.Ordinal))
                        {
                            clean &= Clear(key, text);
                        }
                        else if (text.Length != 0 && IsRemoved(Unpack(text).Id))
                        {
                            clean &= Clear(key, text);
                        }
                    }
                }
                catch
                {
                    return false;
                }
                return clean;
            }
        }

        private static bool Track(string key)
        {
            List<string> list = new List<string>(Read("PerformanceActionReceiptsV1").Split(new char[1] { ';' }, StringSplitOptions.RemoveEmptyEntries));
            if (!list.Contains(key))
            {
                list.Add(key);
            }
            return Save("PerformanceActionReceiptsV1", string.Join(";", list.ToArray()));
        }

        private static bool Clear(string key, string expected = null)
        {
            if (expected != null)
            {
                string readResult = Read(key);
                if (readResult.Length == 0)
                {
                    return true;
                }
                if (readResult != expected)
                {
                    return false;
                }
            }
            if (!Save(key, ""))
            {
                return false;
            }
            List<string> list = new List<string>(Read("PerformanceActionReceiptsV1").Split(new char[1] { ';' }, StringSplitOptions.RemoveEmptyEntries));
            list.Remove(key);
            return Save("PerformanceActionReceiptsV1", string.Join(";", list.ToArray()));
        }

        internal static bool Change(string id, string target, string wanted, Func<string> read, Func<string, bool> write, Func<string, bool> satisfied)
        {
            lock (gate)
            {
                lastChangeFailure = null;
                string key = Slot(id, target);
                string readResult = Read(key);
                Receipt receipt = ((readResult.Length == 0) ? null : Unpack(readResult));
                string originalValue = read();
                if (receipt != null && (receipt.Id != id || !string.Equals(receipt.Target, target, StringComparison.OrdinalIgnoreCase)))
                {
                    return ChangeFailed("Recovery record ownership does not match the target");
                }
                if (satisfied(originalValue))
                {
                    if (receipt == null || receipt.Committed)
                    {
                        return true;
                    }
                    return Save(key, Pack(new Receipt
                    {
                        Id = id,
                        Target = target,
                        Original = receipt.Original,
                        Expected = originalValue,
                        Committed = true
                    })) || ChangeFailed("Could not commit the recovery record");
                }
                if (receipt != null && receipt.Committed && originalValue != receipt.Expected)
                {
                    return ChangeFailed(Clear(key, readResult) ? "Configuration changed externally; previous ownership released" : "Configuration changed externally; recovery record could not be cleared");
                }
                if (receipt == null)
                {
                    Receipt receipt3 = new Receipt();
                    receipt3.Id = id;
                    receipt3.Target = target;
                    receipt3.Original = originalValue;
                    receipt3.Expected = wanted;
                    receipt = receipt3;
                }
                if (!Track(key) || !Save(key, Pack(receipt)))
                {
                    return ChangeFailed("Could not save the recovery record");
                }
                if (!satisfied(originalValue))
                {
                    if (receipt.Committed || receipt.Expected != wanted)
                    {
                        Receipt receipt4 = new Receipt();
                        receipt4.Id = id;
                        receipt4.Target = target;
                        receipt4.Original = receipt.Original;
                        receipt4.Expected = wanted;
                        receipt4.Committed = false;
                        receipt = receipt4;
                        if (!Save(key, Pack(receipt)))
                        {
                            return ChangeFailed("Could not prepare the recovery record");
                        }
                    }
                    if (!write(wanted))
                    {
                        return ChangeFailed("Configuration write did not complete");
                    }
                }
                originalValue = read();
                if (!satisfied(originalValue))
                {
                    return ChangeFailed("Configuration did not match the requested state after writing");
                }
                receipt.Expected = originalValue;
                receipt.Committed = true;
                return Save(key, Pack(receipt)) || ChangeFailed("Could not commit the recovery record");
            }
        }

        internal static bool Restore(Receipt r, Func<string> read, Func<string, bool> write, Func<string, bool> preparedMatch)
        {
            lock (gate)
            {
                string readResult = Read(Slot(r.Id, r.Target));
                if (readResult.Length == 0)
                {
                    return true;
                }
                if (readResult != Pack(r))
                {
                    return false;
                }
                string readResult2 = read();
                if ((r.Committed ? (readResult2 == r.Expected) : preparedMatch(readResult2)) && readResult2 != r.Original && (!write(r.Original) || read() != r.Original))
                {
                    return false;
                }
                return Clear(Slot(r.Id, r.Target), readResult);
            }
        }
    }
}
