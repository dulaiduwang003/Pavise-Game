using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

namespace PaviseApp
{
    internal struct IrqCounts
    {
        internal long Isr, Dpc, IsrTicks, DpcTicks, MaxDpcTicks, LongDpc;
        private static readonly long HalfMillisecond = (Stopwatch.Frequency + 1999) / 2000;

        internal void Add(bool isr, long ticks)
        {
            if (isr) { Isr++; IsrTicks += ticks; }
            else
            {
                Dpc++;
                DpcTicks += ticks;
                if (ticks > MaxDpcTicks) MaxDpcTicks = ticks;
                if (ticks >= HalfMillisecond) LongDpc++;
            }
        }

        internal void Merge(IrqCounts other)
        {
            Isr += other.Isr;
            Dpc += other.Dpc;
            IsrTicks += other.IsrTicks;
            DpcTicks += other.DpcTicks;
            MaxDpcTicks = Math.Max(MaxDpcTicks, other.MaxDpcTicks);
            LongDpc += other.LongDpc;
        }

        internal static IrqCounts Sum(IrqCounts[] cells)
        {
            var result = new IrqCounts();
            if (cells != null) foreach (var cell in cells) result.Merge(cell);
            return result;
        }

        internal static double Milliseconds(long ticks) { return ticks * 1000.0 / Stopwatch.Frequency; }
    }

    // The consumer is the only writer. No parsing of strings, locks or per-event allocations.
    internal sealed class IrqTraceGrid
    {
        internal const string Unknown = "<unmapped>";
        internal readonly IrqCounts[] Total;
        internal readonly Dictionary<string, IrqCounts[]> Drivers =
            new Dictionary<string, IrqCounts[]>(StringComparer.OrdinalIgnoreCase);
        internal long Invalid, BadTimes;
        internal string ModuleError;
        internal volatile bool Overflow;
        private int routines;
        private long from = long.MaxValue, until = long.MaxValue;
        private int events;
        private long initialCpu = -1, budgetStart;
        internal long ConsumerTime100ns;
        [DllImport("kernel32.dll")]
        private static extern IntPtr GetCurrentThread();
        [DllImport("kernel32.dll")]
        private static extern bool GetThreadTimes(IntPtr thread, out long created, out long exited, out long kernel, out long user);

        internal void CheckBudget()
        {
            long created, exited, kernel, user;
            if (!GetThreadTimes(GetCurrentThread(), out created, out exited, out kernel, out user)) return;
            if (initialCpu < 0)
            {
                initialCpu = kernel + user;
                budgetStart = Stopwatch.GetTimestamp();
                return;
            }
            ConsumerTime100ns = kernel + user - initialCpu;
            double seconds = (Stopwatch.GetTimestamp() - budgetStart) / (double)Stopwatch.Frequency;
            if (seconds >= 2 && (ConsumerTime100ns > seconds * 200000 || events > seconds * 100000))
                Overflow = true;
        }
        internal sealed class VectorHit
        {
            internal ulong Routine;
            internal string Handler;
            internal IrqCounts Counts;
        }
        internal readonly Dictionary<int, VectorHit> Vectors = new Dictionary<int, VectorHit>();

        internal void Vector(int cpu, int vector, ulong routine, long ticks)
        {
            if (cpu >= 64 || vector <= 0 || vector > ushort.MaxValue || cpu < 0 || cpu >= Total.Length) return;
            int key = (cpu << 16) | vector;
            VectorHit hit;
            if (!Vectors.TryGetValue(key, out hit))
            {
                if (Vectors.Count >= 8192) { Overflow = true; return; }
                Vectors.Add(key, hit = new VectorHit { Routine = routine });
            }
            else if (hit.Routine != routine) hit.Routine = 0;
            hit.Counts.Add(true, ticks);
        }

        internal void ResolveVectors(Func<ulong, string> resolve)
        {
            foreach (VectorHit hit in Vectors.Values)
            {
                if (hit.Routine != 0) hit.Handler = resolve(hit.Routine);
            }
        }

