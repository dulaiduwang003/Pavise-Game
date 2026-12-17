using System.Collections.Generic;
using System.Linq;

namespace PaviseApp
{
    // 每个阶段仅在准入时选核 后续保持目标
    internal static class RenderIsolationPlan
    {
        internal struct ProcessorSample
        {
            internal long[] Idle, Interrupt;
        }

        internal struct ProcessorLoad
        {
            internal ulong Busy, Interrupt;
            internal bool Valid;
        }

        private static int Tier(ulong core, ulong performanceMask, ulong favoredMask, ProcessorLoad load)
        {
            return ((core & performanceMask) != 0 ? 8 : 0)
                | ((core & favoredMask) != 0 ? 4 : 0)
                | ((core & load.Busy) == 0 ? 2 : 0)
                | ((core & load.Interrupt) == 0 ? 1 : 0);
        }

        // allowed 已经是进程实际范围和用户游戏核心范围的交集 并扣掉了其他功能预留的核
        private static ulong[] RankedCores(ulong allowed, ulong[] physicalCores, ulong performanceMask, ulong favoredMask, ProcessorLoad load, out string reason)
        {
            reason = null;
            if (allowed == 0 || physicalCores == null || physicalCores.Length == 0)
            { reason = Logger.Text("进程范围或物理拓扑未知", "process range or physical topology unknown"); return null; }
            ulong union = 0;
            var cores = new List<ulong>(physicalCores.Length);
            foreach (ulong core in physicalCores)
            {
                if (core == 0 || (union & core) != 0) { reason = Logger.Text("物理核心范围为空或重叠", "physical core ranges empty or overlapping"); return null; }
                union |= core;
                if ((core & allowed) != 0) cores.Add(core);
            }
            if ((allowed & ~union) != 0) { reason = Logger.Text("授权范围包含未知物理核心", "granted range includes unknown physical cores"); return null; }
            if (cores.Count == 0) { reason = Logger.Text("授权范围内没有可用物理核", "no usable physical core in the granted range"); return null; }
            return cores
                .OrderByDescending(core => Tier(core, performanceMask, favoredMask, load))
                .ThenBy(core => (core & 1UL) != 0)
                .ThenBy(core => core).ToArray();
        }

        internal static ulong Choose(ulong allowed, ulong[] physicalCores, ulong performanceMask, ulong favoredMask, out string reason)
        {
            ulong[] cores = RankedCores(allowed, physicalCores, performanceMask, favoredMask, default(ProcessorLoad), out reason);
            if (cores == null) return 0;
            ulong usable = cores[0] & allowed;
            var logical = new List<ulong>();
            for (int index = 0; index < 64; index++) if ((usable & (1UL << index)) != 0) logical.Add(1UL << index);
            return logical.OrderByDescending(cpu => favoredMask != 0 && (cpu & favoredMask) != 0)
                .ThenBy(cpu => (cpu & 1UL) != 0).ThenBy(cpu => cpu).First();
        }

        // 可用物理核不足三颗时不固定 否则渲染线程等于占满全部核心
        internal static ulong ChooseDual(ulong allowed, ulong[] physicalCores, ulong performanceMask, ulong favoredMask, out string reason, ulong[] l3Masks = null)
        {
            bool shared;
            return ChooseDualByLoad(allowed, physicalCores, performanceMask, favoredMask, default(ProcessorLoad), l3Masks, out shared, out reason);
        }

        internal static ulong ChooseDualByLoad(ulong allowed, ulong[] physicalCores, ulong performanceMask, ulong favoredMask, ProcessorLoad load, out string reason)
        {
            bool shared;
            return ChooseDualByLoad(allowed, physicalCores, performanceMask, favoredMask, load, null, out shared, out reason);
        }

        internal static ulong ChooseDualByLoad(ulong allowed, ulong[] physicalCores, ulong performanceMask, ulong favoredMask,
            ProcessorLoad load, ulong[] l3Masks, out bool shared, out string reason)
        {
            shared = false;
            ulong[] cores = RankedCores(allowed, physicalCores, performanceMask, favoredMask, load, out reason);
            if (cores == null) return 0;
            if (cores.Length < 3)
            {
                reason = Logger.Text("可用物理核不足三颗，留不出两颗给渲染线程", "fewer than three usable physical cores; two cannot be set aside for the render thread");
                return 0;
            }
            ulong pair = SharedCachePair(cores, physicalCores, performanceMask, favoredMask, load, l3Masks);
            shared = pair != 0;
            return (shared ? pair : (cores[0] | cores[1])) & allowed;
        }

