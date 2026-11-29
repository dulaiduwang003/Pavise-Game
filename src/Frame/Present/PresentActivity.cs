using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

namespace PaviseApp
{
    // 根据运行时及内核的 Present 事件识别画面提交者 不依赖图形接口类型 文件名 启动器和窗口都不能证明提交归属

    internal sealed class PresentActivitySample
    {
        private readonly Dictionary<int, int> frames;
        internal readonly bool Valid;
        internal readonly string Failure;
        internal readonly int WindowMs;
        // 通道送达事件总数 未知时为 -1
        internal readonly int Events;

        // 采样无效时的现场读数 只写进告警日志 不参与判定 也不改变 Failure 的原有文本
        internal readonly string Diagnostics;

        private PresentActivitySample(bool valid, string failure, Dictionary<int, int> frames, int windowMs, int events, string diagnostics = null)
        {
            Valid = valid; Failure = failure ?? ""; WindowMs = windowMs; Events = events; Diagnostics = diagnostics ?? "";
            this.frames = frames ?? new Dictionary<int, int>();
        }

        internal static PresentActivitySample Unavailable(string failure)
        { return Unavailable(failure, null); }

        internal static PresentActivitySample Unavailable(string failure, string diagnostics)
        { return new PresentActivitySample(false, string.IsNullOrEmpty(failure) ? "unavailable" : failure, null, 0, -1, diagnostics); }

        internal static PresentActivitySample FromFrames(IDictionary<int, int> frames, int windowMs)
        { return FromFrames(frames, windowMs, -1); }

        internal static PresentActivitySample FromFrames(IDictionary<int, int> frames, int windowMs, int events)
        { return new PresentActivitySample(windowMs > 0, windowMs > 0 ? "" : "empty-window", frames == null ? null : new Dictionary<int, int>(frames), windowMs, events); }

        internal int FramesOf(int pid)
        { int value; return pid > 0 && frames.TryGetValue(pid, out value) ? value : 0; }

        internal double FpsOf(int pid)
        { return WindowMs > 0 ? FramesOf(pid) * 1000.0 / WindowMs : 0.0; }

        internal int ProcessCount { get { return frames.Count; } }

        // 顶层窗口 到 交帧进程 到 帧数 只来自带 hWindow 的内核 Present 事件
        private Dictionary<ulong, Dictionary<int, int>> rootFrames;
        private Dictionary<ulong, int> rootOwners;
        private HashSet<int> unattributed;

        internal static PresentActivitySample WithWindows(PresentActivitySample sample, Dictionary<ulong, Dictionary<int, int>> roots,
            Dictionary<ulong, int> owners, HashSet<int> incomplete)
        {
            if (sample == null || !sample.Valid) return sample;
            sample.rootFrames = roots ?? new Dictionary<ulong, Dictionary<int, int>>();
            sample.rootOwners = owners ?? new Dictionary<ulong, int>();
            sample.unattributed = incomplete ?? new HashSet<int>();
            return sample;
        }

        // 有进程的窗口没记全 谁往哪个窗口交了多少帧就不可信
        internal bool WindowsIncomplete(int pid) { return unattributed != null && unattributed.Contains(pid); }

        // owner 的顶层窗口里 presenter 交帧最多的那一扇 own 是它的帧 rival 是同一扇窗里其他进程最多的帧
        // presenter 没往 owner 的窗口交帧时 rival 取 owner 各扇窗里其他进程最多的帧 没有人往 owner 的窗口交帧时返回 false
        internal bool WindowContest(int owner, int presenter, out int own, out int rival)
        {
            own = rival = 0;
            if (rootFrames == null) return false;
            bool any = false;
            ulong best = 0; int bestOwn = 0;
            foreach (KeyValuePair<ulong, Dictionary<int, int>> root in rootFrames)
            {
                int rootOwner;
                if (!rootOwners.TryGetValue(root.Key, out rootOwner) || rootOwner != owner || root.Value.Count == 0) continue;
                any = true;
                int value;
                if (root.Value.TryGetValue(presenter, out value) && value > bestOwn) { bestOwn = value; best = root.Key; }
            }
            if (!any) return false;
            foreach (KeyValuePair<ulong, Dictionary<int, int>> root in rootFrames)
            {
                int rootOwner;
                if (!rootOwners.TryGetValue(root.Key, out rootOwner) || rootOwner != owner || bestOwn > 0 && root.Key != best) continue;
                foreach (KeyValuePair<int, int> pair in root.Value) if (pair.Key != presenter && pair.Value > rival) rival = pair.Value;
            }
            own = bestOwn;
            return true;
        }

