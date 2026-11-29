using System;
using System.Globalization;

namespace PaviseApp
{
    // 同一阶段共享两次有界采集额度
    internal sealed class ThreadLayoutCaptureRequest
    {
        private enum BaselineState { Pending, CoolingDown, WaitingForReservation, Frozen, Exhausted, Intervened }
        private readonly object gate = new object();
        private readonly Action<string, string, bool> report;
        internal readonly int Pid;
        internal readonly long Birth;
        internal readonly string Identity;
        internal readonly FrameLayoutCapture Capture;
        private readonly long createdAt;
        private const int MaximumAttempts = 2;
        private BaselineState baselineState;
        private bool capturing, canceled, foreground = true, captureForegroundLost, roleReview;
        private long appliedAt, nextBaselineAt, foregroundSince, lastIdentitySnapshot;
        private int attempts, identityConfirmations;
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
            Action<string, string, bool> writer, FrameLayoutCapture capture = FrameLayoutCapture.Render)
        {
            Pid = pid; Birth = birth; Identity = identity; report = writer; Capture = capture;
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

        // 开局一两分钟游戏多在编译着色器 加载资源 CPU 最满 测到的线程关系也不稳定 首次采集等对局稳定后再做
        internal static int StartupSettleSeconds = 120;

        private long NextCaptureDueLocked()
        {
            if (canceled || capturing || attempts >= MaximumAttempts || !foreground) return long.MaxValue;
            if (appliedAt > 0) return long.MaxValue;
            if (baselineState == BaselineState.Pending)
                return Math.Max(createdAt + TimeSpan.FromSeconds(StartupSettleSeconds).Ticks, foregroundSince + TimeSpan.FromSeconds(15).Ticks);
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
                lock (gate) return !capturing && (canceled || attempts >= MaximumAttempts
                    || baselineState == BaselineState.Exhausted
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
            // 在途采集即使用完总次数 也必须保活到完成或取消 冷却期不保留 ETW 观察器
            lock (gate) return !canceled && foreground && (capturing && !captureForegroundLost
                || now >= NextCaptureDueLocked() && IdentityReadyLocked(now));
        }

        private bool ReservationRecoveredLocked()
        { return FrameCaptureReservation.AcquisitionVersion != failedReservationVersion; }

        private bool IdentityReadyLocked(long now)
        { return identityConfirmations >= 2 && now >= lastIdentitySnapshot && now - lastIdentitySnapshot <= TimeSpan.FromSeconds(30).Ticks; }

        // 调用方须先证明角色退出并结清旧写入 共享原发现预算 保留前台和进程身份门禁
        internal bool RequestRenderRoleReview(long now)
        {
            lock (gate)
            {
                if (canceled || capturing || roleReview || attempts >= MaximumAttempts || baselineState == BaselineState.WaitingForReservation) return false;
                roleReview = true;
                finalFailureKey = null;
                appliedAt = 0;
                unifiedBaseline = null;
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
                stage = 0;
                capturing = true; captureForegroundLost = false; attempts++;
                return true;
            }
        }

        internal void Complete(int stage, FrameCoordinationSample sample)
        { Complete(stage, sample, AutoCores.NowTicks); }

        internal void Complete(int stage, FrameCoordinationSample sample, long now)
        {
            UnifiedThreadCaptureEvidence evidence;
            bool changedDuringCapture, reservationUnavailable, recoveringReservation, frozen = false, final;
#if PAVISE_SELFTEST
            bool usable;
#endif
            int completedAttempts;
            lock (gate)
            {
                if (!capturing || stage != 0) return;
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
                evidence = new UnifiedThreadCaptureEvidence(sample, now);
                if (!changedDuringCapture)
                {
                    frozen = sample != null && sample.Pid == Pid && sample.Birth == Birth
                        && evidence.Valid && evidence.RenderThread != null
                        && sample.PresentStreamsKnown && sample.PresentStreamCount == 1;
                    if (frozen)
                    {
                        unifiedBaseline = evidence;
                        baselineState = BaselineState.Frozen;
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
                    else if (attempts >= MaximumAttempts) baselineState = BaselineState.Exhausted;
                    else
                    {
                        baselineState = BaselineState.CoolingDown;
                        nextBaselineAt = now + TimeSpan.FromSeconds(30).Ticks;
                    }
                }
                final = frozen || changedDuringCapture || baselineState == BaselineState.Exhausted
                    || reservationUnavailable && !recoveringReservation;
                if (frozen) finalFailureKey = null;
                else if (reservationUnavailable && !changedDuringCapture) finalFailureKey = ReservationOccupiedKey;
                else if (final && !changedDuringCapture)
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
            if (!final || frozen && recoveringReservation) return;
            string detail = Logger.Text("采集次数=", "captures=") + completedAttempts + "/" + MaximumAttempts + Logger.Text("；基线已冻结=", "; baselineFrozen=") + frozen;
            detail += Logger.Text("；采集用途=渲染身份", "; capturePurpose=render identity");
            if (reservationUnavailable)
                detail += Logger.Text("；系统采样名额被占用，本次采集失败", "; system capture slots are occupied, capture failed");
            else if (!frozen && completedAttempts >= MaximumAttempts)
                detail += Logger.Text("；采集次数已用完，本阶段停止采集", "; capture attempts exhausted, capture stopped for this phase");
            if (sample != null)
            {
                detail += Logger.Text("；丢失事件=", "; lostEvents=") + sample.LostEvents + Logger.Text("；返回码=", "; traceCode=") + sample.TraceCode
                    + Logger.Text("；采集会话阶段=", "; traceStage=") + sample.TraceStage
                    + Logger.Text("；来源字段已核验=", "; sourceFieldsVerified=") + sample.PresentStreamsKnown + Logger.Text("；成功提交流数量=", "; presentStreamCount=") + sample.PresentStreamCount
                    + Logger.Text("；呈现候选=", "; presenterCandidate=") + sample.PresentTid
                    + Logger.Text("；渲染候选=", "; renderCandidate=") + (evidence.RenderThread == null ? 0 : evidence.RenderThread.Tid)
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
                    : baselineState == BaselineState.CoolingDown ? (roleReview ? Logger.Text("原角色已退出，等待稳定前台后用剩余次数复核新角色", "original role exited; the new role will be reviewed with remaining attempts after a stable foreground")
                        : Logger.Text("基线未通过，等待稳定前台后使用剩余次数", "baseline failed; waiting for a stable foreground to use remaining attempts"))
                    : baselineState == BaselineState.WaitingForReservation ? Logger.Text("等待系统采样名额", "waiting for a system capture slot")
                    : baselineState == BaselineState.Frozen ? Logger.Text("有效基线已冻结", "valid baseline frozen")
                    : baselineState == BaselineState.Exhausted ? Logger.Text("基线未通过，角色采集预算已耗尽", "baseline failed; role capture budget exhausted")
                    : Logger.Text("已施加干预，禁止重建原布局基线", "intervention applied; rebuilding the original layout baseline is not allowed");
                return Logger.Text("观察阶段=", "observationPhase=") + state + Logger.Text("；角色采集次数=", "; roleCaptures=") + attempts + "/" + MaximumAttempts
                    + Logger.Text("；连续身份确认=", "; consecutiveIdentityConfirmations=") + identityConfirmations + "/2"
                    + Logger.Text("；下次采集=", "; nextCapture=") + (NextCaptureDueLocked() == long.MaxValue ? Logger.Text("当前无新增采集", "none scheduled")
                        : Logger.Text("至少等待", "in at least ") + Math.Ceiling(Math.Max(0, NextCaptureDueLocked() - now) / (double)TimeSpan.TicksPerSecond) + Logger.Text("秒", " s"))
                    + Logger.Text("；接管后观察=", "; postTakeoverObservation=") + (appliedAt > 0 ? Logger.Text("已停止追加", "no further captures") : Logger.Text("尚未施加干预", "no intervention yet"));
            }
        }

        internal UnifiedThreadCaptureEvidence ReadUnifiedBaseline()
        { lock (gate) return canceled ? null : unifiedBaseline; }

        internal void MarkApplied(long now)
        {
            string failure;
            lock (gate)
            {
                if (canceled || appliedAt != 0) return;
                appliedAt = now;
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
