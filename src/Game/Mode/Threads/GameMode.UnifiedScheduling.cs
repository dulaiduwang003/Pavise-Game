using System;
using System.Collections.Generic;
using System.Linq;
using System.ComponentModel;
using System.Runtime.InteropServices;

namespace PaviseApp
{
    internal partial class GameMode
    {
        private sealed class UnifiedSchedulingPhase
        {
            internal int InitialAttempts;
            // 最近一次接管成功的时刻 0 表示当前没有接管
            internal long PlacedAt;
            internal long NextInitial;
            internal string InitialFailure, FinalFailureKey;
            internal HardThreadIdentity[] Roles;
            internal string Evidence, RoleEvidence;
            internal bool ObservationOnly;
            // 逻辑 CPU 掩码 0 表示本阶段无法放置
            internal ulong RenderTarget;
            internal ulong MainLogicTarget;
            internal bool RenderClear;
            // 本局没能放置时的原因说明 供界面详情和日志使用
            internal string AffinityNote, PreflightError;
            // 新线程接纳仅失败时扣次数 预算归属原阶段 规则往返不补充
            internal int ClearCoreFailures;
            internal bool RoleExitPending, RoleReviewAllowed;
            internal bool RefreshRenderTarget;
            internal bool LoadPending, LoadNoted;
            internal long LoadStart, LoadThreadCpu, LoadProcessCpu;
            internal ulong PairScope;
            internal long PairSampleAt;
            internal RenderIsolationPlan.ProcessorSample CpuStart;
            internal RenderIsolationPlan.ProcessorLoad CpuLoad;
            internal readonly HardThreadWorkerAdmissionBudget WorkerAdmissionBudget = new HardThreadWorkerAdmissionBudget();
        }

        private readonly Dictionary<string, UnifiedSchedulingPhase> unifiedSchedulingPhases = new Dictionary<string, UnifiedSchedulingPhase>(StringComparer.Ordinal);
        private long unifiedPhaseSerial, unifiedNextRoleCheck, unifiedNextAudit, unifiedNextUiPublish, unifiedNextClearCoreScan;
        private int unifiedClearedWorkers, unifiedClearCoreQuickScans;
        private bool unifiedClearCoreCoverageKnown;
        private string unifiedClearCoreNote = "";
        private string unifiedLastState;

        private readonly SchedulingDiagnosticLog unifiedStateLog = new SchedulingDiagnosticLog();
        // 按游戏和模式保留最近一次已准入的放置前读数
        private readonly Dictionary<string, RenderAffinityObservation> singleCoreObservations =
            new Dictionary<string, RenderAffinityObservation>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, RenderAffinityObservation> manualObservations =
            new Dictionary<string, RenderAffinityObservation>(StringComparer.OrdinalIgnoreCase);

        private void NoteSchedulingEvidence(CriticalRuntimeSource source, UnifiedThreadCaptureEvidence baseline)
        {
            bool manual = source.Rule.IsManualPin;
            var observations = manual ? manualObservations : singleCoreObservations;
            var observation = new RenderAffinityObservation(baseline.SampledAt, baseline.Presenter.Tid, baseline.Streams);
            lock (observations) observations[source.Profile] = observation;
        }

        internal RenderAffinityObservation LastSchedulingEvidence(string profileId, bool manual)
        {
            if (string.IsNullOrEmpty(profileId)) return null;
            var observations = manual ? manualObservations : singleCoreObservations;
            RenderAffinityObservation observed;
            lock (observations) return observations.TryGetValue(profileId, out observed) ? observed : null;
        }

        private static string EffectiveGameSchedulingRaw(GameProfile profile)
        {
            CriticalThreadRule effective = PolicyResolver.GameSchedulingRule(profile);
            return effective == null ? null : effective.Encode();
        }

        private static string UnifiedPhaseKey(CriticalRuntimeSource source)
        { return source.Profile + "|" + source.Pid + "|" + source.Birth + "|" + source.Rule.Encode(); }

        private UnifiedSchedulingPhase UnifiedPhase(CriticalRuntimeSource source)
        {
            if (unifiedPhaseSerial != source.Serial)
            { unifiedSchedulingPhases.Clear(); unifiedPhaseSerial = source.Serial; }
            string key = UnifiedPhaseKey(source);
            UnifiedSchedulingPhase phase;
            if (!unifiedSchedulingPhases.TryGetValue(key, out phase))
                unifiedSchedulingPhases.Add(key, phase = new UnifiedSchedulingPhase());
            return phase;
        }

