using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace PaviseApp
{
    // 只在补采已经找到稳定主逻辑线程时，复用已排空的原生记录。
    // 唤醒次数仅筛选候选。实际提优要求同一条等待链多次以成功提交收尾。
    internal sealed class FrameDependencyChain
    {
        private const int MaximumRecords = 131072;
        private const int DelayMicroseconds = 150;
        private const int MinimumReturns = 12;
        private enum Step { Idle, Queued, Running, LogicReady, LogicRunning, PresenterReady, PresenterRunning, Submitting }

        private readonly int presenter, logic, producer;
        private readonly long half, frequency;
        private readonly int[] frames = new int[2], delayed = new int[2];
        private readonly int[] millisecondWaits = new int[2];
        private readonly long[] blocked = new long[2];
        private long presenterWait, logicWait, producerWait, queued, delay, last, resumed;
        private Step step;
        private bool invalid, submitting;
        private ulong stream;
        private ulong dispatchCpu, delayedCpus;
        private bool unknownCpu;
        private int streamKind;
        private int peer, peerCpu = -1, dispatchedAfter, samePeer, firstMatches, secondMatches;
        private long peerReady, peerStart;

        internal FrameDependencyChain(int presenter, int logic, int producer, long half, long frequency)
        {
            this.presenter = presenter;
            this.logic = logic;
            this.producer = producer;
            this.half = half;
            this.frequency = frequency;
        }

        internal static int Candidate(Dictionary<long, int> edges, int presenter, int logic)
        {
            // 提交线程分发给主逻辑的工作不属于上游返回，排除这条回边。
            int best = 0, peak = 0;
            long total = 0;
            foreach (var edge in edges)
            {
                int sender = (int)edge.Key;
                if ((int)(edge.Key >> 32) != logic || sender <= 0 || sender == presenter || sender == logic) continue;
                total += edge.Value;
                if (edge.Value > peak) { peak = edge.Value; best = sender; }
            }
            return peak >= MinimumReturns && peak * 4L >= total * 3L ? best : 0;
        }

        // 两个线程轮流完成同一类工作时，单条返回边可能只有一半。候选只供完整等待链复核。
        internal static bool Alternating(Dictionary<long, int> edges, int presenter, int logic, out int a, out int b)
        {
            int high = 0, low = 0;
            long total = 0;
            a = b = 0;
            foreach (var edge in edges)
            {
                int sender = (int)edge.Key;
                if ((int)(edge.Key >> 32) != logic || sender <= 0 || sender == presenter || sender == logic) continue;
                total += edge.Value;
                if (edge.Value > high)
                { low = high; b = a; high = edge.Value; a = sender; }
                else if (edge.Value > low)
                { low = edge.Value; b = sender; }
            }
            if (low < MinimumReturns || low * 4L < total || high * 4L >= total * 3L
                || (high + (long)low) * 10 < total * 9) return false;
            if (a > b) { int t = a; a = b; b = t; }
            return true;
        }

        internal static void Inspect(FrameCoordinationSampler.Evidence evidence, FrameCoordinationSample sample)
        {
            if (sample.WorkerTid <= 0 || sample.WorkerTid == sample.PresentTid || sample.LayoutObservation || sample.LossTolerated
                || sample.LostEvents != 0 || sample.SkippedReplayRecords != 0 || sample.UsedDxgKrnlPresent
                || evidence.NativeCapture == null || evidence.Edges == null
                || evidence.Presents[0].Count != 1 || evidence.Presents[1].Count != 1
                || evidence.Edges[0].Count + evidence.Edges[1].Count > 8192) return;
            long start = Stopwatch.GetTimestamp();
            int candidate = Candidate(evidence.Edges[0], sample.PresentTid, sample.WorkerTid);
            int other = 0;
            if (candidate == 0)
            {
                int a, b;
                if (!Alternating(evidence.Edges[0], sample.PresentTid, sample.WorkerTid, out candidate, out other)
                    || !Alternating(evidence.Edges[1], sample.PresentTid, sample.WorkerTid, out a, out b)
                    || candidate != a || other != b || !sample.Threads.ContainsKey(other)) return;
            }
            else if (candidate != Candidate(evidence.Edges[1], sample.PresentTid, sample.WorkerTid)) return;
            if (!sample.Threads.ContainsKey(candidate)) return;
            var chain = new FrameDependencyChain(sample.PresentTid, sample.WorkerTid, candidate, evidence.Half, Stopwatch.Frequency);
            var second = other == 0 ? null : new FrameDependencyChain(sample.PresentTid, sample.WorkerTid, other, evidence.Half, Stopwatch.Frequency);
            int records = 0;
            NativeEtw.Stats stats;
            // 只读现有缓冲，不延长 ETW 窗口。超出附加工作预算时原来两条线程的判定仍然有效。
            bool read = evidence.NativeCapture.Read(out stats, delegate(ref NativeEtw.Record item, ref NativeEtw.PresentRecord present)
            {
                if ((++records & 1023) == 0 && Stopwatch.GetTimestamp() - start > Stopwatch.Frequency / 100)
                    return false;
                chain.Observe(ref item, ref present);
                if (second != null) second.Observe(ref item, ref present);
                return !chain.invalid && (second == null || !second.invalid);
            }, MaximumRecords);
            if (!read || stats.Fault != NativeEtw.FaultNone || records <= 0 || records != stats.Records
                || Stopwatch.GetTimestamp() - start > Stopwatch.Frequency / 100) return;
            int first = evidence.Presents[0][sample.PresentTid], last = evidence.Presents[1][sample.PresentTid];
            if (second != null && (!second.HasSubmissions(first, last) || !second.FrequentWaits(first, last))) return;
            chain.Publish(sample, first, last, second == null);
            if (second == null && sample.DependencyTid == candidate)
            {
                int peer = chain.IndependentPeer(evidence.Edges[0], evidence.Edges[1]);
                if (peer > 0 && sample.Threads.ContainsKey(peer) && Stopwatch.GetTimestamp() - start <= Stopwatch.Frequency / 100)
                    sample.DependencyPeerTid = peer;
            }
            if (second != null && sample.DependencyTid == candidate)
            {
                sample.SecondDependencyTid = other;
                sample.SecondDependencyFrames = second.delayed[0] + second.delayed[1];
                sample.SecondDependencyProcessors = second.unknownCpu ? 0 : second.delayedCpus;
            }
        }

        private bool Relevant(int tid) { return tid == presenter || tid == logic || tid == producer; }

        // 只承认主逻辑刚分派的另一条任务。它须在同一 CPU 上从上游就绪前一直运行，
        // 直至主动进入等待、直接切换到上游。中途换人或被抢占均不能证明它占满了等待段。
        private void ObservePeer(ref NativeEtw.Record item)
        {
            if (item.A == producer)
            {
                dispatchedAfter = step == Step.Queued && peerCpu == item.Cpu && peer == item.B && item.State == 5
                    && peerReady <= peerStart && peerStart <= queued && queued - peerReady <= frequency / 400
                    ? peer : 0;
            }
            if (item.Cpu == peerCpu || item.B == peer)
            {
                // 切出后必须重新看到主逻辑分派，不能用之前的唤醒为下一次调度作证。
                peerCpu = -1;
                peer = 0;
                return;
            }
            if (item.A == peer && peer > 0 && item.Cpu < 64 && item.Time >= peerReady)
            {
                peerCpu = item.Cpu;
                peerStart = item.Time;
            }
        }

        // 两段各至少一半、合计至少三分之二的长等待须由同一线程解释。只要它反向唤醒过游戏线程，
        // 或者也接受其他线程分派，就不能把它视作可让行的独立工作。
        internal int IndependentPeer(Dictionary<long, int> first, Dictionary<long, int> second)
        {
            if (samePeer <= 0 || invalid || unknownCpu || firstMatches < 5 || secondMatches < 5
                || firstMatches * 2 < millisecondWaits[0] || secondMatches * 2 < millisecondWaits[1]
                || (firstMatches + secondMatches) * 3 < (millisecondWaits[0] + millisecondWaits[1]) * 2)
                return 0;
            return Independent(first, firstMatches, frames[0]) && Independent(second, secondMatches, frames[1]) ? samePeer : 0;
        }

        private bool Independent(Dictionary<long, int> edges, int matches, int submissions)
        {
            int sent;
            // 仅处理间歇性任务。逐帧工作或经常承担其他分派的线程可能参与流水线，不能降级。
            if (!edges.TryGetValue(((long)samePeer << 32) | (uint)logic, out sent)
                || sent < matches || sent > matches * 2 || sent * 4L > submissions) return false;
            foreach (var edge in edges)
            {
                int sender = (int)edge.Key;
                if (sender == samePeer || ((int)(edge.Key >> 32) == samePeer && sender != logic)) return false;
            }
            return true;
        }

        internal void Observe(ref NativeEtw.Record item, ref NativeEtw.PresentRecord present)
        {
            switch (item.Kind)
            {
                case NativeEtw.KindSwitch:
                    if (peer > 0) ObservePeer(ref item);
                    if (!Relevant(item.A) && !Relevant(item.B)) return;
                    break;
                case NativeEtw.KindReady:
                    if (!Relevant(item.A))
                    {
                        if (item.B == logic || item.A == peer)
                        {
                            peer = item.B == logic && item.State == 0 ? item.A : 0;
                            peerReady = item.Time;
                            peerCpu = -1;
                        }
                        return;
                    }
                    break;
                case NativeEtw.KindPresent:
                    if (present.IsDxgi != 0 && present.Id == 55) return;
                    break;
                case NativeEtw.KindDxgKrnlPresent: return;
                default: invalid = true; return;
            }
            if (item.Time < last) { invalid = true; return; }
            last = item.Time;
            if (step != Step.Idle && (last - queued > frequency / 30 || (queued < half && last >= half))) step = Step.Idle;
            if (item.Kind == NativeEtw.KindSwitch) Switch(item.A, item.B, item.State, item.Cpu);
            else if (item.Kind == NativeEtw.KindReady) Ready(item.A, item.B, item.State);
            else Present(ref present);
        }

        private void Switch(int incoming, int outgoing, int state, int cpu)
        {
            // 只计算主逻辑和提交线程已同时阻塞，上游就绪后尚未首次得到 CPU 的交集。
            long wait = state == 5 ? last : 0;
            if (outgoing == presenter)
            {
                presenterWait = wait;
                if (wait > 0 && step == Step.PresenterRunning) step = Step.Idle;
            }
            if (outgoing == logic)
            {
                logicWait = wait;
                if (wait > 0 && step == Step.LogicRunning) step = Step.Idle;
            }
            if (outgoing == producer)
            {
                producerWait = wait;
                if (wait > 0 && step == Step.Running) step = Step.Idle;
            }
            if (incoming == producer)
            {
                producerWait = 0;
                if (step == Step.Queued)
                {
                    if (presenterWait <= 0 || logicWait < queued) { step = Step.Idle; return; }
                    dispatchCpu = cpu < 64 ? 1UL << cpu : 0;
                    delay = last - Math.Max(presenterWait, logicWait);
                    step = Step.Running;
                }
            }
            if (incoming == logic)
            {
                logicWait = 0;
                if (step == Step.LogicReady) step = Step.LogicRunning;
                else if (step == Step.Running) step = Step.Idle;
            }
            if (incoming == presenter)
            {
                presenterWait = 0;
                if (step == Step.PresenterReady) { step = Step.PresenterRunning; resumed = last; }
                else if (step != Step.PresenterRunning && step != Step.Submitting) step = Step.Idle;
            }
        }

        private void Ready(int target, int sender, int flags)
        {
            // NativeEtw 在产生记录的 CPU 上跟踪当前运行者。中断或换入产生的 Ready 不能充当线程唤醒。
            if (target == producer)
            {
                dispatchedAfter = 0;
                step = flags == 0 && sender == logic && producerWait > 0 && !submitting ? Step.Queued : Step.Idle;
                queued = last;
                producerWait = 0;
            }
            else if (target == logic)
            {
                step = flags == 0 && sender == producer && step == Step.Running && logicWait > 0 ? Step.LogicReady : Step.Idle;
                logicWait = 0;
            }
            else
            {
                step = flags == 0 && sender == logic && step == Step.LogicRunning && presenterWait > 0 ? Step.PresenterReady : Step.Idle;
                presenterWait = 0;
            }
        }

        private void Present(ref NativeEtw.PresentRecord present)
        {
            int start = present.IsDxgi != 0 ? 42 : 1;
            if (present.ThreadId != presenter || present.Version != 0) { invalid = true; return; }
            if (present.Id == start)
            {
                if (submitting || (present.Properties & 2) == 0 || present.StreamStatus != 0 || present.Stream == 0
                    || (start == 42 && ((present.Properties & 1) == 0 || present.FlagsStatus != 0 || (present.FlagsValue & 1) != 0))
                    || (stream != 0 && (stream != present.Stream || streamKind != start))) { invalid = true; return; }
                stream = present.Stream;
                streamKind = start;
                submitting = true;
                step = step == Step.PresenterRunning && last - resumed <= frequency / 250 ? Step.Submitting : Step.Idle;
                return;
            }
            if (submitting && step == Step.Submitting && present.Id == streamKind + 1 && present.UserDataLength >= 4 && present.Result == 0)
            {
                int side = last < half ? 0 : 1;
                frames[side]++;
                // 每次最多计入 1 ms，单次长时间切出不能主导结论。
                if (delay * 1000000L >= frequency * DelayMicroseconds)
                {
                    delayed[side]++;
                    if (delay * 1000 >= frequency)
                    {
                        millisecondWaits[side]++;
                        if (dispatchedAfter > 0)
                        {
                            if (samePeer == 0) samePeer = dispatchedAfter;
                            if (samePeer != dispatchedAfter) samePeer = -1;
                            if (side == 0) firstMatches++; else secondMatches++;
                        }
                    }
                    delayedCpus |= dispatchCpu;
                    if (dispatchCpu == 0) unknownCpu = true;
                    blocked[side] += Math.Min(delay, frequency / 1000);
                }
            }
            submitting = false;
            step = Step.Idle;
        }

        private bool HasSubmissions(int first, int second)
        {
            return !invalid && stream != 0 && first >= 16 && second >= 16;
        }

        private bool FrequentWaits(int first, int second)
        {
            return Enough(0, first) && Enough(1, second);
        }

        // 少数长等待会被 10% 的频率条件漏掉。两半各自要求至少一半提交有完整等待链，
        // 至少 5 帧且至少 3% 的提交同时阻塞满 1 ms。单次尖峰和仅一半繁忙均不采纳。
        private bool RepeatedLongWaits(int side, int presentations)
        {
            return frames[side] >= MinimumReturns && frames[side] * 2 >= presentations
                && millisecondWaits[side] >= 5 && millisecondWaits[side] * 100L >= presentations * 3L;
        }

        internal void Publish(FrameCoordinationSample sample, int first, int second, bool singleProducer = true)
        {
            if (!HasSubmissions(first, second)) return;
            bool frequent = FrequentWaits(first, second);
            if (!frequent && (!singleProducer || !RepeatedLongWaits(0, first) || !RepeatedLongWaits(1, second))) return;
            sample.DependencyLongWaitsOnly = !frequent;
            sample.DependencyTid = producer;
            sample.DependencyFrames = delayed[0] + delayed[1];
            sample.DependencyProcessors = unknownCpu ? 0 : delayedCpus;
        }

        private bool Enough(int side, int presentations)
        {
            // 两半均须覆盖至少 1/4 的提交，至少 10% 的提交因上游排队等待 150 μs 以上。
            return frames[side] >= MinimumReturns && frames[side] * 4 >= presentations && delayed[side] >= 4
                && delayed[side] * 10 >= presentations
                && blocked[side] * 1000 >= 2 * frequency;
        }
    }

    // 上游线程继续工作时也可能已没有竞争。仅跟踪发生过排队的提交中，上游实际得到调度的逻辑核。
    // 复用租约复核节奏，计数只能撤销这次附加提优，不能单独成为新提优的依据。
    internal sealed class FrameDependencyLoad
    {
        private readonly ulong processors;
        private long[] previous;
        private long at;
        private int quiet;

        internal FrameDependencyLoad(ulong processors) { this.processors = processors; }
#if PAVISE_SELFTEST
        internal static Action<ulong, long[], long[], long> Observed;
#endif

        internal bool Eased()
        {
            long[] unused, idle;
            if (processors == 0 || CpuTopology.MultiGroup) return false;
            if (!DpcSampler.ReadPerfRows(out unused, out idle)) idle = null;
            return Observe(idle, (long)(Stopwatch.GetTimestamp() * ((double)TimeSpan.TicksPerSecond / Stopwatch.Frequency)));
        }

        internal bool Observe(long[] idle, long now)
        {
            long elapsed = now - at;
            long[] before = previous;
            at = now;
            previous = idle;
#if PAVISE_SELFTEST
            if (Observed != null) Observed(processors, before, idle, elapsed);
#endif
            if (processors == 0 || before == null || idle == null || idle.Length == 0 || idle.Length > 64
                || idle.Length != before.Length || (idle.Length < 64 && (processors >> idle.Length) != 0)
                || elapsed < TimeSpan.TicksPerSecond * 4 || elapsed > TimeSpan.TicksPerSecond * 10)
            { quiet = 0; return false; }
            for (int cpu = 0; cpu < idle.Length; cpu++)
            {
                if ((processors & (1UL << cpu)) == 0) continue;
                long delta = idle[cpu] - before[cpu];
                if (before[cpu] < 0 || idle[cpu] < before[cpu] || delta > elapsed + TimeSpan.TicksPerSecond / 10
                    || delta < elapsed * 8 / 10)
                { quiet = 0; return false; }
            }
            return ++quiet >= 2;
        }
    }
}
