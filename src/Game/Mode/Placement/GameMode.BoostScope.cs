using System;
using System.Collections.Generic;
using System.Threading;

namespace PaviseApp
{
    // 提优范围的会话接线 开局解析一次整局不变
    internal partial class GameMode
    {
        private BoostScopeKind sessionBoostScope;
        private string sessionBoostScopeProfile;
        private long sessionBoostScopeSerial = -1;

        // 开局冻结本局范围 调用方持有会话锁
        private void CaptureSessionBoostScopeLocked(GameProfile profile)
        {
            if (!Monitor.IsEntered(sync)) throw new InvalidOperationException("Session preference gate required");
            sessionBoostScope = BoostScope.KindOf(BoostScope.Choice(profile));
            sessionBoostScopeProfile = profile == null ? null : profile.Id;
            sessionBoostScopeSerial = gameSessionStarts;
        }

        // 本局使用的范围 开局解析过就用开局结果 没有时解析一次记成本局结果 之后整局不再解析
        private BoostScopeKind SessionBoostScopeLocked(string profileId)
        {
            if (sessionBoostScopeSerial == gameSessionStarts
                && string.Equals(sessionBoostScopeProfile, profileId, StringComparison.OrdinalIgnoreCase))
                return sessionBoostScope;
            GameProfile profile = profileId == null ? null : FindProfileLocked(profileId);
            if (profile == null && activeDetection != null && activeDetection.Profile != null
                && string.Equals(activeDetection.Profile.Id, profileId, StringComparison.OrdinalIgnoreCase)) profile = activeDetection.Profile;
            sessionBoostScope = BoostScope.KindOf(BoostScope.Choice(profile));
            sessionBoostScopeProfile = profileId;
            sessionBoostScopeSerial = gameSessionStarts;
            return sessionBoostScope;
        }

        // 开局在锁外调用 记一行日志
        private void BeginBoostScopeSession(string game)
        {
            BoostScopeKind scope;
            string profileId;
            lock (sync)
            {
                if (sessionBoostScopeSerial != gameSessionStarts) return;
                scope = sessionBoostScope;
                profileId = sessionBoostScopeProfile;
            }
            RenderPinPriority.BeginSession();
            Logger.Info(BoostScope.LogLine(scope, game ?? profileId ?? "-"));
        }

        private void EndBoostScopeSession()
        {
            lock (sync)
            {
                sessionBoostScopeProfile = null;
                sessionBoostScopeSerial = -1;
            }
        }

        // 逐游戏选择存在软件设置里 不写游戏库文件 本局已解析的范围不变 下一局生效
        internal bool SetGameBoostScope(string profileId, string value)
        {
            lock (sync)
            {
                if (stopping) return false;
                GameProfile profile = FindProfileLocked(profileId);
                if (profile == null || profile.Transient) return false;
            }
            if (!BoostScope.SaveGameChoice(profileId, value)) return false;
            NotifyCorePlacementChanged();
            return true;
        }

        // 最近一轮统一调度用的阶段和来源 由调度步骤记下 固定线程提优只读
        private UnifiedSchedulingPhase renderPinPhase;
        private CriticalRuntimeSource renderPinPhaseSource;
        // 本局提优范围 每轮提优准备时发布 固定线程提优不拿会话锁
        private volatile int classicThreadScope;
        private int renderPinPid, renderPinTid, renderPinLevel;
        private long renderPinBirth, renderPinThreadBirth, renderPinNextCheck;
        private bool renderPinHeld;

