using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;

namespace PaviseApp
{
    internal static class FrameCoordination
    {
        internal const string ActionKey = "FrameCoordination";

        internal const string JournalKey = "FrameCoordinationJournalV1";

        // TimeCritical 相对于进程优先级类别计算 High 类进程中的该值仍对应基础优先级 15
        internal const int PresentThreadPriority = (int)ThreadPriorityLevel.TimeCritical;

        private static int configuredPresent = PresentThreadPriority;
        private static int configuredWorker = PresentThreadPriority;
        private static int runPresent, runWorker;
        private static bool configuredWholeGame, runWholeGame;

        internal static int PresentTarget { get { lock (sync) return configuredPresent; } }

        internal static int WorkerTarget { get { lock (sync) return configuredWorker; } }

        internal static bool ValidTarget(int priority)
        {
            return priority == 1 || priority == 2 || priority == PresentThreadPriority;
        }

        // 档位和正在持有的提优不同时让它结束 恢复原值后按新档位重新识别
        internal static void ConfigureTargets(int present, int workerPriority, bool wholeGame = false)
        {
            if (!ValidTarget(present) || !ValidTarget(workerPriority)) throw new ArgumentOutOfRangeException("present", "Unsupported thread boost target");
            // 每轮提优都会调用 档位没变时不拿锁
            if (Volatile.Read(ref configuredPresent) == present && Volatile.Read(ref configuredWorker) == workerPriority
                && Volatile.Read(ref configuredWholeGame) == wholeGame) return;
            lock (sync)
            {
                configuredPresent = present;
                configuredWorker = workerPriority;
                configuredWholeGame = wholeGame;
                if (worker != null && worker.IsAlive && !observing
                    && (runPresent != present || runWorker != workerPriority || runWholeGame != wholeGame))
                {
                    Interlocked.Increment(ref generation);
                }
            }
        }

        private static void StampTargets(FrameCoordinationSample sample, int present, int workerPriority, bool wholeGame)
        {
            if (sample == null) return;
            sample.PresentTarget = present;
            sample.WorkerTarget = workerPriority;
            sample.WholeGameBoost = wholeGame;
        }

        private static int SamplePresentTarget(FrameCoordinationSample sample)
        {
            return sample != null && ValidTarget(sample.PresentTarget) ? sample.PresentTarget : PresentTarget;
        }

        private static int SampleWorkerTarget(FrameCoordinationSample sample)
        {
            return sample != null && ValidTarget(sample.WorkerTarget) ? sample.WorkerTarget : WorkerTarget;
        }

        internal const int LeaseCheckMs = 5000;

        internal const int ObserveGapMs = 30000;

        internal const string CaptureSessionKey = "FrameCoordinationCaptureSessionsV1";

        internal const int MaxCaptureFailures = 5;

        // 连续两轮丢事件作废就提前用尽识别额度 交给不依赖 ETW 的备用提优
        internal const int LostEventsFallbackStreak = 2;

        // 线程识别刚放弃时通知游戏模式 备用提优不用等下一轮巡检
        internal static Action<int, long> IdentificationExhaustedNotify;

        internal const int MaxCaptureSessions = 64;

        private static readonly object sync = new object();

        private static readonly object mutation = new object();

        private static Thread worker;
        private static Task<bool> closeTask;

        private static int generation;

        private static int priorityReleaseVersion;

        private static int pid;

        private static long birth;

        private static bool closed;

        private static volatile int state;

        private static IFrameThreads platform = new NativeFrameThreads();
        private static string verifiedLeaseJournal;
        private static List<FrameThreadReceipt> verifiedLeaseRows;
        private static readonly Dictionary<int, FrameDependencyLoad> dependencyLoads = new Dictionary<int, FrameDependencyLoad>();

        [ThreadStatic]
        private static string applyExecutionFailure;

        private static bool observing;

        // 提优租约期内的只读观察线程 与提优线程分开 不占用 worker 也不撤回已生效的提优
        private static Thread leaseObserver;
        private static int leaseObserverEpoch;

        private static readonly object captureSessionGate = new object();

        private static readonly Dictionary<int, FrameCaptureSession> captureSessions = new Dictionary<int, FrameCaptureSession>();
        private static readonly Dictionary<string, Dictionary<int, FrameCaptureSession>> capturePhases = new Dictionary<string, Dictionary<int, FrameCaptureSession>>(StringComparer.Ordinal);
        private static string capturePhase;
        private static long capturePhaseSerial;

        private static bool captureSessionsLoaded;

        private static bool captureSessionStoreFailed;

        private static ThreadLayoutCaptureRequest layoutObservation;

        internal static void ConfigureLayoutObservation(ThreadLayoutCaptureRequest request)
        { Volatile.Write(ref layoutObservation, request); }

        internal static int State
        {
            get
            {
                return state;
            }
        }

        internal static bool HasResidue
        {
            get
            {
                string value;
                if (Settings.TryLoadStr("FrameCoordinationJournalV1", out value) && value.Length <= 0 && !FrameMemoryProtection.HasResidue)
                {
                    return FrameCoordinationTrace.HasResidue;
                }
                return true;
            }
        }

        internal static bool Observing
        {
            get
            {
                lock (sync)
                {
                    return observing && worker != null && worker.IsAlive;
                }
            }
        }

        internal static void Ensure(int target, long created, string name, Func<bool> admitted)
        {
            bool stopped;
            Ensure(target, created, name, admitted, out stopped);
        }

        internal static void Ensure(int target, long created, string name, Func<bool> admitted, out bool stopped,
            Func<int, bool> foregroundOwner = null)
        {
            stopped = false;
            if (target <= 0 || created <= 0 || admitted == null || !admitted() || ThreadPriorityReservation.HasProcess(target, created))
            {
                return;
            }
            ActionFailureStore.BeginAutomaticCycle(ActionKey, name, FrameRecoveryBudget.Cycle(target, created));
            lock (sync)
            {
                if (closed)
                {
                    return;
                }
                if (worker != null && worker.IsAlive)
                {
                    if (pid != target || birth != created || (observing && !GameManagedLocked(target, created, name)))
                    {
                        Interlocked.Increment(ref generation);
                    }
                    return;
                }
                if (ActionFailureStore.IsBlocked("FrameCoordination", name))
                {
                    stopped = ActionFailureStore.ReadExecutionSnapshot(ActionKey, name).Stopped;
                    state = 4;
                    return;
                }
                FrameCaptureSession session = CaptureSession(target, created);
                bool waitingToOfferFallback = session != null && session.Stopped && session.NeedsForegroundStability;
                bool hasResidue = HasResidue;
                if ((session == null || session.Stopped && !waitingToOfferFallback) && !hasResidue)
                {
                    state = ((session == null) ? 3 : ((!session.NoChangeNeeded) ? 4 : 0));
                    stopped = state == 4 || session == null && captureSessionStoreFailed;
                    return;
                }
                if (!hasResidue && (!StartupSettled(created) || !FrameCaptureForeground.IsForeground(target, foregroundOwner))) return;
                pid = target;
                birth = created;
                observing = false;
                int epoch = Interlocked.Increment(ref generation);
                int present = configuredPresent, workerPriority = configuredWorker;
                bool wholeGame = configuredWholeGame;
                runPresent = present;
                runWorker = workerPriority;
                runWholeGame = wholeGame;
                worker = new Thread((ThreadStart)delegate
                {
                    Run(target, created, name, epoch, admitted, session, foregroundOwner, present, workerPriority, wholeGame);
                });
                worker.IsBackground = true;
                worker.Name = "Pavise.FrameCoordination";
                worker.Priority = ThreadPriority.BelowNormal;
                worker.Start();
            }
        }

        private static bool GameManagedLocked(int target, long created, string name)
        {
            if (ActionFailureStore.IsBlocked("FrameCoordination", name))
            {
                return false;
            }
            FrameCaptureSession frameCaptureSession = CaptureSession(target, created);
            if (frameCaptureSession != null && frameCaptureSession.Stopped)
            {
                return frameCaptureSession.NoChangeNeeded;
            }
            return false;
        }

        private static bool Current(int epoch, Func<bool> admitted)
        {
            if (!closed && Volatile.Read(ref generation) == epoch)
            {
                return admitted();
            }
            return false;
        }

        // 开局 3 秒后开始识别提交线程 避开进程刚起来时的初始化。测试可以改成 0。
        internal static int StartupSettleMs = 3000;
        // 提优生效后复查提交线程换没换（ETW 采集）为 0 时不复查。默认关：3.3.1.7 识别完就停止采集，
        // 整局定期采集是对局后段帧率低于 3.3.1.7 的主要嫌疑；提优线程退出仍由租约检查即时发现并重新识别
        internal static int VerifyLeaseMs = 0;
        private const int VerifyRepeatMs = 120000;
        private const int ForegroundSettleMs = 5000;

        // 开局宽限期 这段时间里游戏多半还在启动或加载 画面提交稀少 也可能还没有固定的提交线程
        // 宽限期内证据不足不算识别失败 不消耗识别额度 仍按原间隔重试 否则开局一分钟就会把额度用光 整局只剩备用提优
        // 宽限期内认出的提交线程可能只是启动或加载画面的线程 过了宽限期复查一次 没换就不再复查 换了就放开重新识别
        // 为 0 时两项都关闭 行为与没有宽限期时相同。测试可以改。
        internal static int StartupGraceMs = 120000;
        private const int EarlyConfirmMarginMs = 15000, EarlyConfirmRetryMs = 30000, EarlyConfirmMaxInconclusive = 4;

        // 常规补采仍等开局确认。前台持续高负载可提前用掉这次采样，不开启周期 ETW。
        // 设为 0 则同时禁用常规与提前补采。
        internal static int WorkerProbeDelayMs = 30000;

#if PAVISE_FRAME_LIFECYCLE
        internal static Func<long[]> WorkerLoadForTest;
#endif
        private sealed class WorkerLoadWindow
        {
            private readonly HardThreadIdentity presenter;
            private long at, thread, process;
            private int busy;

            internal WorkerLoadWindow(int tid, long creation)
            { presenter = new HardThreadIdentity(tid, creation); }

            internal bool Observe(int target, long created, Func<int, bool> foregroundOwner)
            {
                long t, p, now;
#if PAVISE_FRAME_LIFECYCLE
                long[] sample = WorkerLoadForTest == null ? null : WorkerLoadForTest();
                if (sample == null || !FrameCaptureForeground.IsForeground(target, foregroundOwner))
                { at = 0; busy = 0; return false; }
                now = sample[0]; t = sample[1]; p = sample[2];
#else
                if (!FrameCaptureForeground.IsForeground(target, foregroundOwner)
                    || !UnifiedThreadRuntimeSampling.ReadLoad(target, created, presenter, out t, out p))
                { at = 0; busy = 0; return false; }
                now = AutoCores.NowTicks;
#endif
                long span = now - at;
                // 复用 5 秒租约节拍。加载时只有其他线程繁忙，不足以提前接管。
                bool loaded = at > 0 && span >= 4 * TimeSpan.TicksPerSecond && span <= 8 * TimeSpan.TicksPerSecond
                    && t - thread >= span / 20 && p - process >= 2 * span;
                at = now; thread = t; process = p;
                busy = loaded ? busy + 1 : 0;
                return busy >= 2;
            }
        }

