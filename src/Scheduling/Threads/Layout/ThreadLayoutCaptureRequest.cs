using System;
using System.Globalization;

namespace PaviseApp
{
    // 只在游戏前台采集 开局提交稀少时提早复查一次 其余失败每 30 秒重试
    internal sealed class ThreadLayoutCaptureRequest
    {
        private enum BaselineState { Pending, StartupRetry, CoolingDown, WaitingForReservation, Frozen, Intervened }
        private readonly object gate = new object();
        private readonly Action<string, string, bool> report;
        internal readonly int Pid;
        internal readonly long Birth;
        internal readonly string Identity;
        private readonly FrameLayoutCapture capture;
        internal FrameLayoutCapture Capture
        {
            get
            {
                lock (gate)
                    return capture == FrameLayoutCapture.Render && (verifying || attempts > 1)
                        ? FrameLayoutCapture.Presenter : capture;
            }
        }
        private HardThreadIdentity mainLogic;
        private long mainLogicObserved;
        private readonly long createdAt;
        private BaselineState baselineState;
        private bool capturing, canceled, foreground = true, captureForegroundLost, roleReview;
        private long appliedAt, nextBaselineAt, foregroundSince, lastIdentitySnapshot;
        private int attempts, failures, identityConfirmations;
        private long failedReservationVersion;
        private UnifiedThreadCaptureEvidence unifiedBaseline;
        private string pendingFailure;
        private string finalFailureKey;

        internal const string ReservationOccupiedKey = "lib.runtime.capture.reservationOccupied";

        internal string LibraryStatusKey
        {
            get
            {
                lock (gate)
                    return canceled ? null : finalFailureKey;
            }
        }

        internal ThreadLayoutCaptureRequest(int pid, long birth, string identity, long now,
            Action<string, string, bool> writer, FrameLayoutCapture capture = FrameLayoutCapture.Presenter)
        {
            Pid = pid; Birth = birth; Identity = identity; report = writer; this.capture = capture;
            createdAt = foregroundSince = now;
            nextBaselineAt = now + TimeSpan.FromSeconds(15).Ticks;
        }

        // 重复前台通知不改变稳定起点 切出只撤销观察资格 不重建阶段或补充次数
        internal void SetForeground(bool value, long now)
        {
            lock (gate)
            {
                if (foreground == value) return;
                foreground = value;
                foregroundSince = now;
                identityConfirmations = 0;
                lastIdentitySnapshot = 0;
                if (!value && capturing) captureForegroundLost = true;
                if (!value) mainLogic = null;
                if (!value && baselineState == BaselineState.StartupRetry) baselineState = BaselineState.CoolingDown;
            }
        }

        // 调用者先核验本请求的 PID 与创建时间 只保留连续有效确认 不在等待时重新枚举所有线程
        internal void ObserveIdentitySnapshot(bool valid, long now)
        {
            lock (gate)
            {
                if (!valid || !foreground || now < lastIdentitySnapshot)
                { identityConfirmations = 0; lastIdentitySnapshot = 0; return; }
                if (now == lastIdentitySnapshot) return;
                if (lastIdentitySnapshot == 0 || now - lastIdentitySnapshot > TimeSpan.FromSeconds(30).Ticks)
                    identityConfirmations = 1;
                else identityConfirmations = Math.Min(2, identityConfirmations + 1);
                lastIdentitySnapshot = now;
            }
        }

        internal static int StartupSettleSeconds = 1;
        internal static int FirstForegroundSeconds = 1;

        // 接管后只复查提交线程换没换 为 0 时不复查。默认关，理由同 FrameCoordination.VerifyLeaseMs：
        // 对局中不再定期开 ETW 采集；渲染线程退出仍由运行期身份核验发现并重新识别
        internal static int VerifySeconds = 0;
        private const int VerifyRepeatSeconds = 120, VerifyConfirmSeconds = 5;
        // 开局宽限期内认出的提交线程可能只是启动或加载画面的线程 接管后过了宽限期复查一次
        // 没换就不再复查 换了照常由 PresenterChanged 撤回绑定重新识别 看不清最多再看几次
        // 宽限期由 FrameCoordination.StartupGraceMs 决定 为 0 时不做这次复查
        private const int EarlyConfirmRetrySeconds = 30, EarlyConfirmMaxInconclusive = 4;
        private bool baselineEarly, earlyConfirm;
        private int earlyInconclusive;
        private long verifyAt;
        private bool verifying, presenterChanged;
        private HardThreadIdentity changedPresenter;

