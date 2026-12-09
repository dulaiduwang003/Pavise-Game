using System;
using System.Globalization;
using System.Runtime.InteropServices;

namespace PaviseApp
{
    // 一局的提优范围采样 只读全系统逐核忙闲计数 不打开游戏进程 由对局循环顺带调用 不另开线程
    // 每秒这条路径不分配托管内存 不加锁 不写日志 只有一次系统调用和所选核心上的几次减法
    internal sealed class BoostScopeSampler
    {
        private readonly long startTicks;

        private readonly ulong coreSet;

        private readonly long[] lastIdle = new long[64];

        private readonly long[] lastTotal = new long[64];

        private int lastCount;

        private long lastTicks;

        private bool lastForeground;

        private int lastPid;

        private long lastCreation;

        private double validSeconds;

        private double highSeconds;

        internal BoostScopeSampler(long sessionStartTicks, ulong cores, bool ac)
        {
            startTicks = sessionStartTicks;
            coreSet = cores;
            Ac = ac;
        }

        internal readonly bool Ac;

        internal bool Finished { get; private set; }

        // 窗口内供电变过 整局样本作废
        internal bool PowerChanged { get; private set; }

        internal ulong CoreSet
        {
            get { return coreSet; }
        }

        internal double ValidSeconds
        {
            get { return validSeconds; }
        }

        internal double HighSeconds
        {
            get { return highSeconds; }
        }

        private double Elapsed(long nowTicks)
        {
            return (nowTicks - startTicks) / (double)TimeSpan.TicksPerSecond;
        }

        // 开局 2 分钟后才读 两次读之间至少隔 0.9 秒 窗口过了还要再调一次才结束
        internal bool Due(long nowTicks)
        {
            if (Finished) return false;
            if (nowTicks - startTicks < BoostScope.WindowStartSeconds * TimeSpan.TicksPerSecond) return false;
            return lastTicks == 0 || nowTicks - lastTicks >= TimeSpan.TicksPerMillisecond * 900;
        }

        // 计数读不到时传 false 第一次读只建立基线 前后两次都在前台且还是同一个渲染进程的区间才计入
        // 间隔不在 0.5 到 3 秒之间（睡眠或循环卡住）的区间跳过 基线都换成这次的读数
        internal void Observe(long nowTicks, bool foreground, bool read, long[] idle, long[] total, int count, int rendererPid, long rendererCreation, bool ac)
        {
            if (Finished) return;
            if (ac != Ac)
            {
                PowerChanged = true;
                Finished = true;
                lastCount = 0;
                return;
            }
            double elapsed = Elapsed(nowTicks);
            if (elapsed >= BoostScope.WindowEndSeconds)
            {
                Finished = true;
                lastCount = 0;
                return;
            }
            if (elapsed < BoostScope.WindowStartSeconds) return;
            double seconds = lastTicks == 0 ? 0 : (nowTicks - lastTicks) / (double)TimeSpan.TicksPerSecond;
            bool sameRenderer = rendererPid > 0 && rendererPid == lastPid && rendererCreation == lastCreation;
            if (read && lastCount > 0 && count == lastCount && foreground && lastForeground && sameRenderer && seconds >= 0.5 && seconds <= 3.0)
            {
                double busy;
                if (AverageBusy(lastIdle, lastTotal, idle, total, count, coreSet, out busy))
                {
                    validSeconds += seconds;
                    if (HighLoad(busy)) highSeconds += seconds;
                }
            }
            lastTicks = nowTicks;
            lastForeground = foreground;
            lastPid = rendererPid;
            lastCreation = rendererCreation;
            int keep = read ? Math.Min(64, count) : 0;
            if (keep > 0)
            {
                Array.Copy(idle, lastIdle, keep);
                Array.Copy(total, lastTotal, keep);
            }
            lastCount = keep;
        }

        // 内核时间含空闲时间 总时间取内核加用户 每核忙碌 = (总时间增量 - 空闲增量) / 总时间增量 只用相邻两次读数的增量
        // 所选核心各核等权平均 增量为零或为负的核不计
        internal static bool AverageBusy(long[] idleBefore, long[] totalBefore, long[] idleAfter, long[] totalAfter, int count, ulong mask, out double busy)
        {
            busy = 0;
            double sum = 0;
            int counted = 0;
            int limit = Math.Min(64, count);
            for (int i = 0; i < limit; i++)
            {
                if ((mask & (1UL << i)) == 0) continue;
                long totalDelta = totalAfter[i] - totalBefore[i];
                long idleDelta = idleAfter[i] - idleBefore[i];
                if (totalDelta <= 0 || idleDelta < 0) continue;
                double value = (totalDelta - idleDelta) / (double)totalDelta;
                sum += value < 0.0 ? 0.0 : (value > 1.0 ? 1.0 : value);
                counted++;
            }
            if (counted == 0) return false;
            busy = sum / counted;
            return true;
        }