        private static long ProcessAgeMs(long created)
        {
            return (DateTime.UtcNow.ToFileTimeUtc() - created) / TimeSpan.TicksPerMillisecond;
        }

        private static bool StartupSettled(long created)
        {
            long ageMs = ProcessAgeMs(created);
            return ageMs < 0 || ageMs >= StartupSettleMs;
        }

        internal static bool InStartupGrace(long created)
        {
            long ageMs = ProcessAgeMs(created);
            return StartupGraceMs > 0 && ageMs >= 0 && ageMs < StartupGraceMs;
        }

        // 提优生效时进程还在宽限期内 返回离复查还要等的毫秒数 否则为 0 表示不用复查
        internal static int EarlyConfirmDelayMs(long created)
        {
            long ageMs = ProcessAgeMs(created);
            if (StartupGraceMs <= 0 || ageMs < 0 || ageMs >= StartupGraceMs) return 0;
            return (int)(StartupGraceMs - ageMs) + EarlyConfirmMarginMs;
        }

        private static bool Wait(int ms, Func<bool> alive)
        {
#if PAVISE_SELFTEST
            if (WaitForTest != null) return WaitForTest(ms, alive);
#endif
            for (int i = 0; i < ms; i += 200)
            {
                if (!alive())
                {
                    return false;
                }
                Thread.Sleep(Math.Min(200, ms - i));
            }
            return alive();
        }

        internal sealed class CaptureNotice
        {
            internal readonly string Body;
            internal readonly LogEventSeverity TerminalSeverity;

            internal CaptureNotice(string body, LogEventSeverity terminalSeverity)
            { Body = body; TerminalSeverity = terminalSeverity; }
        }

        internal static CaptureNotice WaitingLine(string name, FrameCoordinationSample sample)
        {
            LogEventSeverity severity = LogEventSeverity.Warning;
            if (sample != null)
            {
                switch (sample.Issue)
                {
                    case FrameCaptureIssue.Canceled:
                    case FrameCaptureIssue.TargetChanged:
                    case FrameCaptureIssue.InsufficientEvidence:
                    case FrameCaptureIssue.ForegroundInterrupted:
                        severity = LogEventSeverity.Info;
                        break;
                    case FrameCaptureIssue.TraceStopFailed:
                    case FrameCaptureIssue.DecodeFailed:
                    case FrameCaptureIssue.CaptureFailed:
                        severity = LogEventSeverity.Error;
                        break;
                }
                if (sample.Valid && sample.NoChangeNeeded) severity = LogEventSeverity.Info;
            }
            string textResult = ((sample == null) ? PerformancePolicy.Text("采样暂不可用", "Capture is unavailable") : ((!sample.Valid) ? sample.Detail : (sample.NoChangeNeeded ? UnchangedPriorityLine(sample) : PerformancePolicy.Text("目标线程读取或优先级写入受限，保持原调度", "Thread access or priority writes are blocked; original scheduling retained"))));
            string eventCount = sample == null ? "" : sample.SkippedReplayRecords > 0
                ? " replaySkippedRecords=" + sample.SkippedReplayRecords.ToString(CultureInfo.InvariantCulture)
                : " eventCount=" + sample.Events.ToString(CultureInfo.InvariantCulture);
            string concatResult = ((sample == null) ? "" : string.Concat(" [reason=", sample.Issue, " traceCode=", sample.TraceCode, sample.TraceStage.Length == 0 ? "" : " traceStage=" + sample.TraceStage, " lostEvents=", sample.LostEvents, eventCount, " sampleCpuMs=", sample.CpuMs.ToString("F1", CultureInfo.InvariantCulture), " systemEvents=", sample.SystemEvents, "]"));
            return new CaptureNotice("FRAME " + PerformancePolicy.Text("线程协同待命：", "Coordination waiting: ") + name + " | " + textResult + concatResult, severity);
        }

        private static string UnchangedPriorityLine(FrameCoordinationSample sample)
        {
            int present = SamplePresentTarget(sample), workerPriority = SampleWorkerTarget(sample);
            bool reached = sample.ObservedPresentPriority >= present &&
                (!sample.ObservedWorkerPriority.HasValue || sample.ObservedWorkerPriority >= workerPriority);
            string detail = reached ? PerformancePolicy.Text("目标线程优先级已达到设定值", "Target threads already meet their priority targets")
                : PerformancePolicy.Text("按提优规则保留线程原优先级", "Existing thread priorities retained by the boost policy");
            if (sample.ObservedPresentPriority.HasValue)
                detail += " presentTid=" + sample.PresentTid + " presentPriority=" + sample.ObservedPresentPriority.Value + " target=" + present;
            if (sample.ObservedWorkerPriority.HasValue)
                detail += " workerTid=" + sample.WorkerTid + " workerPriority=" + sample.ObservedWorkerPriority.Value + " target=" + workerPriority;
            return detail;
        }