        // 连续两次复查都是同一条新线程在提交
        internal bool PresenterChanged { get { lock (gate) return !canceled && presenterChanged; } }
        private bool fewerSubmissions;
        internal bool FewerSubmissions { get { lock (gate) return !canceled && fewerSubmissions; } }

        private long VerifyDueLocked()
        {
            return verifyAt == 0 || presenterChanged ? long.MaxValue
                : Math.Max(verifyAt, foregroundSince + TimeSpan.FromSeconds(FirstForegroundSeconds).Ticks);
        }

        private void FinishVerifyLocked(FrameCoordinationSample sample, long now)
        {
            var evidence = new UnifiedThreadCaptureEvidence(sample, now);
            bool known = sample != null && sample.Pid == Pid && sample.Birth == Birth && evidence.Valid && evidence.Presenter != null
                && sample.PresentStreamsKnown && sample.PresentStreamCount == 1 && unifiedBaseline != null;
            fewerSubmissions = known && evidence.FewerSubmissionsThan(unifiedBaseline);
            if (!known || evidence.Presenter.Key == unifiedBaseline.Presenter.Key)
            {
                changedPresenter = null;
                if (earlyConfirm)
                {
                    if (!known) earlyInconclusive++;
                    bool settled = known || earlyInconclusive >= EarlyConfirmMaxInconclusive;
                    if (settled) earlyConfirm = false;
                    verifyAt = settled ? 0 : now + TimeSpan.FromSeconds(EarlyConfirmRetrySeconds).Ticks;
                }
                else verifyAt = now + TimeSpan.FromSeconds(VerifyRepeatSeconds).Ticks;
            }
            else if (changedPresenter != null && changedPresenter.Key == evidence.Presenter.Key)
            {
                presenterChanged = true;
                verifyAt = 0;
            }
            else
            {
                changedPresenter = evidence.Presenter;
                verifyAt = now + TimeSpan.FromSeconds(VerifyConfirmSeconds).Ticks;
            }
        }

        private long NextCaptureDueLocked()
        {
            if (canceled || capturing || !foreground) return long.MaxValue;
            if (appliedAt > 0) return VerifyDueLocked();
            if (baselineState == BaselineState.Pending)
                return Math.Max(createdAt + TimeSpan.FromSeconds(StartupSettleSeconds).Ticks, foregroundSince + TimeSpan.FromSeconds(FirstForegroundSeconds).Ticks);
            if (baselineState == BaselineState.StartupRetry) return nextBaselineAt;
            if (baselineState == BaselineState.CoolingDown
                || baselineState == BaselineState.WaitingForReservation && ReservationRecoveredLocked())
                return Math.Max(nextBaselineAt, foregroundSince + TimeSpan.FromSeconds(30).Ticks);
            return long.MaxValue;
        }

        internal long NextCaptureDueTicks
        { get { lock (gate) return NextCaptureDueLocked(); } }

        internal bool NeedsIdentitySnapshot(long now)
        {
            lock (gate)
            {
                long due = NextCaptureDueLocked();
                return due != long.MaxValue && now >= due;
            }
        }

        internal bool HasUsableBaseline
        { get { lock (gate) return !canceled && unifiedBaseline != null; } }

        internal bool ObservationExhausted
        {
            get
            {
                lock (gate) return !capturing && (canceled
                    || baselineState == BaselineState.WaitingForReservation && !ReservationRecoveredLocked()
                    || baselineState == BaselineState.Intervened);
            }
        }

        internal bool NeedsCapture(long now)
        {
            lock (gate) return now >= NextCaptureDueLocked() && IdentityReadyLocked(now);
        }

        internal bool NeedsObserver(long now)
        {
            // 在途采集必须保活到完成或取消 冷却期不保留 ETW 观察器
            lock (gate) return !canceled && foreground && (capturing && !captureForegroundLost
                || now >= NextCaptureDueLocked() && IdentityReadyLocked(now));
        }

        private bool ReservationRecoveredLocked()
        { return FrameCaptureReservation.AcquisitionVersion != failedReservationVersion; }

        private bool IdentityReadyLocked(long now)
        { return identityConfirmations >= 2 && now >= lastIdentitySnapshot && now - lastIdentitySnapshot <= TimeSpan.FromSeconds(30).Ticks; }