        // 会话循环已持有同一个进程门禁 控制 关闭和恢复不并发执行 也不靠新建控制器补充失败预算
        private bool StepUnifiedThreadRuntimeLocked(CriticalRuntimeSource source, string missing)
        {
            // 每轮重新判定是否仍在等角色采集 提前返回的分支都按不在等处理
            placementCaptureSource = null;
            UnifiedSchedulingPhase phase = null;
            bool startingAffinity = false;
            HardThreadIdentity pairedLogic = null;
            try
            {
                if (criticalSource != null && !criticalSource.Same(source))
                {
                    if (!WithdrawCriticalThreadsLocked(source == null ? missing : criticalSource.Difference(source))) return true;
                    if (source == null || criticalSource.Serial != source.Serial || UnifiedPhaseKey(criticalSource) != UnifiedPhaseKey(source))
                        FinishInitialAffinityAttempt(criticalSource);
                    FinishCriticalDiagnosticLogs();
                    EndThreadLayoutDiagnostics();
                    criticalSource = null;
                    unifiedNextRoleCheck = unifiedNextAudit = unifiedNextUiPublish = 0;
                    unifiedLastState = null;
                }
                if (source == null || !source.Rule.PinsRenderThread)
                {
                    bool restored = WithdrawCriticalThreadsLocked(source == null ? missing : Logger.Text("用户关闭渲染线程亲和性", "User turned off render thread affinity"));
                    if (source != null) PublishUnifiedState(source, restored ? "off" : "recovery-pending",
                        restored ? Logger.Text("渲染线程亲和性已关闭，原设置恢复已核验", "Render thread affinity off, restore of original settings verified") : Logger.Text("已停止运行期写入，原设置恢复待确认", "Runtime writes stopped, restore of original settings awaiting confirmation"), false, !restored);
                    return true;
                }
                if (criticalSource == null)
                {
                    criticalSource = source;
                }
                phase = UnifiedPhase(source);
                renderPinPhase = phase;
                renderPinPhaseSource = source;
                // 撤权后的承载只做收尾 不参与维护或重新获得首次接管额度
                if (criticalOriginalTarget != null && criticalOriginalTarget.Revoked
                    || criticalSession == null && (criticalThreadResidue || criticalPriorityReservation != null))
                {
                    if (!RestoreCriticalThreadsLocked())
                    {
                        PublishUnifiedStateDetail(source, "recovery-pending", Logger.Text("原线程控制已撤销，等待原恢复归属及辅助资源结清；未新增接管", "Original thread control revoked, waiting for the original restore ownership and helper resources to settle; no new takeover"), false, true, true, phase.FinalFailureKey);
                        return true;
                    }
                }
                if (criticalSession == null && threadLayoutIdentity != ThreadLayoutIdentity(source))
                {
                    if (phase.PreflightError == null) phase.PreflightError = RenderAffinityPreflightError(source);
                    if (phase.PreflightError != null)
                    {
                        PublishUnifiedStateDetail(source, "unsupported", phase.PreflightError, false, false, true, "lib.runtime.affinity.range");
                        return true;
                    }
                }
                BeginThreadLayoutDiagnostics(source);
                long now = AutoCores.NowTicks;
                ThreadLayoutCaptureRequest request = EnsureThreadLayoutCapture(source);
                // 亲和性还没选定角色 仍有采集额度时 线程提优通道先让出采集线程（见 PlacementCaptureFirst）
                if (phase.Roles == null && !phase.ObservationOnly && phase.InitialAttempts < 3
                    && request != null && !request.ObservationExhausted && criticalSession == null)
                    placementCaptureSource = source;
                bool foreground = !smartSwitchedOut && RendererForegroundPid() == source.Pid;
                if (!foreground && phase.LoadPending)
                {
                    phase.LoadStart = phase.PairSampleAt = 0;
                    phase.CpuStart = default(RenderIsolationPlan.ProcessorSample);
                }
                if (request != null) request.SetForeground(foreground, now);
                if (phase.RoleExitPending)
                {
                    ReviewExitedRoles(source, phase, request, now);
                    return true;
                }
                bool observingRequest = request != null && request.NeedsObserver(now) && foreground;
                // 已在途的观察要完成原窗口 不另开采集
                bool captureInFlight = observingRequest && !request.NeedsCapture(now);
                if (captureInFlight) WantCriticalRoles(source);
                if (phase.ObservationOnly)
                {
                    bool released = criticalSession == null || RestoreCriticalThreadsLocked();
                    string detail = Logger.Text("调度观察；", "Scheduling observation; ") + phase.Evidence
                        + (released ? Logger.Text("；已停止线程扫描", "; thread scanning stopped") : Logger.Text("；恢复归属尚未结清", "; restore ownership not yet settled"));
                    if (released && phase.RenderTarget == 0 && phase.AffinityNote != null)
                        PublishUnifiedStateDetail(source, "unsupported", phase.AffinityNote, false, false, true, "lib.runtime.affinity.range");
                    else
                        PublishUnifiedStateDetail(source, released ? "observing" : "recovery-pending", detail, false, !released, true,
                            released ? phase.FinalFailureKey : null);
                    return true;
                }
                if (criticalSession != null)
                {
                    if (request != null && request.PresenterChanged)
                    {
                        Logger.Info(Logger.Format("游戏调度 {0} 提交线程已更换，撤回原绑定并重新识别", "Game scheduling {0} presenting thread changed; withdrawing the binding and identifying again", source.Name));
                        SettleHeldPlacement(phase, now);
                        phase.RoleExitPending = true;
                        phase.RoleReviewAllowed = true;
                        ReviewExitedRoles(source, phase, request, now);
                        return true;
                    }
                    // 到期的提交线程复查 只读采集
                    if (observingRequest) WantCriticalRoles(source);
                    if (now < unifiedNextAudit) return true;
                    unifiedNextAudit = now + TimeSpan.FromSeconds(2).Ticks;
                    bool loadEased = foreground && phase.LoadPending && PairLoadEased(phase, now);
                    if (ReconcileInactiveRenderPlan(source, phase, request, now, loadEased)) return true;
                    bool placementKnown = criticalSession.MaintainApplied(now);
                    if (ReconcileInactiveRenderPlan(source, phase, request, now)) return true;
                    if (criticalPlan.RequireWorkerCoverage)
                    {
                        if (!placementKnown) unifiedClearCoreCoverageKnown = false;
                        if (criticalSession.RendererPlacementVerified(criticalPlan)) AdmitClearCoreNewcomers(source, phase, now);
                        if (ReconcileInactiveRenderPlan(source, phase, request, now)) return true;
                        unifiedClearedWorkers = criticalSession.ActiveReceipts.Count(receipt => !criticalPlan.IsCandidate(receipt.Thread));
                    }
                    bool rendererKnown = criticalSession.RendererPlacementVerified(criticalPlan);
                    if (rendererKnown && foreground && request != null && phase.MainLogicTarget != 0
                        && !source.Rule.IsManualPin && !phase.RenderClear && criticalPlan.MainLogic == null)
                    {
                        HardThreadIdentity logic = request.TakeMainLogic(phase.Roles[0], now);
                        if (logic != null)
                        {
                            TryPlaceMainLogic(source, phase, logic);
                            if (ReconcileInactiveRenderPlan(source, phase, request, now)) return true;
                            rendererKnown = criticalSession.RendererPlacementVerified(criticalPlan);
                        }
                    }
                    if (rendererKnown) PublishBackgroundCoreReservation(source);
                    string detail = Logger.Text("策略=", "strategy=") + StrategyName(source.Rule) + Logger.Text("；运行期纠偏=无限；原角色冻结", "; runtimeCorrection=unlimited; original roles frozen")
                        + Logger.Text("；亲和性=", "; affinity=") + DescribeUnifiedAffinity(phase, rendererKnown)
                        + Logger.Text("；本计划仅维护 CPU 范围", "; this plan only maintains CPU ranges");
                    // 复用现有核验结果 保留前台角色复核的身份确认
                    if (request != null) request.ObserveIdentitySnapshot(rendererKnown, now);
                    string clearCoreFailure = criticalSession.WorkerRecoveryPending || phase.WorkerAdmissionBudget.ReclamationFailures >= 3
                        ? "lib.runtime.affinity.clearCoreRecovery" : phase.ClearCoreFailures >= 3 ? "lib.runtime.affinity.clearCore" : null;
                    bool review = rendererKnown && RenderLoadGated(source.Rule) && request != null && request.FewerSubmissions;
                    PublishUnifiedStateDetail(source, rendererKnown ? "active" : "conflict", detail, rendererKnown, false, true, clearCoreFailure, review);
                    return true;
                }
                if (CriticalThreadHasRecoveryDebt(false))
                {
                    PublishUnifiedStateDetail(source, "recovery-pending", Logger.Text("旧线程恢复记录尚未结清，未新增控制", "Old thread restore records not yet settled, no new control"), false, true, true, phase.FinalFailureKey);
                    return true;
                }
                if (!foreground)
                {
                    PublishUnifiedStateDetail(source, "observing", Logger.Text("等待游戏返回前台；既有规则与采样次数保留", "Waiting for the game to return to the foreground; existing rules and capture counts retained"), false, false, true, phase.FinalFailureKey);
                    return true;
                }
                if (phase.Roles == null && request == null)
                {
                    PublishUnifiedStateDetail(source, "observing", Logger.Text("本局无法建立有界角色观察；未启动线程扫描或新增写入", "Bounded role observation cannot be set up this session; no thread scan started and no new writes"), false, false, true, "lib.runtime.capture.unavailable");
                    return true;
                }
                if (phase.InitialAttempts >= 3)
                {
                    PublishUnifiedStateDetail(source, "conflict", Logger.Text("首次接管次数已用完；本局停止新增接管，保留恢复归属", "Initial acquisition attempts used up; no new takeovers this session, restore ownership retained"), false, false, false, phase.FinalFailureKey);
                    return true;
                }
                if (phase.Roles == null && !request.HasUsableBaseline)
                {
                    // 采集前只核验进程身份 呈现线程身份由采集器确认
                    if (captureInFlight || now < unifiedNextRoleCheck) return true;
                    bool needsObserver = observingRequest;
                    if (!needsObserver && request.NeedsIdentitySnapshot(now))
                    {
                        unifiedNextRoleCheck = now + TimeSpan.FromSeconds(1).Ticks;
                        long captureDue = request.NextCaptureDueTicks;
                        if (now < captureDue) unifiedNextRoleCheck = Math.Min(unifiedNextRoleCheck, captureDue);
                        request.ObserveIdentitySnapshot(NativeFrameThreads.ProcessState(source.Pid, source.Birth) == 0, now);
                        needsObserver = request.NeedsObserver(now);
                    }
                    if (needsObserver) WantCriticalRoles(source);
                    string detail = request.DescribeState(now)
                        + Logger.Text("；等待期间不枚举线程，识别成功前持续重试", "; threads are not enumerated while waiting, capture keeps retrying until identification succeeds");
                    PublishUnifiedStateDetail(source, "observing", detail, false, false, false);
                    return true;
                }
                if (now < phase.NextInitial || now < unifiedNextRoleCheck) return true;
                UnifiedThreadCaptureEvidence baseline = phase.Roles == null ? request.ReadUnifiedBaseline() : null;
                if (baseline != null && now - baseline.Observed > TimeSpan.FromSeconds(65).Ticks)
                {
                    // 证据过期就重新采集 不用旧证据接管
                    bool requeued = request.RequestRenderRoleReview(now);
                    PublishUnifiedStateDetail(source, "observing", requeued
                        ? Logger.Text("角色证据已超过准入新鲜度；重新识别", "Role evidence is past admission freshness; identifying again")
                        : Logger.Text("角色证据已超过准入新鲜度；等待采集名额后重新识别", "Role evidence is past admission freshness; identifying again once a capture slot is available"), false, false, false);
                    return true;
                }
                unifiedNextRoleCheck = now + TimeSpan.FromSeconds(5).Ticks;
                if (phase.Roles == null)
                {
                    ThreadTimes snapshot = baseline == null || baseline.Presenter == null ? null
                        : UnifiedThreadRuntimeSampling.Read(source.Pid, source.Birth, baseline.Presenter);
                    long sampledAt = AutoCores.NowTicks;
                    string reason;
                    HardThreadIdentity[] roles = UnifiedThreadAdmissionPolicy.Select(baseline, snapshot, source.Pid, source.Birth, sampledAt, out reason);
                    request.ObserveIdentitySnapshot(roles.Length != 0, now);
                    if (roles.Length == 0)
                    {
                        PublishUnifiedStateDetail(source, "observing", reason, false, false, false);
                        return true;
                    }
                    phase.Roles = roles;
                    NoteSchedulingEvidence(source, baseline);
                    phase.Evidence = reason + Logger.Text("；", "; ") + (source.Rule.IsManualPin
                        ? Logger.Text("手动亲和性：按所选逻辑 CPU 调整渲染线程的核心范围", "Manual affinity adjusts the render thread's CPU range to the selected logical processors")
                        : Logger.Text("自动双核：按选出的两颗物理核调整渲染线程的核心范围", "Auto dual core adjusts the render thread's CPU range to the two chosen physical cores"));
                    phase.RoleEvidence = phase.Evidence;
                    phase.LoadPending = RenderLoadGated(source.Rule);
                    phase.LoadNoted = false;
                    if (phase.LoadPending)
                    {
                        BeginRenderLoadWindow(source, phase, now);
                        PublishUnifiedStateDetail(source, "observing", RenderLoadMeasuring(), false, false, false);
                        return true;
                    }
                    AdmitRenderPlacement(source, phase);
                }
                else
                {
                    HardThreadRead identity = UnifiedThreadRuntimeSampling.Check(source.Pid, source.Birth, phase.Roles[0]);
                    if (request != null) request.ObserveIdentitySnapshot(identity == HardThreadRead.Known, now);
                    if (identity == HardThreadRead.Unknown)
                    {
                        PublishUnifiedStateDetail(source, "observing", Logger.Text("原渲染线程身份暂不可核验；等待下一轮", "The original render thread identity is temporarily unavailable; waiting for the next check"), false, false, false);
                        return true;
                    }
                    if (identity == HardThreadRead.Gone)
                    {
                        // 接管前线程就没了 重新识别
                        phase.Roles = null;
                        phase.LoadPending = false;
                        phase.LoadStart = 0;
                        phase.CpuStart = default(RenderIsolationPlan.ProcessorSample);
                        phase.RenderTarget = phase.MainLogicTarget = 0; phase.RenderClear = false; phase.AffinityNote = null;
                        request.RequestRenderRoleReview(now);
                        PublishUnifiedStateDetail(source, "observing", Logger.Text("原渲染线程已退出或身份已变化；重新识别", "The original render thread exited or changed identity; identifying again"), false, false, false);
                        return true;
                    }
                    if (phase.LoadPending)
                    {
                        string waiting;
                        if (!FinishRenderLoadWindow(source, phase, request, now, out waiting, out pairedLogic))
                        {
                            PublishUnifiedStateDetail(source, "observing", waiting, false, false, false);
                            return true;
                        }
                        if (pairedLogic == null) AdmitRenderPlacement(source, phase);
                    }
                    else if (phase.RefreshRenderTarget)
                    {
                        PrepareRenderAffinity(source, phase);
                        if (phase.RefreshRenderTarget)
                        {
                            phase.NextInitial = now + TimeSpan.FromSeconds(10).Ticks;
                            PublishUnifiedStateDetail(source, "observing", phase.AffinityNote, false, false, true);
                            return true;
                        }
                        phase.ObservationOnly = phase.RenderTarget == 0;
                    }
                }
                if (phase.ObservationOnly)
                {
                    PublishUnifiedStateDetail(source, "unsupported", phase.AffinityNote ?? phase.Evidence, false, false, true, "lib.runtime.affinity.range");
                    return true;
                }
                phase.InitialAttempts++;
                phase.NextInitial = now + TimeSpan.FromSeconds(10).Ticks;
                startingAffinity = true;
                StartUnifiedThreadControl(source, phase, pairedLogic);
                phase.PlacedAt = AutoCores.NowTicks;
                phase.InitialFailure = null;
                phase.FinalFailureKey = null;
            }
            catch (Exception error)
            {
                if (startingAffinity)
                {
                    phase.InitialFailure = error.GetType().Name + " " + error.Message;
                    if (phase.InitialAttempts >= 3)
                    {
                        phase.FinalFailureKey = RenderAffinityFailureKey(error);
                        FinishInitialAffinityAttempt(source);
                    }
                    PublishUnifiedStateDetail(source, "conflict", phase.InitialFailure ?? error.Message, false, false, false, phase.FinalFailureKey);
                    return true;
                }
                // 会话启动失败也只计本阶段已实际执行的尝试 退避 恢复债和三次上限沿用同一账本
                // 已经接管后的异常不整组撤回 关闭或退局仍由原恢复门禁结算
                if (source != null) PublishUnifiedState(source, "conflict", Logger.Text("统一调度本轮未能核验：", "Unified scheduling could not be verified this round: ") + error.GetType().Name
                    + " " + error.Message + Logger.Text("；保留规则与恢复记录", "; rules and restore records retained"), false, false);
                Logger.RepeatedInfo("unified-game-scheduling", Logger.Format("游戏调度核验未完成： {0}", "Game scheduling verification did not complete: {0}", error.Message));
            }
            return true;
        }