        private static void Run(int target, long created, string name, int epoch, Func<bool> admitted,
            FrameCaptureSession session, Func<int, bool> foregroundOwner, int presentPriority, int workerPriority, bool wholeGame)
        {
            Func<bool> func = () => Current(epoch, admitted);
            try
            {
                while (func())
                {
                    bool restoreSucceeded = Restore();
                    if (!(restoreSucceeded & FrameCoordinationTrace.Heal()))
                    {
                        state = 3;
                        SetPendingCaptureFailure(session, WaitingLine(name, new FrameCoordinationSample().Reject(FrameCaptureIssue.TraceStopFailed)));
                        if (!Wait(30000, func))
                        {
                            break;
                        }
                        continue;
                    }
                    if (session == null || !StartupSettled(created) || CaptureProcessState(target, created) > 0
                        || !FrameCaptureForeground.IsForeground(target, foregroundOwner))
                    {
                        break;
                    }
                    if (session.NeedsForegroundStability && !WaitForStableForeground(session, name, func, foregroundOwner)) break;
                    if (session.Stopped) break;
                    state = 1;
                    FrameCoordinationSample frameCoordinationSample = TakeCapture(target, created, func, foregroundOwner);
                    StampTargets(frameCoordinationSample, presentPriority, workerPriority, wholeGame);
                    if (frameCoordinationSample != null && frameCoordinationSample.Issue == FrameCaptureIssue.ForegroundInterrupted)
                    {
                        if (func()) ObserveForegroundInterruption(session, frameCoordinationSample, name);
                        break;
                    }
                    if (!func())
                    {
                        if (frameCoordinationSample != null && !frameCoordinationSample.Valid && frameCoordinationSample.Issue != FrameCaptureIssue.Canceled && frameCoordinationSample.Issue != FrameCaptureIssue.TargetChanged)
                        {
                            ObserveCapture(session, frameCoordinationSample, false);
                            SetPendingCaptureFailure(session, WaitingLine(name, frameCoordinationSample));
                        }
                        break;
                    }
                    if (frameCoordinationSample != null && (frameCoordinationSample.Issue == FrameCaptureIssue.Canceled || frameCoordinationSample.Issue == FrameCaptureIssue.TargetChanged))
                    {
                        break;
                    }
                    if (frameCoordinationSample == null || frameCoordinationSample.Issue == FrameCaptureIssue.CaptureFailed || frameCoordinationSample.Issue == FrameCaptureIssue.DecodeFailed || frameCoordinationSample.Issue == FrameCaptureIssue.TraceStopFailed)
                    {
                        ActionFailureStore.Trip("FrameCoordination", name, (frameCoordinationSample == null) ? "Thread capture returned no result" : frameCoordinationSample.Detail);
                    }
                    int appliedReleaseVersion;
                    bool applied;
                    bool foregroundLost = false;
                    Func<bool> canApply = delegate
                    {
                        if (!func() || foregroundLost) return false;
                        foregroundLost = !FrameCaptureForeground.IsForeground(target, foregroundOwner);
                        return !foregroundLost;
                    };
                    lock (ThreadPriorityReservation.Gate)
                    {
                        appliedReleaseVersion = Volatile.Read(ref priorityReleaseVersion);
                        applied = frameCoordinationSample != null && frameCoordinationSample.Valid && ApplyIsolated(frameCoordinationSample, canApply, name);
                    }
                    if (foregroundLost && func() && !ActionFailureStore.IsBlocked(ActionKey, name))
                    {
                        ObserveForegroundInterruption(session, frameCoordinationSample.Reject(FrameCaptureIssue.ForegroundInterrupted), name);
                        break;
                    }
                    ObserveCapture(session, frameCoordinationSample, applied);
                    if (!applied && (frameCoordinationSample == null || !frameCoordinationSample.PriorityReserved))
                        SetPendingCaptureFailure(session, WaitingLine(name, frameCoordinationSample));
                    if (!applied && frameCoordinationSample != null && frameCoordinationSample.PriorityReserved)
                    {
                        break;
                    }
                    if (!applied && ActionFailureStore.IsBlocked("FrameCoordination", name))
                    {
                        // 字典由阶段切换在锁内替换 枚举和保存都要在同一把锁里
                        lock (captureSessionGate) { session.Stopped = true; SaveCaptureSessions(); }
                        state = 4;
                        break;
                    }
                    if (!applied)
                    {
                        state = ((frameCoordinationSample == null || !frameCoordinationSample.NoChangeNeeded) ? 3 : 0);
                        if (session.Stopped)
                        {
                            break;
                        }
                        if (!Wait(session.Retry.DelayMs, func))
                        {
                            break;
                        }
                        continue;
                    }
                    if (session.Stopped)
                    {
                        break;
                    }
                    SetPendingCaptureFailure(session, null);
                    PublishSettled(0, 0);
                    state = 2;
                    Logger.SuccessFormat("线程协同 {0}{1} 进程编号={2} 画面提交={3} 工作线程={4} 采样CPU毫秒={5} 系统事件={6} 丢失事件={7} 目标档位={8}/{9}", "FRAME {0}{1} pid={2} present={3} worker={4} sampleCpuMs={5} systemEvents={6} lostEvents={7} targets={8}/{9}", Logger.Text("线程协同已执行：", "Coordination active: "), name, target, frameCoordinationSample.PresentTid, frameCoordinationSample.WorkerTid, frameCoordinationSample.CpuMs.ToString("F1", CultureInfo.InvariantCulture), frameCoordinationSample.SystemEvents, frameCoordinationSample.LostEvents, presentPriority, workerPriority);
                    int verifyIn = VerifyLeaseMs, changedTid = 0;
                    // 定期复查开着时由它负责 不再另做开局确认
                    int confirmIn = VerifyLeaseMs > 0 ? 0 : EarlyConfirmDelayMs(created), confirmInconclusive = 0;
                    // 定期复查开着时由它在首次复查后补主逻辑线程 已经带着工作线程或本局补过的不再补
                    int workerIn = VerifyLeaseMs > 0 || frameCoordinationSample.WorkerTid > 0 || session.WorkerProbeDone ? 0 : Math.Max(0, WorkerProbeDelayMs);
                    long presenterBirth = frameCoordinationSample.Threads[frameCoordinationSample.PresentTid];
                    long changedBirth = 0;
                    WorkerLoadWindow load = null;
                    if (workerIn > 0 && confirmIn > 0 && session.WorkerProbeAttempts == 0)
                    {
                        load = new WorkerLoadWindow(frameCoordinationSample.PresentTid, presenterBirth);
                        load.Observe(target, created, foregroundOwner);
                    }
                    while (true)
                    {
                        if (confirmIn <= 0 && workerIn <= 0) PublishSettled(target, created);
                        if (!Wait(LeaseCheckMs, func)) break;
                        bool healthy;
                        bool priorityReleased;
                        int leaseState;
                        lock (ThreadPriorityReservation.Gate)
                        {
                            leaseState = LeaseState();
                            healthy = leaseState == LeaseOk;
                            int releaseVersion = Volatile.Read(ref priorityReleaseVersion);
                            priorityReleased = releaseVersion != appliedReleaseVersion && LeaseReturnedByReservation();
                            if (healthy) appliedReleaseVersion = releaseVersion;
                        }
                        if (!healthy)
                        {
                            // 换地图 改分辨率时引擎可能重建渲染线程 线程退出不是游戏在接管优先级 放开后由下一轮重新识别
                            if (!priorityReleased && leaseState == LeaseThreadGone)
                            {
                                Logger.Info(Logger.Format("线程协同 {0} | {1}", "FRAME {0} | {1}", name, Logger.Text("提优线程已退出；放开并重新识别", "A boosted thread exited; releasing and identifying again")));
                            }
                            else if (!priorityReleased)
                            {
                                YieldBoostToGame(session);
                                Logger.Info(Logger.Format("线程协同 {0} | {1}", "FRAME {0} | {1}", name, Logger.Text("线程状态已变化；恢复自有设置并停止本进程重复提优", "Thread state changed; owned settings restored and repeated boosting stopped for this process")));
                            }
                            break;
                        }
                        bool periodic = VerifyLeaseMs > 0 && (verifyIn -= LeaseCheckMs) <= 0;
                        bool confirming = !periodic && confirmIn > 0 && (confirmIn -= LeaseCheckMs) <= 0;
                        // 开局确认和完整补采不能重叠。提前补采也要核验原提交线程的身份。
                        bool early = load != null && confirmIn > 0 && workerIn > 0 && changedTid == 0
                            && load.Observe(target, created, foregroundOwner);
                        bool probing = !periodic && !confirming && confirmIn <= 0 && workerIn > 0 && (workerIn -= LeaseCheckMs) <= 0;
                        if (probing || early)
                        {
                            load = null;
                            if (!FrameCaptureForeground.IsForeground(target, foregroundOwner))
                            { workerIn = WorkerProbeDelayMs; continue; }
                            FrameCoordinationSample added;
                            int outcome = TryAddWorker(target, created, name, func, canApply, foregroundOwner, session,
                                frameCoordinationSample, ref appliedReleaseVersion, out added, early);
                            workerIn = session.WorkerProbeDone ? 0 : WorkerProbeDelayMs;
                            if (outcome > 0) frameCoordinationSample = added;
                            else if (outcome < 0) break;
                            continue;
                        }
                        if (!periodic && !confirming) continue;
                        // 只看谁在提交画面 不撤提优 连续两次都是同一条新线程才结束租约重新识别
                        FrameCoordinationSample check = TakeCapture(target, created, func, foregroundOwner);
                        if (!func()) break;
                        long observedBirth = PresenterBirth(check, target, created);
                        bool samePresenter = observedBirth == presenterBirth && observedBirth > 0
                            && check.PresentTid == frameCoordinationSample.PresentTid;
                        if (observedBirth == 0 || samePresenter)
                        {
                            changedTid = 0;
                            if (confirming)
                            {
                                // 开局确认 没换就到此为止 没看清隔一会再看 切出游戏打断的不算次数 看不清的次数有上限
                                bool interrupted = check != null && check.Issue == FrameCaptureIssue.ForegroundInterrupted;
                                if (!samePresenter && !interrupted) confirmInconclusive++;
                                confirmIn = samePresenter || confirmInconclusive >= EarlyConfirmMaxInconclusive ? 0 : EarlyConfirmRetryMs;
                                if (samePresenter)
                                    Logger.Info(Logger.Format("线程协同 {0} | {1}", "FRAME {0} | {1}", name, Logger.Text("开局认出的提交线程过了加载期仍在提交画面；不再复查", "The presenter identified at startup is still presenting after loading; no further rechecks")));
                                continue;
                            }
                            verifyIn = VerifyRepeatMs;
                            if (samePresenter && frameCoordinationSample.WorkerTid <= 0 && !session.WorkerProbeDone)
                            {
                                FrameCoordinationSample upgraded;
                                int probe = TryAddWorker(target, created, name, func, canApply, foregroundOwner, session,
                                    frameCoordinationSample, ref appliedReleaseVersion, out upgraded);
                                if (probe > 0) frameCoordinationSample = upgraded;
                                else if (probe < 0) break;
                            }
                            continue;
                        }
                        if (check.PresentTid == changedTid && observedBirth == changedBirth)
                        {
                            if (session.WorkerProbeAttempts == 1 && frameCoordinationSample.WorkerTid > 0)
                                lock (captureSessionGate) session.WorkerProbeDone = false;
                            Logger.Info(Logger.Format("线程协同 {0} | {1}", "FRAME {0} | {1}", name, Logger.Text("提交线程已更换；放开原线程并重新识别", "Presenting thread changed; releasing the old thread and identifying again")));
                            break;
                        }
                        changedTid = check.PresentTid;
                        changedBirth = observedBirth;
                        if (confirming) confirmIn = LeaseCheckMs;
                        else verifyIn = LeaseCheckMs;
                    }
                    break;
                }
            }
            catch (Exception ex)
            {
                state = 3;
                if (session != null)
                {
                    ObserveCapture(session, new FrameCoordinationSample
                    {
                        Pid = target,
                        Birth = created
                    }.Reject(FrameCaptureIssue.CaptureFailed), false);
                    if (func())
                    {
                        ActionFailureStore.Trip("FrameCoordination", name, "Thread capture execution failed: " + ex.Message);
                        lock (captureSessionGate) { session.Stopped = true; SaveCaptureSessions(); }
                    }
                }
                SetPendingCaptureFailure(session, WaitingLine(name, new FrameCoordinationSample().Reject(FrameCaptureIssue.CaptureFailed, ex.Message)));
            }
            finally
            {
                if (session != null && (session.Stopped || closed))
                    lock (captureSessionGate) FinishCaptureFailure(session);
                Restore();
                FrameCoordinationTrace.Heal();
                if (Volatile.Read(ref generation) == epoch)
                {
                    state = ((session != null && session.Stopped && !session.NoChangeNeeded) ? 4 : 0);
                }
            }
        }

        private static bool WaitForStableForeground(FrameCaptureSession session, string name, Func<bool> admitted, Func<int, bool> foregroundOwner)
        {
            using (var foreground = new FrameCaptureForeground(session.Pid, foregroundOwner))
            {
                if (!foreground.Available)
                {
                    if (admitted())
                    {
                        string reason = Logger.Text("无法监视前台切换", "could not monitor foreground changes");
                        ActionFailureStore.Trip(ActionKey, name, reason);
                        var failure = new FrameCoordinationSample().Reject(FrameCaptureIssue.CaptureFailed, reason);
                        SetPendingCaptureFailure(session, WaitingLine(name, failure));
                        lock (captureSessionGate) FinishCaptureFailure(session, true);
                    }
                    return false;
                }
                if (!Wait(ForegroundSettleMs, () => admitted() && foreground.StillForeground())) return false;
            }
            lock (captureSessionGate) session.NeedsForegroundStability = false;
            return true;
        }

        private static void ObserveForegroundInterruption(FrameCaptureSession session, FrameCoordinationSample sample, string name)
        {
            lock (captureSessionGate) session.NeedsForegroundStability = true;
            if (!sample.TraceStarted) return;
            ObserveCapture(session, sample, false);
            SetPendingCaptureFailure(session, WaitingLine(name, sample));
        }

        internal static bool Apply(FrameCoordinationSample sample, Func<bool> alive)
        {
            if (sample != null && sample.LayoutObservation) return false;
            lock (ThreadPriorityReservation.Gate)
            lock (mutation)
            {
                applyExecutionFailure = null;
                if (sample != null)
                {
                    sample.NoChangeNeeded = false;
                    sample.DependencyBoosted = false;
                    sample.DependencyPeerAdjusted = false;
                    sample.SecondDependencyBoosted = false;
                    sample.PriorityReserved = false;
                    sample.ObservedPresentPriority = sample.ObservedWorkerPriority = null;
                }
                long presentBirth;
                if (sample == null || !sample.Valid || sample.Pid <= 0 || sample.Birth <= 0 || sample.PresentTid <= 0 || !sample.Threads.TryGetValue(sample.PresentTid, out presentBirth) || presentBirth <= 0 || !alive())
                {
                    return false;
                }
                int presentTarget = SamplePresentTarget(sample), workerTarget = SampleWorkerTarget(sample);
                long workerBirth = 0;
                bool hasWorker = sample.WorkerTid > 0 && sample.WorkerTid != sample.PresentTid &&
                    sample.Threads.TryGetValue(sample.WorkerTid, out workerBirth);
                bool presentReserved = ThreadPriorityReservation.Contains(sample.Pid, sample.Birth, sample.PresentTid, presentBirth);
                bool workerReserved = hasWorker && ThreadPriorityReservation.Contains(sample.Pid, sample.Birth, sample.WorkerTid, workerBirth);
                sample.PriorityReserved = presentReserved || workerReserved;
                if (presentReserved && (!hasWorker || workerBirth <= 0 || workerReserved)) return false;
                // 渲染亲和性的固定线程提优先归还原值 同一条线程只按线程协同的档位 不叠加
                if (!RenderPinPriority.ReleaseFor(sample.Pid, sample.Birth, sample.PresentTid, presentBirth)
                    || (hasWorker && workerBirth > 0 && !RenderPinPriority.ReleaseFor(sample.Pid, sample.Birth, sample.WorkerTid, workerBirth))) return false;
                if (!RestoreLocked()) return false;
                List<FrameThreadReceipt> list = new List<FrameThreadReceipt>(2);
                for (int role = 0; role < 2; role++)
                {
                    bool present = role == 0;
                    if (present ? presentReserved : !hasWorker || workerReserved) continue;
                    var receipt = new FrameThreadReceipt {
                        Pid = sample.Pid, ProcessBirth = sample.Birth, Tid = present ? sample.PresentTid : sample.WorkerTid,
                        ThreadBirth = present ? presentBirth : workerBirth, Applied = present ? presentTarget : workerTarget
                    };
                    int priority;
                    int readResult = platform.Read(receipt, out priority);
                    if (readResult != 0)
                    {
                        if (readResult < 0)
                        {
                            applyExecutionFailure = "Thread original state could not be read";
                        }
                        return false;
                    }
                    if (present) sample.ObservedPresentPriority = priority;
                    else sample.ObservedWorkerPriority = priority;
                    if (priority >= -2 && priority < 1)
                    {
                        receipt.Original = priority;
                        list.Add(receipt);
                    }
                }
                if (list.Count == 0)
                {
                    sample.NoChangeNeeded = !sample.PriorityReserved;
                    return false;
                }
                string encodeResult = Encode(list);
                if (!alive())
                {
                    return false;
                }
                string value2;
                if (!Settings.SaveStrDurable("FrameCoordinationJournalV1", encodeResult) || !Settings.TryLoadStr("FrameCoordinationJournalV1", out value2) || value2 != encodeResult)
                {
                    applyExecutionFailure = "Thread recovery record could not be saved or verified";
                    return false;
                }
                FrameRecoveryBudget.Own("priority", sample.Pid, sample.Birth);
                foreach (FrameThreadReceipt item in list)
                {
                    if (!alive())
                    {
                        RestoreLocked();
                        return false;
                    }
                    if (!platform.Set(item, item.Original, item.Applied))
                    {
                        int priority2;
                        int readResult2 = platform.Read(item, out priority2);
                        if (readResult2 <= 0 && (readResult2 < 0 || priority2 == item.Original || priority2 == item.Applied))
                        {
                            applyExecutionFailure = "Thread priority apply or readback failed";
                        }
                        RestoreLocked();
                        return false;
                    }
                }
                if (!FrameMemoryProtection.Apply(list, platform as IFrameThreadMemory, alive))
                {
                    applyExecutionFailure = FrameMemoryProtection.ExecutionFailure;
                    if (!FrameMemoryProtection.Restore())
                    {
                        applyExecutionFailure = "Thread memory protection could not be restored";
                    }
                    RestoreLocked();
                    return false;
                }
                // 附加线程不参与内存提优，也不抢占已有线程的优先级所有权。
                if (list.Count == 2 && sample.DependencyTid > 0 && !AddDependencies(sample, list, encodeResult, alive))
                {
                    applyExecutionFailure = "Could not reconcile dependency-thread priority ownership";
                    RestoreLocked();
                    return false;
                }
                if (!alive())
                {
                    sample.DependencyBoosted = sample.DependencyPeerAdjusted = sample.SecondDependencyBoosted = false;
                    RestoreLocked();
                    return false;
                }
                return true;
            }
        }

