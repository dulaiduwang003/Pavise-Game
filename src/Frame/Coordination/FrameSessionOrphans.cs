using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;

namespace PaviseApp
{
    // 属主进程已不在的本产品实时会话没有消费者 缓冲写满放久了会让新开的同类会话整窗丢事件
    // 会话名里带属主进程编号 属主仍在或查不清时一律不动 回执管理的会话照旧由 Heal 处理
    internal static class FrameSessionOrphans
    {
        private static readonly Regex Owned = new Regex(@"\APavise\.(PresentProbe|FrameCoordination|GpuIdentity)\.([0-9]+)\.[0-9a-f]{32}\z", RegexOptions.CultureInvariant);
        private const int MaxSessions = 64, NameChars = 1024;
        private static long nextSweepTicks;

#if PAVISE_SELFTEST
        internal static Func<int, bool?> OwnerAliveForTest;
        internal static Func<List<string>> SessionsForTest;
        internal static Func<string, int> StopForTest;
        internal static Func<string, bool> ActiveForTestHook;
        internal static void ResetForTest() { Interlocked.Exchange(ref nextSweepTicks, 0); }
#endif

        // 限频 连续丢事件的探测每 30 秒最多扫一次
        internal static int SweepIfDue()
        {
            long now = DateTime.UtcNow.Ticks, next = Interlocked.Read(ref nextSweepTicks);
            if (now < next || Interlocked.CompareExchange(ref nextSweepTicks, now + TimeSpan.FromSeconds(30).Ticks, next) != next) return 0;
            return Sweep();
        }

        internal static int Sweep()
        {
            int self;
            using (var current = System.Diagnostics.Process.GetCurrentProcess()) self = current.Id;
            int stopped = 0;
            foreach (string name in Sessions())
            {
                Match match = Owned.Match(name);
                int owner;
                if (!match.Success || !int.TryParse(match.Groups[2].Value, out owner)) continue;
                // 编号是自己但不是自己正在用的会话 来自复用了同一编号的上一个实例
                if (owner == self ? ActiveForTest(name) : OwnerAlive(owner) != false) continue;
                if (Stop(name) == 0)
                {
                    stopped++;
                    Logger.Info(Logger.Format("已停止属主进程不在的残留采集会话 {0}", "Stopped a leftover capture session whose owner is gone: {0}", name));
                }
            }
            return stopped;
        }

        private static bool ActiveForTest(string name)
        {
#if PAVISE_SELFTEST
            if (ActiveForTestHook != null) return ActiveForTestHook(name);
#endif
            return FrameCoordinationTrace.ActiveSessionName(name);
        }

        // 编号被别的程序复用时 它的映像路径里没有 Pavise 产品和测试程序都在带 Pavise 的路径下
        private static bool? OwnerAlive(int pid)
        {
#if PAVISE_SELFTEST
            if (OwnerAliveForTest != null) return OwnerAliveForTest(pid);
#endif
            IntPtr handle = Native.OpenProcess(0x1000, false, pid);
            if (handle == IntPtr.Zero) return Marshal.GetLastWin32Error() == 87 ? false : (bool?)null;
            try
            {
                uint code;
                if (!GetExitCodeProcess(handle, out code)) return null;
                if (code != 259) return false;
                var image = new System.Text.StringBuilder(1024);
                uint length = (uint)image.Capacity;
                if (!QueryFullProcessImageNameW(handle, 0, image, ref length)) return null;
                return image.ToString().IndexOf("Pavise", StringComparison.OrdinalIgnoreCase) >= 0;
            }
            finally { Native.CloseHandle(handle); }
        }

        private static int Stop(string name)
        {
#if PAVISE_SELFTEST
            if (StopForTest != null) return StopForTest(name);
#endif
            int size = Marshal.SizeOf(typeof(Native.EventTraceProperties)) + NameChars * 4;
            IntPtr props = Allocate(size);
            try
            {
                int rc = Native.ControlTrace(0, name, props, Native.EventTraceControlStop);
                return rc == 4201 ? 0 : rc;
            }
            finally { Marshal.FreeHGlobal(props); }
        }

        private static List<string> Sessions()
        {
            bool more;
            List<string> names = Sessions(MaxSessions, out more);
            if (!more) return names;
            // 扩大重查被系统拒绝时返回空表 保留第一批结果
            List<string> wider = Sessions(MaxSessions * 4, out more);
            return wider.Count >= names.Count ? wider : names;
        }

        private static List<string> Sessions(int slots, out bool more)
        {
            more = false;
#if PAVISE_SELFTEST
            if (SessionsForTest != null) return SessionsForTest();
#endif
            var names = new List<string>();
            int size = Marshal.SizeOf(typeof(Native.EventTraceProperties)) + NameChars * 4;
            var blocks = new IntPtr[slots];
            try
            {
                for (int i = 0; i < blocks.Length; i++) blocks[i] = Allocate(size);
                uint count;
                // 会话多于数组时返回 234 已填的部分照常处理
                int rc = QueryAllTracesW(blocks, (uint)blocks.Length, out count);
                more = rc == 234;
                if (rc != 0 && rc != 234) return names;
                for (int i = 0; i < count && i < blocks.Length; i++)
                {
                    var value = (Native.EventTraceProperties)Marshal.PtrToStructure(blocks[i], typeof(Native.EventTraceProperties));
                    // 只认实时会话 本产品的采集会话都不写文件
                    if (value.LoggerNameOffset == 0 || value.LoggerNameOffset >= size || (value.LogFileMode & 0x100u) == 0) continue;
                    string name = Marshal.PtrToStringUni(IntPtr.Add(blocks[i], (int)value.LoggerNameOffset));
                    if (!string.IsNullOrEmpty(name)) names.Add(name);
                }
            }
            finally { foreach (IntPtr block in blocks) if (block != IntPtr.Zero) Marshal.FreeHGlobal(block); }
            return names;
        }

        private static IntPtr Allocate(int size)
        {
            IntPtr block = Marshal.AllocHGlobal(size);
            Marshal.Copy(new byte[size], 0, block, size);
            int header = Marshal.SizeOf(typeof(Native.EventTraceProperties));
            var value = new Native.EventTraceProperties { WnodeBufferSize = (uint)size,
                LoggerNameOffset = (uint)header, LogFileNameOffset = (uint)(header + NameChars * 2) };
            Marshal.StructureToPtr(value, block, false);
            return block;
        }

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
        private static extern int QueryAllTracesW([In] IntPtr[] properties, uint count, out uint loggers);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GetExitCodeProcess(IntPtr handle, out uint code);

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern bool QueryFullProcessImageNameW(IntPtr handle, uint flags, System.Text.StringBuilder name, ref uint size);
    }
}