        private static bool RenderLoadGated(CriticalThreadRule rule)
        {
            return RenderIsolationPlan.DominantSharePercent > 0 && !rule.IsManualPin;
        }

        private static string RenderLoadMeasuring()
        {
            return Logger.Text("已识别渲染线程，正在测量游戏 CPU 时间占比和单核占用", "Render thread identified, measuring its share of game CPU time and single-core utilization");
        }

        private static RenderIsolationPlan.ProcessorSample ReadRenderProcessors()
        {
            RenderIsolationPlan.ProcessorSample sample;
            if (!DpcSampler.ReadPerfRows(out sample.Interrupt, out sample.Idle)) return default(RenderIsolationPlan.ProcessorSample);
            return sample;
        }

        private static void BeginRenderLoadWindow(CriticalRuntimeSource source, UnifiedSchedulingPhase phase, long now)
        {
            phase.PairScope = 0;
            phase.PairSampleAt = 0;
            if (phase.RoleEvidence != null) phase.Evidence = phase.RoleEvidence;
            phase.LoadStart = UnifiedThreadRuntimeSampling.ReadLoad(source.Pid, source.Birth, phase.Roles[0], out phase.LoadThreadCpu, out phase.LoadProcessCpu) ? now : 0;
            phase.CpuStart = phase.LoadStart != 0 ? ReadRenderProcessors() : default(RenderIsolationPlan.ProcessorSample);
        }

        // 渲染负载达标时沿用普通选核。高负载分组须同时返回已核验的主逻辑线程和两组目标。
        private bool FinishRenderLoadWindow(CriticalRuntimeSource source, UnifiedSchedulingPhase phase,
            ThreadLayoutCaptureRequest request, long now, out string detail, out HardThreadIdentity pairedLogic)
        {
            pairedLogic = null;
            detail = RenderLoadMeasuring();
            long threadCpu, processCpu;
            if (phase.LoadStart == 0 || now < phase.LoadStart)
            {
                BeginRenderLoadWindow(source, phase, now);
                return false;
            }
            long elapsed = now - phase.LoadStart;
            if (elapsed < TimeSpan.FromSeconds(RenderIsolationPlan.LoadWindowSeconds).Ticks) return false;
            var cpuStart = phase.CpuStart;
            phase.CpuStart = default(RenderIsolationPlan.ProcessorSample);
            phase.LoadStart = 0;
            if (!UnifiedThreadRuntimeSampling.ReadLoad(source.Pid, source.Birth, phase.Roles[0], out threadCpu, out processCpu)) return false;
            int share, core;
            int verdict = RenderIsolationPlan.JudgeLoad(elapsed, threadCpu - phase.LoadThreadCpu, processCpu - phase.LoadProcessCpu, out share, out core);
            if (verdict < 0)
            {
                phase.LoadStart = now;
                phase.LoadThreadCpu = threadCpu;
                phase.LoadProcessCpu = processCpu;
                phase.CpuStart = ReadRenderProcessors();
                return false;
            }
            if (verdict > 0)
            {
                phase.LoadPending = false;
                phase.CpuLoad = cpuStart.Idle == null ? default(RenderIsolationPlan.ProcessorLoad)
                    : RenderIsolationPlan.MeasureProcessors(cpuStart, ReadRenderProcessors(), elapsed, CpuTopology.AllMask);
                phase.Evidence += Logger.Format("，渲染线程占游戏 CPU 时间 {0}%，单核占用 {1}%",
                    ", render thread share of game CPU time {0}%, single-core utilization {1}%", share, core);
                return true;
            }
            // 多线程游戏中，呈现线程等待主逻辑时自身的 CPU 占比可能很低。
            // 只复用已核验的双角色和当前负载窗口。两组都可用才进入此分支。
            if (CpuTopology.Hybrid && CpuTopology.CoreTypesConfirmed && cpuStart.Idle != null
                && processCpu - phase.LoadProcessCpu >= 2 * elapsed && request != null
                && request.HasFreshMainLogic(phase.Roles[0], now))
            {
                var current = ReadRenderProcessors();
                phase.CpuLoad = RenderIsolationPlan.MeasureProcessors(cpuStart, current, elapsed, CpuTopology.AllMask);
                if (phase.CpuLoad.Busy != 0)
                {
                    PrepareRenderTargets(source, phase, true);
                    if (phase.RenderTarget != 0 && phase.MainLogicTarget != 0)
                        pairedLogic = request.TakeMainLogic(phase.Roles[0], AutoCores.NowTicks);
                    if (pairedLogic != null)
                    {
                        phase.CpuStart = current;
                        phase.PairSampleAt = now;
                        // 绑定失效或首次写入失败时必须重新通过负载门槛，不能只留下渲染绑定。
                        phase.Evidence += Logger.Text("，高负载分组，渲染和主逻辑各用两颗性能核",
                            ", two separate performance cores each for rendering and game logic under load");
                        return true;
                    }
                    phase.RenderTarget = phase.MainLogicTarget = 0;
                    phase.AffinityNote = null;
                }
            }
            detail = Logger.Format("渲染线程占游戏 CPU 时间 {0}%（门槛 {1}%），单核占用 {2}%（门槛 {3}%），继续观察",
                "Render thread uses {0}% of game CPU time (threshold {1}%) and {2}% of one core (threshold {3}%). Still observing",
                share, RenderIsolationPlan.DominantSharePercent, core, RenderIsolationPlan.SingleCorePercent);
            if (!phase.LoadNoted)
            {
                phase.LoadNoted = true;
                Logger.Info(Logger.Format("游戏调度 {0} PID={1} 角色={2} {3}", "Game scheduling {0} PID={1} role={2} {3}", source.Name, source.Pid, phase.Roles[0].Key, detail));
            }
            // 加载界面和对局里的负载差别很大 隔一段再量 变重了再固定
            phase.NextInitial = now + TimeSpan.FromSeconds(RenderIsolationPlan.LoadRetrySeconds).Ticks;
            return false;
        }