        // 必须在两条原有线程均已成功接管时追加。候选消失、已有优先级或拒绝提优时保留原来的两条。
        private static bool AddDependencies(FrameCoordinationSample sample, List<FrameThreadReceipt> pair, string original, Func<bool> alive)
        {
            // 游戏也可能自行提到高。只有本局明确开启整个游戏提优才允许给同核线程让行。
            if (sample.DependencyLongWaitsOnly || (sample.WholeGameBoost && sample.DependencyPeerTid > 0))
            {
                uint priority = NativeFrameThreads.ReadPriorityClass(sample.Pid, sample.Birth);
                if (sample.WholeGameBoost && priority == Native.HIGH_PRIORITY_CLASS
                    && sample.DependencyPeerTid > 0 && sample.SecondDependencyTid == 0)
                    return AddContentionPair(sample, pair, original, alive);
                if (sample.DependencyLongWaitsOnly && priority != Native.NORMAL_PRIORITY_CLASS) return true;
            }
            if (!AddDependency(sample, pair, original, alive, false)) return false;
            if (!sample.DependencyBoosted || sample.SecondDependencyTid <= 0 || sample.SecondDependencyTid == sample.DependencyTid)
                return true;
            return AddDependency(sample, pair, Encode(pair), alive, true);
        }

        private static FrameThreadReceipt OptionalThread(FrameCoordinationSample sample, int tid, int applied)
        {
            long created;
            if (tid <= 0 || tid == sample.PresentTid || tid == sample.WorkerTid
                || sample.LostEvents != 0 || sample.LossTolerated || sample.Issue != FrameCaptureIssue.None || sample.SkippedReplayRecords != 0
                || !sample.Threads.TryGetValue(tid, out created) || created <= 0
                || ThreadPriorityReservation.Contains(sample.Pid, sample.Birth, tid, created)
                || RenderPinPriority.Holds(sample.Pid, sample.Birth, tid, created)) return null;
            var row = new FrameThreadReceipt { Pid = sample.Pid, ProcessBirth = sample.Birth, Tid = tid,
                ThreadBirth = created, Original = 0, Applied = applied };
            int priority;
            return platform.Read(row, out priority) == 0 && priority == 0 ? row : null;
        }

        // 高优先级进程中仅抬高上游，仍可能和同核竞争者并列。只对已核实的两条普通线程
        // 同时建立回执。任一端不可用、发生外部改动或进程不再是高优先级时都不保留单边调整。
        private static bool AddContentionPair(FrameCoordinationSample sample, List<FrameThreadReceipt> pair,
            string original, Func<bool> alive)
        {
            if (sample.DependencyFrames < 10 || sample.DependencyPeerTid == sample.DependencyTid
                || sample.DependencyProcessors == 0 || pair[0].Applied != PresentThreadPriority
                || pair[1].Applied != PresentThreadPriority || !alive()) return true;
            var upstream = OptionalThread(sample, sample.DependencyTid, 2);
            var peer = OptionalThread(sample, sample.DependencyPeerTid, -2);
            if (upstream == null || peer == null || !alive()) return true;
            string next = Encode(new List<FrameThreadReceipt>(pair) { upstream, peer });
            if (!ReplacePriorityJournal(original, next)) return UndoJournalAppend(original, next);
            if (alive() && platform.Set(upstream, 0, upstream.Applied) && alive()
                && NativeFrameThreads.ReadPriorityClass(sample.Pid, sample.Birth) == Native.HIGH_PRIORITY_CLASS
                && platform.Set(peer, 0, peer.Applied) && OwnsPriority(upstream) && OwnsPriority(peer)
                && NativeFrameThreads.ReadPriorityClass(sample.Pid, sample.Birth) == Native.HIGH_PRIORITY_CLASS)
            {
                sample.DependencyBoosted = sample.DependencyPeerAdjusted = true;
                var load = new FrameDependencyLoad(sample.DependencyProcessors);
                dependencyLoads[upstream.Tid] = load;
                load.Eased();
                return true;
            }
            bool clean = !peer.PriorityWritten || ReturnPriority(peer);
            if (upstream.PriorityWritten && !ReturnPriority(upstream)) clean = false;
            return clean && ReplacePriorityJournal(next, original);
        }

        private static bool OwnsPriority(FrameThreadReceipt row)
        {
            int priority;
            return platform.Read(row, out priority) == 0 && priority == row.Applied;
        }

        private static bool ReturnPriority(FrameThreadReceipt row)
        {
            int priority;
            int read = platform.Read(row, out priority);
            return read > 0 || (read == 0 && (priority != row.Applied || platform.Set(row, row.Applied, row.Original)));
        }

        private static bool UndoJournalAppend(string original, string next)
        {
            string current;
            return Settings.TryLoadStr(JournalKey, out current) && (current == original
                || (current == next && ReplacePriorityJournal(next, original)));
        }

        private static bool AddDependency(FrameCoordinationSample sample, List<FrameThreadReceipt> pair, string original,
            Func<bool> alive, bool second)
        {
            int tid = second ? sample.SecondDependencyTid : sample.DependencyTid;
            int count = second ? sample.SecondDependencyFrames : sample.DependencyFrames;
            if (count < 8 || !alive()) return true;
            var row = OptionalThread(sample, tid, 1);
            if (row == null || !alive()) return true;
            var extended = new List<FrameThreadReceipt>(pair) { row };
            string next = Encode(extended);
            if (!ReplacePriorityJournal(original, next)) return UndoJournalAppend(original, next);
            if (alive() && platform.Set(row, row.Original, row.Applied))
            {
                pair.Add(row);
                if (second) sample.SecondDependencyBoosted = true;
                else sample.DependencyBoosted = true;
                var load = new FrameDependencyLoad(second ? sample.SecondDependencyProcessors : sample.DependencyProcessors);
                dependencyLoads[tid] = load;
                load.Eased();
                return true;
            }
            return (!row.PriorityWritten || ReturnPriority(row)) && ReplacePriorityJournal(next, original);
        }

        private static bool ReplacePriorityJournal(string expected, string next)
        {
            string check;
            return Settings.TryLoadStr(JournalKey, out check) && check == expected && Settings.SaveStrDurable(JournalKey, next)
                && Settings.TryLoadStr(JournalKey, out check) && check == next;
        }

        internal static bool ApplyIsolated(FrameCoordinationSample sample, Func<bool> alive, string target)
        {
            if (sample != null && sample.LayoutObservation) return false;
            if (sample == null || !sample.Valid || alive == null || !alive() || string.IsNullOrEmpty(target))
            {
                return false;
            }
            if (HasResidue && !Restore())
            {
                return false;
            }
            string reason;
            if (!ActionFailureStore.TryBeginApply("FrameCoordination", target, out reason))
            {
                return false;
            }
            bool applied = false;
            string applyExecutionFailureSnapshot = null;
            try
            {
                applied = Apply(sample, alive);
                applyExecutionFailureSnapshot = applyExecutionFailure;
            }
            catch (Exception ex)
            {
                applyExecutionFailureSnapshot = ex.Message;
            }
            if (applied && ActionFailureStore.CompleteApply("FrameCoordination", target))
            {
                return true;
            }
            if (applied)
            {
                applyExecutionFailureSnapshot = "Thread action completion could not be saved";
            }
            if (applyExecutionFailureSnapshot == null)
            {
                if (Restore())
                {
                    if (sample.NoChangeNeeded || sample.PriorityReserved) ActionFailureStore.CompleteApply("FrameCoordination", target);
                    else ActionFailureStore.CancelApply("FrameCoordination", target);
                }
                else
                {
                    ActionFailureStore.Trip("FrameCoordination", target, "Thread restoration is incomplete; new applications stopped");
                }
            }
            else
            {
                ActionFailureStore.Trip("FrameCoordination", target, applyExecutionFailureSnapshot);
                Restore();
            }
            return false;
        }

        private static string Encode(List<FrameThreadReceipt> receipts)
        {
            List<string> list = new List<string>();
            list.Add(IsContentionPair(receipts) ? "v5" : receipts.Count == 4 ? "v4" : receipts.Count == 3 ? "v3" : "v2");
            List<string> list2 = list;
            foreach (FrameThreadReceipt receipt in receipts)
            {
                list2.Add(receipt.Encode() + "|" + receipt.Applied);
            }
            return string.Join(";", list2.ToArray());
        }

        private static bool IsContentionPair(List<FrameThreadReceipt> rows)
        {
            return rows.Count == 4 && rows[3].Applied == -2;
        }

