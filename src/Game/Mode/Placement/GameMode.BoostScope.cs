using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;

namespace PaviseApp
{
    // 提优范围的会话接线 开局解析一次整局不变 自动档按开局 2 到 5 分钟的全系统逐核忙闲判定 下一局生效
    internal partial class GameMode
    {
        private BoostScopeDecision sessionBoostScope;
        private string sessionBoostScopeProfile;
        private long sessionBoostScopeSerial = -1;
        private long sessionBoostScopeStartTicks;

        // 采样器只在需要判定的那一局存在 对局循环不加锁读它 为空时每轮只有这一次判断
        private volatile BoostScopeSampler boostScopeSampler;
        private string boostScopeSamplerProfile;
        private long boostScopeSamplerSerial = -1;
        // 逐核计数的缓冲区建一次 整个程序生命周期复用
        private CpuBusyCounters boostScopeCounters;

#if PAVISE_SELFTEST
        internal int BoostScopeSampleReadsForTest;
#endif

        // 最近一轮渲染进程是否在前台 由会话前台判定写入 采样只读
        private volatile bool sessionGameForeground;

        // 开局冻结本局范围 调用方持有会话锁
        private void CaptureSessionBoostScopeLocked(GameProfile profile)
        {
            if (!Monitor.IsEntered(sync)) throw new InvalidOperationException("Session preference gate required");
            BoostScopeDecision decision = BoostScope.Resolve(profile, Native.OnAcPower());
            // 没有档案或台架临时档案的判定无处保存 不量 逻辑处理器超过 64 个或分多组时计数和掩码对不上 不量
            if (profile == null || profile.Transient || CpuTopology.MultiGroup || Environment.ProcessorCount > 64)
            {
                decision.Measure = false;
                decision.Next = null;
            }
            sessionBoostScope = decision;
            sessionBoostScopeProfile = profile == null ? null : profile.Id;
            sessionBoostScopeSerial = gameSessionStarts;
            sessionBoostScopeStartTicks = DateTime.UtcNow.Ticks;
            boostScopeSampler = null;
            boostScopeSamplerProfile = null;
            boostScopeSamplerSerial = -1;
        }

        // 本局使用的范围 开局解析过就用开局结果 没有时解析一次记成本局结果 不量也不写回 之后整局不再解析
        private BoostScopeDecision SessionBoostScopeLocked(string profileId)
        {
            if (sessionBoostScope != null && sessionBoostScopeSerial == gameSessionStarts
                && string.Equals(sessionBoostScopeProfile, profileId, StringComparison.OrdinalIgnoreCase))
                return sessionBoostScope;
            GameProfile profile = profileId == null ? null : FindProfileLocked(profileId);
            if (profile == null && activeDetection != null && activeDetection.Profile != null
                && string.Equals(activeDetection.Profile.Id, profileId, StringComparison.OrdinalIgnoreCase)) profile = activeDetection.Profile;
            BoostScopeDecision fresh = BoostScope.Resolve(profile, Native.OnAcPower());
            fresh.Measure = false;
            fresh.Next = null;
            sessionBoostScope = fresh;
            sessionBoostScopeProfile = profileId;
            sessionBoostScopeSerial = gameSessionStarts;
            return fresh;
        }

        // 开局在锁外调用 记一行日志 写回需要更新的判定记录 需要时开始本局采样
        private void BeginBoostScopeSession(string game)
        {
            try { BeginBoostScopeSessionCore(game); }
            catch (Exception error)
            {
                // 开局出错只让本局不量 范围已在开局解析 不影响对局循环
                boostScopeSampler = null;
                Logger.RepeatedInfo("boost-scope-begin", Logger.Format("提优范围 本局不采样 {0}: {1}", "Boost scope: no sample this session {0}: {1}", error.GetType().Name, error.Message));
            }
        }

