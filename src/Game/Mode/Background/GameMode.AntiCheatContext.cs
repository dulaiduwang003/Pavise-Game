using System;
using System.Collections.Generic;
using System.Threading;

namespace PaviseApp
{
    internal partial class GameMode
    {
        private int antiCheatStablePid;
        private long antiCheatStableBirth, antiCheatStableSerial, antiCheatStableSince;

        private sealed class AceCoreTopologyPreview
        {
            internal readonly AntiCheatAffinitySnapshot Topology;
            internal readonly ulong Allocated;
            internal AceCoreTopologyPreview(AntiCheatAffinitySnapshot topology, ulong allocated)
            { Topology = topology; Allocated = allocated; }
        }

        private volatile AceCoreTopologyPreview aceCoreTopologyPreview;
        private int aceCoreTopologyRefreshQueued;
        private sealed class AceCorePrediction
        {
            internal readonly string Range;
            internal readonly ulong Mask;
            internal AceCorePrediction(string range, ulong mask) { Range = range; Mask = mask; }
        }
        private readonly Dictionary<string, AceCorePrediction> aceCorePredictions = new Dictionary<string, AceCorePrediction>(StringComparer.OrdinalIgnoreCase);
        internal Func<string, ulong> ReadVerifiedAceAffinity;

        internal void QueueAceCoreTopologyRefresh()
        {
            if (stopping || Interlocked.Exchange(ref aceCoreTopologyRefreshQueued, 1) != 0) return;
            if (!ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    aceCoreTopologyPreview = new AceCoreTopologyPreview(AntiCheatAffinityTopology.Capture(), AutoCores.LiveAllocated());
                }
                catch { aceCoreTopologyPreview = null; }
                finally
                {
                    Interlocked.Exchange(ref aceCoreTopologyRefreshQueued, 0);
                }
                if (!stopping) NotifyCorePlacementChanged();
            })) Interlocked.Exchange(ref aceCoreTopologyRefreshQueued, 0);
        }

        private void CaptureSessionAceCoreForecast(GameProfile profile)
        {
            if (profile == null || CpuTopology.MultiGroup || !AntiCheatSuppressionPolicy.Enabled(profile)) return;
            AceCoreTopologyPreview preview = aceCoreTopologyPreview;
            if (preview == null)
            {
                try { preview = new AceCoreTopologyPreview(AntiCheatAffinityTopology.Capture(), AutoCores.LiveAllocated()); }
                catch { return; }
                aceCoreTopologyPreview = preview;
            }
            string range = ManualCorePlan.Raw(profile);
            ulong predicted = PredictAceCoreMask(preview.Topology, allMask, ManualCorePlan.Parse(range), preview.Allocated);
            lock (sync) aceCorePredictions[profile.Id] = new AceCorePrediction(range, predicted);
        }

        internal ulong ReadAceCoreMarkers(GameProfile profile, bool running, out string mismatchLangKey)
        {
            mismatchLangKey = null;
            if (profile == null || !AntiCheatSuppressionPolicy.Enabled(profile) || CpuTopology.MultiGroup) return 0;
            lock (sync)
            {
                string range = ManualCorePlan.Raw(profile);
                if (running)
                {
                    GameDetection detection = activeDetection;
                    Func<string, ulong> read = ReadVerifiedAceAffinity;
                    if (read == null || !active || !enabled || stopping || panicReq || gameGoneSinceTicks != 0
                        || detection == null || detection.Profile == null || !detection.RendererCandidateSelected || detection.RendererSafetyOnly
                        || detection.RequiresGpuConfirm || !string.Equals(detection.Profile.Id, profile.Id, StringComparison.OrdinalIgnoreCase)) return 0;
                    if (!AntiCheatSuppressionPolicy.Enabled(FindProfileLocked(profile.Id) ?? profile)) return 0;
                    ulong actual = read(AntiCheatAffinityGameContext.SessionKey(detection.RendererPid, detection.RendererCreation, gameSessionStarts));
                    AceCorePrediction prediction;
                    if (actual != 0 && aceCorePredictions.TryGetValue(profile.Id, out prediction) && prediction.Range == range
                        && prediction.Mask != 0 && prediction.Mask != actual)
                        mismatchLangKey = "lib.ace.cores.actualDiffers";
                    return actual;
                }
                AceCoreTopologyPreview preview = aceCoreTopologyPreview;
                if (preview == null) return 0;
                ulong predicted = PredictAceCoreMask(preview.Topology, allMask, ManualCorePlan.Parse(range), preview.Allocated);
                aceCorePredictions[profile.Id] = new AceCorePrediction(range, predicted);
                return predicted;
            }
        }

        internal static ulong PredictAceCoreMask(AntiCheatAffinitySnapshot topology, ulong all, ManualCorePlan manual, ulong allocated)
        {
            AntiCheatAffinityPlacement placement = BuildAcePlacement(false, all, manual, manual == null ? 0 : allocated, 0, 0);
            return placement.Select(topology, 0, all, AntiCheatModes.CoreLimit).Mask;
        }

        private static AntiCheatAffinityPlacement BuildAcePlacement(bool multiGroup, ulong all, ManualCorePlan manual,
            ulong allocated, ulong sessionProtected, ulong verifiedDomain)
        {
            if (multiGroup) return new AntiCheatAffinityPlacement(-1, 0, 0, 0);
            ulong avoid = manual == null ? 0 : manual.GameMask & all;
            return new AntiCheatAffinityPlacement(0, allocated | sessionProtected, verifiedDomain, avoid);
        }

        internal AntiCheatAffinityGameContext GetAntiCheatAffinityContext()
        {
            lock (sync)
            {
                GameDetection detection = activeDetection;
                if (!active || !enabled || stopping || panicReq || ProfileStoreSaveFailed || gameGoneSinceTicks != 0
                    || detection == null || !detection.RendererCandidateSelected || detection.RendererSafetyOnly
                    || detection.RequiresGpuConfirm || detection.RendererPid <= 0 || detection.RendererCreation <= 0)
                {
                    AntiCheatContextStable(null, 0);
                    return null;
                }
                if (!AntiCheatContextStable(detection, AutoCores.NowTicks)) return null;
                ulong reserved = 0, domain = 0;
                if (!CpuTopology.MultiGroup)
                {
                    HardPin pin;
                    if (coreEngaged && hardPins.TryGetValue(detection.RendererPid, out pin) && pin.Creation == detection.RendererCreation)
                    {
                        if (pin.AppliedAffinity != allMask) domain = pin.AppliedAffinity;
                        if (coreManual != null && coreManual.Isolation && CoreIsolationClient.State == "schedule.isolation.active") reserved |= pin.AppliedAffinity;
                    }
                    CriticalThreadUiState threads = criticalThreadUi;
                    if (threads.TargetPid == detection.RendererPid && threads.TargetBirth == detection.RendererCreation && (threads.Applied || threads.Pending))
                        foreach (ulong mask in threads.CandidateMasks) reserved |= mask;
                }
                ProcessSnapshot processes = latestProcessSnapshot;
                System.Collections.Generic.HashSet<int> ancestors = VerifiedAntiCheatAncestors(processes, detection);
                if (ancestors == null) return null;
                AntiCheatAffinityPlacement placement = BuildAcePlacement(CpuTopology.MultiGroup, allMask, coreManual,
                    corePlan == null ? 0 : corePlan.Allocated, reserved, domain);
                return new AntiCheatAffinityGameContext(detection.RendererPid, detection.RendererCreation, gameSessionStarts,
                    placement, ancestors, processes);
            }
        }

        // 反作弊引擎每轮读取 为空表示不在对局 游戏退出宽限开始即视为退局
        // 读取游戏库里的最新设置 对局中改动立即生效 没有单独设置过的游戏按关处理
        internal bool? GetAntiCheatSessionChoice()
        {
            lock (sync)
            {
                GameDetection detection = activeDetection;
                if (!active || !enabled || stopping || panicReq || ProfileStoreSaveFailed || gameGoneSinceTicks != 0
                    || detection == null || detection.Profile == null)
                {
                    return null;
                }
                return AntiCheatSuppressionPolicy.Enabled(FindProfileLocked(detection.Profile.Id) ?? detection.Profile);
            }
        }

        // 对局开始 退局和逐游戏开关变化时唤醒反作弊引擎 其余时间引擎不轮询
        internal System.Action AntiCheatSessionChanged;

        private void NotifyAntiCheatSession()
        {
            if (aceCoreTopologyPreview != null && (!active || gameGoneSinceTicks != 0))
                QueueAceCoreTopologyRefresh();
            Action changed = AntiCheatSessionChanged;
            if (changed == null) return;
            try { changed(); }
            catch { }
        }

        private static System.Collections.Generic.HashSet<int> VerifiedAntiCheatAncestors(ProcessSnapshot snapshot, GameDetection detection)
        {
            if (snapshot == null || detection == null) return null;
            ProcEntry renderer = snapshot.Find(detection.RendererPid);
            if (renderer == null || renderer.Creation != detection.RendererCreation || renderer.Creation <= 0) return null;
            var seeds = new System.Collections.Generic.HashSet<int>(detection.FamilyPids) { detection.RendererPid };
            var result = new System.Collections.Generic.HashSet<int>();
            foreach (int seed in seeds)
            {
                if (seed <= 4) continue;
                result.Add(seed);
                ProcEntry child = snapshot.Find(seed);
                var chain = new System.Collections.Generic.HashSet<int>();
                while (child != null && child.Pid > 4)
                {
                    if (child.Creation <= 0 || !chain.Add(child.Pid)) return null;
                    result.Add(child.Pid);
                    if (child.ParentPid <= 4) break;
                    ProcEntry parent = snapshot.Find(child.ParentPid);
                    // 完整快照中缺失的父进程视为已退出 更晚的创建时间证明 PID 已复用
                    if (parent == null || parent.Creation > child.Creation) break;
                    child = parent;
                }
            }
            return result;
        }

        // 会话时钟独立于首次提优和 GPU 自动化 前台变化期间 调用方需持续持有 sync
        private bool AntiCheatContextStable(GameDetection detection, long now)
        {
            if (detection == null || now <= 0)
            {
                antiCheatStablePid = 0;
                antiCheatStableSince = 0;
                return false;
            }
            if (antiCheatStablePid != detection.RendererPid || antiCheatStableBirth != detection.RendererCreation
                || antiCheatStableSerial != gameSessionStarts || antiCheatStableSince == 0 || now < antiCheatStableSince)
            {
                antiCheatStablePid = detection.RendererPid;
                antiCheatStableBirth = detection.RendererCreation;
                antiCheatStableSerial = gameSessionStarts;
                antiCheatStableSince = now;
                return false;
            }
            return now - antiCheatStableSince >= 3 * System.TimeSpan.TicksPerSecond;
        }
    }
}
