using System;
using System.Collections.Generic;
using System.Threading;

namespace PaviseApp
{
    internal partial class GameMode
    {
        private sealed class BackgroundCoreReservation
        {
            internal readonly CriticalRuntimeSource Source;
            internal readonly CriticalThreadTargetLease Owner;
            internal readonly CriticalThreadHardAffinitySession Session;
            internal readonly HardThreadPlan Plan;
            internal readonly ulong PhysicalMask;

            internal BackgroundCoreReservation(CriticalRuntimeSource source, CriticalThreadTargetLease owner,
                CriticalThreadHardAffinitySession session, HardThreadPlan plan, ulong physicalMask)
            { Source = source; Owner = owner; Session = session; Plan = plan; PhysicalMask = physicalMask; }
        }

        private BackgroundCoreReservation backgroundCoreReservation;
        private ulong reconciledBackgroundGameScope, reconciledBackgroundReservation, reconciledBackgroundAllowed;
        private bool backgroundJobPolicyChanged;
        private HashSet<int> backgroundCoreProtected = new HashSet<int>();
        private int backgroundCoreProtectionEpoch = -1;

        // 只有线程会话建立 身份复核且首次范围读回成功后才发布 候选窗口不占用后台核心
        // 也不反过来用后台先占的范围改变游戏选核 撤权只结束预留 恢复债仍归原控制器
        private void PublishBackgroundCoreReservation(CriticalRuntimeSource source)
        {
            if (!Monitor.IsEntered(criticalProcessGate)) throw new InvalidOperationException(Logger.Text("缺少原始线程放置门禁，不能发布后台核心预留", "original thread placement gate not held; cannot publish the background core reservation"));
            HardThreadPlan plan = criticalPlan;
            CriticalThreadTargetLease owner = criticalOriginalTarget;
            if (plan == null || owner == null || owner.Revoked || criticalSession == null
                || !criticalSession.RendererPlacementVerified(plan)
                || plan.Target.SessionId != owner.SessionId || plan.Target.ProcessId != source.Pid
                || plan.Target.ProcessCreation != source.Birth) return;
            BackgroundCoreReservation existing = Volatile.Read(ref backgroundCoreReservation);
            if (existing != null && ReferenceEquals(existing.Owner, owner) && ReferenceEquals(existing.Session, criticalSession)
                && ReferenceEquals(existing.Plan, plan)) return;
            ulong chosen = 0;
            foreach (HardThreadChoice choice in plan.Choices) chosen |= choice.Mask;
            ulong physical = AutoCores.WholeCores(chosen, CpuTopology.PhysicalCoreMasks());
            if (physical == 0 || (chosen & ~physical) != 0) return;
            Volatile.Write(ref backgroundCoreReservation, new BackgroundCoreReservation(source, owner, criticalSession, plan, physical));
        }

        private ulong GameBackgroundReservedCores()
        {
            BackgroundCoreReservation reservation = Volatile.Read(ref backgroundCoreReservation);
            if (reservation == null || reservation.Owner.Revoked
                || !object.ReferenceEquals(reservation.Owner, criticalOriginalTarget)
                || !object.ReferenceEquals(reservation.Session, criticalSession)
                || !object.ReferenceEquals(reservation.Plan, criticalPlan)
                || reservation.Session.ThreadHasExited
                || !reservation.Session.RendererPlacementVerified(reservation.Plan)) return 0;
            return ReservationSourceCurrent(reservation.Source) ? reservation.PhysicalMask : 0;
        }

        // 全选即生效，子集从当前游戏已接管的亲和性取得。
        private ulong GameBackgroundScope()
        {
            lock (sync)
            {
                GameDetection detection = activeDetection;
                if (!active || detection == null || !detection.RendererCandidateSelected
                    || detection.RendererPid <= 0 || detection.RendererCreation <= 0) return 0;
                if (coreRangeUnrestricted) return CpuTopology.AllMask;

                HardPin pin;
                if (!hardPins.TryGetValue(detection.RendererPid, out pin) || pin.Creation != detection.RendererCreation) return 0;
                // 恢复待办和复查读回暂缺时继续保护仍可能在用的核。
                if (pin.RestoreRequested || pin.RestoreInFlight) return pin.AppliedAffinity;
                if (!coreEngaged || coreWatchPid != detection.RendererPid || coreWatchCreation != detection.RendererCreation) return 0;
                return pin.AppliedAffinity | coreAffinityObserved;
            }
        }