        private void BeginBoostScopeSessionCore(string game)
        {
            BoostScopeDecision decision;
            string profileId;
            long serial;
            lock (sync)
            {
                decision = sessionBoostScope;
                profileId = sessionBoostScopeProfile;
                serial = sessionBoostScopeSerial;
                if (decision == null || serial != gameSessionStarts) return;
                if (decision.Next != null && profileId != null)
                {
                    if (!SaveBoostScopeJudgmentLocked(profileId, decision.Next))
                        Logger.RepeatedInfo("boost-scope-save", Logger.Text("提优范围判定记录未能保存；本局按已解析的范围执行", "Boost scope judgment could not be saved; this session uses the resolved scope"));
                    decision.Next = null;
                }
                if (decision.Measure && profileId != null)
                {
                    if (boostScopeCounters == null) boostScopeCounters = new CpuBusyCounters();
                    boostScopeSamplerProfile = profileId;
                    boostScopeSamplerSerial = serial;
                    boostScopeSampler = new BoostScopeSampler(sessionBoostScopeStartTicks, decision.CoreSet, decision.Ac);
                }
            }
            RenderPinPriority.BeginSession();
            Logger.Info(decision.LogLine(game ?? profileId ?? "-"));
        }

        private void EndBoostScopeSession()
        {
            lock (sync)
            {
                sessionBoostScope = null;
                sessionBoostScopeProfile = null;
                sessionBoostScopeSerial = -1;
                boostScopeSampler = null;
                boostScopeSamplerProfile = null;
                boostScopeSamplerSerial = -1;
            }
        }

        // 对局循环每轮调用 不用判定的局只有一次空引用判断 到期才读一次计数
        // 这条路径不加锁 不分配 不写日志 只读全系统逐核忙闲和供电状态 不碰游戏进程 换局后由序号作废
        private void StepBoostScopeSample(int rendererPid, long rendererCreation)
        {
            BoostScopeSampler sampler = boostScopeSampler;
            if (sampler == null) return;
            try
            {
                long now = DateTime.UtcNow.Ticks;
                if (!sampler.Due(now)) return;
                long serial = boostScopeSamplerSerial;
                if (serial != Interlocked.Read(ref gameSessionStarts))
                {
                    boostScopeSampler = null;
                    return;
                }
                CpuBusyCounters counters = boostScopeCounters;
                bool read = counters.Read();
#if PAVISE_SELFTEST
                BoostScopeSampleReadsForTest++;
#endif
                sampler.Observe(now, sessionGameForeground, read, counters.Idle, counters.Total, counters.Count, rendererPid, rendererCreation, Native.OnAcPower());
                if (sampler.Finished) FinishBoostScopeSample(sampler, boostScopeSamplerProfile, serial);
            }
            catch (Exception error)
            {
                // 采样出错只作废本局样本 不影响对局循环
                boostScopeSampler = null;
                Logger.RepeatedInfo("boost-scope-sample", Logger.Format("提优范围采样 本局作废 {0}: {1}", "Boost scope sample abandoned for this session {0}: {1}", error.GetType().Name, error.Message));
            }
        }

        private void FinishBoostScopeSample(BoostScopeSampler sampler, string profileId, long serial)
        {
            bool cpuBound;
            int percent;
            bool usable = sampler.TryResult(out cpuBound, out percent);
            bool saved = false;
            string game = profileId;
            lock (sync)
            {
                if (!object.ReferenceEquals(boostScopeSampler, sampler)) return;
                boostScopeSampler = null;
                if (usable && serial == gameSessionStarts)
                {
                    GameProfile profile = FindProfileLocked(profileId);
                    // 窗口里绑核设置变过 样本对应的核心已不是这局的设置 整局作废
                    if (profile != null && BoostScope.CoreSet(PolicyResolver.For(profile)) != sampler.CoreSet) usable = false;
                    if (profile != null && usable)
                    {
                        game = profile.Name ?? profileId;
                        string fingerprintValue = BoostScope.Fingerprint();
                        BoostScopeJudgment stored = BoostScopeJudgment.Of(profile);
                        if (stored == null || !stored.Matches(fingerprintValue, sampler.CoreSet))
                            stored = new BoostScopeJudgment(fingerprintValue, sampler.CoreSet, "", "", 0, 0);
                        saved = SaveBoostScopeJudgmentLocked(profileId, stored.WithVerdict(sampler.Ac, cpuBound, percent));
                    }
                }
            }
            string valid = sampler.ValidSeconds.ToString("F0", CultureInfo.InvariantCulture);
            if (!usable)
            {
                Logger.Info(Logger.Format("提优范围采样 丢弃 游戏={0} 有效秒={1}（需要 {2}，或供电、绑核已变化） 核心={3}", "Boost scope sample discarded game={0} validSeconds={1} (needs {2}, or the power source or core binding changed) cores={3}",
                    game, valid, BoostScope.MinValidSeconds, sampler.DescribeCores()));
                return;
            }
            Logger.Info(Logger.Format("提优范围采样 游戏={0} 判定={1} 高负载占比={2}% 有效秒={3} 核心={4} 供电={5}{6}",
                "Boost scope sample game={0} verdict={1} highLoad={2}% validSeconds={3} cores={4} power={5}{6}",
                game, cpuBound ? Logger.Text("CPU瓶颈", "cpu-bound") : Logger.Text("有余量", "headroom"), percent, valid, sampler.DescribeCores(),
                sampler.Ac ? Logger.Text("插电", "AC") : Logger.Text("电池", "battery"),
                saved ? "" : Logger.Text(" 未能保存", " not saved")));
            if (saved) NotifyCorePlacementChanged();
        }