        // 调用方须先证明角色退出并结清旧写入 保留前台和进程身份门禁
        internal bool RequestRenderRoleReview(long now)
        {
            lock (gate)
            {
                if (canceled || capturing || baselineState == BaselineState.WaitingForReservation) return false;
                roleReview = true;
                failures = 0;
                finalFailureKey = null;
                appliedAt = 0;
                verifyAt = 0; presenterChanged = false; changedPresenter = null; fewerSubmissions = false;
                baselineEarly = earlyConfirm = false; earlyInconclusive = 0;
                unifiedBaseline = null;
                mainLogic = null;
                mainLogicObserved = 0;
                baselineState = BaselineState.CoolingDown; nextBaselineAt = now + TimeSpan.FromSeconds(5).Ticks;
                return true;
            }
        }

        internal bool TryBegin(long now, out int stage)
        {
            stage = -1;
            lock (gate)
            {
                if (now < NextCaptureDueLocked() || !IdentityReadyLocked(now)) return false;
                verifying = appliedAt > 0;
                stage = verifying ? 1 : 0;
                capturing = true; captureForegroundLost = false; attempts++;
                return true;
            }
        }

        internal void Complete(int stage, FrameCoordinationSample sample)
        { Complete(stage, sample, AutoCores.NowTicks); }