        // 渲染亲和性已核验固定的线程 线程提优开着时按提优范围提一档 已由线程协同或备用提优持有的线程不动
        // 线程身份或档位变化时才写 之后只按线程协同租约检查的 5 秒节奏核对 不重复写入 每轮其余情况只有几次字段比较
        // 调用方持有 criticalProcessGate 角色和放置状态都在这把锁里读
        private void SyncRenderPinPriorityLocked()
        {
            CriticalRuntimeSource source = criticalSource;
            HardThreadIdentity role = null;
            UnifiedSchedulingPhase phase = renderPinPhase;
            if (criticalSession != null && source != null && phase != null && object.ReferenceEquals(renderPinPhaseSource, source)
                && phase.PlacedAt != 0 && phase.Roles != null && phase.Roles.Length > 0)
            {
                CriticalThreadUiState view = criticalThreadUi;
                if (view != null && view.RenderPlacementMask != 0 && view.TargetPid == source.Pid && view.TargetBirth == source.Birth)
                    role = phase.Roles[0];
            }
            int level = role != null && Volatile.Read(ref classicThreadBoostOn) && !LaneFallbackFor(source.Pid, source.Birth)
                ? BoostScope.PinnedPriority((BoostScopeKind)classicThreadScope) : 0;
            if (level == 0)
            {
                if (renderPinPid != 0 || RenderPinPriority.HasResidue) ReleaseRenderPinPriority();
                return;
            }
            long now = AutoCores.NowTicks;
            bool same = renderPinPid == source.Pid && renderPinBirth == source.Birth && renderPinTid == role.Tid
                && renderPinThreadBirth == role.Creation && renderPinLevel == level;
            if (same && now < renderPinNextCheck) return;
            renderPinNextCheck = now + TimeSpan.FromSeconds(5).Ticks;
            renderPinPid = source.Pid;
            renderPinBirth = source.Birth;
            renderPinTid = role.Tid;
            renderPinThreadBirth = role.Creation;
            renderPinLevel = level;
            // 游戏自己管线程优先级或线程提优已停止时不写 已持有的归还
            FrameCoordination.Phase frame = FrameCoordination.PhaseFor(source.Pid, source.Birth, source.Name);
            if (frame == FrameCoordination.Phase.NoChange || frame == FrameCoordination.Phase.Blocked || frame == FrameCoordination.Phase.Unavailable)
            {
                if (RenderPinPriority.HasResidue) ReleaseRenderPinPriority();
                renderPinPid = source.Pid;
                return;
            }
            RenderPinOutcome outcome = RenderPinPriority.Apply(source.Pid, source.Birth, role.Tid, role.Creation, level);
            if (outcome == RenderPinOutcome.Applied)
                Logger.Info(Logger.Format("渲染亲和性固定线程 已提优 {0} PID={1} TID={2} 档位={3}", "Render affinity pinned thread boosted {0} PID={1} TID={2} level={3}", source.Name, source.Pid, role.Tid, level));
            else if (outcome == RenderPinOutcome.Yielded)
                Logger.Info(Logger.Format("渲染亲和性固定线程 优先级已被其他程序改动；本局不再写这条线程 {0} PID={1} TID={2}", "Render affinity pinned thread priority changed by someone else; no more writes to this thread this session {0} PID={1} TID={2}", source.Name, source.Pid, role.Tid));
            else if (outcome == RenderPinOutcome.Failed && !same)
                Logger.RepeatedInfo("render-pin-priority", Logger.Format("渲染亲和性固定线程 提优未完成 {0} PID={1} TID={2}", "Render affinity pinned thread boost not completed {0} PID={1} TID={2}", source.Name, source.Pid, role.Tid));
            renderPinHeld = outcome == RenderPinOutcome.Applied || outcome == RenderPinOutcome.Held;
        }

        private void ReleaseRenderPinPriority()
        {
            bool held = renderPinHeld;
            if (!RenderPinPriority.Release()) return;
            if (held) Logger.Info(Logger.Format("渲染亲和性固定线程 已恢复原优先级 PID={0} TID={1}", "Render affinity pinned thread original priority restored PID={0} TID={1}", renderPinPid, renderPinTid));
            renderPinHeld = false;
            renderPinPid = renderPinTid = renderPinLevel = 0;
            renderPinBirth = renderPinThreadBirth = 0;
        }
    }
}