        internal IrqTraceGrid(int count) { Total = new IrqCounts[count]; }
        internal void Begin(long start) { Volatile.Write(ref from, start); }
        internal void End(long end) { Volatile.Write(ref until, end); }
        internal bool Accepts(long timestamp)
        {
            return !Overflow && timestamp >= Volatile.Read(ref from) && timestamp < Volatile.Read(ref until);
        }

        internal bool ReserveRoutine()
        {
            // At most 8 MiB of dense per-routine counters on large machines.
            if (++routines > Math.Min(4096, (8388608 / 48) / Total.Length)) Overflow = true;
            return !Overflow;
        }

        internal void Record(IrqCounts[] cells, int cpu, bool isr, long ticks)
        {
            if ((uint)cpu >= (uint)Total.Length) { Invalid++; return; }
            if (ticks < 0) { BadTimes++; ticks = 0; }
            cells[cpu].Add(isr, ticks);
            Total[cpu].Add(isr, ticks);
            if (++events >= 4000000) Overflow = true;
            if ((events & 4095) == 0) CheckBudget();
        }

        internal void Fold(string image, IrqCounts[] cells)
        {
            string name = image ?? Unknown;
            IrqCounts[] combined;
            if (!Drivers.TryGetValue(name, out combined)) Drivers[name] = cells;
            else for (int i = 0; i < cells.Length; i++) combined[i].Merge(cells[i]);
        }

        internal string Error(InterruptAttributionResult result)
        {
            if (result.Incomplete) return Lang.Text("ETW 未完整停止", "Incomplete ETW stop");
            if (result.Lossy) return Lang.Text("ETW 丢失事件或缓冲区", "Lost ETW events or buffers");
            if (Overflow) return Lang.Text("已达到采集预算", "Capture budget exceeded");
            if (Invalid != 0) return Lang.Text("中断事件格式或处理器编号异常", "Invalid event layout or CPU index");
            if (BadTimes != 0) return Lang.Text("部分事件耗时无效", "Invalid event durations");
            if (events == 0) return Lang.Text("未收到中断事件", "No interrupt events received");
            return ModuleError;
        }
    }

    internal static class IrqProcessorTimes
    {
        [DllImport("kernel32.dll")]
        private static extern uint GetActiveProcessorCount(ushort group);
        [DllImport("ntdll.dll")]
        private static extern int NtQuerySystemInformation(int infoClass, [Out] long[] data, int length, out int returned);

        internal static int Count()
        {
            uint count = GetActiveProcessorCount(ushort.MaxValue);
            if (count == 0 || count > 4096) throw new InvalidOperationException("GetActiveProcessorCount");
            return (int)count;
        }

        // SYSTEM_PROCESSOR_PERFORMANCE_INFORMATION, x64. Kernel time includes idle.
        internal static long[] Read(int count)
        {
            var snapshot = new long[count * 6];
            int returned, bytes = snapshot.Length * 8;
            return NtQuerySystemInformation(8, snapshot, bytes, out returned) == 0 && returned == bytes
                ? snapshot : null;
        }

        [DllImport("kernel32.dll")]
        private static extern UIntPtr SetThreadAffinityMask(IntPtr thread, UIntPtr mask);

        // A parked CPU can report idle ticks from before a short capture in its
        // first interval. Let a disposable thread run once on each allowed CPU
        // before the baseline. Never move the caller or any application thread.
        internal static void PrepareShortCapture(int count, Func<bool> cancel)
        {
            if (cancel()) throw new OperationCanceledException();
            if (count < 2 || count > 64 || IntPtr.Size != 8 || CpuTopology.MultiGroup) return;
            long deadline = Stopwatch.GetTimestamp() + Stopwatch.Frequency / 20;
            var worker = new Thread(() =>
            {
                IntPtr current = new IntPtr(-2);
                UIntPtr original = UIntPtr.Zero;
                try
                {
                    for (int cpu = 0; cpu < count && Stopwatch.GetTimestamp() < deadline; cpu++)
                    {
                        UIntPtr prior = SetThreadAffinityMask(current, new UIntPtr(1UL << cpu));
                        if (original == UIntPtr.Zero) original = prior;
                    }
                }
                finally
                {
                    if (original != UIntPtr.Zero) SetThreadAffinityMask(current, original);
                }
            }) { IsBackground = true, Name = "Pavise.IRQ.SampleStart" };
            worker.Start();
            worker.Join();
            if (cancel()) throw new OperationCanceledException();
        }

