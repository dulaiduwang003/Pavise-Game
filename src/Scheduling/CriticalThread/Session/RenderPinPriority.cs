using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;

namespace PaviseApp
{
    internal enum RenderPinOutcome
    {
        // 本方写入仍在
        Held,
        Applied,
        // 不写 线程已退出 已由线程协同或备用提优持有 或线程原本就高于正常
        Skipped,
        // 本方写入被别人改掉 让出 本局不再写这条线程
        Yielded,
        Failed
    }

    // 渲染亲和性固定的线程不是线程协同的提交或主逻辑线程时 跟随提优范围给它提一档
    // 只持有一条线程 写前存档并回读 只有当前值仍是本方写入的值才恢复 异常退出后下次启动按存档恢复
    // 线程协同或备用提优要提同一条线程时先归还原值 一条线程只按最高的那个角色 不叠加
    // 所有写入都在 ThreadPriorityReservation.Gate 里做 与线程协同和备用提优的写入互斥
    internal static class RenderPinPriority
    {
        internal const string JournalKey = "RenderPinPriorityJournalV1";

        private static IFrameThreads platform = new NativeFrameThreads();

        // 本方写入被改掉的线程 本局不再写
        private static readonly HashSet<string> yielded = new HashSet<string>(StringComparer.Ordinal);

#if PAVISE_SELFTEST
        internal static IFrameThreads PlatformForTest
        {
            get { return platform; }
            set { platform = value ?? new NativeFrameThreads(); }
        }
#endif

        // 存档只由本类写 结果缓存在内存 对局循环每轮查询不读注册表 -1 未知 0 没有 1 有
        private static int residueState = -1;

        internal static bool HasResidue
        {
            get
            {
                int state = Volatile.Read(ref residueState);
                if (state >= 0) return state != 0;
                string value;
                bool residue = !Settings.TryLoadStr(JournalKey, out value) || value.Length != 0;
                Volatile.Write(ref residueState, residue ? 1 : 0);
                return residue;
            }
        }

#if PAVISE_SELFTEST
        internal static void ForgetCachedStateForTest()
        {
            Volatile.Write(ref residueState, -1);
            lock (ThreadPriorityReservation.Gate) yielded.Clear();
        }
#endif

        private static string Identity(int pid, long birth, int tid, long threadBirth)
        {
            return pid.ToString(CultureInfo.InvariantCulture) + "|" + birth.ToString(CultureInfo.InvariantCulture) + "|"
                + tid.ToString(CultureInfo.InvariantCulture) + "|" + threadBirth.ToString(CultureInfo.InvariantCulture);
        }

        internal static string Encode(FrameThreadReceipt row)
        {
            return "v1;" + row.Encode() + "|" + row.Applied.ToString(CultureInfo.InvariantCulture);
        }