        // 判定阈值 按原样比较
        internal static bool HighLoad(double busy)
        {
            return busy >= BoostScope.HighLoadBusy;
        }

        internal static bool Enough(double validSeconds)
        {
            return validSeconds >= BoostScope.MinValidSeconds;
        }

        internal static bool CpuBound(double highSeconds, double validSeconds)
        {
            return validSeconds > 0 && highSeconds / validSeconds >= BoostScope.CpuBoundRatio;
        }

        // 有效秒不足两分钟丢弃本局
        internal bool TryResult(out bool cpuBound, out int highLoadPercent)
        {
            cpuBound = false;
            highLoadPercent = 0;
            if (PowerChanged || !Enough(validSeconds)) return false;
            double ratio = highSeconds / validSeconds;
            cpuBound = CpuBound(highSeconds, validSeconds);
            highLoadPercent = (int)Math.Round(ratio * 100.0, MidpointRounding.AwayFromZero);
            // 显示的百分比和判定一致 不因四舍五入跨过 30%
            if (cpuBound && highLoadPercent < 30) highLoadPercent = 30;
            if (!cpuBound && highLoadPercent >= 30) highLoadPercent = 29;
            return true;
        }

        internal string DescribeCores()
        {
            return "CPU" + CpuTopology.DescribeRanges(coreSet) + " (0x" + coreSet.ToString("X", CultureInfo.InvariantCulture) + ")";
        }
    }

    // 全系统逐核忙闲计数 SystemProcessorPerformanceInformation 只读 不需要任何进程句柄
    // 缓冲区和结果数组建一次反复用 每次读只有一次系统调用 不分配托管内存
    internal sealed class CpuBusyCounters : IDisposable
    {
        // 每个逻辑 CPU 一行 空闲 内核 用户 DPC 中断各 8 字节 中断次数 4 字节 对齐后 48 字节
        internal const int RowSize = 48;

        [DllImport("ntdll.dll")]
        private static extern int NtQuerySystemInformation(int infoClass, IntPtr buffer, int length, out int returned);

        private IntPtr buffer;

        private readonly int capacity;

        internal readonly long[] Idle;

        internal readonly long[] Total;

        internal int Count { get; private set; }

#if PAVISE_SELFTEST
        internal static Func<long[], long[], int> ReadForTest;
#endif

        internal CpuBusyCounters()
        {
            capacity = Math.Max(1, Math.Min(64, Environment.ProcessorCount));
            Idle = new long[capacity];
            Total = new long[capacity];
            buffer = Marshal.AllocHGlobal(RowSize * capacity);
        }

        // 内核时间里已含空闲时间 总时间取内核加用户
        internal bool Read()
        {
            Count = 0;
#if PAVISE_SELFTEST
            if (ReadForTest != null)
            {
                Count = Math.Max(0, Math.Min(capacity, ReadForTest(Idle, Total)));
                return Count > 0;
            }
#endif
            if (buffer == IntPtr.Zero) return false;
            int returned;
            if (NtQuerySystemInformation(8, buffer, RowSize * capacity, out returned) != 0) return false;
            int count = Math.Min(capacity, returned / RowSize);
            DecodeRows(buffer, count, Idle, Total);
            Count = count;
            return count > 0;
        }

        // 每行按系统结构取空闲 内核 用户三项 内核时间已含空闲时间 总时间 = 内核 + 用户
        internal static void DecodeRows(IntPtr rows, int count, long[] idle, long[] total)
        {
            for (int i = 0; i < count; i++)
            {
                long row = (long)rows + (long)i * RowSize;
                idle[i] = Marshal.ReadInt64((IntPtr)row);
                total[i] = Marshal.ReadInt64((IntPtr)(row + 8)) + Marshal.ReadInt64((IntPtr)(row + 16));
            }
        }

        public void Dispose()
        {
            IntPtr owned = buffer;
            buffer = IntPtr.Zero;
            if (owned != IntPtr.Zero) Marshal.FreeHGlobal(owned);
        }

        ~CpuBusyCounters()
        {
            Dispose();
        }
    }
}