        private void AdmitRenderPlacement(CriticalRuntimeSource source, UnifiedSchedulingPhase phase)
        {
            PrepareRenderAffinity(source, phase);
            if (!string.IsNullOrEmpty(phase.AffinityNote)) phase.Evidence += Logger.Text("；", "; ") + phase.AffinityNote;
            phase.ObservationOnly = phase.RenderTarget == 0;
            Logger.Info(Logger.Format("游戏调度 角色准入： {0} PID={1} 创建={2} 规则={3} 角色={4} 目标CPU={5} 计划整核避让={6}；{7}；性能收益需实测",
                "Game scheduling role admission: {0} PID={1} birth={2} rule={3} role={4} targetCpu={5} plannedWholeCoreAvoidance={6}; {7}; performance gains require measurement",
                source.Name, source.Pid, source.Birth, source.Rule.Encode(), phase.Roles[0].Key,
                phase.RenderTarget == 0 ? Logger.Text("无", "none") : TargetProcessors(phase.RenderTarget),
                phase.RenderClear ? Logger.Text("开", "on") : Logger.Text("关", "off"), phase.Evidence));
        }

        private static string RenderAffinityFailureKey(Exception error)
        {
            var native = error as Win32Exception;
            if (error is UnauthorizedAccessException || native != null && native.NativeErrorCode == 5)
                return "lib.runtime.affinity.permission";
            var operation = error as HardThreadOperationException;
            if (operation == null) return "lib.runtime.affinity.write";
            switch (operation.Kind)
            {
                case HardThreadFailureKind.AuthorityUnavailable: return "lib.runtime.affinity.permission";
                case HardThreadFailureKind.ObservationUnavailable:
                    return operation.CandidateHasCpuSets ? "lib.runtime.affinity.cpusets" : "lib.runtime.affinity.identity";
                case HardThreadFailureKind.InvalidRequest: return "lib.runtime.affinity.range";
                case HardThreadFailureKind.RecoveryPending: return "lib.runtime.affinity.recovery";
                default: return "lib.runtime.affinity.write";
            }
        }

        private void FinishInitialAffinityAttempt(CriticalRuntimeSource source)
        {
            UnifiedSchedulingPhase phase;
            if (source == null || !unifiedSchedulingPhases.TryGetValue(UnifiedPhaseKey(source), out phase)
                || phase.InitialFailure == null) return;
            string failure = phase.InitialFailure;
            phase.InitialFailure = null;
            string line = Logger.Format("游戏调度 {0} 亲和性首次接管失败 尝试={1}/3 原因={2}",
                "Game scheduling {0} initial affinity acquisition failed attempts={1}/3 reason={2}", source.Name, phase.InitialAttempts, failure);
            if (phase.InitialAttempts < 3 || phase.FinalFailureKey == "lib.runtime.affinity.exited") Logger.Info(line);
            else Logger.Error(line);
        }

        // 稳定接管过的绑定失效后重新给足次数 短时间内反复失效仍受三次限制
        private static void SettleHeldPlacement(UnifiedSchedulingPhase phase, long now)
        {
            if (phase.PlacedAt != 0 && now - phase.PlacedAt >= TimeSpan.FromSeconds(60).Ticks) phase.InitialAttempts = 0;
            phase.PlacedAt = 0;
        }

        // 复用现有维护节拍，只有分组生效后才读取累计空闲时间。无需枚举线程或启动采集会话。
        private static bool PairLoadEased(UnifiedSchedulingPhase phase, long now)
        {
            if (phase.PairScope == 0) return false;
            long elapsed = now - phase.PairSampleAt;
            if (phase.PairSampleAt != 0 && elapsed >= 0
                && elapsed < TimeSpan.FromSeconds(RenderIsolationPlan.PairReviewSeconds).Ticks) return false;
            var previous = phase.CpuStart;
            var current = ReadRenderProcessors();
            phase.CpuStart = current;
            phase.PairSampleAt = now;
            if (previous.Idle == null || current.Idle == null) return false;
            var load = RenderIsolationPlan.MeasureProcessors(previous, current, elapsed, CpuTopology.AllMask, true);
            return RenderIsolationPlan.PairLoadEased(phase.PairScope, CpuTopology.PhysicalCoreMasks(), load);
        }

        private bool ReconcileInactiveRenderPlan(CriticalRuntimeSource source, UnifiedSchedulingPhase phase,
            ThreadLayoutCaptureRequest request, long now, bool loadEased = false)
        {
            if (criticalSession.ThreadHasExited)
            {
                SettleHeldPlacement(phase, now);
                // 未知读值不会撤回原绑定或启动角色替换。
                phase.RoleExitPending = true;
                phase.RoleReviewAllowed = true;
                ReviewExitedRoles(source, phase, request, now);
                return true;
            }
            // 仅靠分组通过的计划仍须通过负载门槛才能单独绑渲染线程。
            // 普通双核已经独立达标，第三核的线程退出时维持原行为。
            bool partnerGone = phase.LoadPending && criticalSession.MainLogicExited;
            if (!loadEased && !partnerGone && criticalSession.HasActiveOriginalPlan(criticalPlan)) return false;

            SettleHeldPlacement(phase, now);
            string detail = loadEased ? Logger.Text("性能核负载已下降，撤回高负载分组",
                "Performance core load eased, withdrawing the paired placement") : partnerGone ? Logger.Text("主逻辑线程已退出，撤回高负载分组",
                "Main thread exited, withdrawing the paired placement") : Logger.Format("原渲染绑定计划已失效，原因={0} {1}；{2}",
                "Original render affinity plan is inactive, reason={0} {1}; {2}",
                criticalSession.Status, criticalSession.LastFailureKind, criticalSession.Detail);
            phase.RefreshRenderTarget = true;
            phase.NextInitial = Math.Max(phase.NextInitial, now + TimeSpan.FromSeconds(10).Ticks);
            unifiedClearCoreCoverageKnown = false;
            unifiedClearedWorkers = unifiedClearCoreQuickScans = 0;
            unifiedNextClearCoreScan = 0;
            unifiedClearCoreNote = "";
            bool restored = WithdrawCriticalThreadsLocked(detail);
            PublishUnifiedStateDetail(source, restored ? "observing" : "recovery-pending", detail
                + (restored ? Logger.Text("；原归属已结清，等待重新核验原角色", "; original ownership settled, waiting to reverify the original role")
                    : Logger.Text("；原归属尚未结清，暂停新增绑定", "; original ownership not settled, new bindings paused")),
                false, !restored, true, restored ? phase.FinalFailureKey : "lib.runtime.affinity.recovery");
            return true;
        }