        // 会话起不来 原生组件不可用 或者探测前通道就在退避 只有这些才算采集用不了 丢事件不算
        internal bool ChannelUnavailable
        {
            get
            {
                return !Valid && (Failure == "budget-exhausted" || Failure.StartsWith("start-", StringComparison.Ordinal)
                    || Failure.StartsWith("native-unavailable", StringComparison.Ordinal) || Failure == "native-attach");
            }
        }

        internal KeyValuePair<int, int>[] Entries()
        { return new List<KeyValuePair<int, int>>(frames).ToArray(); }
    }

    // 渲染探测的画面提交计数 事件在原生回调里按进程累计 托管侧只负责会话与收尾
    internal sealed class PresentActivityCapture
    {
        internal enum Kind { None, RuntimeDxgi, RuntimeD3d9, KernelPresent, KernelHistory }

        private readonly object gate = new object();
        private readonly FrameCoordinationTrace trace;
        private readonly Stopwatch clock = new Stopwatch();
        private readonly PropertyReader reader;
        private readonly byte[] propertyBuffer = new byte[8];
        private NativeEtwCapture native;
        private int nativeReleased;
        private Native.EventRecordCallback receive;
        private bool finishing, finished;
        private Dictionary<int, int> settled;
        private NativeEtw.ProcessCount[] settledRows;

        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        private delegate uint PropertyReader(ref Native.EventRecord record, ref FrameCoordinationSampler.Property property, uint bytes, IntPtr data);

        private PresentActivityCapture(FrameCoordinationTrace owner)
        {
            trace = owner;
            reader = ReadProperty;
        }

        internal static PresentActivityCapture TryStart(out string failure)
        {
            failure = "";
            var capture = new PresentActivityCapture(new FrameCoordinationTrace());
            try
            {
                FrameSessionOrphans.SweepIfDue();
                if (!capture.Attach(out failure)) return null;
                capture.clock.Start();
                if (capture.trace.StartPresentProbe(capture.receive)) return capture;
                failure = "start-error-" + capture.trace.Error + "@" + capture.trace.Stage + " (" + capture.trace.FailureDetail + ")";
            }
            catch (Exception error) { failure = "start-" + error.GetType().Name; }
            try { capture.trace.Stop(); } catch { }
            if (capture.trace.Drained) capture.ConsumerReturned();
            capture.ReleaseNative();
            return null;
        }

        private bool Attach(out string failure)
        {
            native = NativeEtwCapture.CreateProcessCounter(ConsumerCpuMs, reader, out failure);
            if (native == null) { failure = "native-unavailable (" + failure + ")"; return false; }
            receive = Deliver;
            trace.OwnDrainedCleanup(ConsumerReturned);
            if (trace.UseNativeConsumer(native.Callback, native.Context)) return true;
            failure = "native-attach";
            return false;
        }

        // 只有替换了 ProcessTrace 的测试才经托管回调送事件
        private void Deliver(ref Native.EventRecord record)
        {
            NativeEtwCapture current = native;
            if (current != null) current.Deliver(ref record);
        }

        private void ConsumerReturned()
        {
            NativeEtwCapture current = native;
            if (current != null) current.ConsumerReturned();
        }

        // 缓冲在消费者返回且这里放手后才真正释放 消费者迟迟不返回时由收尾回调补上
        private void ReleaseNative()
        {
            NativeEtwCapture current = native;
            if (current != null && Interlocked.Exchange(ref nativeReleased, 1) == 0) current.Release();
        }

        private static double ConsumerCpuMs()
        {
            long creation, exit, kernel, user;
            return Native.GetThreadTimes(new IntPtr(-2), out creation, out exit, out kernel, out user) ? (kernel + user) / 10000.0 : double.NaN;
        }

