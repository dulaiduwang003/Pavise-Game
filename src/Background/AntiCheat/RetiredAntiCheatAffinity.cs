using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;

namespace PaviseApp
{
    // ACE 亲和性已移除 只按老版本留下的 AntiCheatHardAffinityV1 回执把进程范围恢复一次
    // 新的逐游戏 ACE 压制用自己的 AceSuppressionLedgerV1 存档 这里只读老回执 不会归还新功能的写入
    internal static class RetiredAntiCheatAffinity
    {
        internal const string ReceiptKey = "AntiCheatHardAffinityV1";

        private sealed class Row
        {
            internal int Pid;
            internal long Creation;
            internal string Path, Line;
            internal ushort Group;
            internal ulong Original, Applied, Previous;
            internal char Phase;
        }

        private enum Read { Known, Gone, DifferentProcess, Unavailable }

        [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
        [DllImport("kernel32.dll", SetLastError = true)] private static extern bool CloseHandle(IntPtr handle);
        [DllImport("kernel32.dll", SetLastError = true)] private static extern bool GetProcessTimes(IntPtr handle, out long creation, out long exit, out long kernel, out long user);
        [DllImport("kernel32.dll", SetLastError = true)] private static extern bool GetExitCodeProcess(IntPtr handle, out uint code);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern bool QueryFullProcessImageName(IntPtr handle, uint flags, StringBuilder text, ref int capacity);
        [DllImport("kernel32.dll", SetLastError = true)] private static extern bool GetProcessGroupAffinity(IntPtr handle, ref ushort count, [Out] ushort[] groups);
        [DllImport("kernel32.dll", SetLastError = true)] private static extern bool GetProcessAffinityMask(IntPtr handle, out UIntPtr process, out UIntPtr system);
        [DllImport("kernel32.dll", SetLastError = true)] private static extern bool SetProcessAffinityMask(IntPtr handle, UIntPtr mask);

        // 结清的行删掉 读不到或写不回的行留到下次启动 进程退出后自然结清
        internal static bool Recover()
        {
            string receipt;
            if (!Settings.TryLoadStr(ReceiptKey, out receipt)) return false;
            if (string.IsNullOrEmpty(receipt)) return true;
            // 读不到本机标识时不丢回执 下次启动再试
            string device = DeviceIdentity();
            if (device.Length == 0) return false;
            List<Row> rows;
            if (!Parse(receipt, device, out rows))
            {
                Logger.Warn(Logger.Text("反作弊亲和性旧回执无法解析或不属于本机，已丢弃", "Retired anti-cheat affinity receipt unreadable or from another device; discarded"));
                return Save(new List<Row>(), device);
            }
            var kept = new List<Row>();
            foreach (Row row in rows)
            {
                bool settled;
                try { settled = Restore(row); }
                catch { settled = false; }
                if (!settled) kept.Add(row);
            }
            if (kept.Count != rows.Count && !Save(kept, device)) return false;
            if (kept.Count != 0) Logger.Warn(Logger.Format("反作弊亲和性旧回执还有 {0} 项未结清，下次启动再试", "Retired anti-cheat affinity receipt has {0} unsettled rows; retried on next start", kept.Count));
            return kept.Count == 0;
        }

        private static string DeviceIdentity()
        {
            try
            {
                using (RegistryKey root = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
                using (RegistryKey key = root.OpenSubKey("SOFTWARE\\Microsoft\\Cryptography"))
                { Guid id; return key != null && Guid.TryParse(key.GetValue("MachineGuid") as string, out id) && id != Guid.Empty ? id.ToString("N") : ""; }
            }
            catch { return ""; }
        }

        private static bool Parse(string receipt, string device, out List<Row> rows)
        {
            rows = new List<Row>();
            try
            {
                string[] lines = receipt.Split('\n');
                if (lines.Length < 2 || lines.Length > 1026 || lines[0] != "ACHA1|" + device) return false;
                for (int i = 1; i < lines.Length; i++)
                {
                    if (lines[i].Length == 0) continue;
                    string[] p = lines[i].Split('|');
                    if (p.Length != 8 || p[7].Length != 1) return false;
                    var row = new Row
                    {
                        Line = lines[i],
                        Pid = int.Parse(p[0], CultureInfo.InvariantCulture),
                        Creation = long.Parse(p[1], CultureInfo.InvariantCulture),
                        Path = Encoding.UTF8.GetString(Convert.FromBase64String(p[2])),
                        Group = ushort.Parse(p[3], CultureInfo.InvariantCulture),
                        Original = ulong.Parse(p[4], NumberStyles.HexNumber, CultureInfo.InvariantCulture),
                        Applied = ulong.Parse(p[5], NumberStyles.HexNumber, CultureInfo.InvariantCulture),
                        Previous = ulong.Parse(p[6], NumberStyles.HexNumber, CultureInfo.InvariantCulture),
                        Phase = p[7][0]
                    };
                    if (row.Pid <= 0 || row.Creation <= 0 || !Path.IsPathRooted(row.Path) || row.Original == 0 || row.Applied == 0
                        || (row.Phase != 'P' && row.Phase != 'A' && row.Phase != 'R')) return false;
                    rows.Add(row);
                }
                return true;
            }
            catch { return false; }
        }

        private static bool Save(List<Row> rows, string device)
        {
            var text = new StringBuilder();
            if (rows.Count != 0)
            {
                text.Append("ACHA1|").Append(device).Append('\n');
                foreach (Row row in rows) text.Append(row.Line).Append('\n');
            }
            string value = text.ToString(), read;
            return Settings.SaveStrDurable(ReceiptKey, value) && Settings.TryLoadStr(ReceiptKey, out read) && read == value;
        }

        private static Read Inspect(IntPtr handle, Row row, out ushort group, out ulong mask, out ulong allowed)
        {
            group = 0; mask = 0; allowed = 0;
            uint code;
            if (!GetExitCodeProcess(handle, out code)) return Read.Unavailable;
            if (code != 259) return Read.Gone;
            long born, exit, kernel, user;
            if (!GetProcessTimes(handle, out born, out exit, out kernel, out user)) return Read.Unavailable;
            if (exit != 0) return Read.Gone;
            if (born != row.Creation) return Read.DifferentProcess;
            var image = new StringBuilder(32768);
            int length = image.Capacity;
            if (!QueryFullProcessImageName(handle, 0, image, ref length)) return Read.Unavailable;
            string path;
            try { path = Path.GetFullPath(image.ToString()); }
            catch { return Read.Unavailable; }
            if (!string.Equals(path, row.Path, StringComparison.OrdinalIgnoreCase)) return Read.DifferentProcess;
            ushort count = 64; ushort[] groups = new ushort[count];
            if (!GetProcessGroupAffinity(handle, ref count, groups) || count != 1) return Read.Unavailable;
            UIntPtr process, system;
            if (!GetProcessAffinityMask(handle, out process, out system) || process == UIntPtr.Zero || system == UIntPtr.Zero) return Read.Unavailable;
            group = groups[0]; mask = process.ToUInt64(); allowed = system.ToUInt64();
            return Read.Known;
        }

        private static bool Restore(Row row)
        {
            // 先解开老版本的反作弊 Job 它锁着的掩码写不进去
            if (!SuppressionCore.ClearRecordedAntiCheatJob(row.Pid, row.Creation)) return false;
            IntPtr handle = OpenProcess(0x1600, false, row.Pid);
            if (handle == IntPtr.Zero)
            {
                if (Marshal.GetLastWin32Error() == 87) return true;
                handle = OpenProcess(0x1000, false, row.Pid);
                if (handle == IntPtr.Zero) return Marshal.GetLastWin32Error() == 87;
                try { ushort g; ulong m, a; Read state = Inspect(handle, row, out g, out m, out a); return state == Read.Gone || state == Read.DifferentProcess; }
                finally { CloseHandle(handle); }
            }
            try
            {
                ushort group; ulong mask, allowed;
                Read read = Inspect(handle, row, out group, out mask, out allowed);
                if (read == Read.Gone || read == Read.DifferentProcess) return true;
                if (read != Read.Known || group != row.Group) return false;
                bool owned = mask == row.Applied || ((row.Phase == 'P' || row.Phase == 'R') && row.Previous != 0 && mask == row.Previous);
                if (!owned || mask == row.Original) return true;
                if ((row.Original & ~allowed) != 0) return false;
                bool sguard = string.Equals(Path.GetFileNameWithoutExtension(row.Path), "SGuard64", StringComparison.OrdinalIgnoreCase);
                string reason;
                if (!sguard && !GameThreadAffinityAdmission.Check(handle, row.Pid, row.Creation, mask, out reason)) return false;
                bool wrote = SetProcessAffinityMask(handle, new UIntPtr(row.Original));
                ulong after;
                read = Inspect(handle, row, out group, out after, out allowed);
                if (read == Read.Gone || read == Read.DifferentProcess) return true;
                bool settled = read == Read.Known && group == row.Group && (after == row.Original || (after != row.Applied && after != row.Previous));
                if (settled) Logger.Info(Logger.Format("反作弊亲和性旧回执已结清：进程={0} 编号={1}{2}", "Retired anti-cheat affinity receipt settled: process={0} pid={1}{2}",
                    Path.GetFileName(row.Path), row.Pid, wrote && after == row.Original ? Logger.Text(" 原进程范围已读回", " original process range read back") : ""));
                return settled;
            }
            finally { CloseHandle(handle); }
        }
    }
}
