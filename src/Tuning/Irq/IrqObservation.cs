using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;

namespace PaviseApp
{
    internal sealed class IrqEvidence
    {
        internal IrqEndpoint Endpoint;
        internal IrqCounts[] Cores;
        internal readonly List<string> Handlers = new List<string>();
        internal readonly List<int> Vectors = new List<int>();
        internal ulong Seen;
        internal bool DpcLinked;
        internal string Limitation;
        internal IrqCounts Totals { get { return IrqCounts.Sum(Cores); } }
    }

    internal sealed class IrqObservation
    {
        internal const int MinimumIsr = 100;
        internal readonly List<IrqEvidence> Results = new List<IrqEvidence>();
        internal IrqTraceGrid Grid;
        internal InterruptAttributionResult Trace;
        internal IrqInventory Inventory;
        internal long From, Until;
        internal double?[] Load;
        internal bool FromBenchmark;
        internal string Boot;
        internal DateTime FinishedUtc;
        internal string Problem;
        internal double Seconds { get { return (Until - From) / (double)Stopwatch.Frequency; } }
        internal bool Complete { get { return Trace != null && Trace.Ok && string.IsNullOrEmpty(Problem); } }

#if PAVISE_IRQ_CHECKS
        internal static Action<IrqObservation, int, Func<bool>> WindowForChecks;
#endif

        internal static IrqObservation Capture(int seconds, Func<bool> cancel,
            Action waitForWindow = null, Func<bool> workloadExited = null)
        {
            if (seconds < 3 || seconds > 30) throw new ArgumentOutOfRangeException("seconds");
            var report = new IrqObservation { Boot = BootSessionIdentity.Read() };
            int count = IrqProcessorTimes.Count();
            var before = IrqInventory.Read();
            report.Grid = new IrqTraceGrid(count);
            if (waitForWindow != null) waitForWindow();
            Func<bool> interrupted = cancel;
            if (workloadExited != null) interrupted = () => cancel() || workloadExited();
            if (interrupted()) throw new OperationCanceledException();
#if PAVISE_IRQ_CHECKS
            if (WindowForChecks != null) WindowForChecks(report, seconds, interrupted);
            else
#endif
                report.CaptureWindow(seconds, interrupted);

            // 采样结束后排空 ETW 可能晚于子进程正常退出。此时只响应外部取消，
            // 由 IrqBench 根据退出状态、首尾帧时间和采样时间核验有效性。
            if (cancel()) throw new OperationCanceledException();
            report.Inventory = IrqInventory.Read();
            report.FinishedUtc = DateTime.UtcNow;
            report.Problem = report.Trace.Error;
            if (string.IsNullOrEmpty(report.Problem) && Array.Exists(report.Load, v => !v.HasValue))
                report.Problem = Lang.Text("部分逻辑核的负载不可用", "Some CPU counters are unavailable");
            if (count != IrqProcessorTimes.Count() || report.Seconds > seconds + 1 || report.Boot != BootSessionIdentity.Read())
                report.Problem = Lang.Text("观测窗口或处理器拓扑发生变化", "Capture window or CPU topology changed");
            report.Attach(before);
            return report;
        }

        private void CaptureWindow(int seconds, Func<bool> cancel)
        {
            var grid = Grid;
            int count = grid.Total.Length;
            long[] initial, final, midpoint = null;
            long midpointQpc = 0;
            using (var probe = new InterruptAttribution(grid))
            {
                if (!probe.Start(cancel)) throw new InvalidOperationException(InterruptAttribution.StartFailureText(probe));
                // The warm-up is outside both the ETW and the CPU measurement windows.
                if (seconds <= 5) IrqProcessorTimes.PrepareShortCapture(count, cancel);
                initial = IrqProcessorTimes.Read(count);
                From = Stopwatch.GetTimestamp();
                grid.Begin(From);
                long deadline = From + seconds * Stopwatch.Frequency;
                while (Stopwatch.GetTimestamp() < deadline && !grid.Overflow)
                {
                    if (cancel()) throw new OperationCanceledException();
                    if (midpointQpc == 0 && Stopwatch.GetTimestamp() - From >= seconds * Stopwatch.Frequency / 2)
                    {
                        midpoint = IrqProcessorTimes.Read(count);
                        midpointQpc = Stopwatch.GetTimestamp() - From;
                    }
                    long left = deadline - Stopwatch.GetTimestamp();
                    if (left > 0) Thread.Sleep((int)Math.Max(1, Math.Min(250, left * 1000 / Stopwatch.Frequency)));
                }
                // A scheduling tick can straddle the requested endpoint. Keep the same
                // ETW window open briefly and validate fresh counter pairs against it.
                for (int attempt = 0; ; attempt++)
                {
                    if (cancel()) throw new OperationCanceledException();
                    final = IrqProcessorTimes.Read(count);
                    Until = Stopwatch.GetTimestamp();
                    Load = IrqProcessorTimes.Load(count, initial, final, Until - From, midpoint, midpointQpc);
                    if (attempt >= 5 || grid.Overflow || final == null || initial == null ||
                        Until >= deadline + Stopwatch.Frequency / 4 || !Array.Exists(Load, v => !v.HasValue)) break;
                    Thread.Sleep(39);
                }
                grid.End(Until);
                Trace = probe.Stop();
            }
        }