        internal static bool Parse(string text, out List<FrameThreadReceipt> result)
        {
            result = new List<FrameThreadReceipt>();
            if (text == "")
            {
                return true;
            }
            string[] parts = text.Split(';');
            bool coupled = parts[0] == "v5";
            int chainSize = coupled || parts[0] == "v4" ? 4 : parts[0] == "v3" ? 3 : 0;
            if (chainSize != 0 ? parts.Length != chainSize + 1 : (parts.Length < 2 || parts.Length > 3 || (parts[0] != "v1" && parts[0] != "v2")))
            {
                return false;
            }
            bool legacy = parts[0] == "v1";
            HashSet<int> hashSet = new HashSet<int>();
            for (int i = 1; i < parts.Length; i++)
            {
                string[] parts2 = parts[i].Split('|');
                FrameThreadReceipt frameThreadReceipt = new FrameThreadReceipt();
                if (parts2.Length != (legacy ? 5 : 6) || !int.TryParse(parts2[0], out frameThreadReceipt.Pid)
                    || !long.TryParse(parts2[1], out frameThreadReceipt.ProcessBirth) || !int.TryParse(parts2[2], out frameThreadReceipt.Tid)
                    || !long.TryParse(parts2[3], out frameThreadReceipt.ThreadBirth) || !int.TryParse(parts2[4], out frameThreadReceipt.Original)
                    || (!legacy && !int.TryParse(parts2[5], out frameThreadReceipt.Applied))
                    || frameThreadReceipt.Pid <= 0 || frameThreadReceipt.Tid <= 0 || frameThreadReceipt.ProcessBirth <= 0
                    || frameThreadReceipt.ThreadBirth <= 0 || frameThreadReceipt.Original < -2 || frameThreadReceipt.Original > 0
                    || !hashSet.Add(frameThreadReceipt.Tid))
                {
                    return false;
                }
                if (result.Count > 0 && (frameThreadReceipt.Pid != result[0].Pid || frameThreadReceipt.ProcessBirth != result[0].ProcessBirth))
                {
                    return false;
                }
                int level = frameThreadReceipt.Applied;
                if (i >= 3 && frameThreadReceipt.Original != 0) return false;
                if (coupled)
                {
                    if (level != (i <= 2 ? PresentThreadPriority : i == 3 ? 2 : -2)) return false;
                }
                else if (i >= 3 ? level != 1 : level != 1 && level != 2 && level != PresentThreadPriority) return false;
                result.Add(frameThreadReceipt);
            }
            return true;
        }

        private static bool LeaseHealthy()
        {
            return LeaseState() == LeaseOk;
        }

        private const int LeaseOk = 0, LeaseThreadGone = 1, LeaseChanged = 2;

        // 区分被提优的线程已退出和优先级被别人改动 前者重新识别 后者视为游戏接管 停止重复提优
        private static int LeaseState()
        {
            lock (mutation)
            {
                string value;
                if (!Settings.TryLoadStr(JournalKey, out value) || value.Length == 0) return LeaseChanged;
                if (value != verifiedLeaseJournal)
                {
                    List<FrameThreadReceipt> rows;
                    if (!Parse(value, out rows)) return LeaseChanged;
                    verifiedLeaseJournal = value;
                    verifiedLeaseRows = rows;
                }
                bool gone = false;
                for (int index = 0; index < verifiedLeaseRows.Count; index++)
                {
                    FrameThreadReceipt item = verifiedLeaseRows[index];
                    int priority;
                    long previousCpu = item.CpuTime;
                    int read = platform.Read(item, out priority);
                    bool coupled = index >= 2 && IsContentionPair(verifiedLeaseRows);
                    if (index >= 2 && !gone && (read >= 0 || coupled))
                    {
                        // 退出、游戏自行改档或连续两轮无 CPU 进展时撤回可选调整。成对写入的两端须一起撤回。
                        item.InactiveChecks = previousCpu >= 0 && item.CpuTime == previousCpu ? item.InactiveChecks + 1 : 0;
                        FrameDependencyLoad load;
                        if (read != 0 || priority != item.Applied || item.InactiveChecks >= 2
                            || (coupled && index == 2 && NativeFrameThreads.ReadPriorityClass(item.Pid, item.ProcessBirth) != Native.HIGH_PRIORITY_CLASS)
                            || (dependencyLoads.TryGetValue(item.Tid, out load) && load.Eased()))
                        {
                            int first = coupled ? 2 : index, last = coupled ? 3 : index;
                            for (int i = last; i >= first; i--)
                                if (!ReturnPriority(verifiedLeaseRows[i])) return LeaseChanged;
                            var retained = new List<FrameThreadReceipt>(verifiedLeaseRows);
                            retained.RemoveRange(first, last - first + 1);
                            string updated = Encode(retained);
                            if (!ReplacePriorityJournal(value, updated)) return LeaseChanged;
                            for (int i = first; i <= last; i++) dependencyLoads.Remove(verifiedLeaseRows[i].Tid);
                            value = verifiedLeaseJournal = updated;
                            verifiedLeaseRows = retained;
                            index = first - 1;
                            continue;
                        }
                    }
                    if (read > 0) { gone = true; continue; }
                    if (read != 0 || priority != item.Applied)
                    {
                        return LeaseChanged;
                    }
                }
                if (gone) return LeaseThreadGone;
                return FrameMemoryProtection.Healthy() ? LeaseOk : LeaseChanged;
            }
        }

        private static long PresenterBirth(FrameCoordinationSample sample, int target, long created)
        {
            long birth;
            if (sample == null || !sample.Valid || sample.Pid != target || sample.Birth != created || sample.PresentTid <= 0
                || sample.Threads == null || !sample.Threads.TryGetValue(sample.PresentTid, out birth) || birth <= 0) return 0;
            return birth;
        }

        // 按常规时机或连续高负载触发一次完整采样，识别稳定唤醒提交线程的主逻辑线程。
        // 切出打断、提前采样证据不足或确认提交线程更换时，最多保留一次补采。超出预算不重试。
        // 返回 1 已补充 0 保持原状 -1 补充失败且原提优也没能恢复 调用方结束本轮 由下一轮重新识别
        private static int TryAddWorker(int target, long created, string name, Func<bool> alive, Func<bool> canApply,
            Func<int, bool> foregroundOwner, FrameCaptureSession session, FrameCoordinationSample current,
            ref int appliedReleaseVersion, out FrameCoordinationSample upgraded, bool early = false)
        {
            upgraded = null;
            lock (captureSessionGate)
            {
                session.WorkerProbeDone = true;
                if (session.WorkerProbeAttempts >= 2) return 0;
                session.WorkerProbeAttempts++;
            }
            ThreadLayoutCaptureRequest request = Volatile.Read(ref layoutObservation);
            FrameCoordinationSample full = TakeWorkerCapture(target, created, alive, foregroundOwner);
            // 补充的主逻辑线程沿用本次租约的档位
            StampTargets(full, SamplePresentTarget(current), SampleWorkerTarget(current), current.WholeGameBoost);
            bool interrupted = full != null && full.Issue == FrameCaptureIssue.ForegroundInterrupted;
            bool inconclusive = full != null && (full.Issue == FrameCaptureIssue.InsufficientEvidence
                || (full.Valid && (full.WorkerTid <= 0 || full.PresentTid != current.PresentTid)));
            if (session.WorkerProbeAttempts == 1 && (interrupted || (early && inconclusive)))
                lock (captureSessionGate) session.WorkerProbeDone = false;
            if (!alive()) return 0;
            if (full == null || !full.Valid || full.WorkerTid <= 0 || full.PresentTid != current.PresentTid
                || PresenterBirth(full, target, created) != current.Threads[current.PresentTid])
            {
                string outcome = full == null ? Logger.Text("采样不可用", "capture unavailable")
                    : !full.Valid ? full.Issue + " " + full.Detail
                    : full.WorkerTid <= 0 ? Logger.Text("没有稳定的主逻辑线程", "no stable main thread")
                    : Logger.Text("提交线程不一致", "presenting thread differs");
                Logger.Info(Logger.Format("线程协同 {0} | {1}{2} 采样CPU毫秒={3}", "FRAME {0} | {1}{2} sampleCpuMs={3}", name,
                    Logger.Text("本次未补充主逻辑线程：", "Main-thread boost not added on this attempt: "), outcome,
                    full == null ? "0" : full.CpuMs.ToString("F1", CultureInfo.InvariantCulture)));
                return 0;
            }
            if (request != null && ReferenceEquals(request, Volatile.Read(ref layoutObservation)))
                request.ObserveMainLogic(full, AutoCores.NowTicks);
            bool applied, restored = false;
            lock (ThreadPriorityReservation.Gate)
            {
                appliedReleaseVersion = Volatile.Read(ref priorityReleaseVersion);
                applied = ApplyIsolated(full, canApply, name);
                if (!applied) restored = ApplyIsolated(current, canApply, name);
            }
            if (!applied)
            {
                Logger.Info(Logger.Format("线程协同 {0} | {1}", "FRAME {0} | {1}", name,
                    restored ? Logger.Text("主逻辑线程提优未生效；保持只提优提交线程", "Main-thread boost was not applied; keeping the presenting-thread boost")
                        : Logger.Text("主逻辑线程提优未生效；放开并重新识别", "Main-thread boost was not applied; releasing and identifying again")));
                return restored ? 0 : -1;
            }
            Logger.SuccessFormat("线程协同 {0} | 已补充主逻辑线程 工作线程={1} 采样CPU毫秒={2} 系统事件={3} 丢失事件={4}",
                "FRAME {0} | Main thread added worker={1} sampleCpuMs={2} systemEvents={3} lostEvents={4}",
                name, full.WorkerTid, full.CpuMs.ToString("F1", CultureInfo.InvariantCulture), full.SystemEvents, full.LostEvents);
            if (full.DependencyPeerAdjusted)
                Logger.SuccessFormat("线程协同 {0} | 上游线程 {1} +2，同核独立任务 {2} -2，排队帧数={3}",
                    "FRAME {0} | Upstream {1} +2, independent same-core worker {2} -2, delayed frames={3}",
                    name, full.DependencyTid, full.DependencyPeerTid, full.DependencyFrames);
            else if (full.DependencyBoosted)
                Logger.SuccessFormat("线程协同 {0} | 依赖链 {1} → {2} → {3} 排队帧数={4} 上游提优一级",
                    "FRAME {0} | Dependency chain {1} -> {2} -> {3}, delayed frames={4}, upstream priority +1",
                    name, full.DependencyTid, full.WorkerTid, full.PresentTid, full.DependencyFrames);
            if (full.SecondDependencyBoosted)
                Logger.SuccessFormat("线程协同 {0} | 依赖链 {1} → {2} → {3} 排队帧数={4} 上游提优一级",
                    "FRAME {0} | Dependency chain {1} -> {2} -> {3}, delayed frames={4}, upstream priority +1",
                    name, full.SecondDependencyTid, full.WorkerTid, full.PresentTid, full.SecondDependencyFrames);
            upgraded = full;
            return 1;
        }

        private static FrameCoordinationSample TakeWorkerCapture(int target, long created, Func<bool> alive, Func<int, bool> foregroundOwner)
        {
#if PAVISE_SELFTEST
            // 测试替换了常规采样却没给完整采样替身时不做真实采集
            if (WorkerCaptureForTest != null) return WorkerCaptureForTest(target, created, alive);
            if (CaptureForTest != null) return null;
#endif
            return FrameCoordinationSampler.Capture(target, created, alive, FrameLayoutCapture.None, presenterOnly: false, foregroundOwner: foregroundOwner);
        }

        internal static bool Restore()
        {
            lock (mutation)
            {
                return RestoreLocked();
            }
        }