        private void ReviewExitedRoles(CriticalRuntimeSource source, UnifiedSchedulingPhase phase, ThreadLayoutCaptureRequest request, long now)
        {
            if (!WithdrawCriticalThreadsLocked(Logger.Text("关键角色已退出，先撤回原计划及清核限制，再检查剩余复核预算", "critical role exited; withdrawing the original plan and core-clearing limits before checking the remaining review budget")))
            {
                PublishUnifiedState(source, "recovery-pending", Logger.Text("关键角色退出；原计划恢复未结清，未启动新角色观察或写入", "critical role exited; restore of the original plan is unsettled; no new role observation or writes started"), false, true);
                return;
            }
            phase.RoleExitPending = false;
            phase.Roles = null;
            phase.RefreshRenderTarget = false;
            phase.RenderTarget = phase.MainLogicTarget = 0; phase.RenderClear = false; phase.AffinityNote = null;
            // 恢复结清后才能使新证据获得准入资格 沿用原阶段全部预算 不沿用旧线程的原值或核心选择
            bool queued = phase.RoleReviewAllowed && request != null && request.RequestRenderRoleReview(now);
            phase.RoleReviewAllowed = false;
            phase.ObservationOnly = !queued;
            phase.FinalFailureKey = queued && phase.InitialAttempts < 3 ? null : "lib.runtime.affinity.exited";
            phase.Evidence = queued ? Logger.Text("原角色退出，原计划及清核归属已结清；等待新角色证据", "original role exited; original plan and core-clearing ownership settled; waiting for new role evidence")
                : Logger.Text("原角色退出；暂时无法复核，原计划及清核归属已结清", "original role exited; review currently unavailable; original plan and core-clearing ownership settled");
            unifiedClearCoreCoverageKnown = false;
            unifiedClearedWorkers = unifiedClearCoreQuickScans = 0; unifiedClearCoreNote = "";
            unifiedNextRoleCheck = unifiedNextClearCoreScan = 0;
            PublishUnifiedStateDetail(source, "observing", phase.ObservationOnly ? phase.Evidence
                : Logger.Text("原计划已结清；重新识别新角色，不凭新线程号沿用旧原值", "original plan settled; identifying the new role again without carrying old original values over by new thread ID"), false, false, true, phase.FinalFailureKey);
        }

        private bool TryPlaceMainLogic(CriticalRuntimeSource source, UnifiedSchedulingPhase phase, HardThreadIdentity logic)
        {
            ulong mask = phase.MainLogicTarget;
            phase.MainLogicTarget = 0;
            ulong reserved = AutoCores.WholeCores(AutoCores.LiveAllocated() & ~CoreIsolationClient.ActiveMask, CpuTopology.PhysicalCoreMasks());
            if (mask == 0 || (reserved & mask) != 0 || (mask & ~criticalPlan.Workers) != 0) return false;
            HardThreadPlan updated;
            if (!criticalSession.TryAddMainLogic(criticalPlan, new HardThreadChoice(logic, mask), out updated))
            {
                Logger.Info(Logger.Format("游戏调度 {0} 主逻辑线程 {1} 未通过分核核验", "Game scheduling {0} main thread {1} did not pass placement checks", source.Name, logic.Key));
                return false;
            }
            criticalPlan = updated;
            Logger.Info(Logger.Format("游戏调度 {0} 渲染线程 {1} 使用 {2}，主逻辑线程 {3} 使用 {4}，其他游戏线程范围不变",
                "Game scheduling {0} renderer {1} on {2}, main thread {3} on {4}, other game threads unchanged",
                source.Name, phase.Roles[0].Key, TargetProcessors(phase.RenderTarget), logic.Key, TargetProcessors(mask)));
            return true;
        }

        private void StartUnifiedThreadControl(CriticalRuntimeSource source, UnifiedSchedulingPhase phase, HardThreadIdentity pairedLogic)
        {
            IntPtr process = Native.OpenProcess(0x1000, false, source.Pid);
            if (process == IntPtr.Zero)
            {
                int error = Marshal.GetLastWin32Error();
                throw new Win32Exception(error, Logger.Format("游戏进程查询句柄不可用 错误码={0}", "Game process query handle unavailable code={0}", error));
            }
            try
            {
                ulong mask = 0;
                if (!Native.TryQueryAffinity(process, out mask) || mask == 0)
                    throw new InvalidOperationException(Logger.Text("游戏当前允许范围不可核验", "Game's current allowed range cannot be verified"));
                var pass = new BoostPass { RendererPid = source.Pid, RendererCreation = source.Birth, RendererName = source.Name };
                CriticalThreadTargetLease target = CreateCriticalThreadTarget(pass, process, source.Rule, source.Profile, source.RuleText,
                    mask, source.Epoch, source.Serial, phase.RenderClear);
                if (target == null) throw new InvalidOperationException(Logger.Text("游戏身份、范围或当前用户规则未通过写入授权核验", "Game identity, range or current user rule failed write authorization verification"));
                criticalSession = CriticalThreadHardAffinitySession.OpenNative(target);
                criticalSession.UseWorkerAdmissionBudget(phase.WorkerAdmissionBudget);
                criticalRestorationConfirmed = false;
                criticalThreadResidue = true;
                unifiedClearedWorkers = 0;
                unifiedClearCoreCoverageKnown = false;
                unifiedClearCoreNote = "";
                HardThreadChoice[] choices = { new HardThreadChoice(phase.Roles[0], phase.RenderTarget) };
                if (phase.RenderClear && phase.ClearCoreFailures < 3) ApplyClearCore(source, phase, choices);
                else
                {
                    criticalPlan = criticalSession.CreatePlan(choices, false, phase.RenderClear, null, true);
                    if (!criticalSession.Apply(criticalPlan, phase.Roles, HardThreadCoverage.CandidatesOnly))
                        throw new HardThreadOperationException(criticalSession.LastFailureKind,
                            Logger.Text("渲染线程首次固定未核验：", "Initial render thread pin not verified: ") + criticalSession.Detail) { CandidateHasCpuSets = criticalSession.CandidateHasCpuSets };
                }
                if (pairedLogic != null && !TryPlaceMainLogic(source, phase, pairedLogic))
                    throw new HardThreadOperationException(criticalSession.LastFailureKind,
                        Logger.Text("主逻辑分组未核验，撤回本次绑定", "Main thread placement unverified, releasing both groups"));
                PublishBackgroundCoreReservation(source);
                if (threadLayoutCapture != null) threadLayoutCapture.MarkApplied(AutoCores.NowTicks);
                unifiedNextAudit = 0;
                PublishUnifiedState(source, "coverage-pending", Logger.Text("角色已冻结；亲和性逐线程核验；", "Roles frozen; affinity verified per thread; ") + phase.Evidence
                    + Logger.Text("；已接管字段运行期持续纠偏，未新增 ETW 或角色重选次数", "; managed fields are continuously corrected at runtime, no extra ETW or role reselection attempts"), false, false);
            }
            catch
            {
                // 首次接管失败沿用同一有限阶段 先结算在途写入与恢复 不能丢掉对象再新建补次数
                if (RestoreCriticalThreadsLocked()) criticalPlan = null;
                throw;
            }
            finally { Native.CloseHandle(process); }
        }

        // 日志里的目标 CPU 单个写成 CPU2 手动多选写成 CPU2,4 这样的列表
        private static string TargetProcessors(ulong mask)
        {
            return (mask & (mask - 1)) == 0 ? CriticalThreadRule.ProcessorName(mask) : "CPU" + CpuTopology.DescribeRanges(mask);
        }

        private static string StrategyName(CriticalThreadRule rule)
        {
            string name = rule.IsManualPin ? Logger.Text("手动亲和性", "Manual affinity") : Logger.Text("自动双核", "Auto dual core");
            return name + (rule.ClearCore ? Logger.Text("+整核避让", "+whole-core avoidance") : "");
        }

        private static ulong ChooseDualRenderCores(ulong allowed, ulong[] physical, out string reason)
        { return RenderIsolationPlan.ChooseDual(allowed, physical, CpuTopology.PerfMask, CpuTopology.CriticalPlacementPreferredMask, out reason, CpuTopology.L3Masks()); }

        // 固定目标的位数 手动是 1 到 4 个逻辑 CPU 自动双核是两颗物理核的 2 到 4 个逻辑 CPU 返回空表示合规
        private static string RenderTargetShapeError(CriticalThreadRule rule, ulong target)
        {
            int count = AutoCores.CountBits(target);
            if (rule.IsManualPin)
                return count >= 1 && count <= CriticalThreadRule.MaximumIsolated ? null
                    : Logger.Text("手动所选 CPU 有 ", "Manual selection has ") + count + Logger.Text(" 个，只支持 1 到 ", " CPUs; only 1 to ") + CriticalThreadRule.MaximumIsolated + Logger.Text(" 个", " are supported");
            return count >= 2 && count <= CriticalThreadRule.MaximumIsolated ? null
                : Logger.Text("自动双核选出的目标不是两颗物理核（0x", "the auto dual core target is not two physical cores (0x") + target.ToString("X") + Logger.Text("）", ")");
        }