        internal void Complete(int stage, FrameCoordinationSample sample, long now)
        {
            UnifiedThreadCaptureEvidence evidence;
            bool changedDuringCapture, reservationUnavailable, recoveringReservation, frozen = false, final, firstFailure = false;
            int retrySeconds = 0;
#if PAVISE_SELFTEST
            bool usable;
#endif
            int completedAttempts;
            lock (gate)
            {
                if (!capturing || stage != (verifying ? 1 : 0)) return;
                capturing = false;
                if (canceled) return;
                changedDuringCapture = appliedAt > 0;
                bool lostForeground = captureForegroundLost || !foreground
                    || sample != null && sample.Issue == FrameCaptureIssue.ForegroundInterrupted;
                if (lostForeground)
                {
                    attempts--;
                    identityConfirmations = 0;
                    lastIdentitySnapshot = 0;
                    foregroundSince = now;
                    return;
                }
                if (verifying)
                {
                    // 复查不占识别次数 也不改原基线
                    attempts--;
                    FinishVerifyLocked(sample, now);
                    return;
                }
                evidence = new UnifiedThreadCaptureEvidence(sample, now);
                if (!changedDuringCapture)
                {
                    frozen = sample != null && sample.Pid == Pid && sample.Birth == Birth
                        && evidence.Valid && evidence.Presenter != null
                        && sample.PresentStreamsKnown && sample.PresentStreamCount == 1;
                    if (frozen)
                    {
                        unifiedBaseline = evidence;
                        baselineState = BaselineState.Frozen;
                        if (capture == FrameLayoutCapture.Render) ObserveMainLogicLocked(sample, now);
                        baselineEarly = FrameCoordination.InStartupGrace(Birth);
                    }
                }
                reservationUnavailable = sample != null && sample.Issue == FrameCaptureIssue.TraceUnavailable
                    && sample.TraceStage == "reservation";
                recoveringReservation = finalFailureKey == ReservationOccupiedKey;
                if (reservationUnavailable)
                {
                    attempts--;
                    failedReservationVersion = sample.ReservationVersion;
                    baselineState = changedDuringCapture ? BaselineState.Intervened : BaselineState.WaitingForReservation;
                    nextBaselineAt = now;
                }
                else if (!frozen)
                {
                    if (changedDuringCapture) baselineState = BaselineState.Intervened;
                    else
                    {
                        // 采集被取消不算识别失败 照常等下一轮
                        if (sample == null || sample.Issue != FrameCaptureIssue.Canceled) failures++;
                        firstFailure = failures == 1 && (sample == null || sample.Issue != FrameCaptureIssue.Canceled);
                        bool startupRetry = attempts == 1 && !roleReview && now >= createdAt && now - createdAt < TimeSpan.FromSeconds(30).Ticks
                            && sample != null && sample.Pid == Pid && sample.Birth == Birth
                            && sample.TraceStarted && sample.TraceCode == 0 && sample.LostEvents == 0
                            && sample.Issue == FrameCaptureIssue.InsufficientEvidence && sample.SparsePresentWindow;
                        retrySeconds = startupRetry ? 5 : 30;
                        baselineState = startupRetry ? BaselineState.StartupRetry : BaselineState.CoolingDown;
                        nextBaselineAt = now + TimeSpan.FromSeconds(retrySeconds).Ticks;
                    }
                }
                final = frozen || changedDuringCapture || reservationUnavailable && !recoveringReservation;
                if (frozen) { finalFailureKey = null; failures = 0; }
                else if (reservationUnavailable && !changedDuringCapture) finalFailureKey = ReservationOccupiedKey;
                else if (!changedDuringCapture && (sample == null || sample.Issue != FrameCaptureIssue.Canceled))
                    finalFailureKey = sample == null ? "lib.runtime.capture.failed" : sample.LibraryFailureKey();
                pendingFailure = final || reservationUnavailable ? null : ShortReason(evidence.FailureReason);
                completedAttempts = attempts;
#if PAVISE_SELFTEST
                usable = frozen;
                if (sample != null && sample.Relation != null)
                    usable = !canceled && sample.Pid == Pid && sample.Birth == Birth
                        && !changedDuringCapture && sample.Valid && sample.Issue == FrameCaptureIssue.None
                        && sample.LostEvents == 0 && sample.Relation.Valid
                        && sample.Relation.Pid == Pid && sample.Relation.Birth == Birth && sample.Relation.LostEvents == 0;
#endif
            }
            // 只记成功 干预 名额失败和第一次识别失败 之后的重试不刷日志
            if (!final && !firstFailure || frozen && recoveringReservation) return;
            string detail = Logger.Text("采集次数=", "captures=") + completedAttempts + Logger.Text("；基线已冻结=", "; baselineFrozen=") + frozen;
            detail += Logger.Text("；采集用途=渲染身份", "; capturePurpose=render identity");
            if (reservationUnavailable)
                detail += Logger.Text("；系统采样名额被占用，本次采集失败", "; system capture slots are occupied, capture failed");
            else if (firstFailure)
                detail += Logger.Format("；识别未通过，{0} 秒后重试，之后持续重试直到识别成功", "; identification failed, retrying in {0} s and continuing until it succeeds", retrySeconds);
            if (sample != null)
            {
                detail += Logger.Text("；丢失事件=", "; lostEvents=") + sample.LostEvents + LossText(sample) + Logger.Text("；返回码=", "; traceCode=") + sample.TraceCode
                    + Logger.Text("；采集会话阶段=", "; traceStage=") + sample.TraceStage
                    + Logger.Text("；来源字段已核验=", "; sourceFieldsVerified=") + sample.PresentStreamsKnown + Logger.Text("；成功提交流数量=", "; presentStreamCount=") + sample.PresentStreamCount
                    + Logger.Text("；呈现候选=", "; presenterCandidate=") + sample.PresentTid
                    + Logger.Text("；相关事件=", "; relevantEvents=") + sample.Events + Logger.Text("（参考=", " (reference=") + FrameCoordinationSampler.MaxRelevantEvents + Logger.Text("）", ")")
                    + Logger.Text("；系统事件=", "; systemEvents=") + sample.SystemEvents + Logger.Text("（参考=", " (reference=") + FrameCoordinationSampler.MaxSystemEvents + Logger.Text("）", ")")
                    + Logger.Text("；采样CPU毫秒=", "; sampleCpuMs=") + CpuText(sample.CpuMs) + Logger.Text("（参考=", " (reference=") + CpuText(FrameCoordinationSampler.MaxCaptureCpuMs) + Logger.Text("）", ")")
                    + Logger.Text("；事件消费CPU毫秒=", "; consumerCpuMs=") + CpuText(sample.ConsumerCpuMs)
                    + Logger.Text("；采集调用CPU毫秒=", "; callerCpuMs=") + CpuText(sample.CallerCpuMs)
                    + Logger.Text("；后处理让出次数=", "; processingYields=") + sample.ProcessingYields
                    + Logger.Text("；线程身份未核验=", "; unverifiedThreadIdentities=") + sample.ThreadIdentityReadFailures;
                if (sample.ThreadIdentityReadFailures > 0)
                    detail += Logger.Text("；首个未核验TID=", "; firstUnverifiedTid=") + sample.FirstUnverifiedThreadId + Logger.Text("；身份错误码=", "; identityError=") + sample.FirstThreadIdentityError
                        + Logger.Text("；身份失败阶段=", "; identityFailurePhase=") + sample.FirstThreadIdentityStage;
#if PAVISE_SELFTEST
                if (sample.Relation != null)
                {
                    detail += Logger.Text("；关系可用=", "; relationUsable=") + usable
                        + Logger.Text("；状态转换=", "; stateTransitions=") + sample.Relation.RecordedTransitions
                        + Logger.Text("；状态块=", "; stateBlocks=") + sample.Relation.AllocatedBlocks;
                }
#endif
                if (!frozen)
                {
                    detail += Logger.Text("；原因=", "; reason=") + ShortReason(evidence.FailureReason);
                }
            }
            else detail += Logger.Text("；原因=采样未返回", "; reason=sample not returned");
            if (changedDuringCapture) detail += Logger.Text("；采集期间已施加干预，本轮不能作为原布局基线", "; intervention applied during capture; this round cannot serve as the original layout baseline");
            Write(Logger.Text("角色基线", "role baseline"), detail, frozen);
        }