        internal void Attach(IrqInventory before)
        {
            foreach (var endpoint in Inventory.Devices)
            {
                var item = new IrqEvidence { Endpoint = endpoint, Cores = new IrqCounts[Grid.Total.Length] };
                Results.Add(item);
                IrqEndpoint previous = before.Find(endpoint.Id);
                if (!endpoint.Same(previous))
                {
                    item.Limitation = Lang.Text("实例或配置变化，无法归属", "Device identity or configuration changed");
                    continue;
                }
                IrqCounts[] byImage;
                if (previous.UniqueService && endpoint.UniqueService && Grid.Drivers.TryGetValue(endpoint.Image, out byImage))
                {
                    for (int i = 0; i < byImage.Length; i++)
                    {
                        if (byImage[i].Dpc != 0) item.DpcLinked = true;
                        item.Cores[i].Dpc = byImage[i].Dpc;
                        item.Cores[i].DpcTicks = byImage[i].DpcTicks;
                        item.Cores[i].MaxDpcTicks = byImage[i].MaxDpcTicks;
                        item.Cores[i].LongDpc = byImage[i].LongDpc;
                    }
                }
                if (!before.Map.Known || !Inventory.Map.Known)
                {
                    item.Limitation = Lang.Text("没有可靠的设备中断资源表", "Interrupt resource map unavailable");
                    continue;
                }
                foreach (var pair in Grid.Vectors)
                {
                    string handler = pair.Value.Handler;
                    if (string.IsNullOrEmpty(handler) || before.Map.Owner(pair.Key) != endpoint.Pdo ||
                        Inventory.Map.Owner(pair.Key) != endpoint.Pdo) continue;
                    int cpu = pair.Key >> 16, vector = pair.Key & 65535;
                    item.Cores[cpu].Merge(pair.Value.Counts);
                    item.Seen |= 1UL << cpu;
                    if (!item.Handlers.Contains(handler)) item.Handlers.Add(handler);
                    if (!item.Vectors.Contains(vector)) item.Vectors.Add(vector);
                }
                if (item.Seen == 0) item.Limitation = Lang.Text("无独占向量命中，可能共享或未触发", "No unique ISR hit, shared or inactive");
                else if (!item.DpcLinked) item.Limitation = Lang.Text("DPC 无法唯一关联", "DPC link unavailable");
            }
            Results.Sort((a,b) => b.Totals.Isr.CompareTo(a.Totals.Isr));
        }

        internal IrqEvidence Evidence(IrqEndpoint endpoint)
        {
            return endpoint == null ? null : Results.Find(r => r.Endpoint.Same(endpoint));
        }

        // A quiet physical core in this benchmark only. Never infer a specific game's affinity.
        internal int Suggest(IrqEvidence evidence)
        {
            if (!Complete || !FromBenchmark || Load == null || Load.Length != Environment.ProcessorCount ||
                Load.Length > 64 || Seconds < 8 || Grid.BadTimes > 0 || evidence == null ||
                evidence.Totals.Isr < MinimumIsr || !IrqPolicy.CanAssign(evidence.Endpoint) ||
                evidence.Endpoint.Device.IsPinned || Array.Exists(Load, v => !v.HasValue)) return -1;
            ulong eligible = CpuTopology.AllMask;
            if (CpuTopology.Hybrid) eligible &= CpuTopology.PerfMask;
            double best = 65;
            int choice = -1;
            foreach (ulong core in CpuTopology.PhysicalCoreMasks())
            {
                if ((core & eligible) == 0 || (core & 1) != 0) continue;
                double peak = 0;
                for (int i = 0; i < Load.Length; i++)
                    if ((core & (1UL << i)) != 0) peak = Math.Max(peak, Load[i].Value);
                if (peak >= 65) continue;
                for (int i = 0; i < Load.Length; i++)
                {
                    if ((core & eligible & (1UL << i)) == 0) continue;
                    var irq = Grid.Total[i];
                    double score = peak * 0.6 + Load[i].Value * 0.4 +
                        100.0 * (irq.IsrTicks + irq.DpcTicks) / (Until - From);
                    if (score < best) { best = score; choice = i; }
                }
            }
            return choice;
        }

        // null is deliberately distinct from an observed out-of-mask ISR.
        internal bool? Placement(IrqEndpoint endpoint, ulong target)
        {
            var evidence = Evidence(endpoint);
            if (!Complete || target == 0 || evidence == null || evidence.Totals.Isr < MinimumIsr || evidence.Seen == 0 ||
                !endpoint.Exclusive || endpoint.Lines != 1 || endpoint.Assigned == 0) return null;
            return ((evidence.Seen | endpoint.Assigned) & ~target) == 0;
        }

        internal string Verify(IrqEndpoint endpoint, IrqBackup backup)
        {
            if (backup == null) return "";
            if (!backup.Matches(endpoint)) return Lang.Text("配置或驱动变化，需复核", "Configuration or driver changed");
            var reboot = BootSessionIdentity.Compare(backup.Boot, Boot);
            if (reboot == IrqRebootState.Unknown) return Lang.Text("启动标识未知", "Unknown boot identity");
            if (reboot == IrqRebootState.AwaitingReboot) return Lang.Text("已写入，等待重启", "Written, restart pending");
            bool? placement = Placement(endpoint, backup.Target);
            if (!placement.HasValue || Boot != BootSessionIdentity.Read())
                return Lang.Text("重启后 ISR 证据不足", "Insufficient post-reboot ISR evidence");
            if (!IrqPolicyValues.Pin(backup.Target).Same(IrqPolicy.Store.Read(endpoint.Id)))
                return Lang.Text("配置已由外部更改", "External configuration change");
            return !placement.Value
                ? Lang.Text("落点不符，建议恢复", "Outside target, restore recommended")
                : Lang.Text("重启后 ISR 落点已核验", "Post-reboot ISR placement verified");
        }
    }
}