        internal static double?[] Load(int count, long[] start, long[] stop, long elapsedQpc,
            long[] midpoint = null, long midpointQpc = 0)
        {
            var load = new double?[count];
            if (elapsedQpc <= 0 || start == null || stop == null || start.Length != count * 6 || stop.Length != start.Length) return load;
            // Windows % Processor Time measures non-idle time against the same
            // elapsed wall time on each CPU. Per-CPU scheduler tick totals can drift
            // in opposite directions even on sibling threads in a short window.
            double wall = elapsedQpc * 10000000.0 / Stopwatch.Frequency;
            const long tick = 156250; // 15.625 ms in 100 ns units
            for (int i = 0; i < count; i++)
            {
                int j = i * 6;
                long idle = stop[j] - start[j], kernel = stop[j+1] - start[j+1], user = stop[j+2] - start[j+2];
                long total = kernel + user;
                if (idle < 0 || kernel < idle || user < 0 || Math.Abs(total - wall) > wall * 0.10) continue;
                // Only an advancing clock can push idle beyond the wall interval.
                // When tick accounting lags, retain the wall denominator used by
                // % Processor Time. A short kernel+user interval is not proof of 0%.
                if (total - wall > tick && midpoint != null && midpoint.Length == start.Length &&
                    midpointQpc > 0 && midpointQpc < elapsedQpc &&
                    ValidInterval(start, midpoint, j, midpointQpc) &&
                    ValidInterval(midpoint, stop, j, elapsedQpc - midpointQpc))
                    load[i] = 100.0 * (total - idle) / total;
                else if (idle <= wall + tick)
                    load[i] = Math.Max(0, 100.0 * (wall - idle) / wall);
                // An idle vCPU can lead its peers by exactly two ticks. If that
                // crosses the two-tick wall limit, require a valid peer within
                // one tick of wall time and no user or non-idle kernel ticks.
                else if (total == idle && (idle <= wall + 2 * tick ||
                    (idle <= wall + 3 * tick && SharesInterval(start, stop, j, idle - 2 * tick))))
                    load[i] = 0;
                // Several vCPUs can advance by the same two ticks plus a partial
                // tick at a window boundary. If another valid CPU confirms that
                // interval, use actual busy ticks instead of erasing a short burst.
                else if (total <= wall + 3 * tick && SharesInterval(start, stop, j, total))
                    load[i] = 100.0 * (total - idle) / total;
            }
            return load;
        }

        private static bool ValidInterval(long[] a, long[] b, int j, long elapsedQpc)
        {
            long idle = b[j] - a[j], kernel = b[j + 1] - a[j + 1], user = b[j + 2] - a[j + 2];
            double elapsed = elapsedQpc * 10000000.0 / Stopwatch.Frequency;
            return idle >= 0 && kernel >= idle && user >= 0 && elapsed >= 10000000 &&
                Math.Abs(kernel + user - elapsed) <= elapsed * 0.15;
        }

        private static bool SharesInterval(long[] start, long[] stop, int offset, long total)
        {
            for (int j = 0; j < start.Length; j += 6)
            {
                if (j == offset) continue;
                long idle = stop[j] - start[j], kernel = stop[j+1] - start[j+1], user = stop[j+2] - start[j+2];
                if (idle >= 0 && kernel >= idle && user >= 0 && kernel + user == total) return true;
            }
            return false;
        }
    }
}
