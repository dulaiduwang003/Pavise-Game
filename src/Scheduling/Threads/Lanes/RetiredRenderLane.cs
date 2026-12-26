using System;
using System.Runtime.InteropServices;

namespace PaviseApp
{
    internal static class RetiredRenderLane
    {
        private const string JournalKey = "RenderLane", BirthKey = "RenderLaneThreadBirthV1";
        private static readonly object gate = new object();

#if PAVISE_SELFTEST
        internal static Func<int, long, int, long, int, int> RestoreForTest;
#endif

        internal static bool Recover()
        {
            lock (gate)
            {
                string raw, birthText;
                if (!Settings.TryLoadStr(JournalKey, out raw)) return false;
                if (raw.Length == 0) return true;
                int pid, tid, original;
                long birth, threadBirth = 0;
                if (!Parse(raw, out pid, out birth, out tid, out original) || !Settings.TryLoadStr(BirthKey, out birthText)) return false;
                string prefix = raw + "|";
                if (birthText.StartsWith(prefix, StringComparison.Ordinal)) long.TryParse(birthText.Substring(prefix.Length), out threadBirth);
                int outcome = Restore(pid, birth, tid, threadBirth, original);
                if (outcome < 0) return false;
                string left;
                if (!Settings.SaveStr(JournalKey, "") || !Settings.TryLoadStr(JournalKey, out left) || left.Length != 0) return false;
                Settings.SaveStr(BirthKey, "");
                Logger.Info(outcome > 0
                    ? Logger.Format("旧版备用提优留下的线程 {0} 优先级已还原为 {1}", "Thread {0} left by the retired backup boost was restored to priority {1}", tid, original)
                    : Logger.Format("旧版备用提优留下的线程 {0} 已结束或已被外部改动，已清除记录", "Thread {0} left by the retired backup boost ended or was changed externally; the record was cleared", tid));
                return true;
            }
        }

        internal static bool Parse(string raw, out int pid, out long birth, out int tid, out int original)
        {
            pid = 0; birth = 0; tid = 0; original = 0;
            string[] parts = (raw ?? "").Split('|');
            return parts.Length == 4 && int.TryParse(parts[0], out pid) && pid > 0 && long.TryParse(parts[1], out birth) && birth > 0
                && int.TryParse(parts[2], out tid) && tid > 0 && int.TryParse(parts[3], out original);
        }

        private static int Restore(int pid, long birth, int tid, long threadBirth, int original)
        {
#if PAVISE_SELFTEST
            if (RestoreForTest != null) return RestoreForTest(pid, birth, tid, threadBirth, original);
#endif
            int process = NativeFrameThreads.ProcessState(pid, birth);
            if (process != 0) return process > 0 ? 0 : -1;
            IntPtr thread = Native.OpenThread(3072, false, tid);
            if (thread == IntPtr.Zero) return Marshal.GetLastWin32Error() == 87 ? 0 : -1;
            try
            {
                int owner = Native.QueryThreadOwnerPid(thread);
                if (owner < 0) return -1;
                if (owner != pid) return 0;
                long created, exit, kernel, user;
                if (!Native.GetThreadTimes(thread, out created, out exit, out kernel, out user)) return -1;
                if (exit != 0 || threadBirth > 0 && created != threadBirth) return 0;
                int current = Native.GetThreadPriority(thread);
                if (current == Native.THREAD_PRIORITY_ERROR_RETURN) return -1;
                if (current == original) return 1;
                if (current != Native.THREAD_PRIORITY_HIGHEST) return 0;
                if (threadBirth <= 0) return -1;
                return Native.SetThreadPriority(thread, original) && Native.GetThreadPriority(thread) == original ? 1 : -1;
            }
            finally { Native.CloseHandle(thread); }
        }
    }
}