        internal static void SyncAutomaticPhase(long gameSerial, int target, long created, string materialConfig)
        {
            lock (captureSessionGate)
            {
                if (!FrameRecoveryBudget.Sync(gameSerial, target, created, materialConfig)) return;
                string phase = FrameRecoveryBudget.Cycle(target, created);
                if (phase == capturePhase) return;
                if (capturePhase != null)
                {
                    foreach (FrameCaptureSession session in captureSessions.Values) FinishCaptureFailure(session);
                    // 已结束的游戏会话不能再进入 只保留本局切回旧配置时需要的采集额度
                    if (gameSerial != capturePhaseSerial) capturePhases.Clear();
                    else if (captureSessions.Count != 0)
                        capturePhases[capturePhase] = new Dictionary<int, FrameCaptureSession>(captureSessions);
                    captureSessions.Clear();
                    Dictionary<int, FrameCaptureSession> previous;
                    if (capturePhases.TryGetValue(phase, out previous))
                    {
                        foreach (var row in previous) captureSessions[row.Key] = row.Value;
                        capturePhases.Remove(phase);
                    }
                    captureSessionsLoaded = true;
                }
                capturePhase = phase;
                capturePhaseSerial = gameSerial;
            }
        }

        private static bool LeaseReturnedByReservation()
        {
            lock (mutation)
            {
                string raw;
                List<FrameThreadReceipt> rows;
                if (!Settings.TryLoadStr(JournalKey, out raw) || !Parse(raw, out rows)) return false;
                foreach (FrameThreadReceipt row in rows)
                {
                    if (ThreadPriorityReservation.Contains(row.Pid, row.ProcessBirth, row.Tid, row.ThreadBirth)) continue;
                    int priority;
                    if (platform.Read(row, out priority) != 0 || priority != row.Applied) return false;
                }
                // 部分读取结果不能掩盖同一个五秒窗口中其他线程的所有权变化

                return FrameMemoryProtection.HealthyOutsideReservation();
            }
        }

        internal static bool ReleaseReservedPriority()
        {
            if (!HasResidue) return true;
            return FrameRecoveryBudget.Run("priority", ReleaseReservedPriorityCore,
                delegate { string raw; return Settings.TryLoadStr(JournalKey, out raw) && raw.Length == 0; });
        }

        private static bool ReleaseReservedPriorityCore()
        {
            lock (ThreadPriorityReservation.Gate)
            lock (mutation)
            {
                string raw;
                List<FrameThreadReceipt> rows;
                if (!Settings.TryLoadStr(JournalKey, out raw) || !Parse(raw, out rows)) return false;
                List<FrameThreadReceipt> remaining = new List<FrameThreadReceipt>();
                bool matched = false, releaseUpstream = false;
                if (IsContentionPair(rows))
                {
                    for (int i = 2; i < 4; i++)
                    {
                        var r = rows[i];
                        if (ThreadPriorityReservation.Contains(r.Pid, r.ProcessBirth, r.Tid, r.ThreadBirth)) releaseUpstream = true;
                    }
                }
                for (int i = 0; i < rows.Count; i++)
                {
                    FrameThreadReceipt row = rows[i];
                    // 任一主角色交出所有权后，上游线程也不再单独持有提优。
                    if (!(releaseUpstream && i >= 2)
                        && !ThreadPriorityReservation.Contains(row.Pid, row.ProcessBirth, row.Tid, row.ThreadBirth))
                    {
                        remaining.Add(row);
                        continue;
                    }
                    if (!matched) Interlocked.Increment(ref priorityReleaseVersion);
                    matched = true;
                    if (i < 2) releaseUpstream = true;
                    int priority;
                    int read = platform.Read(row, out priority);
                    if (read < 0 || (read == 0 && priority == row.Applied && !platform.Set(row, row.Applied, row.Original))) return false;
                }
                if (!FrameMemoryProtection.ReleaseReservedPriority()) return false;
                if (!matched) return true;
                string next = remaining.Count == 0 ? "" : Encode(remaining);
                if (!ReplacePriorityJournal(raw, next)) return false;
                foreach (var row in rows)
                    if (!remaining.Contains(row)) dependencyLoads.Remove(row.Tid);
                return true;
            }
        }

        private static void YieldBoostToGame(FrameCaptureSession session)
        {
            lock (captureSessionGate)
            {
                // 所有权变化后保留只读采样 禁止备用候选覆盖外部改动

                session.Stopped = true;
                session.NoChangeNeeded = true;
                session.Failures = 0;
                session.LastAttemptInterrupted = false;
                SaveCaptureSessions();
            }
        }

        private static bool RestoreLocked()
        {
            verifiedLeaseJournal = null;
            verifiedLeaseRows = null;
            dependencyLoads.Clear();
            FrameRecoveryBudget.ObserveExit(CaptureProcessState);
            bool restoreSucceeded = FrameMemoryProtection.Restore();
            string raw;
            if (Settings.TryLoadStr(JournalKey, out raw) && raw.Length == 0) return restoreSucceeded;
            return FrameRecoveryBudget.Run("priority", RestorePriorityCore) && restoreSucceeded;
        }

        private static bool RestorePriorityCore()
        {
            string value;
            List<FrameThreadReceipt> result;
            if (!Settings.TryLoadStr("FrameCoordinationJournalV1", out value) || !Parse(value, out result))
            {
                return false;
            }
            if (value.Length == 0)
            {
                return true;
            }
            bool allRestored = true;
            foreach (FrameThreadReceipt item in result)
            {
                int priority;
                int readResult = platform.Read(item, out priority);
                if (readResult < 0)
                {
                    allRestored = false;
                }
                else if (readResult == 0 && priority == item.Applied && !platform.Set(item, item.Applied, item.Original))
                {
                    allRestored = false;
                }
            }
            string value2;
            bool journalCleared = allRestored && Settings.TryLoadStr("FrameCoordinationJournalV1", out value2) && value2 == value && Settings.SaveStr("FrameCoordinationJournalV1", "") && Settings.TryLoadStr("FrameCoordinationJournalV1", out value2) && value2.Length == 0;
            return journalCleared;
        }

        internal static bool ReleaseExcept(int keepPid, long keepBirth)
        {
            lock (sync)
            {
                List<FrameThreadReceipt> result = null;
                string value;
                bool keepOwnedRenderer = keepPid > 0 && pid == keepPid && birth == keepBirth && Settings.TryLoadStr("FrameCoordinationJournalV1", out value) && Parse(value, out result);
                if (keepOwnedRenderer)
                {
                    foreach (FrameThreadReceipt item in result)
                    {
                        if (item.Pid != keepPid || item.ProcessBirth != keepBirth)
                        {
                            keepOwnedRenderer = false;
                        }
                    }
                    if (keepOwnedRenderer)
                    {
                        return true;
                    }
                }
                Interlocked.Increment(ref generation);
                state = 0;
            }
            bool restoreSucceeded = Restore();
            return restoreSucceeded & FrameCoordinationTrace.Heal();
        }

        internal static bool Close(int timeout)
        {
            Stopwatch stopwatch = Stopwatch.StartNew();
            Task<bool> pending;
            lock (sync)
            {
                closed = true;
                Interlocked.Increment(ref generation);
                Thread thread = worker, observer = leaseObserver;
                if (thread == Thread.CurrentThread || observer == Thread.CurrentThread) return false;
                // ETW 停止可能阻塞 由清理任务持有会话并结清回执
                if (closeTask == null || closeTask.IsCompleted)
                    closeTask = Task.Run(() => CloseCore(thread, observer, stopwatch, timeout));
                pending = closeTask;
            }
            return pending.Wait(RemainingCloseMs(stopwatch, timeout)) && pending.Result;
        }

        private static int RemainingCloseMs(Stopwatch stopwatch, int timeout)
        { return (int)Math.Max(0L, timeout - stopwatch.ElapsedMilliseconds); }

        private static bool CloseCore(Thread thread, Thread observer, Stopwatch stopwatch, int timeout)
        {
            bool result = FrameCoordinationTrace.CloseIdentity(RemainingCloseMs(stopwatch, timeout));
            if (thread != null && thread.IsAlive && !thread.Join(RemainingCloseMs(stopwatch, timeout)))
            {
                return false;
            }
            if (observer != null && observer.IsAlive && !observer.Join(RemainingCloseMs(stopwatch, timeout)))
            {
                return false;
            }
            FinishCaptureFailures();
            bool restoreSucceeded = Restore();
            if (restoreSucceeded & FrameCoordinationTrace.Heal() & FrameCaptureReservation.StopRuntime())
            {
                return result;
            }
            return false;
        }

        internal static bool HealFromCrash()
        { return HealFromCrash(true); }

        internal static bool HealFromCrash(bool recoverReservation)
        {
            return FrameCoordinationTrace.Heal() & (!recoverReservation || FrameCaptureReservation.Recover()) & Restore() & RenderPinPriority.Heal();
        }

        internal static void EnsureObserver(int target, long created, string name, Func<bool> admitted)
        {
            if (target <= 0 || created <= 0 || admitted == null || !admitted())
            {
                return;
            }
            ThreadLayoutCaptureRequest request = Volatile.Read(ref layoutObservation);
            if (request == null || request.Pid != target || request.Birth != created) return;
            if (!request.NeedsCapture(AutoCores.NowTicks)) return;
            lock (sync)
            {
                if (closed)
                {
                    return;
                }
                if (worker != null && worker.IsAlive)
                {
                    if (!observing && pid == target && birth == created && state == 2)
                    {
                        // 提优已生效 在租约期内另开只读观察 不为采集撤回提优
                        StartLeaseObserverLocked(target, created, admitted, request);
                        return;
                    }
                    // 提优正在采集或写入 等它有结果再决定 不打断也不撤回
                    if (!observing && pid == target && birth == created && state == 1) return;
                    if ((observing && (pid != target || birth != created))
                        || (!observing && object.ReferenceEquals(request, Volatile.Read(ref layoutObservation))
                            && request.NeedsCapture(AutoCores.NowTicks)))
                    {
                        Interlocked.Increment(ref generation);
                    }
                    return;
                }
                int stage;
                if (object.ReferenceEquals(request, Volatile.Read(ref layoutObservation))
                    && request.TryBegin(AutoCores.NowTicks, out stage))
                {
                    pid = target;
                    birth = created;
                    observing = true;
                    int epoch = Interlocked.Increment(ref generation);
                    try
                    {
                        worker = new Thread((ThreadStart)delegate
                        {
                            Observe(target, created, epoch, admitted, request, stage);
                        });
                        worker.IsBackground = true;
                        worker.Name = "Pavise.FrameObserver";
                        worker.Priority = ThreadPriority.BelowNormal;
                        worker.Start();
                    }
                    catch (Exception error)
                    {
                        observing = false;
                        worker = null;
                        state = 3;
                        request.Complete(stage, new FrameCoordinationSample { Pid = target, Birth = created, LayoutObservation = true }
                            .Reject(FrameCaptureIssue.CaptureFailed, Logger.Text("观察线程启动失败：", "Observer thread failed to start: ") + error.GetType().Name + " " + error.Message));
                    }
                }
            }
        }

        internal static void ReleaseObserver()
        {
            lock (sync)
            {
                // 租约期观察只撤自己的代次 不能连带撤回提优
                Interlocked.Increment(ref leaseObserverEpoch);
                if (observing && worker != null && worker.IsAlive)
                {
                    Interlocked.Increment(ref generation);
                }
            }
        }

