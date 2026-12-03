using System.Collections.Generic;
using System.Linq;

namespace PaviseApp
{
    // 每个阶段仅在准入时选核 后续保持目标
    internal static class RenderIsolationPlan
    {
        // allowed 已经是进程实际范围和用户游戏核心范围的交集 并扣掉了其他功能预留的核
        // 返回一个逻辑 CPU 位 返回 0 时 reason 说明不固定的原因
        internal static ulong Choose(ulong allowed, ulong[] physicalCores, ulong performanceMask, ulong favoredMask, out string reason)
        {
            reason = null;
            if (allowed == 0 || physicalCores == null || physicalCores.Length == 0)
            { reason = Logger.Text("进程范围或物理拓扑未知", "process range or physical topology unknown"); return 0; }
            ulong union = 0;
            var cores = new List<ulong>();
            foreach (ulong core in physicalCores)
            {
                if (core == 0 || (union & core) != 0) { reason = Logger.Text("物理核心范围为空或重叠", "physical core ranges empty or overlapping"); return 0; }
                union |= core;
                if ((core & allowed) != 0) cores.Add(core);
            }
            if ((allowed & ~union) != 0) { reason = Logger.Text("授权范围包含未知物理核心", "granted range includes unknown physical cores"); return 0; }
            if (cores.Count == 0) { reason = Logger.Text("授权范围内没有可用物理核", "no usable physical core in the granted range"); return 0; }
            // 优先性能核和系统首选核 同等条件避开 CPU 0 再按编号选核
            ulong chosen = cores
                .OrderByDescending(core => performanceMask != 0 && (core & performanceMask) != 0)
                .ThenByDescending(core => favoredMask != 0 && (core & favoredMask) != 0)
                .ThenBy(core => (core & 1UL) != 0)
                .ThenBy(core => core).First();
            ulong usable = chosen & allowed;
            var logical = new List<ulong>();
            for (int index = 0; index < 64; index++) if ((usable & (1UL << index)) != 0) logical.Add(1UL << index);
            return logical.OrderByDescending(cpu => favoredMask != 0 && (cpu & favoredMask) != 0)
                .ThenBy(cpu => (cpu & 1UL) != 0).ThenBy(cpu => cpu).First();
        }

        // 自动双核 按 Choose 的顺序取前两颗物理核 返回这两颗核在授权范围内的全部逻辑 CPU
        // 可用物理核不足三颗时不固定 否则渲染线程等于占满全部核心
        internal static ulong ChooseDual(ulong allowed, ulong[] physicalCores, ulong performanceMask, ulong favoredMask, out string reason)
        {
            if (Choose(allowed, physicalCores, performanceMask, favoredMask, out reason) == 0) return 0;
            List<ulong> cores = physicalCores.Where(core => (core & allowed) != 0)
                .OrderByDescending(core => performanceMask != 0 && (core & performanceMask) != 0)
                .ThenByDescending(core => favoredMask != 0 && (core & favoredMask) != 0)
                .ThenBy(core => (core & 1UL) != 0)
                .ThenBy(core => core).ToList();
            if (cores.Count < 3)
            {
                reason = Logger.Text("可用物理核不足三颗，留不出两颗给渲染线程", "fewer than three usable physical cores; two cannot be set aside for the render thread");
                return 0;
            }
            return (cores[0] | cores[1]) & allowed;
        }

        // 自动双核不清核时 渲染线程和其他游戏线程共用那两颗核 只有渲染线程是主要负载才值得固定
        // 负载分散在很多线程上的游戏 固定只会让渲染线程在两颗核都忙时排队
        internal static int DominantSharePercent = 35;
        internal static int LoadWindowSeconds = 10, LoadRetrySeconds = 30;

        // 返回 1 够重可以固定 0 不够重 -1 这段时间不能用来判断（窗口太短 太长 或游戏几乎没在跑）
        internal static int JudgeLoad(long elapsed, long threadCpu, long processCpu, out int sharePercent)
        {
            sharePercent = 0;
            long window = System.TimeSpan.FromSeconds(LoadWindowSeconds).Ticks;
            if (elapsed < window || elapsed > window * 4 || threadCpu < 0 || processCpu < threadCpu) return -1;
            // 整个游戏用不到五分之一颗核 多半在加载或最小化
            if (processCpu * 5 < elapsed) return -1;
            sharePercent = (int)(threadCpu * 100 / processCpu);
            return sharePercent >= DominantSharePercent ? 1 : 0;
        }

        // 清核后须至少剩两颗物理核 容量不足时仅保留固定与提优
        internal static bool LeavesRoomForOthers(ulong allowed, ulong[] physicalCores, ulong reservedCores)
        {
            if (allowed == 0 || physicalCores == null) return false;
            return physicalCores.Count(core => (core & reservedCores) == 0 && (core & allowed) != 0) >= 2;
        }
    }
}