        // 空串表示没有持有 解析失败返回 false
        internal static bool Parse(string text, out FrameThreadReceipt row)
        {
            row = null;
            if (text == "") return true;
            if (text == null || !text.StartsWith("v1;", StringComparison.Ordinal)) return false;
            string[] parts = text.Substring(3).Split('|');
            FrameThreadReceipt parsed = new FrameThreadReceipt();
            if (parts.Length != 6 || !int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out parsed.Pid)
                || !long.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out parsed.ProcessBirth)
                || !int.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out parsed.Tid)
                || !long.TryParse(parts[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out parsed.ThreadBirth)
                || !int.TryParse(parts[4], NumberStyles.Integer, CultureInfo.InvariantCulture, out parsed.Original)
                || !int.TryParse(parts[5], NumberStyles.Integer, CultureInfo.InvariantCulture, out parsed.Applied)) return false;
            if (parsed.Pid <= 0 || parsed.ProcessBirth <= 0 || parsed.Tid <= 0 || parsed.ThreadBirth <= 0
                || parsed.Original < -2 || parsed.Original > 0 || !ValidLevel(parsed.Applied)) return false;
            row = parsed;
            return true;
        }

        internal static bool ValidLevel(int level)
        {
            return level == BoostScope.ThreadAboveNormal || level == BoostScope.ThreadTimeCritical;
        }

        private static bool TryLoad(out string raw, out FrameThreadReceipt row)
        {
            row = null;
            return Settings.TryLoadStr(JournalKey, out raw) && Parse(raw, out row);
        }

        internal static bool Holds(int pid, long birth, int tid, long threadBirth)
        {
            string raw;
            FrameThreadReceipt row;
            return TryLoad(out raw, out row) && row != null && row.Pid == pid && row.ProcessBirth == birth && row.Tid == tid && row.ThreadBirth == threadBirth;
        }

        internal static void BeginSession()
        {
            lock (ThreadPriorityReservation.Gate) yielded.Clear();
        }

        // 线程协同已持有这条线程 读不出来时按已持有处理
        private static bool FrameCoordinationHolds(int pid, long birth, int tid, long threadBirth)
        {
            string raw;
            List<FrameThreadReceipt> rows;
            if (!Settings.TryLoadStr(FrameCoordination.JournalKey, out raw) || !FrameCoordination.Parse(raw, out rows)) return true;
            foreach (FrameThreadReceipt row in rows)
            {
                if (row.Pid == pid && row.ProcessBirth == birth && row.Tid == tid && row.ThreadBirth == threadBirth) return true;
            }
            return false;
        }

        internal static RenderPinOutcome Apply(int pid, long birth, int tid, long threadBirth, int level)
        {
            if (pid <= 0 || birth <= 0 || tid <= 0 || threadBirth <= 0 || !ValidLevel(level)) return RenderPinOutcome.Skipped;
            lock (ThreadPriorityReservation.Gate)
            {
                string raw;
                FrameThreadReceipt row;
                if (!TryLoad(out raw, out row)) return RenderPinOutcome.Failed;
                if (row != null)
                {
                    bool same = row.Pid == pid && row.ProcessBirth == birth && row.Tid == tid && row.ThreadBirth == threadBirth;
                    if (same && row.Applied == level)
                    {
                        int current;
                        int read = platform.Read(row, out current);
                        if (read < 0) return RenderPinOutcome.Failed;
                        if (read > 0) return ClearJournal(raw) ? RenderPinOutcome.Skipped : RenderPinOutcome.Failed;
                        if (current == level) return RenderPinOutcome.Held;
                        // 别人改了这条线程 不写回原值 本局让出
                        if (!ClearJournal(raw)) return RenderPinOutcome.Failed;
                        yielded.Add(Identity(row.Pid, row.ProcessBirth, row.Tid, row.ThreadBirth));
                        return RenderPinOutcome.Yielded;
                    }
                    if (!ReleaseLocked(raw, row)) return RenderPinOutcome.Failed;
                }
                if (yielded.Contains(Identity(pid, birth, tid, threadBirth))) return RenderPinOutcome.Skipped;
                if (FrameCoordinationHolds(pid, birth, tid, threadBirth) || RenderLane.HasResidue()) return RenderPinOutcome.Skipped;
                FrameThreadReceipt receipt = new FrameThreadReceipt { Pid = pid, ProcessBirth = birth, Tid = tid, ThreadBirth = threadBirth, Applied = level };
                int priority;
                int readResult = platform.Read(receipt, out priority);
                if (readResult > 0) return RenderPinOutcome.Skipped;
                // 读不到（拒绝访问等）本局不再试这条线程 不形成失败循环
                if (readResult < 0) { yielded.Add(Identity(pid, birth, tid, threadBirth)); return RenderPinOutcome.Failed; }
                // 和线程协同一样 只提正常及以下的线程 游戏自己提过的保留
                if (priority < -2 || priority >= 1) return RenderPinOutcome.Skipped;
                receipt.Original = priority;
                string encoded = Encode(receipt);
                string check;
                Volatile.Write(ref residueState, -1);
                if (!Settings.SaveStrDurable(JournalKey, encoded) || !Settings.TryLoadStr(JournalKey, out check) || check != encoded)
                    return RenderPinOutcome.Failed;
                Volatile.Write(ref residueState, 1);
                if (platform.Set(receipt, priority, level)) return RenderPinOutcome.Applied;
                // 写入或回读失败 能确认没变或已退出就结清 是本方值就写回原值
                int after;
                int afterRead = platform.Read(receipt, out after);
                if (afterRead > 0 || (afterRead == 0 && after == priority)) ClearJournal(encoded);
                else if (afterRead == 0 && after == level && platform.Set(receipt, level, priority)) ClearJournal(encoded);
                // 写入被拒绝或回读不符 本局不再写这条线程
                yielded.Add(Identity(pid, birth, tid, threadBirth));
                return RenderPinOutcome.Failed;
            }
        }

        // 归还 当前值仍是本方写入的值才写回原值 线程已退出或被别人改过只结清存档
        internal static bool Release()
        {
            if (!HasResidue) return true;
            lock (ThreadPriorityReservation.Gate)
            {
                string raw;
                FrameThreadReceipt row;
                if (!Settings.TryLoadStr(JournalKey, out raw)) return false;
                if (raw.Length == 0) { Volatile.Write(ref residueState, 0); return true; }
                if (!Parse(raw, out row)) return false;
                return ReleaseLocked(raw, row);
            }
        }

        // 线程协同或备用提优要接手这条线程时先归还 其他线程不动
        internal static bool ReleaseFor(int pid, long birth, int tid, long threadBirth)
        {
            if (!HasResidue) return true;
            lock (ThreadPriorityReservation.Gate)
            {
                string raw;
                FrameThreadReceipt row;
                if (!Settings.TryLoadStr(JournalKey, out raw)) return false;
                if (raw.Length == 0) return true;
                if (!Parse(raw, out row)) return false;
                if (row.Pid != pid || row.ProcessBirth != birth || row.Tid != tid || row.ThreadBirth != threadBirth) return true;
                return ReleaseLocked(raw, row);
            }
        }

        // 启动时重新读存档 不信内存里的缓存
        internal static bool Heal()
        {
            Volatile.Write(ref residueState, -1);
            return Release();
        }

        private static bool ReleaseLocked(string raw, FrameThreadReceipt row)
        {
            int current;
            int read = platform.Read(row, out current);
            if (read < 0) return false;
            if (read == 0 && current == row.Applied && !platform.Set(row, row.Applied, row.Original)) return false;
            return ClearJournal(raw);
        }

        private static bool ClearJournal(string expected)
        {
            string check;
            Volatile.Write(ref residueState, -1);
            bool cleared = Settings.TryLoadStr(JournalKey, out check) && check == expected && Settings.SaveStrDurable(JournalKey, "")
                && Settings.TryLoadStr(JournalKey, out check) && check.Length == 0;
            if (cleared) Volatile.Write(ref residueState, 0);
            return cleared;
        }
    }
}
