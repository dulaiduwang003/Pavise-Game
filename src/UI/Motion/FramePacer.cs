using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace PaviseApp
{
    // 固定 60 帧的界面动画节拍 窗口计时器只能按系统时钟 15.6 毫秒一跳 给不出 60 帧
    // 后台线程用高精度可等待计时器按绝对时刻排帧 再投递到界面线程 上一帧没画完就不再叠加
    // 只影响本进程的等待精度 不调系统计时器精度 系统不支持高精度计时器时退回窗口计时器 约 64 帧
    // 投递的消息比重绘和窗口计时器优先 一帧画得比间隔还久时会一直插队 页面切换渐隐等靠计时器的动画就停住
    // 所以一帧处理完后要等界面线程空闲一次 重绘和计时器都处理过了 才排下一帧
    internal sealed class FramePacer : IDisposable
    {
        internal const int FramesPerSecond = 60;
        private const uint HighResolution = 0x00000002, TimerAllAccess = 0x1F0003, Infinite = 0xFFFFFFFF;

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr CreateWaitableTimerExW(IntPtr attributes, string name, uint flags, uint access);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool SetWaitableTimer(IntPtr timer, ref long dueTime, int period, IntPtr routine, IntPtr argument, bool resume);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern uint WaitForMultipleObjects(uint count, IntPtr[] handles, bool waitAll, uint milliseconds);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool CloseHandle(IntPtr handle);

        private readonly Control owner;
        private readonly System.Windows.Forms.Timer fallback;
        private readonly IntPtr waitable;
        private readonly AutoResetEvent wake = new AutoResetEvent(false);
        private readonly Action raise;
        private Thread worker;
        private volatile bool running, disposed;
        private int pending;
        private bool awaitingIdle, idleHooked;
        private long postedAt;

        internal event EventHandler Tick;

        internal bool Precise { get { return waitable != IntPtr.Zero; } }
        internal bool Enabled { get { return running; } }

        internal FramePacer(Control owner)
        {
            this.owner = owner;
            raise = Raise;
            try { waitable = CreateWaitableTimerExW(IntPtr.Zero, null, HighResolution, TimerAllAccess); }
            catch (EntryPointNotFoundException) { waitable = IntPtr.Zero; }
            if (waitable == IntPtr.Zero)
            {
                fallback = new System.Windows.Forms.Timer { Interval = 15 };
                fallback.Tick += delegate { EventHandler handler = Tick; if (handler != null) handler(this, EventArgs.Empty); };
            }
        }

        internal void Start()
        {
            if (disposed || running) return;
            running = true;
            // 句柄重建时投递的消息会丢失 重新开始时清掉挂起状态
            awaitingIdle = false;
            Interlocked.Exchange(ref pending, 0);
            if (!idleHooked) { Application.Idle += OnIdle; idleHooked = true; }
            if (fallback != null) { fallback.Start(); return; }
            if (worker == null)
            {
                worker = new Thread(Loop) { IsBackground = true, Name = "Pavise frame pacer" };
                worker.Start();
            }
            wake.Set();
        }

        internal void Stop()
        {
            if (!running) return;
            running = false;
            if (fallback != null) fallback.Stop();
            else wake.Set();
        }

        private void Loop()
        {
            var handles = new[] { wake.SafeWaitHandle.DangerousGetHandle(), waitable };
            long frame = Stopwatch.Frequency / FramesPerSecond;
            long next = 0;
            while (!disposed)
            {
                if (!running) { wake.WaitOne(); next = 0; continue; }
                long now = Stopwatch.GetTimestamp();
                // 落后超过一帧就从现在重新排 不连续补帧
                if (next == 0 || now - next > frame) next = now + frame;
                long due = -Math.Max(1L, (next - now) * 10000000L / Stopwatch.Frequency);
                if (!SetWaitableTimer(waitable, ref due, 0, IntPtr.Zero, IntPtr.Zero, false)) { Thread.Sleep(15); next = 0; Post(); continue; }
                uint signaled = WaitForMultipleObjects(2, handles, false, Infinite);
                if (signaled != 1) continue;
                next += frame;
                Post();
            }
        }

        private void Post()
        {
            if (!running || disposed) return;
            long now = Stopwatch.GetTimestamp();
            if (Interlocked.CompareExchange(ref pending, 1, 0) != 0)
            {
                // 空闲通知迟迟不来时 例如界面线程的消息循环被重建 最多每 250 毫秒放行一帧 动画不会永久停住
                if (now - Interlocked.Read(ref postedAt) < Stopwatch.Frequency / 4) return;
            }
            Interlocked.Exchange(ref postedAt, now);
            try
            {
                if (owner.IsHandleCreated && !owner.IsDisposed) owner.BeginInvoke(raise);
                else Interlocked.Exchange(ref pending, 0);
            }
            catch (InvalidOperationException) { Interlocked.Exchange(ref pending, 0); }
        }

        private void Raise()
        {
            if (!running || disposed) { Interlocked.Exchange(ref pending, 0); return; }
            awaitingIdle = true;
            EventHandler handler = Tick;
            if (handler != null) handler(this, EventArgs.Empty);
        }

        // 消息队列清空 重绘和计时器都已处理 才允许下一帧投递
        private void OnIdle(object sender, EventArgs e)
        {
            if (!awaitingIdle) return;
            awaitingIdle = false;
            Interlocked.Exchange(ref pending, 0);
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            running = false;
            if (idleHooked) { Application.Idle -= OnIdle; idleHooked = false; }
            if (fallback != null) fallback.Dispose();
            wake.Set();
            Thread thread = worker;
            if (thread != null && thread != Thread.CurrentThread) thread.Join(500);
            if (waitable != IntPtr.Zero && (thread == null || !thread.IsAlive)) CloseHandle(waitable);
            if (thread == null || !thread.IsAlive) wake.Dispose();
        }
    }
}