        // 原生每种 DXGI 提交事件第一次出现时经这里用 TDH 核对一次字段位置 在消费线程上调用 异常不能穿过原生栈帧
        private uint ReadProperty(ref Native.EventRecord record, ref FrameCoordinationSampler.Property property, uint bytes, IntPtr data)
        {
            try
            {
#if PAVISE_SELFTEST
                if (PropertyForTest != null) return PropertyForTest(ref record, bytes, data);
#endif
                if (bytes > propertyBuffer.Length || data == IntPtr.Zero) return 87;
                uint status = TdhGetProperty(ref record, 0u, IntPtr.Zero, 1u, ref property, bytes, propertyBuffer);
                Marshal.Copy(propertyBuffer, 0, data, (int)bytes);
                return status;
            }
            catch (Exception) { return FrameCoordinationSampler.Evidence.ReaderFault; }
        }

        // 停止失败 丢事件 消费者未退出或原生作废都使采样无效
        internal PresentActivitySample Finish()
        {
            lock (gate)
            {
                if (finishing) return PresentActivitySample.Unavailable("finished");
                finishing = true;
            }
            clock.Stop();
            int windowMs = (int)Math.Min(int.MaxValue, clock.ElapsedMilliseconds);
            bool stopped = false;
            try { stopped = trace.Stop(); } catch { }
            try
            {
                NativeEtwCapture current = native;
                if (current != null) current.Stop();
                if (!stopped || trace.Error != 0 || trace.Lost != 0 || !trace.Drained)
                    return PresentActivitySample.Unavailable("stop-error-" + trace.Error + "-lost-" + trace.Lost
                        + "(" + trace.LossDetail + " " + trace.FailureDetail + ")", Diagnostics(windowMs, null));
                NativeEtw.Stats stats;
                NativeEtw.ProcessCount[] rows;
                if (current == null || Volatile.Read(ref nativeReleased) != 0) return PresentActivitySample.Unavailable("native-released");
                current.ConsumerReturned();
                if (!current.ReadProcessCounts(out stats, out rows)) return PresentActivitySample.Unavailable("native-read", Diagnostics(windowMs, null));
                if (stats.Fault != NativeEtw.FaultNone || rows == null)
                    return PresentActivitySample.Unavailable("native-fault-" + stats.Fault, Diagnostics(windowMs, stats));
                var frames = new Dictionary<int, int>();
                foreach (NativeEtw.ProcessCount row in rows)
                {
                    int value = Frames(row);
                    if (value > 0) frames[row.Pid] = value;
                }
                lock (gate) settled = frames;
                return Attribute(PresentActivitySample.FromFrames(frames, windowMs, stats.Count), rows);
            }
            finally
            {
                lock (gate) finished = true;
                ReleaseNative();
            }
        }

        // 把内核 Present 的 hWindow 归到顶层窗口和它的所属进程 窗口已销毁的帧不计入任何人
        // 采集覆盖全系统 窗口句柄只在登录会话内有效 别的会话的交帧进程不参与
        internal static PresentActivitySample Attribute(PresentActivitySample sample, NativeEtw.ProcessCount[] rows)
        {
            var roots = new Dictionary<ulong, Dictionary<int, int>>();
            var owners = new Dictionary<ulong, int>();
            var incomplete = new HashSet<int>();
            uint session = CurrentSession();
            foreach (NativeEtw.ProcessCount row in rows)
            {
                if (row.WindowsUsed <= 0) continue;
                if (!SameSession(row.Pid, session)) continue;
                if (row.WindowsUsed > 4) incomplete.Add(row.Pid);
                ulong[] handles = { row.Window0, row.Window1, row.Window2, row.Window3 };
                int[] counts = { row.WindowFrames0, row.WindowFrames1, row.WindowFrames2, row.WindowFrames3 };
                for (int i = 0; i < Math.Min(row.WindowsUsed, 4); i++)
                {
                    ulong root; int owner;
                    if (counts[i] <= 0 || !WindowRoot(handles[i], out root, out owner)) continue;
                    owners[root] = owner;
                    Dictionary<int, int> into;
                    if (!roots.TryGetValue(root, out into)) roots[root] = into = new Dictionary<int, int>();
                    int value; into.TryGetValue(row.Pid, out value); into[row.Pid] = value + counts[i];
                }
            }
            return PresentActivitySample.WithWindows(sample, roots, owners, incomplete);
        }