        internal static bool ReleaseBoost(int observedPid, long observedBirth)
        {
            bool keepObservation;
            lock (sync)
            {
                keepObservation = observing && worker != null && worker.IsAlive && observedPid > 0 && pid == observedPid && birth == observedBirth;
                if (!keepObservation)
                {
                    Interlocked.Increment(ref generation);
                    state = 0;
                }
            }
            bool restoreSucceeded = Restore();
            if (!keepObservation)
            {
                restoreSucceeded &= FrameCoordinationTrace.Heal();
            }
            return restoreSucceeded;
        }

        // 调用方持有 sync 且提优租约正在生效 提优代次改变 观察资格撤销或进程退出都会停下本次采集
        private static void StartLeaseObserverLocked(int target, long created, Func<bool> admitted, ThreadLayoutCaptureRequest request)
        {
            if (leaseObserver != null && leaseObserver.IsAlive) return;
            int stage;
            if (!object.ReferenceEquals(request, Volatile.Read(ref layoutObservation))
                || !request.TryBegin(AutoCores.NowTicks, out stage)) return;
            int lease = Volatile.Read(ref generation);
            int epoch = Interlocked.Increment(ref leaseObserverEpoch);
            Func<bool> alive = () => Volatile.Read(ref leaseObserverEpoch) == epoch && Current(lease, admitted);
            try
            {
                leaseObserver = new Thread((ThreadStart)delegate
                {
                    ObserveDuringLease(target, created, alive, request, stage);
                });
                leaseObserver.IsBackground = true;
                leaseObserver.Name = "Pavise.FrameLeaseObserver";
                leaseObserver.Priority = ThreadPriority.BelowNormal;
                leaseObserver.Start();
            }
            catch (Exception error)
            {
                leaseObserver = null;
                request.Complete(stage, new FrameCoordinationSample { Pid = target, Birth = created, LayoutObservation = true }
                    .Reject(FrameCaptureIssue.CaptureFailed, Logger.Text("观察线程启动失败：", "Observer thread failed to start: ") + error.GetType().Name + " " + error.Message));
            }
        }

        private static void ObserveDuringLease(int target, long created, Func<bool> alive, ThreadLayoutCaptureRequest request, int stage)
        {
            try
            {
                TakeObserverCapture(target, created, alive, request, stage);
            }
            catch (Exception ex)
            {
                request.Cancel(ex.GetType().Name + " " + ex.Message);
            }
            finally
            {
                lock (sync)
                {
                    if (object.ReferenceEquals(leaseObserver, Thread.CurrentThread)) leaseObserver = null;
                }
            }
        }

        private static void Observe(int target, long created, int epoch, Func<bool> admitted, ThreadLayoutCaptureRequest request, int stage)
        {
            Func<bool> func = () => Current(epoch, admitted);
            try
            {
                state = 1;
                TakeObserverCapture(target, created, func, request, stage);
            }
            catch (Exception ex)
            {
                request.Cancel(ex.GetType().Name + " " + ex.Message);
            }
            finally
            {
                lock (sync)
                {
                    if (Volatile.Read(ref generation) == epoch) state = 0;
                    if (object.ReferenceEquals(worker, Thread.CurrentThread)) { worker = null; observing = false; }
                }
            }
        }

        private static FrameCaptureSession CaptureSession(int target, long created)
        {
            lock (captureSessionGate)
            {
                if (!LoadCaptureSessions())
                {
                    return null;
                }
                FrameCaptureSession value;
                if (captureSessions.TryGetValue(target, out value) && value.Birth == created)
                {
                    return value;
                }
                if (value != null)
                {
                    if (CaptureProcessState(target, created) != 0)
                    {
                        return null;
                    }
                    FinishCaptureFailure(value);
                    captureSessions.Remove(target);
                }
                if (captureSessions.Count >= 64)
                {
                    List<int> list = new List<int>();
                    foreach (KeyValuePair<int, FrameCaptureSession> captureSession in captureSessions)
                    {
                        if (CaptureProcessState(captureSession.Key, captureSession.Value.Birth) > 0)
                        {
                            list.Add(captureSession.Key);
                        }
                    }
                    foreach (int item in list)
                    {
                        FinishCaptureFailure(captureSessions[item]);
                        captureSessions.Remove(item);
                    }
                    if (captureSessions.Count >= 64)
                    {
                        return null;
                    }
                }
                value = new FrameCaptureSession(target, created);
                captureSessions[target] = value;
                return value;
            }
        }

        private static bool LoadCaptureSessions()
        {
            if (captureSessionsLoaded)
            {
                return !captureSessionStoreFailed;
            }
            captureSessionsLoaded = true;
            string value;
            if (!Settings.TryLoadStr("FrameCoordinationCaptureSessionsV1", out value))
            {
                return CaptureSessionLoadFailed();
            }
            if (value.Length == 0)
            {
                return true;
            }
            string[] valueParts = value.Split(';');
            bool firstVersion = valueParts[0] == "v1";
            bool legacy = firstVersion || valueParts[0] == "v2";
            bool storesForeground = valueParts[0] == "v4";
            if ((!legacy && valueParts[0] != "v3" && !storesForeground) || valueParts.Length > 65)
            {
                return CaptureSessionLoadFailed();
            }
            int storedLimit = firstVersion ? 3 : MaxCaptureFailures;
            int failureIndex = legacy ? 3 : 2;
            for (int i = 1; i < valueParts.Length; i++)
            {
                string[] parts = valueParts[i].Split('|');
                int pid, failures, stopped, noChangeNeeded, oldFlag, interrupted = 0;
                long birth;
                if (parts.Length != failureIndex + (storesForeground ? 4 : 3) || !int.TryParse(parts[0], out pid) || pid <= 0
                    || !long.TryParse(parts[1], out birth) || birth <= 0
                    || (legacy && (!int.TryParse(parts[2], out oldFlag) || (oldFlag != 0 && oldFlag != 1)))
                    || !int.TryParse(parts[failureIndex], out failures) || failures < 0 || failures > storedLimit
                    || !int.TryParse(parts[failureIndex + 1], out stopped) || (stopped != 0 && stopped != 1)
                    || !int.TryParse(parts[failureIndex + 2], out noChangeNeeded) || (noChangeNeeded != 0 && noChangeNeeded != 1)
                    || (storesForeground && (!int.TryParse(parts[failureIndex + 3], out interrupted)
                        || (interrupted != 0 && (interrupted != 1 || failures == 0 || noChangeNeeded != 0))))
                    || (failures == storedLimit && stopped == 0) || (noChangeNeeded != 0 && stopped == 0)
                    || captureSessions.ContainsKey(pid))
                {
                    return CaptureSessionLoadFailed();
                }
                captureSessions[pid] = new FrameCaptureSession(pid, birth)
                {
                    Failures = firstVersion && failures == storedLimit ? MaxCaptureFailures : failures,
                    Stopped = stopped != 0,
                    NoChangeNeeded = noChangeNeeded != 0,
                    LastAttemptInterrupted = interrupted != 0,
                    NeedsForegroundStability = interrupted != 0,
                    LastFailureKey = interrupted == 0 ? null : "lib.runtime.capture.foregroundInterrupted"
                };
            }
            return true;
        }

        private static bool CaptureSessionLoadFailed()
        {
            captureSessions.Clear();
            captureSessionStoreFailed = true;
            Logger.Warn(Logger.Format("线程协同 {0}", "FRAME {0}", Logger.Text("采样状态无法读取，保留系统调度", "Capture state is unreadable; system scheduling retained")));
            return false;
        }

        private static void SaveCaptureSessions()
        {
            List<string> list = new List<string>();
            list.Add("v4");
            List<string> list2 = list;
            foreach (FrameCaptureSession value2 in captureSessions.Values)
            {
                if (value2.Failures != 0 || value2.Stopped)
                {
                    list2.Add(value2.Pid.ToString(CultureInfo.InvariantCulture) + "|" + value2.Birth.ToString(CultureInfo.InvariantCulture) + "|" + value2.Failures.ToString(CultureInfo.InvariantCulture) + "|" + (value2.Stopped ? "1" : "0") + "|" + (value2.NoChangeNeeded ? "1" : "0") + "|" + (value2.LastAttemptInterrupted ? "1" : "0"));
                }
            }
            string joinResult = ((list2.Count == 1) ? "" : string.Join(";", list2.ToArray()));
            string value;
            if (Settings.SaveStr("FrameCoordinationCaptureSessionsV1", joinResult) && Settings.TryLoadStr("FrameCoordinationCaptureSessionsV1", out value) && value == joinResult)
            {
                return;
            }
            captureSessionStoreFailed = true;
            foreach (FrameCaptureSession value3 in captureSessions.Values)
            {
                value3.Stopped = true;
            }
        }

        private static void SetPendingCaptureFailure(FrameCaptureSession session, CaptureNotice failure)
        {
            if (session == null) return;
            lock (captureSessionGate)
            {
                session.PendingFailure = failure;
                if (failure == null)
                {
                    session.CaptureFailureLogged = false;
                }
                else if (!session.Stopped && !session.CaptureFailureLogged && failure.TerminalSeverity != LogEventSeverity.Info)
                {
                    session.CaptureFailureLogged = true;
                    Logger.Info(failure.Body);
                }
            }
        }

        private static void FinishCaptureFailure(FrameCaptureSession session, bool terminalFailure = false)
        {
            CaptureNotice failure = session.PendingFailure;
            if (failure == null) return;
            session.PendingFailure = null;
            string line = Logger.Format("{0} | {1}", "{0} | {1}", failure.Body,
                session.Stopped && session.NoChangeNeeded ? Logger.Text("采样确认无需提优", "Capture confirmed no boost needed")
                    : session.Stopped || terminalFailure ? Logger.Text("本阶段停止采集", "Capture stopped for this phase")
                    : Logger.Text("采集已放弃", "Capture abandoned"));
            LogEventSeverity severity = session.Stopped || terminalFailure ? failure.TerminalSeverity : LogEventSeverity.Info;
            if (severity == LogEventSeverity.Error) Logger.Error(line);
            else if (severity == LogEventSeverity.Warning) Logger.Warn(line);
            else Logger.Info(line);
        }

        internal static void FinishCaptureFailures()
        {
            lock (captureSessionGate)
                foreach (FrameCaptureSession session in captureSessions.Values) FinishCaptureFailure(session);
        }

        private static void ObserveCapture(FrameCaptureSession session, FrameCoordinationSample sample, bool applied)
        {
            if (sample != null && sample.LayoutObservation) return;
            if (sample != null && sample.PriorityReserved && !applied) return;
            bool exhaustedNow = false;
            ObserveCaptureLocked(session, sample, applied, ref exhaustedNow);
            if (!exhaustedNow) return;
            Action<int, long> notify = IdentificationExhaustedNotify;
            if (notify != null)
            {
                try { notify(session.Pid, session.Birth); }
                catch (Exception error) { Logger.Warn(Logger.Format("线程识别放弃通知失败：{0}", "Identification exhausted notice failed: {0}", error.Message)); }
            }
        }