        // 开始观察前只核验固定条件 实时进程范围和核心占用留到准入时核验
        private string RenderAffinityPreflightError(CriticalRuntimeSource source)
        {
            ulong all = CpuTopology.AllMask;
            ulong[] physical = CpuTopology.PhysicalCoreMasks();
            if (IntPtr.Size != 8 || CpuTopology.MultiGroup || !CpuTopology.TopologySourcesAgree
                || CpuTopology.AllMaskReconciled || all == 0 || physical.Length == 0)
                return Logger.Text("处理器拓扑不可核验", "Processor topology cannot be verified");
            CriticalThreadRule rule = source.Rule;
            if (rule.IsManualPin && rule.Topology != ManualCorePlan.Stamp(all, physical))
                return Logger.Text("处理器拓扑已变化，请重新选择手动 CPU", "Processor topology changed, choose the manual CPUs again");
            CriticalThreadAllowedRange scope;
            lock (sync) scope = CriticalThreadAllowedRange.FromProfile(CriticalPreferenceProfileLocked(source.Profile),
                all, physical, 0, AutoCores.Supported, true);
            if (scope.Error != null) return scope.Error;
            return rule.IsManualPin && (rule.ManualMask & scope.Mask) != rule.ManualMask
                ? Logger.Text("所选 CPU 不在本局配置的游戏核心范围内", "Selected CPUs are outside this session's configured game core range")
                : null;
        }

        // 自动双核与手动的选核 自动双核选两颗最合适的物理核 手动核验所选 CPU 仍在游戏范围内
        // 只在准入或重新接管前选核；重新接管可等待当前进程范围和占用变化。
        private void PrepareRenderAffinity(CriticalRuntimeSource source, UnifiedSchedulingPhase phase)
        {
            PrepareRenderTargets(source, phase, false);
        }

        private void PrepareRenderTargets(CriticalRuntimeSource source, UnifiedSchedulingPhase phase, bool paired)
        {
            bool rebuilding = phase.RefreshRenderTarget;
            // 分组重试也刚完成了一个新窗口。普通重建没有新采样，不能复用旧数据。
            var load = (paired || !rebuilding) && RenderLoadGated(source.Rule) ? phase.CpuLoad : default(RenderIsolationPlan.ProcessorLoad);
            phase.CpuLoad = default(RenderIsolationPlan.ProcessorLoad);
            phase.RefreshRenderTarget = false;
            phase.RenderTarget = phase.MainLogicTarget = 0;
            phase.RenderClear = false;
            phase.AffinityNote = null;
            string skipped = Logger.Text("本局不固定核心", "no core pinned this session") + (source.Rule.ClearCore ? Logger.Text("、不清核", ", no core clearing") : "");
            if (CpuTopology.MultiGroup || !CpuTopology.TopologySourcesAgree || CpuTopology.AllMaskReconciled)
            { phase.AffinityNote = Logger.Text("处理器拓扑不可核验，", "Processor topology cannot be verified, ") + skipped; return; }
            ulong mask;
            if (!ReadCriticalProcessMask(source.Pid, source.Birth, out mask) || mask == 0)
            {
                RenderTargetUnavailable(phase, rebuilding, skipped,
                    Logger.Text("游戏当前进程范围不可核验", "The game's current process range cannot be verified"));
                return;
            }
            CriticalThreadAllowedRange scope;
            lock (sync) scope = CriticalThreadAllowedRange.For(CriticalPreferenceProfileLocked(source.Profile));
            if (scope.Error != null)
            { phase.AffinityNote = Logger.Text("游戏核心范围未确认（", "Game core range not confirmed (") + scope.Error + Logger.Text("），", "), ") + skipped; return; }
            ulong[] physical = CpuTopology.PhysicalCoreMasks();
            ulong reserved = AutoCores.WholeCores(AutoCores.LiveAllocated() & ~CoreIsolationClient.ActiveMask, physical);
            ulong allowed = mask & scope.Mask & ~reserved;
            string reason;
            ulong target;
            if (source.Rule.IsManualPin)
            {
                // 手动选核只在保存时的处理器拓扑上有效 所选 CPU 必须都在游戏当前可用 且未被其他调度占用的范围内
                ulong chosen = source.Rule.ManualMask;
                if (source.Rule.Topology != ManualCorePlan.Stamp(CpuTopology.AllMask, physical))
                { phase.AffinityNote = Logger.Text("处理器拓扑已变化，手动选核作废，请重新选择；", "Processor topology changed, manual core selection is void, please choose again; ") + skipped; return; }
                string shape = RenderTargetShapeError(source.Rule, chosen);
                if (shape != null) { phase.AffinityNote = shape + Logger.Text("，", ", ") + skipped; return; }
                if ((chosen & allowed) != chosen)
                {
                    bool canReturn = rebuilding && (chosen & scope.Mask) == chosen;
                    string unavailable = canReturn
                        ? Logger.Text("所选 CPU 暂不在游戏当前进程范围内，或已被其他调度占用", "Selected CPUs are temporarily outside the game's process range or reserved by other scheduling")
                        : Logger.Text("所选 CPU 不在游戏当前可用范围内或已被其他调度占用", "Selected CPUs are outside the game's current usable range or taken by other scheduling");
                    RenderTargetUnavailable(phase, canReturn, skipped, unavailable);
                    return;
                }
                target = chosen;
            }
            else
            {
                bool sharedL3;
                ulong[] domains = CpuTopology.L3Masks();
                ulong preferred = CpuTopology.CriticalPlacementPreferredMask;
                target = RenderIsolationPlan.ChooseDualByLoad(allowed, physical, CpuTopology.PerfMask, preferred,
                    load, domains, out sharedL3, out reason);
                if (target == 0)
                {
                    string configuredReason;
                    bool canReturn = rebuilding && allowed != scope.Mask && ChooseDualRenderCores(scope.Mask, physical, out configuredReason) != 0;
                    RenderTargetUnavailable(phase, canReturn, skipped,
                        Logger.Text("未选出可用核心（", "No usable core chosen (") + reason + Logger.Text("）", ")"));
                    return;
                }
                string shape = RenderTargetShapeError(source.Rule, target);
                if (shape != null) { phase.AffinityNote = shape + Logger.Text("，", ", ") + skipped; return; }
                phase.MainLogicTarget = paired
                    ? RenderIsolationPlan.ChooseBusyLogicPair(allowed, target, physical, CpuTopology.PerfMask, load, domains, out phase.PairScope)
                    : RenderIsolationPlan.ChooseMainLogic(allowed, target, physical, CpuTopology.PerfMask, preferred, load, domains);
                if (paired && phase.MainLogicTarget == 0) return;
                if (sharedL3) phase.AffinityNote = Logger.Text("两颗物理核共享三级缓存", "Both physical cores share L3 cache");
                if ((load.Busy | load.Interrupt) != 0)
                {
                    ulong candidates = AutoCores.WholeCores(allowed, physical);
                    if ((load.Busy & candidates) != 0)
                        phase.Evidence += Logger.Text("；同档优先避开高占用物理核", "; preferred less busy physical cores within each tier");
                    if ((load.Interrupt & candidates) != 0)
                        phase.Evidence += Logger.Text("；同档且繁忙程度相同时优先避开中断和 DPC 占用较高的物理核", "; preferred cores with lower interrupt and DPC load within the same tier and busy class");
                }
            }
            if (source.Rule.ClearCore)
            {
                ulong core = AutoCores.WholeCores(target, physical);
                phase.RenderClear = RenderIsolationPlan.LeavesRoomForOthers(allowed, physical, core);
                if (!phase.RenderClear) phase.AffinityNote = Logger.Text("整核避让后其他线程不足两颗物理核，本局不避让", "Whole-core avoidance would leave other threads fewer than two physical cores, no avoidance this session");
            }
            phase.RenderTarget = target;
        }

        private static void RenderTargetUnavailable(UnifiedSchedulingPhase phase, bool retry, string skipped, string reason)
        {
            phase.RefreshRenderTarget = retry;
            phase.AffinityNote = reason + (retry ? Logger.Text("；等待下一轮", "; waiting for the next check") : Logger.Text("，", ", ") + skipped);
        }

        // 先核验渲染绑定，再把已核验的物理核交给独立的清核接纳。
        private void ApplyClearCore(CriticalRuntimeSource source, UnifiedSchedulingPhase phase, HardThreadChoice[] choices)
        {
            criticalPlan = criticalSession.CreatePlan(choices, true, true);
            if (!criticalSession.ApplyRenderPlan(criticalPlan))
                throw new HardThreadOperationException(criticalSession.LastFailureKind,
                    Logger.Text("渲染线程首次固定未核验：", "Initial render thread pin not verified: ") + criticalSession.Detail) { CandidateHasCpuSets = criticalSession.CandidateHasCpuSets };
            unifiedNextClearCoreScan = 0;
            unifiedClearCoreQuickScans = 0;
            AdmitClearCoreNewcomers(source, phase, AutoCores.NowTicks, true);
            if (criticalSession.ThreadHasExited || !criticalSession.HasActiveOriginalPlan(criticalPlan))
                throw new HardThreadOperationException(criticalSession.LastFailureKind, criticalSession.Detail);
            if (ClearCoreCoverageVerified() && criticalSession.RendererPlacementVerified(criticalPlan))
                Logger.Success(() => Logger.Format("游戏调度 {0} 清核已生效：渲染线程固定到 {1}，其余 {2} 个线程让出所在物理核，可用范围=0x{3}{4}；退局逐线程恢复原值", "Game scheduling {0} core clearing active: render thread pinned to {1}, the other {2} threads yield their physical cores, allowedMask=0x{3}{4}; exit restores original values per thread", source.Name, TargetProcessors(choices[0].Mask), unifiedClearedWorkers, criticalPlan.Workers.ToString("X"), unifiedClearCoreNote));
        }