        // 有丢失时写明丢在哪 只采提交事件且两半仍指向同一线程时注明已采用
        private static string LossText(FrameCoordinationSample sample)
        {
            if (sample.LostEvents == 0) return "";
            return Logger.Text("（", " (") + (sample.LossTolerated ? Logger.Text("两半提交证据仍指向同一线程，已采用；", "both halves still point to the same presenter, accepted; ") : "")
                + sample.LossDetail + Logger.Text("）", ")");
        }

        private static string ShortReason(string reason)
        {
            string value = (reason ?? Logger.Text("未知", "unknown")).Replace('\r', ' ').Replace('\n', ' ');
            return value.Length > 256 ? value.Substring(0, 256) : value;
        }

        private static string CpuText(double value)
        { return double.IsNaN(value) || double.IsInfinity(value) || value < 0 ? Logger.Text("未知", "unknown") : value.ToString("F3", CultureInfo.InvariantCulture); }

        internal string DescribeState(long now)
        {
            lock (gate)
            {
                string state = canceled ? Logger.Text("已取消", "canceled") : capturing ? Logger.Text("正在采集角色基线，尚未完成", "capturing role baseline; not yet complete")
                    : baselineState == BaselineState.Pending ? Logger.Text("等待首次基线", "waiting for the first baseline")
                    : baselineState == BaselineState.CoolingDown || baselineState == BaselineState.StartupRetry ? (roleReview ? Logger.Text("原角色已退出，等待稳定前台后复核新角色", "original role exited; the new role will be reviewed after a stable foreground")
                        : Logger.Text("基线未通过，等待稳定前台后重试", "baseline failed; retrying after a stable foreground"))
                    : baselineState == BaselineState.WaitingForReservation ? Logger.Text("等待系统采样名额", "waiting for a system capture slot")
                    : baselineState == BaselineState.Frozen ? Logger.Text("有效基线已冻结", "valid baseline frozen")
                    : Logger.Text("已施加干预，禁止重建原布局基线", "intervention applied; rebuilding the original layout baseline is not allowed");
                return Logger.Text("观察阶段=", "observationPhase=") + state + Logger.Text("；角色采集次数=", "; roleCaptures=") + attempts
                    + Logger.Text("；连续身份确认=", "; consecutiveIdentityConfirmations=") + identityConfirmations + "/2"
                    + Logger.Text("；下次采集=", "; nextCapture=") + (NextCaptureDueLocked() == long.MaxValue ? Logger.Text("当前无新增采集", "none scheduled")
                        : Logger.Text("至少等待", "in at least ") + Math.Ceiling(Math.Max(0, NextCaptureDueLocked() - now) / (double)TimeSpan.TicksPerSecond) + Logger.Text("秒", " s"))
                    + Logger.Text("；接管后观察=", "; postTakeoverObservation=") + (appliedAt > 0 ? verifyAt > 0 ? Logger.Text("只复查提交线程", "presenter recheck only") : Logger.Text("已停止追加", "no further captures") : Logger.Text("尚未施加干预", "no intervention yet"));
            }
        }

        internal UnifiedThreadCaptureEvidence ReadUnifiedBaseline()
        { lock (gate) return canceled ? null : unifiedBaseline; }

        internal void ObserveMainLogic(FrameCoordinationSample sample, long now)
        {
            lock (gate) ObserveMainLogicLocked(sample, now);
        }