        // 判定记录存在软件设置里 不改游戏库文件 调用方持有会话锁
        private bool SaveBoostScopeJudgmentLocked(string profileId, BoostScopeJudgment next)
        {
            if (stopping) return false;
            GameProfile current = FindProfileLocked(profileId);
            if (current == null || current.Transient) return false;
            BoostScopeJudgment before = BoostScopeJudgment.Of(profileId);
            if ((before == null ? null : before.Encode()) == (next == null ? null : next.Encode())) return true;
            return BoostScopeJudgment.Save(profileId, next);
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

        // 深度调优的重新判定 清空这款游戏的判定记录 进行中的采样一并作废 下一局起重新判定
        internal bool ResetBoostScopeJudgment(string profileId)
        {
            bool saved;
            string name;
            lock (sync)
            {
                GameProfile profile = FindProfileLocked(profileId);
                if (profile == null || profile.Transient) return false;
                name = profile.Name;
                saved = SaveBoostScopeJudgmentLocked(profileId, null);
                if (saved && string.Equals(boostScopeSamplerProfile, profileId, StringComparison.OrdinalIgnoreCase))
                {
                    boostScopeSampler = null;
                    boostScopeSamplerProfile = null;
                    boostScopeSamplerSerial = -1;
                }
            }
            if (!saved) return false;
            Logger.Info(Logger.Format("提优范围 已清空判定记录 游戏={0}；下一局起重新判定", "Boost scope judgment cleared game={0}; re-judging from the next session", name));
            NotifyCorePlacementChanged();
            return true;
        }

        // 正在运行的这款游戏本局用的范围 没在运行返回空
        internal BoostScopeDecision RunningBoostScope(string profileId)
        {
            lock (sync)
            {
                if (!active || gameGoneSinceTicks != 0 || sessionBoostScope == null || sessionBoostScopeSerial != gameSessionStarts
                    || activeDetection == null || activeDetection.Profile == null
                    || !string.Equals(sessionBoostScopeProfile, profileId, StringComparison.OrdinalIgnoreCase)
                    || !string.Equals(activeDetection.Profile.Id, profileId, StringComparison.OrdinalIgnoreCase)) return null;
                return sessionBoostScope;
            }
        }

        // 本局正在为这款游戏采样
        internal bool BoostScopeSampling(string profileId)
        {
            lock (sync)
            {
                return boostScopeSampler != null && boostScopeSamplerSerial == gameSessionStarts
                    && string.Equals(boostScopeSamplerProfile, profileId, StringComparison.OrdinalIgnoreCase);
            }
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

        // 深度调优和 MCP 共用的状态说明
        internal string BoostScopeStatus(GameProfile profile)
        {
            if (profile == null) return "";
            PolicySnapshot policy = PolicyResolver.For(profile);
            return BoostScope.Status(BoostScope.Choice(profile), BoostScopeJudgment.Of(profile), BoostScope.Fingerprint(),
                BoostScope.CoreSet(policy), Native.OnAcPower(), RunningBoostScope(profile.Id));
        }
    }
}