        private ulong BackgroundJobAffinity(ulong game, ulong reserved, ulong allowed, out bool insufficientSafeCores)
        {
            // 开局先避开本局已解析的范围。
            if (active && coreManual != null && !coreObservationOnly && !coreRangeUnrestricted
                && corePlan != null && corePlan.Available)
                game |= coreManual.GameMask;
            return BackgroundGovernancePolicy.BackgroundCores(CpuTopology.AllMask, allowed, CpuTopology.EffMask,
                CpuTopology.Hybrid, CpuTopology.MultiGroup, reserved, game, CpuTopology.PhysicalCoreMasks(),
                out insufficientSafeCores, CpuTopology.EfficiencyL2Groups);
        }

        // 每轮扫描只处理已压到 Isolated 的普通后台，排除前台进程及其家族。
        private void PushResourceJobPolicy(ProcessSnapshot all, bool governanceEnabled, int foregroundPid)
        {
            var families = ResourceJobFamilies.Build(all.Entries, selfSession, windowsPrefix);
            var exempt = new HashSet<int>(families.MembersOf(foregroundPid));
            if (foregroundPid > 4) exempt.Add(foregroundPid);
            ulong game = GameBackgroundScope(), reserved = GameBackgroundReservedCores(), allowed = CoreBackgroundAllowed();
            bool insufficientSafeCores;
            core.SetResourceJobPolicy(governanceEnabled, BackgroundJobAffinity(game, reserved, allowed, out insufficientSafeCores),
                exempt, insufficientSafeCores);
            backgroundJobPolicyChanged = BackgroundCoreInputsChanged(game, reserved, allowed);
        }

        private bool BackgroundCoreInputsChanged(ulong game, ulong reserved, ulong allowed)
        {
            return game != reconciledBackgroundGameScope || reserved != reconciledBackgroundReservation || allowed != reconciledBackgroundAllowed;
        }

        // 预留只对发布它的那一局 那个渲染进程和那条规则有效
        private bool ReservationSourceCurrent(CriticalRuntimeSource source)
        {
            lock (sync)
            {
                GameDetection detection = activeDetection;
                GameProfile profile = FindProfileLocked(source.Profile);
                if (!active || !enabled || stopping || panicReq || smartSwitchedOut || ProfileStoreSaveFailed
                    || detection == null || detection.Profile == null || detection.Profile.Id != source.Profile
                    || !detection.RendererCandidateSelected || detection.RendererSafetyOnly || detection.RequiresGpuConfirm
                    || detection.RendererPid != source.Pid || detection.RendererCreation != source.Birth
                    || !string.Equals(detection.RendererPath, source.Path, StringComparison.OrdinalIgnoreCase)
                    || profile == null || EffectiveGameSchedulingRaw(profile) != source.RuleText
                    || gameSessionStarts != source.Serial || Interlocked.Read(ref criticalIntentEpoch) != source.Epoch)
                    return false;
                return true;
            }
        }

        // 游戏放置后在本轮更新后台范围，沿用原有的失败与恢复账本。
        private void ReconcileBackgroundCoreReservation(bool switchedOut)
        {
            ulong game = GameBackgroundScope();
            ulong reserved = GameBackgroundReservedCores();
            ulong allowed = CoreBackgroundAllowed();
            if (!backgroundJobPolicyChanged && !BackgroundCoreInputsChanged(game, reserved, allowed)) return;
            int epoch = backgroundCoreProtectionEpoch;
            if (!EffSuppress || switchedOut || !FamilyPolicyEpochCurrent(epoch)) return;
            if (!RunBackgroundPolicy(epoch, delegate
            {
                bool insufficientSafeCores;
                core.SetResourceJobAffinity(BackgroundJobAffinity(game, reserved, allowed, out insufficientSafeCores), insufficientSafeCores);
                using (SuccessLogBatch.Begin("background-core-coordination session=" + AutomationSession))
                    SyncCoreBackgroundImpl(backgroundCoreProtected, GameSessionDetector.ForegroundPid());
                core.LogResourceJobSummary();
                reconciledBackgroundGameScope = game;
                reconciledBackgroundReservation = reserved;
                reconciledBackgroundAllowed = allowed;
                backgroundJobPolicyChanged = false;
            })) return;
            Logger.Info(Logger.Format("后台核心协调：游戏范围=0x{0} 渲染预留物理核=0x{1}",
                "Background core coordination: game range=0x{0} reserved renderer physical cores=0x{1}", game.ToString("X"), reserved.ToString("X")));
        }
    }
}