        // 批内须包含原角色；持久回执和只读放置共用容量。已排除的线程不占新成员名额。
        private static HardThreadIdentity[] ClearCoreBatch(ThreadTimes sample, HardThreadPlan plan, HashSet<string> placed,
            int occupiedSlots, ISet<string> excluded, out HardThreadCoverage coverage, out int uncovered)
        {
            coverage = HardThreadCoverage.Partial;
            uncovered = 0;
            if (sample == null || !CriticalThreadRuntimePolicy.ValidShape(sample)) return new HardThreadIdentity[0];
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var candidates = new List<HardThreadIdentity>();
            var known = new List<HardThreadIdentity>();
            var fresh = new List<HardThreadIdentity>();
            int newCandidates = 0, excludedWorkers = 0;
            for (int index = 0; index < sample.Ids.Length; index++)
            {
                if (sample.Ids[index] <= 0 || sample.Ids[index] > int.MaxValue || sample.Created[index] <= 0) continue;
                var thread = new HardThreadIdentity((int)sample.Ids[index], sample.Created[index]);
                if (!seen.Add(thread.Key)) return new HardThreadIdentity[0];
                if (plan.IsCandidate(thread))
                {
                    candidates.Add(thread);
                    if (!placed.Contains(thread.Key)) newCandidates++;
                }
                else if (placed.Contains(thread.Key)) known.Add(thread);
                else if (excluded != null && excluded.Contains(thread.Key)) excludedWorkers++;
                else fresh.Add(thread);
            }
            if (candidates.Count != plan.Choices.Length) return new HardThreadIdentity[0];
            int room = Math.Max(0, CriticalThreadHardAffinitySession.MaximumPlacementSlots - occupiedSlots - newCandidates);
            uncovered = Math.Max(0, fresh.Count - room);
            if (uncovered == 0 && excludedWorkers == 0 && seen.Count == sample.Ids.Length)
            {
                coverage = HardThreadCoverage.Complete;
                return known.Concat(fresh).Concat(candidates).ToArray();
            }
            return fresh.Take(room).Concat(candidates).ToArray();
        }

        private void RefreshClearCoreNote(ThreadTimes sample, int uncovered)
        {
            HardThreadOwnership[] receipts = criticalSession.ActiveReceipts;
            unifiedClearedWorkers = receipts.Count(receipt => !criticalPlan.IsCandidate(receipt.Thread));
            var covered = new HashSet<string>(receipts.Select(receipt => receipt.Thread.Key), StringComparer.Ordinal);
            unifiedClearCoreCoverageKnown = uncovered == 0 && CriticalThreadRuntimePolicy.ValidShape(sample);
            if (unifiedClearCoreCoverageKnown)
                for (int index = 0; index < sample.Ids.Length; index++)
                    if (sample.Ids[index] <= 0 || sample.Ids[index] > int.MaxValue || sample.Created[index] <= 0
                        || !covered.Contains(new HardThreadIdentity((int)sample.Ids[index], sample.Created[index]).Key))
                    { unifiedClearCoreCoverageKnown = false; break; }
            int skipped = criticalSession.SkippedThreads;
            unifiedClearCoreNote = (skipped == 0 ? "" : Logger.Text("；", "; ") + skipped + Logger.Text(" 个线程读不到或原范围只在目标核，已跳过", " threads unreadable or originally confined to the target cores, skipped"))
                + (uncovered == 0 ? "" : Logger.Text("；会话记录行数已满，", "; session journal rows full, ") + uncovered + Logger.Text(" 个线程未接纳", " threads not admitted"))
                + Logger.Text("；游戏线程总数=", "; totalGameThreads=") + sample.Ids.Length;
        }

        // 新线程的检查间隔 整批落盘后没有新线程就不写盘
        internal static int ClearCoreScanSeconds = 3;

        // 前台定期检查新增线程 覆盖不完整时提前补扫 接纳累计失败三次后停止新增 保留已生效设置
        private void AdmitClearCoreNewcomers(CriticalRuntimeSource source, UnifiedSchedulingPhase phase, long now, bool firstScan = false)
        {
            if (PauseWorkerAdmissionForRecovery()) return;
            if (phase.ClearCoreFailures >= 3 || now < unifiedNextClearCoreScan || smartSwitchedOut || RendererForegroundPid() != source.Pid
                || !criticalSession.RendererPlacementVerified(criticalPlan)) return;
            unifiedNextClearCoreScan = now + TimeSpan.FromSeconds(ClearCoreScanSeconds).Ticks;
            try
            {
                unifiedClearCoreCoverageKnown = false;
                ThreadTimes all = ProcessSnapshotSource.SampleThreadIdentities(source.Pid, source.Birth, firstScan ? 0 : 1500);
                if (!CriticalThreadRuntimePolicy.Valid(all, source.Birth, AutoCores.NowTicks))
                {
                    unifiedClearCoreNote = Logger.Text("；清核线程快照暂未核验", "; core-clearing thread snapshot has not been verified");
                    ScheduleClearCoreScan(now, 0);
                    return;
                }
                HashSet<string> placed = criticalSession.KnownPlacementKeys();
                var liveIdentities = new HashSet<string>(StringComparer.Ordinal);
                for (int index = 0; index < all.Ids.Length; index++)
                    liveIdentities.Add(new HardThreadIdentity((int)all.Ids[index], all.Created[index]).Key);
                if (criticalPlan.Choices.Any(choice => !liveIdentities.Contains(choice.Thread.Key)))
                {
                    unifiedClearCoreNote = Logger.Text("；清核快照暂缺原渲染角色", "; core-clearing snapshot temporarily lacks the original renderer");
                    ScheduleClearCoreScan(now, 0);
                    return;
                }
                phase.WorkerAdmissionBudget.RetireMissing(liveIdentities);
                int newcomers = liveIdentities.Count(identity => !placed.Contains(identity) && !phase.WorkerAdmissionBudget.Excluded.Contains(identity));
                if (newcomers == 0) { RefreshClearCoreNote(all, 0); ScheduleClearCoreScan(now, 0); return; }
                HardThreadCoverage coverage;
                int uncovered;
                HardThreadIdentity[] batch = ClearCoreBatch(all, criticalPlan, placed, criticalSession.PlacementSlotCount,
                    phase.WorkerAdmissionBudget.Excluded, out coverage, out uncovered);
                // 关键角色退出由运行期核验处理 行数用完属于覆盖不足 都不算接纳失败
                if (batch.Length <= criticalPlan.Choices.Length)
                {
                    if (batch.Length == 0)
                        unifiedClearCoreNote = Logger.Text("；清核快照缺少原渲染角色或线程身份重复", "; core-clearing snapshot lacks the original renderer or contains duplicate identities");
                    else unifiedClearCoreNote = Logger.Text("；会话记录行数已满，", "; session journal rows full, ") + newcomers + Logger.Text(" 个新线程未接纳；游戏线程总数=", " new threads not admitted; totalGameThreads=") + all.Ids.Length;
                    return;
                }
                if (criticalSession.AdmitNewThreads(batch, coverage)) { RefreshClearCoreNote(all, uncovered); ScheduleClearCoreScan(now, uncovered); }
                else if (!PauseWorkerAdmissionForRecovery() && criticalSession.RendererPlacementVerified(criticalPlan))
                    RecordClearCoreFailure(phase, criticalSession.Detail);
            }
            catch (Exception error)
            {
                if (!PauseWorkerAdmissionForRecovery() && criticalSession.HasActiveOriginalPlan(criticalPlan))
                    RecordClearCoreFailure(phase, error.Message);
                Logger.RepeatedWarn("unified-clear-core", Logger.Format("清核接纳新线程未完成： {0}", "Core clearing admission of new threads did not complete: {0}", error.Message));
            }
        }

        private bool PauseWorkerAdmissionForRecovery()
        {
            if (!criticalSession.WorkerRecoveryPending && !criticalSession.WorkerReclamationPending) return false;
            unifiedClearCoreCoverageKnown = false;
            unifiedNextClearCoreScan = 0;
            unifiedClearCoreNote = Logger.Text("；", "; ") + (criticalSession.WorkerRecoveryPending
                ? criticalSession.WorkerRecoveryDetail : criticalSession.WorkerReclamationDetail);
            return true;
        }