        private static bool WindowRoot(ulong handle, out ulong root, out int owner)
        {
            root = 0; owner = 0;
#if PAVISE_SELFTEST
            if (WindowOwnerForTest != null) { root = handle; owner = WindowOwnerForTest(handle); return owner > 0; }
#endif
            if (handle == 0) return false;
            IntPtr top = GetAncestor(new IntPtr(unchecked((long)handle)), 2);
            if (top == IntPtr.Zero) return false;
            uint pid;
            if (GetWindowThreadProcessId(top, out pid) == 0 || pid == 0) return false;
            root = unchecked((ulong)top.ToInt64()); owner = (int)pid;
            return true;
        }

        private static uint CurrentSession()
        {
            uint session;
            using (Process self = Process.GetCurrentProcess()) return ProcessIdToSessionId((uint)self.Id, out session) ? session : uint.MaxValue;
        }

        private static bool SameSession(int pid, uint session)
        {
#if PAVISE_SELFTEST
            if (WindowOwnerForTest != null) return true;
#endif
            uint value;
            return session != uint.MaxValue && ProcessIdToSessionId((uint)pid, out value) && value == session;
        }

        [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr window, uint flags);
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint pid);
        [DllImport("kernel32.dll")] private static extern bool ProcessIdToSessionId(uint pid, out uint session);

        // 同一帧可能同时产生运行时和内核事件 每个来源只计一次 取最大的来源
        internal static int Frames(NativeEtw.ProcessCount row)
        { return Math.Max(Math.Max(row.Dxgi, row.D3d9), Math.Max(row.KernelPresent, Math.Max(row.KernelHistory, row.KernelDetailed))); }

        private string Diagnostics(int windowMs, NativeEtw.Stats? stats)
        {
            string counts = stats.HasValue
                ? " events=" + stats.Value.Count + " processes=" + stats.Value.Processes + " tests=" + stats.Value.TestPresents + " dxgkrnl=" + stats.Value.DxgKrnlEvents
                : "";
            return "window=" + windowMs + "ms" + counts + " " + trace.SessionStats;
        }

        internal static Kind Classify(Guid provider, ushort id, byte opcode)
        {
            if (provider == FrameCoordinationSampler.Dxgi)
                return (id == 42 || id == 55) ? Kind.RuntimeDxgi : Kind.None;            // 事件名 Present_Start PresentMultiplaneOverlay_Start
            if (provider == FrameCoordinationSampler.D3d9)
                return id == 1 ? Kind.RuntimeD3d9 : Kind.None;                          // 事件名 Present_Start
            if (provider == FrameCoordinationTrace.DxgKrnl)
            {
                if (id == 184) return Kind.KernelPresent;                              // 事件名 Present（D3DKMTPresent） PresentHistory(Detailed)_Start
                if ((id == 171 || id == 215) && opcode == 1) return Kind.KernelHistory;
            }
            return Kind.None;
        }

        [DllImport("tdh.dll")]
        private static extern uint TdhGetProperty(ref Native.EventRecord record, uint contextCount, IntPtr context, uint count,
            ref FrameCoordinationSampler.Property property, uint bytes, byte[] data);

#if PAVISE_SELFTEST
        internal static Func<ulong, int> WindowOwnerForTest;
        internal delegate uint PropertyHook(ref Native.EventRecord record, uint bytes, IntPtr data);
        // 合成事件没有系统清单 测试从事件数据里按约定位置给出 Flags
        internal static PropertyHook PropertyForTest;

        internal static PresentActivityCapture ForTest()
        { return ForTrace(null); }

        internal static PresentActivityCapture CleanupForTest()
        { return ForTrace(FrameCoordinationTrace.CleanupFixtureForTest()); }

