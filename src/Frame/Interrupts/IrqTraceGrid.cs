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

        internal static int Count()
        {
            uint count = GetActiveProcessorCount(ushort.MaxValue);
            if (count == 0 || count > 4096) throw new InvalidOperationException("GetActiveProcessorCount");
            return (int)count;
        }
    }
}