        private static bool ValidCacheDomains(ulong[] physical, ulong[] domains)
        {
            if (domains == null || domains.Length < 2 || domains.Length > physical.Length) return false;
            ulong covered = 0, all = 0;
            foreach (ulong core in physical) all |= core;
            foreach (ulong domain in domains)
            {
                if (domain == 0 || (domain & covered) != 0) return false;
                covered |= domain;
                foreach (ulong core in physical)
                    if ((domain & core) != 0 && (domain & core) != core) return false;
            }
            return covered == all;
        }

        internal static ulong ChooseMainLogic(ulong allowed, ulong render, ulong[] physical, ulong performance,
            ulong favored, ProcessorLoad load, ulong[] domains)
        {
            if (render == 0 || (render & allowed) != render) return 0;
            string reason;
            ulong[] ranked = RankedCores(allowed, physical, performance, favored, load, out reason);
            if (ranked == null || ranked.Count(core => (core & render) != 0) != 2) return 0;
            ulong local = 0;
            if (ValidCacheDomains(physical, domains))
                foreach (ulong domain in domains)
                    if ((domain & render) == render) { local = domain; break; }
            ulong best = 0;
            foreach (ulong core in ranked)
            {
                if ((core & (render | load.Busy)) != 0 || performance != 0 && (core & performance) == 0) continue;
                if (best == 0) best = core;
                if (local == 0 || Tier(core, performance, favored, load) != Tier(best, performance, favored, load)) break;
                if ((core & local) != 0) return core & allowed;
            }
            return best & allowed;
        }

        // 自动双核在混合架构高负载下的另一路径。只给两个已确认的角色分组，
        // 不收窄进程，也不把一颗物理核的两个 SMT 线程当成两颗核。
        internal static ulong ChooseBusyLogicPair(ulong allowed, ulong render, ulong[] physical, ulong performance,
            ProcessorLoad load, ulong[] domains)
        {
            ulong scope;
            return ChooseBusyLogicPair(allowed, render, physical, performance, load, domains, out scope);
        }

        internal static ulong ChooseBusyLogicPair(ulong allowed, ulong render, ulong[] physical, ulong performance,
            ProcessorLoad load, ulong[] domains, out ulong scope)
        {
            scope = 0;
            if (render == 0 || (render & allowed & performance) != render || physical == null) return 0;
            ulong local = performance;
            if (domains != null && domains.Length > 1)
            {
                if (!ValidCacheDomains(physical, domains)) return 0;
                local = 0;
                foreach (ulong domain in domains)
                    if ((domain & render) == render) { local = domain & performance; break; }
                if (local == 0) return 0;
            }
            ulong covered = 0, first = 0, second = 0;
            int rendering = 0, busy = 0, count = 0;
            foreach (ulong core in physical)
            {
                if (core == 0 || (core & covered) != 0) return 0;
                covered |= core;
                if ((core & render) != 0 && (core & render) != core) return 0;
                if ((core & local & allowed) != core) continue;
                count++;
                if ((core & load.Busy) != 0) busy++;
                if ((core & render) != 0) { rendering++; continue; }
                // 同档时从高编号端选，给系统和通常较忙的 CPU 0 留出空间。
                if (BetterLogicCore(core, first, load)) { second = first; first = core; }
                else if (BetterLogicCore(core, second, load)) second = core;
            }
            // 至少四颗可用性能核，且过半处于繁忙状态。无效采样的 Busy 为零。
            if ((allowed & ~covered) != 0 || rendering != 2 || count < 4 || busy * 2 <= count || second == 0) return 0;
            scope = allowed & local;
            return first | second;
        }

        // 进入要求过半繁忙，少于一半才退出。无效读数不能作为降载证据。
        internal static bool PairLoadEased(ulong scope, ulong[] physical, ProcessorLoad load)
        {
            if (!load.Valid || scope == 0 || physical == null) return false;
            int count = 0, busy = 0;
            foreach (ulong core in physical)
            {
                if (core == 0 || (core & scope) != core) continue;
                count++;
                if ((core & load.Busy) != 0) busy++;
            }
            return count >= 4 && busy * 2 < count;
        }

        private static bool BetterLogicCore(ulong candidate, ulong current, ProcessorLoad load)
        {
            if (current == 0) return true;
            int a = Tier(candidate, 0, 0, load), b = Tier(current, 0, 0, load);
            return a != b ? a > b : candidate > current;
        }