        private static PresentActivityCapture ForTrace(FrameCoordinationTrace owner)
        {
            var capture = new PresentActivityCapture(owner ?? new FrameCoordinationTrace());
            string failure;
            capture.native = NativeEtwCapture.CreateProcessCounter(ConsumerCpuMs, capture.reader, out failure);
            if (capture.native == null) throw new InvalidOperationException("native counter unavailable: " + failure);
            capture.receive = capture.Deliver;
            capture.clock.Start();
            return capture;
        }

        internal void ReceiveForTest(ref Native.EventRecord record) { Deliver(ref record); }

        // 按种类合成一条事件交给原生 DXGI 事件带 64 位交换链指针和 Flags
        internal void Count(int pid, Kind kind, ushort id, uint flags = 0, ulong window = 0)
        {
            var record = new Native.EventRecord();
            record.EventHeader.ProcessId = (uint)pid;
            record.EventHeader.TimeStamp = Stopwatch.GetTimestamp();
            record.EventHeader.EventDescriptor.Id = id;
            record.EventHeader.EventDescriptor.Opcode = (byte)(kind == Kind.KernelPresent ? 0 : 1);
            record.EventHeader.ProviderId = kind == Kind.RuntimeDxgi ? FrameCoordinationSampler.Dxgi
                : kind == Kind.RuntimeD3d9 ? FrameCoordinationSampler.D3d9 : FrameCoordinationTrace.DxgKrnl;
            IntPtr data = Marshal.AllocHGlobal(16);
            try
            {
                if (kind == Kind.KernelPresent)
                {
                    Marshal.WriteInt32(data, 0, 7);
                    Marshal.WriteInt64(data, 4, unchecked((long)window));
                    Marshal.WriteInt32(data, 12, 0);
                }
                else
                {
                    Marshal.WriteInt64(data, 0, 0x1234);
                    Marshal.WriteInt32(data, 8, (int)flags);
                    Marshal.WriteInt32(data, 12, 0);
                }
                record.UserData = data;
                record.UserDataLength = kind == Kind.RuntimeDxgi || kind == Kind.KernelPresent ? (ushort)16 : (ushort)0;
                if (record.UserDataLength == 0) record.UserData = IntPtr.Zero;
                Deliver(ref record);
            }
            finally { Marshal.FreeHGlobal(data); }
        }

        // 不经会话直接收尾 读出原生计数 之后送来的事件不再计入
        internal PresentActivitySample SnapshotForTest(int windowMs)
        {
            lock (gate)
            {
                if (settled != null)
                    return settledRows == null ? PresentActivitySample.FromFrames(settled, windowMs) : Attribute(PresentActivitySample.FromFrames(settled, windowMs), settledRows);
            }
            NativeEtwCapture current = native;
            if (current == null || Volatile.Read(ref nativeReleased) != 0) return PresentActivitySample.Unavailable("native-released");
            current.Stop();
            current.ConsumerReturned();
            NativeEtw.Stats stats;
            NativeEtw.ProcessCount[] rows;
            try
            {
                if (!current.ReadProcessCounts(out stats, out rows)) return PresentActivitySample.Unavailable("native-read");
                if (stats.Fault != NativeEtw.FaultNone || rows == null) return PresentActivitySample.Unavailable("native-fault-" + stats.Fault);
                var frames = new Dictionary<int, int>();
                foreach (NativeEtw.ProcessCount row in rows) { int value = Frames(row); if (value > 0) frames[row.Pid] = value; }
                lock (gate) { settled = frames; finished = true; settledRows = rows; }
                return Attribute(PresentActivitySample.FromFrames(frames, windowMs), rows);
            }
            finally { ReleaseNative(); }
        }

        internal int TestsForTest
        {
            get
            {
                NativeEtwCapture current = native;
                NativeEtw.Stats stats; NativeEtw.ProcessCount[] rows;
                if (current == null || Volatile.Read(ref nativeReleased) != 0) return -1;
                current.Stop(); current.ConsumerReturned();
                return current.ReadProcessCounts(out stats, out rows) ? stats.TestPresents : -1;
            }
        }

        internal int UnfilteredForTest { get { return trace.UnfilteredProviders; } }
#endif
    }
}