        private bool ClearCoreCoverageVerified()
        { return unifiedClearCoreCoverageKnown && criticalSession != null && !criticalSession.WorkerRecoveryPending && !criticalSession.WorkerReclamationPending; }

        // 覆盖不完整时允许 2 秒后补扫
        // 补扫最多连续两次 仍不完整（读不到或只能跑在目标核的线程）就回到 10 秒一轮 扫描不会因此变密
        private void ScheduleClearCoreScan(long now, int uncovered)
        {
            bool quick = !unifiedClearCoreCoverageKnown && uncovered == 0 && unifiedClearCoreQuickScans < 2;
            if (unifiedClearCoreCoverageKnown) unifiedClearCoreQuickScans = 0;
            else if (quick) unifiedClearCoreQuickScans++;
            unifiedNextClearCoreScan = now + TimeSpan.FromSeconds(quick ? 2 : ClearCoreScanSeconds).Ticks;
        }

        private void RecordClearCoreFailure(UnifiedSchedulingPhase phase, string detail)
        {
            unifiedClearCoreCoverageKnown = false;
            phase.ClearCoreFailures++;
            unifiedClearCoreNote = Logger.Text("；新线程接纳失败 ", "; new thread admission failed ") + phase.ClearCoreFailures + Logger.Text("/3：", "/3: ") + detail
                + (phase.ClearCoreFailures >= 3 ? Logger.Text("；已停止接纳新线程，已生效的固定与清核保持", "; new thread admission stopped, active pinning and core clearing kept") : "");
            if (phase.ClearCoreFailures == 3)
                Logger.WarnFormat("清核已停止接纳新线程，保留现有绑定 原因={0}", "Core clearing stopped admitting new threads; existing bindings kept. Reason={0}", detail);
        }

        private string DescribeUnifiedAffinity(UnifiedSchedulingPhase phase, bool maskKnown)
        {
            string note = string.IsNullOrEmpty(phase.AffinityNote) ? "" : Logger.Text("；", "; ") + phase.AffinityNote;
            if (criticalPlan == null) return Logger.Text("宽域，未接管掩码", "Wide scope, mask not managed") + note;
            if (!maskKnown) return criticalSession.LastRuntimeDetail + note;
            string bound = Logger.Text("指定 CPU 已读回", "Assigned CPU read back");
            HardThreadChoice logic = criticalPlan.MainLogic;
            if (logic != null)
                bound += criticalSession.MainLogicExited ? Logger.Text("，主逻辑线程已退出", ", main thread exited")
                    : criticalSession.VerifiedPlacementMask(logic.Thread) == logic.Mask
                        ? Logger.Text("，主逻辑线程使用 ", ", main thread on ") + TargetProcessors(logic.Mask)
                        : Logger.Text("，主逻辑线程范围待核验", ", main thread placement unconfirmed");
            if (!criticalPlan.RequireWorkerCoverage)
                return bound + Logger.Text("；未清核，非整核独占", "; no core clearing, not whole-core exclusive")
                    + (phase.RenderClear && phase.ClearCoreFailures >= 3 ? Logger.Text("；清核接纳次数已用完", "; core-clearing admission attempts used up") : "") + note;
            ulong cleared = 0;
            foreach (HardThreadChoice choice in criticalPlan.Choices)
                foreach (ulong core in CpuTopology.PhysicalCoreMasks())
                    if ((core & choice.Mask) != 0) cleared |= core;
            return bound + (ClearCoreCoverageVerified() ? Logger.Text("；清核：其余 ", "; core clearing: the other ")
                : Logger.Text("；清核覆盖未完整核验，已确认 ", "; core-clearing coverage is incomplete; verified "))
                + unifiedClearedWorkers + Logger.Text(" 个线程已让出 CPU", " threads vacated CPU") + CpuTopology.DescribeRanges(cleared)
                + unifiedClearCoreNote + note;
        }

        private void PublishUnifiedState(CriticalRuntimeSource source, string state, string detail, bool applied, bool recoveryPending)
        { PublishUnifiedStateDetail(source, state, detail, applied, recoveryPending, true); }

        private void PublishUnifiedStateDetail(CriticalRuntimeSource source, string state, string detail, bool applied, bool recoveryPending, bool log,
            string libraryFailureKey = null, bool review = false)
        {
            if (source == null) return;
            long now = AutoCores.NowTicks;
            string owner = source.Serial + "|" + source.Pid + "|" + source.Birth + "|" + source.Rule.Encode();
            if (unifiedStateLog.AdmitTransition(owner, state, log))
            {
                Logger.Info(Logger.Format("游戏调度 状态={0} 游戏={1} PID={2} 创建={3} 规则={4}；{5}", "Game scheduling state={0} game={1} PID={2} birth={3} rule={4}; {5}", state, source.Name, source.Pid, source.Birth, source.Rule.Encode(), detail));
            }
            ulong verifiedRenderMask = 0;
            if (!recoveryPending && source.Rule.PinsRenderThread && criticalPlan != null && criticalSession != null
                && criticalSession.RendererPlacementVerified(criticalPlan))
                foreach (HardThreadChoice choice in criticalPlan.Choices)
                    verifiedRenderMask |= criticalSession.VerifiedPlacementMask(choice.Thread);
            bool cleared = applied && criticalPlan != null && criticalPlan.RequireWorkerCoverage;
            bool partial = cleared && !ClearCoreCoverageVerified();
            int workers = cleared ? unifiedClearedWorkers : 0;
            CriticalThreadCoverageState coverage = partial ? CriticalThreadCoverageState.WorkersPartial
                : cleared ? CriticalThreadCoverageState.WorkersSnapshotComplete
                : applied ? CriticalThreadCoverageState.CandidatesOnly : CriticalThreadCoverageState.None;
            CriticalThreadUiState previous = criticalThreadUi;
            if (previous != null && state == unifiedLastState && libraryFailureKey == previous.LibraryFailureKey
                && verifiedRenderMask == previous.RenderPlacementMask && applied == previous.Applied && recoveryPending == previous.Pending
                && coverage == previous.Coverage && workers == previous.Workers && now < unifiedNextUiPublish) return;
            unifiedNextUiPublish = now + TimeSpan.FromSeconds(2).Ticks;
            unifiedLastState = state;
            string uiDetail = detail;
            if (Lang.Cur == Lang.TraditionalChinese)
                uiDetail = Lang.ToTraditionalChinese(uiDetail);
            else if (!Lang.IsChineseUi(Lang.Cur))
            {
                uiDetail = state == "active" ? ThreadLayoutDescriptions.Text("", "Managed fields were read back. Saved rules remain under continuous correction.", "管理項目の読み戻しを確認しました。保存したルールを継続的に維持します。")
                    : state == "off" ? ThreadLayoutDescriptions.Text("", "Game scheduling is off; owned settings were restored.", "ゲームスケジューリングは無効で、所有する設定を復元しました。")
                    : recoveryPending ? ThreadLayoutDescriptions.Text("", "New writes stopped; restoration is awaiting verification.", "新規書き込みを停止し、復元の確認を待っています。")
                    : state == "unsupported" ? ThreadLayoutDescriptions.Text("", "This thread-control stage could not be started. Existing recovery ownership is retained; background governance is unaffected.", "")
                    : state == "observing" ? ThreadLayoutDescriptions.Text("", "No new thread control is active. Observation and restoration details are recorded in the log.", "")
                    : ThreadLayoutDescriptions.Text("", "Some fields are unverified or contested. The saved rule is retained; see the log for the affected field.", "一部の項目が未確認または競合中です。保存したルールを維持し、対象項目はログに記録します。");
                if (partial)
                    uiDetail = ThreadLayoutDescriptions.Text("渲染线程已核验，清核覆盖仍不完整。", "Render affinity read back. Core-clearing coverage is incomplete.", "レンダースレッドの固定を確認しました。コア回避の適用は一部に限られます。");
            }
            if (review)
                uiDetail = ThreadLayoutDescriptions.Text("复查时画面提交次数比绑核前少至少 20%。建议在同一场景关闭自动双核做对比，若更流畅可恢复原方案。",
                    "At least 20% fewer frame submissions at recheck. Compare the same scene with auto dual core off and revert if smoother.",
                    "再確認時の描画送信数が固定前より20%以上減少しました。同じ場面で自動デュアルコアをオフにし、滑らかになる場合は元に戻してください。") + " " + uiDetail;
            PublishCriticalThreadState(source, state, uiDetail, applied, recoveryPending, workers, now, coverage, false, libraryFailureKey, verifiedRenderMask);
        }
    }
}