        private static void ObserveCaptureLocked(FrameCaptureSession session, FrameCoordinationSample sample, bool applied, ref bool exhaustedNow)
        {
            lock (captureSessionGate)
            {
                bool stopped = session.Stopped;
                bool noChangeNeeded = session.NoChangeNeeded;
                int failures = session.Failures;
                if (sample != null && sample.Valid && (applied || sample.NoChangeNeeded))
                {
                    session.Failures = 0;
                    session.LostStreak = 0;
                    session.LastAttemptInterrupted = false;
                    session.LastFailureKey = null;
                    session.Retry.Reset();
                    if (sample.NoChangeNeeded)
                    {
                        session.NoChangeNeeded = true;
                        session.Stopped = true;
                    }
                }
                else
                {
                    FrameCaptureIssue frameCaptureIssue = ((sample == null) ? FrameCaptureIssue.CaptureFailed : sample.Issue);
                    if (frameCaptureIssue == FrameCaptureIssue.Canceled || frameCaptureIssue == FrameCaptureIssue.TargetChanged)
                    {
                        return;
                    }
                    session.LastAttemptInterrupted = frameCaptureIssue == FrameCaptureIssue.ForegroundInterrupted;
                    if (!session.LastAttemptInterrupted) session.Retry.Observe(sample);
                    session.LastFailureKey = sample == null ? "lib.runtime.capture.failed"
                        : sample.Valid ? "lib.runtime.thread.write" : sample.LibraryFailureKey();
                    // 切屏打断的窗口不算失败 回到前台稳定后重采
                    // 开局宽限期内的证据不足多半是游戏还没稳定出画面 也不算失败 照常重试
                    bool graced = frameCaptureIssue == FrameCaptureIssue.InsufficientEvidence && InStartupGrace(session.Birth);
                    if (!session.LastAttemptInterrupted && !graced && session.Failures < MaxCaptureFailures)
                    {
                        session.Failures++;
                    }
                    if (!session.LastAttemptInterrupted)
                        session.LostStreak = frameCaptureIssue == FrameCaptureIssue.EventsLost ? session.LostStreak + 1 : 0;
                    // 丢事件且一个事件都没送到 说明这台机器的采样已经失效 不再等第二轮 直接交给备用提优
                    bool nothingDelivered = frameCaptureIssue == FrameCaptureIssue.EventsLost && !session.LastAttemptInterrupted
                        && sample != null && sample.Events == 0 && sample.SystemEvents == 0;
                    if ((session.LostStreak >= LostEventsFallbackStreak || nothingDelivered) && session.Failures < MaxCaptureFailures)
                        session.Failures = MaxCaptureFailures;
                    if (session.Failures >= MaxCaptureFailures)
                    {
                        session.Stopped = true;
                    }
                }
                if (stopped != session.Stopped || noChangeNeeded != session.NoChangeNeeded || failures != session.Failures)
                {
                    SaveCaptureSessions();
                }
                exhaustedNow = !stopped && session.Stopped && !session.NoChangeNeeded;
            }
        }

        // 某个进程的线程提优走到哪一步 只读 不新建采集记录 两把锁先后取 不嵌套
        // Confirming 是已经提优 但开局复查或主逻辑线程追加还没做完 Settled 是这些都做完了
        internal enum Phase { Pending, Confirming, Settled, NoChange, Exhausted, Blocked, Unavailable }

        // 提优已生效且开局复查 主逻辑线程追加都已做完的进程 每次重新提优时先清掉
        private static int settledPid;
        private static long settledBirth;

        private static void PublishSettled(int target, long created)
        {
            lock (sync) { settledPid = target; settledBirth = created; }
        }

        internal static bool SettledFor(int target, long created)
        {
            lock (sync) return target > 0 && settledPid == target && settledBirth == created;
        }

        internal static Phase PhaseFor(int target, long created, string name)
        {
            if (target <= 0 || created <= 0 || string.IsNullOrEmpty(name)) return Phase.Pending;
            if (ActionFailureStore.IsBlocked(ActionKey, name)) return Phase.Blocked;
            lock (sync)
            {
                if (worker != null && worker.IsAlive && !observing && pid == target && birth == created && state == 2)
                    return SettledFor(target, created) ? Phase.Settled : Phase.Confirming;
            }
            lock (captureSessionGate)
            {
                if (captureSessionStoreFailed) return Phase.Unavailable;
                FrameCaptureSession session;
                if (captureSessions.TryGetValue(target, out session) && session.Birth == created && session.Stopped)
                    return session.NoChangeNeeded ? Phase.NoChange : session.NeedsForegroundStability ? Phase.Pending : Phase.Exhausted;
            }
            return Phase.Pending;
        }

        internal static string FinalFailureKey(int target, long created)
        {
            lock (captureSessionGate)
            {
                if (captureSessionStoreFailed) return "lib.runtime.capture.unavailable";
                FrameCaptureSession session;
                return captureSessions.TryGetValue(target, out session) && session.Birth == created
                    && session.Stopped && !session.NoChangeNeeded ? session.LastFailureKey : null;
            }
        }

        internal static bool IdentificationExhausted(int target, long created, string name)
        {
            if (target <= 0 || created <= 0 || string.IsNullOrEmpty(name) || !StartupSettled(created))
            {
                return false;
            }
            lock (captureSessionGate)
            {
                FrameCaptureSession value;
                if (!LoadCaptureSessions() || !captureSessions.TryGetValue(target, out value) || value.Birth != created
                    || !value.Stopped || value.NoChangeNeeded || value.NeedsForegroundStability)
                {
                    return false;
                }
            }
            return !ActionFailureStore.IsBlocked("FrameCoordination", name);
        }

        internal static bool ForegroundInterruptedFallback(int target, long created)
        {
            lock (captureSessionGate)
            {
                FrameCaptureSession session;
                return LoadCaptureSessions() && captureSessions.TryGetValue(target, out session) && session.Birth == created
                    && session.Stopped && session.LastAttemptInterrupted;
            }
        }

        private static int CaptureProcessState(int target, long created)
        {
#if PAVISE_SELFTEST
            if (ProcessStateForTest != null) return ProcessStateForTest(target, created);
#endif
            return NativeFrameThreads.ProcessState(target, created);
        }

        private static FrameCoordinationSample TakeCapture(int target, long created, Func<bool> alive, Func<int, bool> foregroundOwner)
        {
#if PAVISE_SELFTEST
            if (CaptureForTest != null) return CaptureForTest(target, created, alive);
#endif
            return FrameCoordinationSampler.Capture(target, created, alive, FrameLayoutCapture.None, presenterOnly: true, foregroundOwner: foregroundOwner);
        }

#if PAVISE_SELFTEST
        private static FrameCoordinationSample TakeObserverCapture(int target, long created, Func<bool> alive)
        { return TakeObserverCapture(target, created, alive, Volatile.Read(ref layoutObservation)); }

        private static FrameCoordinationSample TakeObserverCapture(int target, long created, Func<bool> alive, ThreadLayoutCaptureRequest request)
        {
            int stage;
            if (request == null || !object.ReferenceEquals(request, Volatile.Read(ref layoutObservation))
                || request.Pid != target || request.Birth != created || !request.TryBegin(AutoCores.NowTicks, out stage))
            {
                // 观察入口只消费本次角色采集预算 等待 在途 耗尽及取消均不另开会话
                bool changed = request != null && (request.Pid != target || request.Birth != created);
                return new FrameCoordinationSample { Pid = target, Birth = created, LayoutObservation = true }
                    .Reject(changed ? FrameCaptureIssue.TargetChanged : FrameCaptureIssue.Canceled,
                        changed ? Logger.Text("观察请求身份不匹配，未启动采集", "observation request identity mismatch; capture not started") : Logger.Text("尚未取得本次角色观察预算，未启动采集", "role observation budget for this round not obtained yet; capture not started"));
            }
            return TakeObserverCapture(target, created, alive, request, stage);
        }

#endif
        private static FrameCoordinationSample TakeObserverCapture(int target, long created, Func<bool> alive, ThreadLayoutCaptureRequest request, int stage)
        {
            FrameCoordinationSample sample = null;
            try
            {
                if (!alive() || !object.ReferenceEquals(request, Volatile.Read(ref layoutObservation)))
                    return sample = new FrameCoordinationSample { Pid = target, Birth = created, LayoutObservation = true }
                        .Reject(FrameCaptureIssue.Canceled, Logger.Text("本次观察开始前资格已撤销，未启动采集", "eligibility revoked before this observation began; capture not started"));
                // 恢复失败也结算本次有限观察 不能靠反复重建观察线程绕过预算
                // 只识别谁在提交画面 线程优先级不影响结论 租约期内的观察不撤回提优
                bool keepBoost = object.ReferenceEquals(Volatile.Read(ref leaseObserver), Thread.CurrentThread);
                if (!((keepBoost || Restore()) & FrameCoordinationTrace.Heal()))
                    return sample = new FrameCoordinationSample { Pid = target, Birth = created, LayoutObservation = true }
                        .Reject(FrameCaptureIssue.TraceStopFailed, Logger.Text("既有线程或采集通道恢复尚未核验，未启动本次采集", "restore of existing threads or the capture channel not verified yet; this capture not started"));
                sample = FrameCoordinationSampler.Capture(target, created, alive, request.Capture);
                return sample;
            }
            catch (Exception ex)
            {
                return sample = new FrameCoordinationSample { Pid = target, Birth = created, LayoutObservation = true }
                    .Reject(FrameCaptureIssue.CaptureFailed, ex.GetType().Name + " " + ex.Message);
            }
            finally { request.Complete(stage, sample); }
        }

#if PAVISE_SELFTEST
        internal static Func<int, long, Func<bool>, FrameCoordinationSample> CaptureForTest;
        internal static Func<int, long, Func<bool>, FrameCoordinationSample> WorkerCaptureForTest;
        internal static Func<int, Func<bool>, bool> WaitForTest;
        internal static Func<int, long, int> ProcessStateForTest;
        internal static bool DrainWorkerForTest(int timeout)
        {
            Thread current, observer; lock (sync) { current = worker; observer = leaseObserver; }
            return (current == null || !current.IsAlive || current != Thread.CurrentThread && current.Join(timeout))
                && (observer == null || !observer.IsAlive || observer != Thread.CurrentThread && observer.Join(timeout));
        }
        internal static void ResetWorkerForTest()
        {
            if (!DrainWorkerForTest(1000)) throw new InvalidOperationException("Capture test worker has not stopped");
            lock (sync) { closed = false; worker = null; leaseObserver = null; pid = 0; birth = 0; state = 0; ++generation; observing = false; }
            ResetCaptureSessionsForTest();
            CaptureForTest = null; WorkerCaptureForTest = null; WaitForTest = null; ProcessStateForTest = null;
        }
        internal static void ResetCaptureSessionsForTest()
        { lock (captureSessionGate) { captureSessions.Clear(); captureSessionsLoaded = captureSessionStoreFailed = false; } }
        internal static FrameCaptureSession CaptureSessionForTest(int target, long created) { return CaptureSession(target, created); }
        internal static void SetPlatformForTest(IFrameThreads replacement)
        { platform = replacement ?? new NativeFrameThreads(); FrameMemoryProtection.SetPlatformForTest(platform as IFrameThreadMemory); }
#endif
    }
}
