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

        // 已下架功能见 RetiredActionCatalog 它们的记录由 RetiredActionRestore 按原值恢复
        internal static bool IsRemoved(string id)
        {
            return RetiredActionCatalog.Find(id) != null;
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

        // 一条已下架功能的记录 Text 是存着的原文 清除时按原文核对
        internal sealed class StoredRecord
        {
            internal string Key;
            internal string Text;
            // 解析不了时为 null 只能清掉
            internal Receipt Receipt;
            // 旧版视觉效果已恢复完 只剩收尾记录
            internal bool AlreadyRestored;
            // 旧版视觉效果格式 留着会让 All() 读失败 必须当场处理完 不能留到下次重试
            internal bool LegacyFormat;
        }

        internal static StoredRecord RecordOf(Receipt r)
        {
            return new StoredRecord { Key = Slot(r.Id, r.Target), Text = Pack(r), Receipt = r };
        }

        // 读出全部已下架功能的记录 旧版视觉效果另有两种格式 也在这里解析
        // 记录读不出来就抛出 交给调用方
        internal static List<StoredRecord> RetiredRecords()
        {
            lock (gate)
            {
                var list = new List<StoredRecord>();
                foreach (string key in Keys())
                {
                    string text = Read(key);
                    if (text.Length == 0) continue;
                    StoredRecord record = ParseRetired(key, text);
                    if (record != null) list.Add(record);
                }
                return list;
            }
        }

        private static StoredRecord ParseRetired(string key, string text)
        {
            var record = new StoredRecord { Key = key, Text = text, LegacyFormat = text.StartsWith("visual", StringComparison.Ordinal) };
            string[] parts = text.Split('|');
            try
            {
                if (parts.Length == 6 && parts[0] == "visual-legacy-terminal1")
                {
                    record.Receipt = new Receipt { Id = Decode(parts[2]), Target = Decode(parts[3]), Original = Decode(parts[4]), Expected = Decode(parts[5]), Committed = true };
                    record.AlreadyRestored = true;
                }
                else if (parts.Length == 8 && parts[0] == "visual2")
                {
                    record.Receipt = new Receipt { Committed = parts[1] == "1", Id = Decode(parts[2]), Target = Decode(parts[3]), Original = Decode(parts[4]), Expected = Decode(parts[5]) };
                    record.AlreadyRestored = parts[7] == "1";
                }
                else if (text.StartsWith("visual", StringComparison.Ordinal))
                {
                    // 其他旧版视觉效果格式 解析不了 只清掉
                    return record;
                }
                else
                {
                    record.Receipt = Unpack(text);
                }
            }
            catch (FormatException)
            {
                // 视觉效果记录解析失败只能清掉 其他格式的坏记录留给常规恢复流程报告
                return text.StartsWith("visual", StringComparison.Ordinal) ? record : null;
            }
            bool owned = record.Receipt.Id != null && record.Receipt.Target != null && IsRemoved(record.Receipt.Id)
                && string.Equals(key, Slot(record.Receipt.Id, record.Receipt.Target), StringComparison.OrdinalIgnoreCase);
            if (owned) return record;
            // 视觉效果格式的记录现有代码都读不了 不属于已下架功能也只能清掉
            if (!text.StartsWith("visual", StringComparison.Ordinal)) return null;
            record.Receipt = null;
            return record;
        }

        internal static bool ClearRecord(StoredRecord record)
        {
            lock (gate)
            {
                return Clear(record.Key, record.Text);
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