        private static ulong SharedCachePair(ulong[] ranked, ulong[] physical, ulong performance, ulong favored,
            ProcessorLoad load, ulong[] domains)
        {
            if (!ValidCacheDomains(physical, domains)) return 0;
            int first = Tier(ranked[0], performance, favored, load);
            int second = Tier(ranked[1], performance, favored, load);
            ulong withCpuZero = 0;
            for (int i = 0; i < ranked.Length - 1 && Tier(ranked[i], performance, favored, load) == first; i++)
            {
                ulong local = 0;
                foreach (ulong domain in domains)
                    if ((domain & ranked[i]) != 0) { local = domain; break; }
                for (int j = i + 1; j < ranked.Length && Tier(ranked[j], performance, favored, load) == second; j++)
                {
                    if ((ranked[j] & local) == 0) continue;
                    ulong pair = ranked[i] | ranked[j];
                    if ((pair & 1UL) == 0) return pair;
                    if (withCpuZero == 0) withCpuZero = pair;
                    break;
                }
            }
            return withCpuZero;
        }

        internal static int DominantSharePercent = 35;
        internal const int SingleCorePercent = 90;
        internal static int LoadWindowSeconds = 10, LoadRetrySeconds = 30;

        private const int InterruptBusyPercent = 1;
        internal const int PairReviewSeconds = 4;
        internal static ProcessorLoad MeasureProcessors(ProcessorSample start, ProcessorSample end, long elapsed, ulong all,
            bool pairReview = false)
        {
            int count = start.Idle == null ? 0 : start.Idle.Length;
            if (count == 0 || count > 64 || end.Idle == null || end.Idle.Length != count
                || all != (count == 64 ? ulong.MaxValue : (1UL << count) - 1)
                || elapsed < System.TimeSpan.FromSeconds(pairReview ? PairReviewSeconds : LoadWindowSeconds).Ticks
                || elapsed > System.TimeSpan.FromSeconds(LoadWindowSeconds * 4).Ticks) return default(ProcessorLoad);
            bool validInterrupt = start.Interrupt != null && end.Interrupt != null
                && start.Interrupt.Length == count && end.Interrupt.Length == count;
            long limit = elapsed + System.TimeSpan.TicksPerSecond / 10;
            var load = new ProcessorLoad();
            for (int i = 0; i < count; i++)
            {
                if (start.Idle[i] < 0 || end.Idle[i] < start.Idle[i]) return default(ProcessorLoad);
                long idle = end.Idle[i] - start.Idle[i];
                if (idle > limit) return default(ProcessorLoad);
                if (idle <= elapsed * 3 / 10) load.Busy |= 1UL << i;
                if (!validInterrupt) continue;
                long before = start.Interrupt[i], after = end.Interrupt[i];
                if (before < 0 || after < before || after - before > limit - idle)
                {
                    validInterrupt = false;
                    load.Interrupt = 0;
                    continue;
                }
                if ((after - before) * 100 >= elapsed * InterruptBusyPercent) load.Interrupt |= 1UL << i;
            }
            load.Valid = true;
            return load;
        }

        // 返回 1 够重可以固定 0 不够重 -1 这段时间不能用来判断（窗口太短 太长 或游戏几乎没在跑）
        internal static int JudgeLoad(long elapsed, long threadCpu, long processCpu, out int sharePercent)
        {
            int corePercent;
            return JudgeLoad(elapsed, threadCpu, processCpu, out sharePercent, out corePercent);
        }

        internal static int JudgeLoad(long elapsed, long threadCpu, long processCpu, out int sharePercent, out int corePercent)
        {
            sharePercent = corePercent = 0;
            long window = System.TimeSpan.FromSeconds(LoadWindowSeconds).Ticks;
            if (elapsed <= 0 || elapsed < window || elapsed > window * 4 || threadCpu < 0 || processCpu < threadCpu
                || threadCpu > elapsed + System.TimeSpan.TicksPerSecond / 10 || processCpu < (elapsed + 4) / 5) return -1;
            sharePercent = (int)(threadCpu * 100 / processCpu);
            corePercent = (int)System.Math.Min(100L, threadCpu * 100 / elapsed);
            return sharePercent >= DominantSharePercent || corePercent >= SingleCorePercent ? 1 : 0;
        }

        // 清核后须至少剩两颗物理核 容量不足时仅保留固定与提优
        internal static bool LeavesRoomForOthers(ulong allowed, ulong[] physicalCores, ulong reservedCores)
        {
            if (allowed == 0 || physicalCores == null) return false;
            return physicalCores.Count(core => (core & reservedCores) == 0 && (core & allowed) != 0) >= 2;
        }
    }
}
