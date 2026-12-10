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
        private ulong reconciledBackgroundReservation;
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

        // 后台共用的 3 个核 避开游戏渲染线程占用的物理核 开了核心隔离或预留时只在后台允许的范围里选
        private ulong BackgroundJobAffinity()
        {
            ulong target = CoreBackgroundTarget();
            return BackgroundGovernancePolicy.BackgroundCores(CpuTopology.AllMask, target != 0 ? target : CpuTopology.AllMask,
                CpuTopology.EffMask, CpuTopology.Hybrid, CpuTopology.MultiGroup, GameBackgroundReservedCores());
        }

        // 每轮扫描下发资源 Job 进不进 Job 只看是否已压到 Isolated 不另列豁免名单
        // 唯一例外是切到前台的程序和它的整个家族 切过去时当场解除 回到游戏后下一轮重新加上
        private void PushResourceJobPolicy(ProcessSnapshot all, bool governanceEnabled, int foregroundPid)
        {
            var exempt = new HashSet<int>(ResourceJobFamilies.Build(all.Entries, selfSession, windowsPrefix).MembersOf(foregroundPid));
            if (foregroundPid > 4) exempt.Add(foregroundPid);
            core.SetResourceJobPolicy(governanceEnabled, BackgroundJobAffinity(), exempt);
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

        // 会话循环在游戏首次接管之后调用 仅预留发生变化时补齐同轮后台协调
        // 后端仍沿用同一目标的失败与恢复账本 预留变化不提供新的尝试次数
        private void ReconcileBackgroundCoreReservation(ProcessSnapshot snapshot, HashSet<int> gamePids, bool switchedOut)
        {
            ulong reserved = GameBackgroundReservedCores();
            if (reserved == reconciledBackgroundReservation) return;
            reconciledBackgroundReservation = reserved;
            int epoch = backgroundCoreProtectionEpoch;
            if (EffSuppress && !switchedOut && FamilyPolicyEpochCurrent(epoch))
                RunBackgroundPolicy(epoch, delegate
                {
                    // 资源 Job 先换到新范围 收核再按新预留避让
                    core.SetResourceJobAffinity(BackgroundJobAffinity());
                    using (SuccessLogBatch.Begin("background-core-coordination session=" + AutomationSession))
                        SyncCoreBackgroundImpl(backgroundCoreProtected, GameSessionDetector.ForegroundPid());
                });
            Logger.Info(Logger.Format("后台核心协调：已接管游戏关键物理核=0x{0}；后台仅在原允许范围内避让，余核不足时撤回本方收核，保留其他后台策略及恢复归属", "Background core coordination: game critical physical cores taken over=0x{0}; background only yields inside its original allowed range, our narrowing is withdrawn when spare cores run short, other background policies and restore ownership kept", reserved.ToString("X")));
        }
    }
}
