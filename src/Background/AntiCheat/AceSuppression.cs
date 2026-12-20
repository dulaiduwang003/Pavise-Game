using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace PaviseApp
{
    // 逐游戏「ACE 压制」 只管腾讯 ACE（白名单 ace 组的进程名 且映像在 AntiCheatExpert 目录下）
    // 对局中逐进程写入：空闲优先级 只用一个逻辑 CPU 磁盘 I/O 很低 内存优先级很低 效率模式
    // ACE 服务在会话 0 进不了本会话的 Job 所以不走后台治理和 Job 直接按进程写 普通后台治理照旧按白名单反作弊组跳过 ACE
    // 写入前把原值和要写的值持久记下 恢复时只把仍是本方写入值的项写回原值 别人之后改过的保持不动
    // 存档键与老版本的反作弊回执（AntiCheatHardAffinityV1、日志里的 ac-resources 段、Pavise.AntiCheat.V1 Job）都不同 老版本的清理代码碰不到这里
    internal static class AceSuppression
    {
        internal const string JournalKey = "AceSuppressionLedgerV1";

        private const string Header = "ace1";
        private const uint IdlePriorityClass = 0x40;
        private const int IoVeryLow = 0;
        private const int MemoryVeryLow = 1;
        private const int EcoQos = 1;
        // PROCESS_QUERY_LIMITED_INFORMATION | PROCESS_SET_LIMITED_INFORMATION | PROCESS_SET_INFORMATION
        private const int FullAccess = 0x3200;
        private const int BasicAccess = 0x1200;
        private const int MaxApplyFailures = 3;
        private const int MaxRows = 64;

        private sealed class Row
        {
            internal int Pid;
            internal long Creation;
            internal string Path;
            // -1 表示这一项没有写
            internal long PriorityOriginal = -1, PriorityApplied = -1;
            internal long IoOriginal = -1, IoApplied = -1;
            internal long PageOriginal = -1, PageApplied = -1;
            // 效率模式只动执行速度这一位 原值记这一位的控制和状态
            internal int QosOriginalControl, QosOriginalState;
            internal bool QosApplied;
            internal ulong AffinityOriginal, AffinityApplied;

            internal bool Empty
            {
                get { return PriorityApplied < 0 && IoApplied < 0 && PageApplied < 0 && !QosApplied && AffinityApplied == 0; }
            }
        }

        private enum Identity { Same, Gone, Unknown }

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GetProcessAffinityMask(IntPtr handle, out UIntPtr process, out UIntPtr system);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GetProcessGroupAffinity(IntPtr handle, ref ushort count, [Out] ushort[] groups);

        private static readonly object gate = new object();

        // 写不进去的进程本局最多试三次 不形成每轮失败循环
        private static readonly Dictionary<string, int> applyFailures = new Dictionary<string, int>(StringComparer.Ordinal);

        // 已核对过不需要写或不在 ACE 目录的进程 本局不再打开
        private static readonly HashSet<string> settledProcesses = new HashSet<string>(StringComparer.Ordinal);

        // 存档只由本类写 -1 未知 0 没有 1 有 对局循环每轮查询不读存储
        private static int residueState = -1;

        private static long releaseRetryTicks;

        internal static bool HasResidue
        {
            get
            {
                int state = Volatile.Read(ref residueState);
                if (state >= 0) return state != 0;
                string raw;
                bool residue = !Settings.TryLoadStr(JournalKey, out raw) || raw.Length != 0;
                Volatile.Write(ref residueState, residue ? 1 : 0);
                return residue;
            }
        }

        internal static bool IsTarget(string name, string path)
        {
            return AntiCheatCatalog.IsAceProcess(name) && InAceDirectory(path);
        }

        private static bool InAceDirectory(string path)
        {
            return !string.IsNullOrEmpty(path) && path.Replace('/', '\\').IndexOf("\\AntiCheatExpert\\", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        // 对局循环每轮调用 wanted 为假时归还 为真时给新出现的 ACE 进程写入 已退出的进程结清记录
        internal static void Sync(bool wanted, ProcessSnapshot snapshot, ulong avoidMask)
        {
            if (!wanted)
            {
                if (!HasResidue) return;
                long now = DateTime.UtcNow.Ticks;
                if (now < Interlocked.Read(ref releaseRetryTicks)) return;
                if (!Release()) Interlocked.Exchange(ref releaseRetryTicks, now + TimeSpan.FromSeconds(10).Ticks);
                return;
            }
            if (snapshot == null) return;
            lock (gate)
            {
                List<Row> rows;
                if (!Load(out rows)) return;
                bool changed = false;
                for (int i = rows.Count - 1; i >= 0; i--)
                {
                    ProcEntry entry = snapshot.Find(rows[i].Pid);
                    if (entry != null && (entry.Creation <= 0 || entry.Creation == rows[i].Creation)) continue;
                    // 快照里没有了 再用句柄核对一次 确实退出才结清
                    if (Check(rows[i]) == Identity.Gone) { rows.RemoveAt(i); changed = true; }
                }
                if (changed && !Save(rows)) return;
                foreach (ProcEntry entry in snapshot.Entries)
                {
                    if (entry == null || entry.Pid <= 4 || !AntiCheatCatalog.IsAceProcess(entry.Name)) continue;
                    if (Holds(rows, entry.Pid, entry.Creation)) continue;
                    string key = ProcessKey(entry.Pid, entry.Creation);
                    if (settledProcesses.Contains(key)) continue;
                    int failures;
                    if (applyFailures.TryGetValue(key, out failures) && failures >= MaxApplyFailures) continue;
                    if (rows.Count >= MaxRows) break;
                    string reason;
                    Row row = Apply(entry, avoidMask, rows, out reason);
                    if (row != null && row.Empty) settledProcesses.Add(key);
                    if (row != null || reason == null) continue;
                    applyFailures[key] = failures + 1;
                    if (failures + 1 >= MaxApplyFailures)
                        Logger.Warn(Lang.F("log.ace.failed", entry.Name, entry.Pid, reason));
                }
            }
        }

        // 归还全部本方写入 存档清空才算完成
        internal static bool Release()
        {
            lock (gate)
            {
                applyFailures.Clear();
                settledProcesses.Clear();
                if (!HasResidue) return true;
                List<Row> rows;
                if (!Load(out rows)) return false;
                if (rows.Count == 0) return Save(rows);
                var kept = new List<Row>();
                int restored = 0;
                foreach (Row row in rows)
                {
                    bool settled;
                    try { settled = Restore(row); }
                    catch { settled = false; }
                    if (settled) restored++;
                    else kept.Add(row);
                }
                bool saved = Save(kept);
                if (kept.Count == 0 && saved)
                {
                    Interlocked.Exchange(ref releaseRetryTicks, 0L);
                    if (restored > 0) Logger.Info(Lang.F("log.ace.released", restored));
                    return true;
                }
                Logger.RepeatedWarn("ace-suppression-restore", Lang.F("log.ace.pending", kept.Count));
                return false;
            }
        }

        // 启动时重新读存档 不信内存里的缓存 上次异常退出留下的写入在这里归还
        internal static bool HealFromCrash()
        {
            Volatile.Write(ref residueState, -1);
            return Release();
        }

        private static string ProcessKey(int pid, long creation)
        {
            return pid.ToString(CultureInfo.InvariantCulture) + "|" + creation.ToString(CultureInfo.InvariantCulture);
        }

        private static bool Holds(List<Row> rows, int pid, long creation)
        {
            foreach (Row row in rows)
                if (row.Pid == pid && (creation <= 0 || row.Creation == creation)) return true;
            return false;
        }

        private static IntPtr Open(int pid, out int error)
        {
            Native.TryEnableDebugPrivilege();
            IntPtr handle = Native.OpenProcess(FullAccess, false, pid);
            error = handle == IntPtr.Zero ? Marshal.GetLastWin32Error() : 0;
            if (handle == IntPtr.Zero && error != 87)
            {
                handle = Native.OpenProcess(BasicAccess, false, pid);
                error = handle == IntPtr.Zero ? Marshal.GetLastWin32Error() : 0;
            }
            return handle;
        }

        private static Identity Check(Row row)
        {
            Native.TryEnableDebugPrivilege();
            IntPtr handle = Native.OpenProcess(0x1000, false, row.Pid);
            if (handle == IntPtr.Zero) return Marshal.GetLastWin32Error() == 87 ? Identity.Gone : Identity.Unknown;
            try
            {
                int state = Native.QueryProcessIdentityState(handle, row.Creation);
                return state == 0 ? Identity.Same : state == 1 ? Identity.Gone : Identity.Unknown;
            }
            finally { Native.CloseHandle(handle); }
        }

        private static bool TryReadAffinity(IntPtr handle, out ulong mask, out ulong system)
        {
            mask = 0; system = 0;
            ushort count = 4;
            ushort[] groups = new ushort[count];
            if (!GetProcessGroupAffinity(handle, ref count, groups) || count != 1) return false;
            UIntPtr process, all;
            if (!GetProcessAffinityMask(handle, out process, out all) || process == UIntPtr.Zero || all == UIntPtr.Zero) return false;
            mask = process.ToUInt64(); system = all.ToUInt64();
            return true;
        }

        // 混合架构选最后一颗能效核 其他选最后一颗逻辑 CPU 能避开这款游戏的核心范围时避开
        internal static ulong TargetCpu(ulong system, ulong avoid)
        {
            ulong all = CpuTopology.AllMask & system;
            if (all == 0 || CpuTopology.MultiGroup) all = system;
            ulong pool = CpuTopology.Hybrid ? CpuTopology.EffMask & all : 0;
            if (pool == 0) pool = all;
            ulong free = pool & ~avoid;
            if (free == 0) free = all & ~avoid;
            if (free != 0) pool = free;
            for (int bit = 63; bit >= 0; bit--)
                if ((pool & (1UL << bit)) != 0) return 1UL << bit;
            return 0;
        }

        private static Row Apply(ProcEntry entry, ulong avoidMask, List<Row> rows, out string reason)
        {
            reason = null;
            int error;
            IntPtr handle = Open(entry.Pid, out error);
            if (handle == IntPtr.Zero)
            {
                if (error != 87) reason = "open:" + error.ToString(CultureInfo.InvariantCulture);
                return null;
            }
            try
            {
                long creation;
                if (!Native.TryGetProcessCreation(handle, out creation)) { reason = "identity"; return null; }
                if (entry.Creation > 0 && creation != entry.Creation) return null;
                string path = Native.ImagePath(handle);
                // 同名但不在 ACE 目录的程序不碰 也不计失败
                if (string.IsNullOrEmpty(path)) { reason = "path"; return null; }
                if (!InAceDirectory(path)) { settledProcesses.Add(ProcessKey(entry.Pid, entry.Creation)); return null; }
                var row = new Row { Pid = entry.Pid, Creation = creation, Path = path };
                uint priority = Native.GetPriorityClass(handle);
                if (priority != 0 && priority != IdlePriorityClass) { row.PriorityOriginal = priority; row.PriorityApplied = IdlePriorityClass; }
                int io = Native.QueryIoPriority(handle);
                if (io > IoVeryLow) { row.IoOriginal = io; row.IoApplied = IoVeryLow; }
                int page = Native.QueryPagePriority(handle);
                if (page > MemoryVeryLow) { row.PageOriginal = page; row.PageApplied = MemoryVeryLow; }
                int control, state;
                bool qosRead = Native.TryQueryPowerThrottling(handle, out control, out state) && control >= 0 && state >= 0;
                if (qosRead && ((control & EcoQos) == 0 || (state & EcoQos) == 0))
                {
                    row.QosOriginalControl = control & EcoQos; row.QosOriginalState = state & EcoQos; row.QosApplied = true;
                }
                ulong mask, system;
                if (TryReadAffinity(handle, out mask, out system))
                {
                    ulong target = TargetCpu(system, avoidMask);
                    if (target != 0 && target != mask) { row.AffinityOriginal = mask; row.AffinityApplied = target; }
                }
                if (row.Empty) return row;
                // 先持久记下原值和要写的值 再写 异常退出后按记录归还
                rows.Add(row);
                if (!Save(rows)) { rows.Remove(row); reason = "journal"; return null; }
                // 写入调用失败的项不再记 恢复时也就不碰 写进去但读回不符的项照记 恢复时按当前值判断归属
                bool priorityVerified = true, affinityVerified = true, ioVerified = true, pageVerified = true;
                if (row.PriorityApplied >= 0)
                {
                    if (!Native.SetPriorityClass(handle, IdlePriorityClass)) { row.PriorityApplied = -1; priorityVerified = false; }
                    else priorityVerified = Native.GetPriorityClass(handle) == IdlePriorityClass;
                }
                if (row.AffinityApplied != 0)
                {
                    if (!Native.SetProcessAffinityMask(handle, new UIntPtr(row.AffinityApplied))) { row.AffinityApplied = 0; affinityVerified = false; }
                    else affinityVerified = Native.QueryAffinity(handle) == row.AffinityApplied;
                }
                if (row.IoApplied >= 0)
                {
                    if (!Native.TrySetIoPriority(handle, IoVeryLow)) { row.IoApplied = -1; ioVerified = false; }
                    else ioVerified = Native.QueryIoPriority(handle) == IoVeryLow;
                }
                if (row.PageApplied >= 0)
                {
                    if (!Native.TrySetPagePriority(handle, MemoryVeryLow)) { row.PageApplied = -1; pageVerified = false; }
                    else pageVerified = Native.QueryPagePriority(handle) == MemoryVeryLow;
                }
                bool qosOk = !row.QosApplied || Native.RestorePowerThrottling(handle, control | EcoQos, state | EcoQos);
                if (!qosOk) row.QosApplied = false;
                bool anyFailed = !priorityVerified || !affinityVerified || !ioVerified || !pageVerified || !qosOk;
                if (row.Empty) rows.Remove(row);
                if (anyFailed) Save(rows);
                if (row.Empty)
                {
                    reason = "write";
                    return null;
                }
                Logger.Info(Lang.F("log.ace.applied", Path.GetFileName(path), entry.Pid, entry.Session,
                    Describe(row), anyFailed ? Lang.T("log.ace.partial") : ""));
                return row;
            }
            finally { Native.CloseHandle(handle); }
        }

        private static string Describe(Row row)
        {
            var parts = new List<string>();
            if (row.PriorityApplied >= 0) parts.Add("Idle");
            if (row.AffinityApplied != 0) parts.Add("CPU" + CpuTopology.DescribeRanges(row.AffinityApplied));
            if (row.IoApplied >= 0) parts.Add("I/O=0");
            if (row.PageApplied >= 0) parts.Add("Mem=1");
            if (row.QosApplied) parts.Add("EcoQoS");
            return string.Join(" ", parts.ToArray());
        }

        // 只恢复本方末次写入 外部之后留下的新值照原样保留 进程已退出直接结清
        private static bool Restore(Row row)
        {
            int error;
            IntPtr handle = Open(row.Pid, out error);
            if (handle == IntPtr.Zero) return error == 87 || Check(row) == Identity.Gone;
            try
            {
                int identity = Native.QueryProcessIdentityState(handle, row.Creation);
                if (identity == 1) return true;
                if (identity != 0) return false;
                bool settled = true;
                if (row.PriorityApplied >= 0)
                {
                    uint current = Native.GetPriorityClass(handle);
                    if (current == 0) settled = false;
                    else if (current != row.PriorityApplied || (Native.SetPriorityClass(handle, (uint)row.PriorityOriginal) && Native.GetPriorityClass(handle) == row.PriorityOriginal)) row.PriorityApplied = -1;
                    else settled = false;
                }
                if (row.AffinityApplied != 0)
                {
                    ulong current, system;
                    if (!TryReadAffinity(handle, out current, out system)) settled = false;
                    else if (current != row.AffinityApplied) row.AffinityApplied = 0;
                    else if ((row.AffinityOriginal & ~system) == 0 && Native.SetProcessAffinityMask(handle, new UIntPtr(row.AffinityOriginal)) && Native.QueryAffinity(handle) == row.AffinityOriginal) row.AffinityApplied = 0;
                    else settled = false;
                }
                if (row.IoApplied >= 0)
                {
                    int current = Native.QueryIoPriority(handle);
                    if (current < 0) settled = false;
                    else if (current != row.IoApplied || (Native.TrySetIoPriority(handle, (int)row.IoOriginal) && Native.QueryIoPriority(handle) == row.IoOriginal)) row.IoApplied = -1;
                    else settled = false;
                }
                if (row.PageApplied >= 0)
                {
                    int current = Native.QueryPagePriority(handle);
                    if (current < 0) settled = false;
                    else if (current != row.PageApplied || (Native.TrySetPagePriority(handle, (int)row.PageOriginal) && Native.QueryPagePriority(handle) == row.PageOriginal)) row.PageApplied = -1;
                    else settled = false;
                }
                if (row.QosApplied)
                {
                    int control, state;
                    if (!Native.TryQueryPowerThrottling(handle, out control, out state) || control < 0 || state < 0) settled = false;
                    else if ((control & EcoQos) == 0 || (state & EcoQos) == 0) row.QosApplied = false;
                    else
                    {
                        int targetControl = (control & ~EcoQos) | row.QosOriginalControl;
                        int targetState = (state & ~EcoQos) | row.QosOriginalState;
                        if (Native.RestorePowerThrottling(handle, targetControl, targetState)) row.QosApplied = false;
                        else settled = false;
                    }
                }
                return settled && row.Empty;
            }
            finally { Native.CloseHandle(handle); }
        }

        private static string Encode(List<Row> rows)
        {
            if (rows.Count == 0) return "";
            var text = new StringBuilder(Header).Append('\n');
            foreach (Row row in rows)
            {
                text.Append(row.Pid.ToString(CultureInfo.InvariantCulture)).Append('|')
                    .Append(row.Creation.ToString(CultureInfo.InvariantCulture)).Append('|')
                    .Append(Convert.ToBase64String(Encoding.UTF8.GetBytes(row.Path ?? ""))).Append('|')
                    .Append(row.PriorityOriginal.ToString(CultureInfo.InvariantCulture)).Append('|')
                    .Append(row.PriorityApplied.ToString(CultureInfo.InvariantCulture)).Append('|')
                    .Append(row.IoOriginal.ToString(CultureInfo.InvariantCulture)).Append('|')
                    .Append(row.IoApplied.ToString(CultureInfo.InvariantCulture)).Append('|')
                    .Append(row.PageOriginal.ToString(CultureInfo.InvariantCulture)).Append('|')
                    .Append(row.PageApplied.ToString(CultureInfo.InvariantCulture)).Append('|')
                    .Append(row.QosOriginalControl.ToString(CultureInfo.InvariantCulture)).Append('|')
                    .Append(row.QosOriginalState.ToString(CultureInfo.InvariantCulture)).Append('|')
                    .Append(row.QosApplied ? '1' : '0').Append('|')
                    .Append(row.AffinityOriginal.ToString("X", CultureInfo.InvariantCulture)).Append('|')
                    .Append(row.AffinityApplied.ToString("X", CultureInfo.InvariantCulture)).Append('\n');
            }
            return text.ToString();
        }

        private static bool Parse(string raw, out List<Row> rows)
        {
            rows = new List<Row>();
            if (raw == null) return false;
            if (raw.Length == 0) return true;
            try
            {
                string[] lines = raw.Split('\n');
                if (lines.Length < 2 || lines.Length > MaxRows + 2 || lines[0] != Header) return false;
                for (int i = 1; i < lines.Length; i++)
                {
                    if (lines[i].Length == 0) continue;
                    string[] p = lines[i].Split('|');
                    if (p.Length != 14) return false;
                    var row = new Row
                    {
                        Pid = int.Parse(p[0], NumberStyles.Integer, CultureInfo.InvariantCulture),
                        Creation = long.Parse(p[1], NumberStyles.Integer, CultureInfo.InvariantCulture),
                        Path = Encoding.UTF8.GetString(Convert.FromBase64String(p[2])),
                        PriorityOriginal = long.Parse(p[3], NumberStyles.Integer, CultureInfo.InvariantCulture),
                        PriorityApplied = long.Parse(p[4], NumberStyles.Integer, CultureInfo.InvariantCulture),
                        IoOriginal = long.Parse(p[5], NumberStyles.Integer, CultureInfo.InvariantCulture),
                        IoApplied = long.Parse(p[6], NumberStyles.Integer, CultureInfo.InvariantCulture),
                        PageOriginal = long.Parse(p[7], NumberStyles.Integer, CultureInfo.InvariantCulture),
                        PageApplied = long.Parse(p[8], NumberStyles.Integer, CultureInfo.InvariantCulture),
                        QosOriginalControl = int.Parse(p[9], NumberStyles.Integer, CultureInfo.InvariantCulture),
                        QosOriginalState = int.Parse(p[10], NumberStyles.Integer, CultureInfo.InvariantCulture),
                        QosApplied = p[11] == "1",
                        AffinityOriginal = ulong.Parse(p[12], NumberStyles.HexNumber, CultureInfo.InvariantCulture),
                        AffinityApplied = ulong.Parse(p[13], NumberStyles.HexNumber, CultureInfo.InvariantCulture)
                    };
                    if (row.Pid <= 0 || row.Creation <= 0 || (p[11] != "0" && p[11] != "1")
                        || (row.PriorityApplied >= 0 && row.PriorityOriginal <= 0)
                        || (row.IoApplied >= 0 && row.IoOriginal < 0) || (row.PageApplied >= 0 && row.PageOriginal < 0)
                        || (row.AffinityApplied != 0 && row.AffinityOriginal == 0)
                        || (row.QosOriginalControl & ~EcoQos) != 0 || (row.QosOriginalState & ~EcoQos) != 0) return false;
                    rows.Add(row);
                }
                return true;
            }
            catch { return false; }
        }

        private static bool Load(out List<Row> rows)
        {
            rows = null;
            string raw;
            if (!Settings.TryLoadStr(JournalKey, out raw)) return false;
            if (Parse(raw, out rows))
            {
                Volatile.Write(ref residueState, rows.Count == 0 ? 0 : 1);
                return true;
            }
            // 认不出的记录不知道归谁 不去改进程 只清掉记录免得每轮重试
            Logger.Warn(Lang.T("log.ace.unreadable"));
            rows = new List<Row>();
            return Save(rows);
        }

        private static bool Save(List<Row> rows)
        {
            string value = Encode(rows), check;
            Volatile.Write(ref residueState, -1);
            bool saved = Settings.SaveStrDurable(JournalKey, value) && Settings.TryLoadStr(JournalKey, out check) && check == value;
            if (saved) Volatile.Write(ref residueState, value.Length == 0 ? 0 : 1);
            return saved;
        }
    }
}