        private void ObserveMainLogicLocked(FrameCoordinationSample sample, long now)
        {
            if (canceled || !foreground || presenterChanged || changedPresenter != null || mainLogicObserved != 0
                || unifiedBaseline == null || unifiedBaseline.Presenter == null || now < unifiedBaseline.Observed
                || sample == null || !sample.Valid || sample.Issue != FrameCaptureIssue.None
                || sample.TraceCode != 0 || sample.SchedulerSwitches <= 0 || sample.Threads == null
                || sample.LostEvents != 0 || sample.SkippedReplayRecords != 0 || sample.UsedDxgKrnlPresent
                || sample.Pid != Pid || sample.Birth != Birth || sample.PresentTid != unifiedBaseline.Presenter.Tid
                || sample.WorkerTid <= 0 || sample.WorkerTid == sample.PresentTid
                || sample.LayoutObservation && (!sample.PresentValid || !sample.PresentStreamsKnown || sample.PresentStreamCount != 1)) return;
            long presenterBirth, logicBirth;
            if (!sample.Threads.TryGetValue(sample.PresentTid, out presenterBirth) || presenterBirth != unifiedBaseline.Presenter.Creation
                || !sample.Threads.TryGetValue(sample.WorkerTid, out logicBirth) || logicBirth <= 0) return;
            mainLogic = new HardThreadIdentity(sample.WorkerTid, logicBirth);
            mainLogicObserved = now;
        }

        private bool CurrentLogicLocked(HardThreadIdentity presenter)
        {
            return mainLogic != null && !canceled && foreground && !presenterChanged && changedPresenter == null
                && unifiedBaseline != null && presenter != null && presenter.Key == unifiedBaseline.Presenter.Key;
        }

        internal bool HasFreshMainLogic(HardThreadIdentity presenter, long now)
        {
            lock (gate) return CurrentLogicLocked(presenter) && now >= mainLogicObserved
                && now - mainLogicObserved <= TimeSpan.FromSeconds(65).Ticks;
        }

        internal HardThreadIdentity TakeMainLogic(HardThreadIdentity presenter, long now)
        {
            lock (gate)
            {
                if (!CurrentLogicLocked(presenter)) return null;
                HardThreadIdentity candidate = mainLogic;
                mainLogic = null;
                return now >= mainLogicObserved && now - mainLogicObserved <= TimeSpan.FromSeconds(65).Ticks ? candidate : null;
            }
        }

        internal void MarkApplied(long now)
        {
            string failure;
            lock (gate)
            {
                if (canceled || appliedAt != 0) return;
                appliedAt = now;
                if (VerifySeconds > 0 && unifiedBaseline != null) verifyAt = now + TimeSpan.FromSeconds(VerifySeconds).Ticks;
                else if (baselineEarly && unifiedBaseline != null)
                {
                    // 定期复查关着时 只对宽限期内认出的提交线程补一次复查 时间定在宽限期结束之后
                    earlyConfirm = true; earlyInconclusive = 0;
                    verifyAt = now + Math.Max(TimeSpan.FromSeconds(VerifyConfirmSeconds).Ticks,
                        FrameCoordination.EarlyConfirmDelayMs(Birth) * TimeSpan.TicksPerMillisecond);
                }
                else verifyAt = 0;
                if (unifiedBaseline == null) baselineState = BaselineState.Intervened;
                failure = capturing ? null : pendingFailure;
                pendingFailure = null;
            }
            if (failure != null)
                Write(Logger.Text("角色基线", "role baseline"),
                    Logger.Text("已施加干预，停止采集；原因=", "intervention applied, capture stopped; reason=") + failure, false);
        }

        internal void Cancel(string reason = null)
        {
            string failure;
            lock (gate)
            {
                if (canceled) return;
                canceled = true;
                failure = reason ?? pendingFailure;
                pendingFailure = null;
                if (failure == null && capturing && appliedAt == 0 && finalFailureKey != ReservationOccupiedKey)
                    failure = Logger.Text("采集资格已撤销", "capture eligibility revoked");
            }
            if (failure != null)
                Write(Logger.Text("角色基线", "role baseline"),
                    Logger.Text("采集已放弃；原因=", "capture abandoned; reason=") + failure, false);
        }
        internal int Attempts { get { lock (gate) return attempts; } }

        private void Write(string stage, string detail, bool usable)
        {
            // 日志出口异常不能推进识别 写入或恢复的失败预算
            try { if (report != null) report(stage, detail, usable); }
            catch { }
        }
    }
}
