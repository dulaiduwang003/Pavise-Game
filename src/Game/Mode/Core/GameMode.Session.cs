using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Threading;

namespace PaviseApp
{
    internal partial class GameMode
    {
        private void ApplyGameProcessActions(ProcessSnapshot all)
        {
            // 性能优先级或游戏线程提优任一开着就走完整提优通道（线程协同在里面） 两项都关才只做核心放置
            if (EffBoost || ClassicThreadBoostWanted())
            {
                corePlacementOnly = false;
                Boost(all);
                return;
            }
            if (!corePlacementOnly)
            {
                if (!UnboostGames())
                {
                    return;
                }
                corePlacementOnly = true;
            }
            BoostPass pass = PrepareBoostPass();
            DropStaleBoosts(pass);
            RunIndependentCorePlacement(pass);
        }
        private bool SyncGuardScheduling()
        {
            lock (sync)
            {
                SyncAutomationPolicy();
                if (!enabled || stopping || ProfileStoreSaveFailed)
                {
                    return SetGuardScheduling(false);
                }
                guardDvrActive = EnvStep("gamedvr", killGameDvr, guardDvrActive || (!killGameDvr && GameDvr.HasResidue), GameDvr.Activate, GameDvr.Restore);
                bool dvrSettled = guardDvrActive == killGameDvr && !envFused.Contains("gamedvr") && !envRestorePending.Contains("gamedvr");
                if (dvrSettled)
                {
                    RecordAutomation("gamedvr", killGameDvr ? "applied" : "restored");
                }
                return dvrSettled;
            }
        }
        private bool SetGuardScheduling(bool dvr)
        {
            bool skipped; string reason;
            bool runGuardedSucceeded = dvr ? RunGuarded(GameDvr.Activate) : RunAutomaticRestoreCore("gamedvr", GameDvr.Restore, out skipped, out reason);
            if (runGuardedSucceeded)
            {
                guardDvrActive = dvr;
                envRestorePending.Remove("gamedvr");
                envFused.Remove("gamedvr");
                envNextAttempt.Remove("gamedvr");
                envFailures.Remove("gamedvr");
            }
            RecordAutomation("gamedvr", (!runGuardedSucceeded) ? (dvr ? "failed" : "restore-failed") : (dvr ? "applied" : "restored"));
            return runGuardedSucceeded;
        }
        private static bool RunGuarded(Func<bool> action)
        {
            try
            {
                return action != null && action();
            }
            catch
            {
                return false;
            }
        }
        private bool ProcessorTuningRequested(PolicySnapshot effective)
        {
            return effective != null && effective.ProcessorTuning;
        }
        private void NotifyExtensionSession(bool active)
        {
            GameProfile gameProfile = null;
            int rendererPid = 0;
            long rendererCreation = 0L;
            GameDetection renderer = null;
            if (active)
            {
                lock (sync)
                {
                    if (this.active && activeDetection != null && activeDetection.RendererCandidateSelected
                        && !activeDetection.RendererSafetyOnly && !activeDetection.RequiresGpuConfirm)
                    {
                        renderer = RendererHandoffTracker.Copy(activeDetection);
                    }
                }
            }
            if (renderer != null && GameExtension.Current != null
                && GameExtension.Current.AppliesTo(renderer.Profile) && HasRendererObservation(renderer.Profile)
                && GameExtension.Current.WantsSessionNotifications)
            {
                RendererObservationStore observations = rendererObservations;
                if (observations != null)
                {
                    observations.Validate(renderer.Profile.Id, renderer.RendererPath);
                    if (observations.Has(renderer.Profile.Id, renderer.RendererPath))
                    {
                        lock (sync)
                        {
                            if (this.active && !stopping && enabled && !panicReq && !ProfileStoreSaveFailed
                                && RendererHandoffTracker.SameIdentity(renderer, activeDetection)
                                && RendererHandoffTracker.SameProfile(renderer.Profile, activeDetection.Profile))
                            {
                                gameProfile = renderer.Profile;
                                rendererPid = renderer.RendererPid;
                                rendererCreation = renderer.RendererCreation;
                            }
                        }
                    }
                }
            }
            GameExtension.NotifySession(gameProfile, rendererPid, rendererCreation, gameProfile != null);
        }
        private bool SessionServiceSuspended(string envKey, long nowTicks)
        {
            if (!smartSwitchedOut)
            {
                return false;
            }
            if (ForegroundConsumesService(switchedOutForegroundName, envKey))
            {
                return true;
            }
            return SwitchOutDebounceElapsed(nowTicks);
        }
        private bool UpdateSessionForeground(ProcessSnapshot all, int rendererPid, HashSet<int> gamePids)
        {
            PublishThreadCaptureForeground(all, rendererPid, gamePids);
            int rendererForegroundPidResult = RendererForegroundPid();
            bool hasRendererForeground = rendererForegroundPidResult > 4;
            bool gameForeground = hasRendererForeground && rendererPid > 0 && (rendererForegroundPidResult == rendererPid || (gamePids != null && gamePids.Contains(rendererForegroundPidResult)));
            long ticks = DateTime.UtcNow.Ticks;
            bool returning = sessionForeground.State == SessionForegroundState.SwitchedOut;
            bool observeSucceeded = sessionForeground.Observe(gameForeground, hasRendererForeground, ticks);
            if (hasRendererForeground && !gameForeground)
            {
                switchedOutForegroundPid = rendererForegroundPidResult;
                ProcEntry procEntry = ((all == null) ? null : all.Find(rendererForegroundPidResult));
                switchedOutForegroundName = ((procEntry == null || string.IsNullOrEmpty(procEntry.Name)) ? "" : procEntry.Name);
            }
            bool switchedOut = sessionForeground.State == SessionForegroundState.SwitchedOut;
            bool smart = switchedOut && EffPreset == PerformancePreset.Standard;
            sessionSwitchedOut = switchedOut;
            smartSwitchedOut = smart;
            if (observeSucceeded)
            {
                if (switchedOut)
                {
                    OnSessionSwitchedOut(smart);
                }
                else
                {
                    OnSessionSwitchedBack(returning);
                }
            }
            return !switchedOut;
        }
        private void OnSessionSwitchedOut(bool smart)
        {
            Interlocked.Increment(ref optionalServiceGeneration);
            string switchedOutForegroundNameOffset = " foregroundPid=" + switchedOutForegroundPid + " foregroundExe=" + switchedOutForegroundName;
            if (!smart)
            {
                Logger.Info(Logger.Format("前台 [{0}] 事件=切出 场景=竞技 后台策略=保留 电源策略=保留 亲和性策略=保留{1}", "FOCUS [{0}] event=switched-out scene=competitive backgroundPolicy=retain powerPolicy=retain affinityPolicy=retain{1}", AutomationSession, switchedOutForegroundNameOffset));
                return;
            }
            Logger.Info(Logger.Format("前台 [{0}] 事件=切出 场景=智能 后台策略=释放 电源策略=保留 亲和性策略=保留{1}", "FOCUS [{0}] event=switched-out scene=smart backgroundPolicy=release powerPolicy=retain affinityPolicy=retain{1}", AutomationSession, switchedOutForegroundNameOffset));
        }
        private void OnSessionSwitchedBack(bool returning)
        {
            Interlocked.Increment(ref optionalServiceGeneration);
            lock (sync)
            {
                firstSweep = true;
                if (returning && activeDetection != null)
                {
                    gameBoostNextAudit.Remove(activeDetection.RendererPid);
                }
            }
            if (returning)
            {
                exclusiveCheckTicks = 0L;
                Interlocked.Exchange(ref criticalForegroundAuditPending, 1);
                Logger.Info(Logger.Format("前台 [{0}] 事件=切回 场景={1}", "FOCUS [{0}] event=switched-back scene={1}", AutomationSession, (EffPreset == PerformancePreset.Standard ? "smart" : "competitive")));
            }
            Interlocked.Exchange(ref urgentProcessScan, 1);
            try
            {
                kick.Set();
            }
            catch
            {
            }
        }
        private void ResetSessionForeground()
        {
            Volatile.Write(ref threadCaptureForeground, null);
            sessionForeground.Reset();
            Interlocked.Exchange(ref criticalForegroundAuditPending, 0);
            smartSwitchedOut = false;
            sessionSwitchedOut = false;
            switchedOutForegroundName = "";
            switchedOutForegroundPid = 0;
        }
        public int AddScannedGames(IList<ScanHit> hits, out string lastError)
        {
            List<FamilyConflict> conflicts;
            return AddScannedGames(hits, null, out lastError, out conflicts);
        }
        // 和游戏库里已有的游戏同一个安装目录的程序不新建卡片 放进 conflicts 交给调用方问用户
        // allowSameFamily 里的程序是用户选了仍然单独添加的
        public int AddScannedGames(IList<ScanHit> hits, ICollection<string> allowSameFamily, out string lastError, out List<FamilyConflict> conflicts)
        {
            lastError = null;
            conflicts = new List<FamilyConflict>();
            int processedCount = 0;
            if (hits == null)
            {
                return 0;
            }
            lock (sync)
            {
                if (stopping || ProfileStoreSaveFailed || !EnsureLibraryReadyLocked())
                {
                    return 0;
                }
                List<GameProfile> next = GetProfiles();
                HashSet<string> nextIgnore = new HashSet<string>(autoAddIgnore, StringComparer.OrdinalIgnoreCase);
                foreach (ScanHit hit in hits)
                {
                    if (hit != null && !string.IsNullOrEmpty(hit.Exe))
                    {
                        string error;
                        GameProfile owner;
                        bool allowed = allowSameFamily != null && allowSameFamily.Contains(hit.Exe);
                        if (StageGameExecutable(hit.Name, hit.Exe, hit.Root, next, nextIgnore, out error, true, allowed, out owner))
                        {
                            processedCount++;
                        }
                        else
                        {
                            if (owner != null) conflicts.Add(new FamilyConflict { Hit = hit, OwnerId = owner.Id, OwnerName = owner.Name, OwnerExecutable = owner.ExecutablePath, Message = error });
                            else if (!string.IsNullOrEmpty(error)) lastError = error;
                        }
                    }
                }
                if (processedCount > 0 && !CommitLibraryLocked(next, nextIgnore))
                {
                    return 0;
                }
            }
            if (processedCount > 0)
            {
                KickLibraryChanged();
            }
            return processedCount;
        }
        public void Start()
        {
            shutdownWritersStopped = false;
            Volatile.Write(ref shutdownDeactivateFailed, false);
            Volatile.Write(ref loopHeartbeat, Stopwatch.GetTimestamp());
            worker = new Thread(Loop);
            worker.IsBackground = true;
            worker.Start();
            loopWatchdog = new Timer(CheckLoopStall, null, LoopWatchdogPeriodMs, LoopWatchdogPeriodMs);
            PowerMaintenance.StartSchemeGuard();
        }
        public bool Stop()
        {
            shutdownWritersStopped = false;
            Stopwatch elapsed = Stopwatch.StartNew();
            stopping = true;
            FrameGenerationService.Request(null, 0, 0);
            FrameCaptureReservation.RequestStopRuntime();
            InvalidatePowerPlanSession();
            Laboratory.Sync();
            RevokeCriticalThreadIntent("Stop");
            InvalidateStandbyCleanerWork();
            kick.Set();
            if (Monitor.IsEntered(sync) || !Monitor.TryEnter(sync, 8000))
            {
                return false;
            }
            try
            {
                ClearFamilyDiscovery();
                InvalidateRendererHandoff();
            }
            finally
            {
                Monitor.Exit(sync);
            }
            Thread thread = worker;
            if (thread != null && (thread == Thread.CurrentThread || !thread.Join(RemainingShutdownMs(elapsed, 8000))))
            {
                return false;
            }
            if (!DrainAsyncShutdown(RemainingShutdownMs(elapsed, 8000)))
            {
                return false;
            }
            bool manualRestored = false;
            try { manualRestored = LaboratoryManualActions.CloseAndRestoreRuntime(8000); }
            catch { }
            // 已停止的写入方仍可持有债务 只有仍在运行的写入方会阻止无关清理
            if (!manualRestored && LaboratoryManualActions.Busy) return false;
            bool allWorkersStopped = true;
            try { if (!Laboratory.CloseSession(8000)) allWorkersStopped = false; }
            catch { allWorkersStopped = false; }
            // 帧协同只写线程优先级 ETW 停止卡住时由它自己的清理任务收尾 其余恢复照常做完 最后整体报失败
            bool frameClosed = true;
            try
            {
                if (!FrameCoordination.Close(8000))
                {
                    frameClosed = false;
                }
            }
            catch
            {
                frameClosed = false;
            }
            try
            {
                if (!RenderLane.CloseForShutdown(8000))
                {
                    allWorkersStopped = false;
                }
            }
            catch
            {
                allWorkersStopped = false;
            }
            try
            {
                if (standbyCleaner != null && !standbyCleaner.Close(8000))
                {
                    allWorkersStopped = false;
                }
            }
            catch
            {
                allWorkersStopped = false;
            }
            if (!allWorkersStopped)
            {
                return false;
            }
            bool stopGameNvDeliverySucceeded = StopGameNvDelivery(RemainingShutdownMs(elapsed, 8000));
            bool drainHistoricalCriticalThreadsSucceeded = DrainHistoricalCriticalThreads(RemainingShutdownMs(elapsed, 8000));
            bool stopCriticalThreadsSucceeded = StopCriticalThreads(RemainingShutdownMs(elapsed, 8000), "Stop");
            if (!stopGameNvDeliverySucceeded || !drainHistoricalCriticalThreadsSucceeded || !stopCriticalThreadsSucceeded)
            {
                return false;
            }
            bool recovered = FinishShutdownRecovery(core.RestoreAutomaticLayouts,
                () => { bool isolationClean = StopCoreIsolation(); bool backgroundClean = core.StopBackgroundAffinityJobs(); return coreAffinityJobs.Stop() && backgroundClean && isolationClean; }, RestoreAllHardPins, RestoreGuardScheduling);
            SelfYield.Release();
            bool frameGenerationClosed = FrameGenerationService.WaitForStop(RemainingShutdownMs(elapsed, 8000));
            DisposeSessionThermalProbe();
            return recovered && manualRestored && frameClosed && frameGenerationClosed && !SelfYield.HasResidue && !Volatile.Read(ref shutdownDeactivateFailed);
        }
        // 检测循环每轮最多等二十来秒 两分钟没转一圈就是卡住了 记一次当时的调用栈 免得下次只能抓转储
        private const int LoopWatchdogPeriodMs = 30000;

        private const int LoopStallSeconds = 120;

        private void CheckLoopStall(object state)
        {
            try
            {
                Thread thread = worker;
                if (stopping || thread == null || !thread.IsAlive) return;
                double stalled = (Stopwatch.GetTimestamp() - Volatile.Read(ref loopHeartbeat)) / (double)Stopwatch.Frequency;
                if (stalled < LoopStallSeconds)
                {
                    if (Interlocked.Exchange(ref loopStallReported, 0) != 0)
                        Logger.Info("游戏检测循环已恢复运转", "Game detection loop resumed");
                    return;
                }
                if (Interlocked.Exchange(ref loopStallReported, 1) != 0) return;
                string stack;
#pragma warning disable 618
                try
                {
                    // 只在挂起期间取栈 取完立刻恢复 写日志放在恢复之后 免得等它手里的锁
                    thread.Suspend();
                    try { stack = new StackTrace(thread, false).ToString(); }
                    finally { thread.Resume(); }
                }
                catch (Exception error)
                {
                    stack = "stack unavailable " + error.GetType().Name;
                }
#pragma warning restore 618
                Logger.ErrorFormat("游戏检测循环已停摆 {0} 秒 调用栈：{1}", "Game detection loop stalled for {0} s; stack: {1}",
                    ((int)stalled).ToString(CultureInfo.InvariantCulture), stack.Replace("\r\n", " <- ").Replace("\n", " <- "));
            }
            catch
            {
            }
        }

        private bool DrainAsyncShutdown(int timeoutMs)
        {
            if (!stopping || timeoutMs < 0)
            {
                return false;
            }
            Stopwatch elapsed = Stopwatch.StartNew();
            if (!DrainShutdownGate(driverStageGate, RemainingShutdownMs(elapsed, timeoutMs)))
            {
                return false;
            }
            if (!LaptopPerformance.Drain(RemainingShutdownMs(elapsed, timeoutMs)))
            {
                return false;
            }
            if (!DrainShutdownGate(powerApplyGate, RemainingShutdownMs(elapsed, timeoutMs)))
            {
                return false;
            }
            if (!DrainShutdownGate(whiteEvalSync, RemainingShutdownMs(elapsed, timeoutMs)))
            {
                return false;
            }
            if (standbyCleaner != null && !standbyCleaner.Close(RemainingShutdownMs(elapsed, timeoutMs)))
            {
                return false;
            }
            RendererObservationStore rendererObservationStore = rendererObservations;
            if (rendererObservationStore != null)
            {
                return rendererObservationStore.Close(RemainingShutdownMs(elapsed, timeoutMs));
            }
            return true;
        }
        private static int RemainingShutdownMs(Stopwatch elapsed, int timeoutMs)
        {
            return (int)Math.Max(0L, timeoutMs - elapsed.ElapsedMilliseconds);
        }
        private static bool DrainShutdownGate(object gate, int timeoutMs)
        {
            if (Monitor.IsEntered(gate) || !Monitor.TryEnter(gate, timeoutMs))
            {
                return false;
            }
            try
            {
                return true;
            }
            finally
            {
                Monitor.Exit(gate);
            }
        }
        public void Poke()
        {
            RequestPolicyApply("Poke");
        }
        private void Loop()
        {
            // 整个循环共用一份策略读取缓存 它按设置写入代次自动失效 没写过设置就不必每轮重读注册表
            IDisposable disposable = PolicyResolver.BeginReadScope();
            try
            {
                LoopCore();
            }
            finally
            {
                disposable.Dispose();
            }
        }

        private void LoopCore()
        {
            while (!stopping)
            {
                Volatile.Write(ref loopHeartbeat, Stopwatch.GetTimestamp());
                try
                {
                    RetryPendingHardPinRestores();
                    RetryPendingSuppressionRestores();
                    ApplyEnvironmentTimerOptions();
                    if (panicReq)
                    {
                        int value = Volatile.Read(ref panicSeq);
                        panicReq = false;
                        panicResult = Deactivate(Lang.T("t.gamemode.42"));
                        Volatile.Write(ref panicServed, value);
                        panicDone.Set();
                        kick.WaitOne(4000);
                        continue;
                    }
                    PrivacyControl.TryRestoreRetired(() => !active && !stopping && !panicReq);
                    var laboratoryReads = new LaboratorySelection.ReadScope();
                    Laboratory.Sync(laboratoryReads);
                    ExeLaunchSettings.Sync(false, -1L);
                    SyncGameNvDelivery();
                    MaybeRecoverHistoricalCriticalThreads();
                    if (!enabled || ProfileStoreSaveFailed)
                    {
                        InvalidateRendererHandoff();
                        bool cleanupNeeded;
                        lock (sync)
                        {
                            cleanupNeeded = active || gameBoost.Count > 0;
                        }
                        if (cleanupNeeded || EnvActive() || core.AnyWith(SuppressReason.Background))
                        {
                            RetryDeactivate(Lang.T("t.gamemode.43"));
                        }
                    }
                    else if (!ScanGameSession(laboratoryReads))
                    {
                        continue;
                    }
                    Logger.RepeatedRecovered("GameMode");
                }
                catch (Exception ex)
                {
                    RevokeCriticalThreadIntent("loop-exception");
                    StopCriticalThreads(0, "loop-exception");
                    Logger.RepeatedWarn("GameMode", Lang.T("log.gamemode.52") + ex.GetType().Name + ": " + ex.Message, -1L);
                }
                kick.WaitOne(LoopWaitMs(enabled ? ProcessScanWaitMs() : 4000));
            }
            bool shutdownCleanupNeeded;
            lock (sync)
            {
                shutdownCleanupNeeded = active || gameBoost.Count > 0;
            }
            bool deactivated = true;
            if (shutdownCleanupNeeded || core.AnyWith(SuppressReason.Background) || EnvActive())
            {
                deactivated = Deactivate(Lang.T("t.gamemode.53"));
            }
            // 退出前这次恢复的结果要交给 Stop 自更新据此判断能否安全提交
            Volatile.Write(ref shutdownDeactivateFailed, !deactivated);
            if (panicReq)
            {
                int value2 = Volatile.Read(ref panicSeq);
                panicReq = false;
                panicResult = deactivated;
                Volatile.Write(ref panicServed, value2);
                panicDone.Set();
            }
            try
            {
                RestoreGuardScheduling();
            }
            catch
            {
            }
            Timer watchdog = Interlocked.Exchange(ref loopWatchdog, null);
            if (watchdog != null) watchdog.Dispose();
        }
        private bool ScanGameSession(LaboratorySelection.ReadScope laboratoryReads)
        {
            bool fallbackOnly;
            if (!ShouldRunProcessScan(out fallbackOnly))
            {
                kick.WaitOne(LoopWaitMs(ProcessScanWaitMs()));
                return false;
            }
            ProcessSnapshot processSnapshot = null;
            CountProcessScan();
            int maxAgeMs = ((fallbackOnly && ProcessEventsAvailable && IsActive) ? 5000 : 0);
            try
            {
                processSnapshot = ProcessSnapshotSource.Capture(selfSession, maxAgeMs);
            }
            catch
            {
                processSnapshot = null;
            }
            if (processSnapshot == null)
            {
                RequeueProcessScanAfterFailure();
                return true;
            }
            PruneWhitelistFamilyMembersIfDue(processSnapshot);
            latestProcessSnapshot = processSnapshot;
            HashSet<int> gamePids;
            string runningGame = FindRunningGame(processSnapshot, out gamePids);
            if (!enabled || stopping || panicReq || ProfileStoreSaveFailed)
            {
                return false;
            }
            if (runningGame != null)
            {
                string detectedProfileId;
                lock (sync)
                {
                    detectedProfileId = ((activeDetection != null && activeDetection.Profile != null) ? activeDetection.Profile.Id : null);
                }
                if (gameGoneSinceTicks != 0)
                {
                    gameGoneSinceTicks = 0L;
                    NotifyAntiCheatSession();
                    NotifyCorePlacementChanged();
                    if (active)
                    {
                        FrameCaptureReservation.OnGameStarted();
                        Logger.Log(() => Lang.T("log.gamemode.44"));
                        lock (sync)
                        {
                            firstSweep = true;
                        }
                    }
                }
                if (!active)
                {
                    lock (sync)
                    {
                        active = true;
                        activeGame = runningGame;
                        firstSweep = true;
                    }
                    Logger.Info(() => Lang.T("log.gamemode.45") + runningGame);
                    GameDetection originDetection;
                    lock (sync)
                    {
                        originDetection = activeDetection;
                    }
                    string origin = DescribeRendererOrigin(originDetection, processSnapshot);
                    if (origin != null)
                    {
                        Logger.Info(origin);
                    }
                    Interlocked.Exchange(ref boostFirstStampTicks, DateTime.UtcNow.Ticks);
                    BeginSessionPolicy();
                    ReportBegin(runningGame);
                    NotifyExtensionSession(true);
                    slowEnvAtTicks = DateTime.UtcNow.AddSeconds(20.0).Ticks;
                }
                else if (!SameReportedProfile(repProfileId, detectedProfileId))
                {
                    lock (sync)
                    {
                        activeGame = runningGame;
                    }
                    Logger.Info(() => Lang.T("log.gamemode.46") + runningGame);
                    Interlocked.Exchange(ref boostFirstStampTicks, DateTime.UtcNow.Ticks);
                    ReleaseBackground(Lang.T("t.gamemodeenv.41"));
                    ReportFinish();
                    BeginSessionPolicy();
                    ReportBegin(runningGame);
                    NotifyExtensionSession(true);
                }
                else if (!string.Equals(activeGame, runningGame, StringComparison.Ordinal))
                {
                    lock (sync)
                    {
                        activeGame = runningGame;
                    }
                }
                int rendererPid;
                long birth;
                lock (sync)
                {
                    rendererPid = ((activeDetection != null) ? activeDetection.RendererPid : 0);
                    birth = ((activeDetection != null) ? activeDetection.RendererCreation : 0);
                }
                SyncFrameGeneration();
                UpdateSessionForeground(processSnapshot, rendererPid, gamePids);
                UpdateSessionTelemetry(rendererPid, birth);
                bool smartSceneSwitchedOut = SmartSceneSwitchedOut;
                ApplyEnv();
                Laboratory.Sync(laboratoryReads);
                ApplyStandbyCleanerPolicy();
                RefreshAutoCoreMode();
                if (EffSuppress && !smartSceneSwitchedOut)
                {
                    Sweep(processSnapshot, gamePids);
                }
                else
                {
                    ReleaseBackground(smartSceneSwitchedOut ? SwitchOutReleaseText : Lang.T("t.gamemodeenv.41"));
                }
                SelfYield.TrackHelperRenderer(rendererPid, birth);
                SelfYield.Engage();
                ApplyGameProcessActions(processSnapshot);
                StepCriticalThreadRuntime();
                ReconcileBackgroundCoreReservation(processSnapshot, gamePids, smartSceneSwitchedOut);
            }
            else if (active)
            {
                StepDisplayAwake(false);
                long ticks = DateTime.UtcNow.Ticks;
                if (gameGoneSinceTicks == 0)
                {
                    gameGoneSinceTicks = ticks;
                    SyncFrameGeneration();
                    Volatile.Write(ref threadCaptureForeground, null);
                    FrameCaptureReservation.OnGameEnded();
                    NotifyAntiCheatSession();
                    InvalidatePowerPlanSession();
                    RevokeCriticalThreadIntent("session-unconfirmed/exit-grace");
                    StopCriticalThreads(0, "session-unconfirmed/exit-grace");
                    NotifyCorePlacementChanged();
                    InvalidateStandbyCleanerWork();
                    Logger.Log(() => Lang.T("log.gamemode.47") + ExitGraceSeconds + Lang.T("log.gamemode.48"));
                    gracePreReleased += ReleaseBackground(Lang.T("t.gamemode.49"));
                }
                // 系统时间往回调时从当前时刻重新计宽限 最多多等一个宽限期 不会无限延长
                if (ticks < gameGoneSinceTicks) gameGoneSinceTicks = ticks;
                // 台架子进程退出后立即结束 不等退出宽限 下一次运行要从干净的状态开始
                if (ExitGraceElapsed(gameGoneSinceTicks, ticks, benchSessionEnding ? 0 : ExitGraceSeconds))
                {
                    Deactivate(Lang.T("t.gamemode.50"));
                }
                if (gameGoneSinceTicks != 0)
                {
                    Interlocked.Exchange(ref transitionScanPending, 1);
                }
            }
            else
            {
                DropVanishedBoosts();
                bool boostsPending;
                lock (sync)
                {
                    boostsPending = gameBoost.Count > 0;
                }
                if (boostsPending || EnvActive() || core.AnyWith(SuppressReason.Background))
                {
                    RetryDeactivate(Lang.T("t.gamemode.51"));
                }
                if (!benchRunActive) AutoAdd.TryForegroundGame();
            }
            return true;
        }

        public bool NeedsGameProcessIdentity(string name, int session)
        {
            if (session != selfSession || string.IsNullOrEmpty(name)) return false;
            lock (sync)
            {
                return MatchesFastGameStart(name, session);
            }
        }
        private void CountProcessScan()
        {
            Interlocked.Increment(ref processScanCount);
        }
        public void NotifyProcessChanges(ProcessChangeBatch batch)
        {
            if (batch == null || stopping)
            {
                return;
            }
            ObserveWhitelistProcessChanges(batch);
            ObserveGameFamilyChanges(batch);
            bool overflowed = batch.Overflowed;
            bool gameSessionBoundary = false;
            bool transitionChanged = false;
            lock (sync)
            {
                // 对局中只有本会话新启动的进程需要马上拍新快照去压制
                // 进程退出不用 它的记录由之后的快照清掉 恢复按创建时间核对 晚几秒无妨 渲染进程退出另走紧急扫描
                // 其他会话 比如服务会话 里启动的进程后台治理本来就不处理
                bool sessionWatch = active || armedAwaitingElection;
                ProcessChange[] changes = batch.Changes;
                foreach (ProcessChange processChange in changes)
                {
                    if (processChange == null)
                    {
                        continue;
                    }
                    if (sessionWatch && ChangeNeedsFreshSnapshot(processChange, selfSession))
                    {
                        overflowed = true;
                    }
                    if (processChange.Kind == ProcessChangeKind.Stopped)
                    {
                        if (activeDetection != null && activeDetection.RendererPid == processChange.Pid)
                        {
                            gameSessionBoundary = true;
                        }
                        continue;
                    }
                    if (IsActiveFamilyChildStart(activeDetection, processChange, selfSession))
                    {
                        overflowed = true;
                        long rendererCreation = activeDetection.RendererCreation;
                        if (!IsSameTransitionEpoch(transitionProbeRendererPid, transitionProbeRendererCreation, activeDetection.RendererPid, rendererCreation))
                        {
                            transitionProbeRendererPid = activeDetection.RendererPid;
                            transitionProbeRendererCreation = rendererCreation;
                            transitionChanged = true;
                        }
                    }
                    if (string.IsNullOrEmpty(processChange.Name))
                    {
                        continue;
                    }
                    foreach (GameProfile profile in profiles)
                    {
                        if (GameSessionDetector.IsProfileEntryProcess(profile, processChange.Name, processChange.Path))
                        {

                            overflowed = true;
                            gameSessionBoundary = true;
                            break;
                        }
                    }
                }
            }
            if (batch.Overflowed)
            {
                Interlocked.Exchange(ref gameDetectionDirty, 1);
            }
            if (transitionChanged)
            {
                Interlocked.Exchange(ref gameDetectionDirty, 1);
                Interlocked.Exchange(ref transitionScanPending, 1);
            }
            if (ProcessEventNeedsImmediateScan(gameSessionBoundary))
            {
                Interlocked.Exchange(ref gameDetectionDirty, 1);
                Interlocked.Exchange(ref urgentProcessScan, 1);
            }
            if (overflowed)
            {
                Interlocked.Exchange(ref processSetDirty, 1);
                kick.Set();
            }
        }
        // 对局中哪些进程事件要马上拍新快照 只有本会话或会话未知的新进程 退出和其他会话的启动都不用
        internal static bool ChangeNeedsFreshSnapshot(ProcessChange change, int selfSession)
        {
            return change != null && change.Kind != ProcessChangeKind.Stopped && (change.Session < 0 || change.Session == selfSession);
        }
        internal static bool IsSameTransitionEpoch(int storedPid, long storedCreation, int currentPid, long currentCreation)
        {
            if (storedPid <= 0 || storedPid != currentPid)
            {
                return false;
            }
            if (storedCreation > 0 && currentCreation > 0)
            {
                return storedCreation == currentCreation;
            }
            return true;
        }
        internal static bool ShouldRearmLauncherTransition(GameDetection previous, GameDetection next)
        {
            if (next != null)
            {
                if (previous != null)
                {
                    return !RendererHandoffTracker.SameIdentity(previous, next);
                }
                return true;
            }
            return false;
        }
        internal static bool ProcessEventNeedsImmediateScan(bool gameSessionBoundary)
        {
            return gameSessionBoundary;
        }
        internal static int ProcessScanIntervalMs(bool eventsAvailable)
        {
            if (!eventsAvailable)
            {
                return 4000;
            }
            return 20000;
        }
        internal static int ProcessScanIntervalMs(bool eventsAvailable, bool gameActive)
        {
            if (gameActive)
            {
                if (!eventsAvailable)
                {
                    return 500;
                }
                return 1000;
            }
            return ProcessScanIntervalMs(eventsAvailable);
        }
        internal static bool DirtyScanDue(bool eventsAvailable, bool dirty, long elapsedMs)
        {
            if (!eventsAvailable || !dirty)
            {
                return false;
            }
            if (elapsedMs >= 0)
            {
                return elapsedMs >= 500;
            }
            return true;
        }
        private bool ShouldRunProcessScan(out bool fallbackOnly)
        {
            fallbackOnly = false;
            long ticks = DateTime.UtcNow.Ticks;
            long processScanRetryAfterTicksSnapshot = Interlocked.Read(ref processScanRetryAfterTicks);
            if (processScanRetryAfterTicksSnapshot > ticks)
            {
                return false;
            }
            if (processScanRetryAfterTicksSnapshot > 0)
            {
                Interlocked.CompareExchange(ref processScanRetryAfterTicks, 0L, processScanRetryAfterTicksSnapshot);
            }
            long lastProcessScanTicksSnapshot = Interlocked.Read(ref lastProcessScanTicks);
            long remainingTicks = ticks - lastProcessScanTicksSnapshot;
            bool urgent = Interlocked.Exchange(ref urgentProcessScan, 0) != 0;
            bool processesChanged = Interlocked.Exchange(ref processSetDirty, 0) != 0;
            if (urgent)
            {
                Interlocked.Exchange(ref transitionScanPending, 0);
                Interlocked.Exchange(ref lastProcessScanTicks, ticks);
                return true;
            }
            if (Interlocked.CompareExchange(ref transitionScanPending, 0, 0) != 0 && (lastProcessScanTicksSnapshot <= 0 || remainingTicks < 0 || remainingTicks >= 50000000))
            {
                Interlocked.Exchange(ref transitionScanPending, 0);
                Interlocked.Exchange(ref lastProcessScanTicks, ticks);
                return true;
            }
            if (DirtyScanDue(ProcessEventsAvailable, processesChanged, ElapsedMsOrMax(lastProcessScanTicksSnapshot, remainingTicks)))
            {
                Interlocked.Exchange(ref transitionScanPending, 0);
                Interlocked.Exchange(ref lastProcessScanTicks, ticks);
                return true;
            }
            // 新进程宽限到期 沿用当前快照补扫一次 不重新枚举进程
            if (TakeDueGraceRescan(DateTime.UtcNow.ToFileTimeUtc()))
            {
                fallbackOnly = true;
                if (processesChanged) Interlocked.Exchange(ref processSetDirty, 1);
                return true;
            }
            int processScanIntervalMsResult = ProcessScanIntervalMs(ProcessEventsAvailable, IsActive);
            if (armedAwaitingElection)
            {
                processScanIntervalMsResult = Math.Min(processScanIntervalMsResult, 4000);
            }
            long scaledProcessScanIntervalMsResult = (long)processScanIntervalMsResult * 10000L;
            if (lastProcessScanTicksSnapshot <= 0 || remainingTicks < 0 || remainingTicks >= scaledProcessScanIntervalMsResult)
            {
                fallbackOnly = !armedAwaitingElection;
                Interlocked.Exchange(ref transitionScanPending, 0);
                Interlocked.Exchange(ref lastProcessScanTicks, ticks);
                return true;
            }
            if (processesChanged)
            {
                Interlocked.Exchange(ref processSetDirty, 1);
            }
            return false;
        }
        private int ProcessScanWaitMs()
        {
            long ticks = DateTime.UtcNow.Ticks;
            long processScanRetryAfterTicksSnapshot = Interlocked.Read(ref processScanRetryAfterTicks);
            if (processScanRetryAfterTicksSnapshot > ticks)
            {
                return TicksToWaitMilliseconds(processScanRetryAfterTicksSnapshot - ticks);
            }
            if (Interlocked.CompareExchange(ref urgentProcessScan, 0, 0) != 0)
            {
                return 1;
            }
            int processScanIntervalMsResult = ProcessScanIntervalMs(ProcessEventsAvailable, IsActive);
            if (armedAwaitingElection)
            {
                processScanIntervalMsResult = Math.Min(processScanIntervalMsResult, 4000);
            }
            long lastProcessScanTicksSnapshot = Interlocked.Read(ref lastProcessScanTicks);
            if (lastProcessScanTicksSnapshot <= 0 || ticks < lastProcessScanTicksSnapshot)
            {
                return 1;
            }
            long ratio = (ticks - lastProcessScanTicksSnapshot) / 10000;
            long remainingProcessScanIntervalMsResult = processScanIntervalMsResult - ratio;
            if (Interlocked.CompareExchange(ref transitionScanPending, 0, 0) != 0)
            {
                remainingProcessScanIntervalMsResult = Math.Min(remainingProcessScanIntervalMsResult, 5000 - ratio);
            }
            if (ProcessEventsAvailable && Interlocked.CompareExchange(ref processSetDirty, 0, 0) != 0)
            {
                remainingProcessScanIntervalMsResult = Math.Min(remainingProcessScanIntervalMsResult, 500 - ratio);
            }
            remainingProcessScanIntervalMsResult = Math.Min(remainingProcessScanIntervalMsResult, GraceRescanWaitMs(DateTime.UtcNow.ToFileTimeUtc()));
            if (remainingProcessScanIntervalMsResult <= 0)
            {
                return 1;
            }
            return (int)Math.Min(processScanIntervalMsResult, remainingProcessScanIntervalMsResult);
        }
        private void RequeueProcessScanAfterFailure()
        {
            Interlocked.Exchange(ref urgentProcessScan, 1);
            Interlocked.Exchange(ref processSetDirty, 1);
            Interlocked.Exchange(ref processScanRetryAfterTicks, DateTime.UtcNow.AddMilliseconds(1000.0).Ticks);
        }
        private void RequestPolicyApply([CallerMemberName] string caller = null)
        {
            RevokeCriticalThreadIntent("RequestPolicyApply/" + caller);
            Interlocked.Exchange(ref corePolicyDirty, 1);
            Interlocked.Exchange(ref gameDetectionDirty, 1);
            Interlocked.Exchange(ref urgentProcessScan, 1);
            Interlocked.Exchange(ref processSetDirty, 1);
            try
            {
                kick.Set();
            }
            catch
            {
            }
        }
        private void BeginSessionPolicy()
        {
            powerSessionEnding = true;
            InvalidatePowerPlanSession();
            corePlacementStopReason = null;
            corePlacementOnly = false;
            lock (sync)
            {
                ModeLockGame.RememberLocked(activeDetection);
            }
            ResetSessionForeground();
            BeginRetrySession();
            LaptopPerformance.BeginSession();
            bool isolationClean = StopCoreIsolation();
            Interlocked.Increment(ref optionalServiceGeneration);
            InvalidateStandbyCleanerWork();
            GameProfile gameProfile;
            lock (sync)
            {
                gameProfile = ((activeDetection != null && activeDetection.Profile != null) ? activeDetection.Profile.Clone() : null);
            }
            ulong renderForecast = PredictRenderCoreMask(gameProfile, PolicyResolver.GameSchedulingRule(gameProfile));
            CaptureSessionAceCoreForecast(gameProfile);
            PolicySnapshot policySnapshot;
            lock (sync)
            {
                policySnapshot = sessionPolicy = ((gameProfile != null) ? PolicyResolver.For(gameProfile) : PolicyResolver.Global());
                CaptureSessionCorePreferencesLocked(gameProfile, policySnapshot);
                sessionRenderCoreForecast = renderForecast;
            }
            FrameCaptureReservation.OnGameStarted();
            SyncAutomationPolicy();
            BeginAutomationEvidence();
            if (!policySnapshot.IsGlobal)
            {
                Logger.Info(() => Lang.T("log.gamemode.34") + policySnapshot.ProfileName + Lang.T("log.gamemode.35") + policySnapshot.OverrideCount + Lang.T("log.gamemode.36"));
            }
            BeginAutoCores(policySnapshot, isolationClean);
            lock (sync)
            {
                lastPowerPolicyKey = -1;
                powerSessionEnding = false;
            }
            NotifyAntiCheatSession();
            NotifyCorePlacementChanged();
        }
#if PAVISE_SELFTEST
        internal void ProbeSessionBegin(string game) { ReportBegin(game); }

        internal void ProbeSessionTrack(int pid, string name) { ReportTrack(pid, name); }

        internal void ProbeSessionSeal(int pid) { ReportSeal(pid); }

        internal void ProbeSessionFinish() { ReportFinish(); }
#endif
        private void DisposeSessionThermalProbe()
        {
            OverviewThermalProbe probe = Interlocked.Exchange(ref sessionThermalProbe, null);
            if (probe != null)
            {
                try { probe.Dispose(); }
                catch { }
            }
            Interlocked.Exchange(ref nextSessionThermalTicks, 0L);
        }

        private void UpdateSessionTelemetry(int rendererPid, long birth)
        {
            SessionTelemetryRecorder.UpdateTarget(rendererPid, birth);
            RecordConfirmedPausedServices();
            long now = Stopwatch.GetTimestamp();
            long next = Volatile.Read(ref nextSessionThermalTicks);
            if (now < next) return;
            bool first = sessionThermalProbe == null;
            if (first) sessionThermalProbe = new OverviewThermalProbe();
            long interval = first ? 2L : 15L;
            Interlocked.Exchange(ref nextSessionThermalTicks, now + Stopwatch.Frequency * interval);
            try
            {
                SessionTelemetryRecorder.RecordThermal(sessionThermalProbe.Sample());
            }
            catch { }
        }

        private void RecordConfirmedPausedServices()
        {
            try
            {
                List<string> paused = new List<string>(DoTweak.CaptureConfirmedStops());
                paused.AddRange(UpdatePause.CaptureConfirmedStops());
                paused.AddRange(OptionalServicePause.CaptureConfirmedStops());
                SessionTelemetryRecorder.RecordPausedServices(paused);
            }
            catch { }
        }

        private void ReportBegin(string game)
        {
            core.ResetOrdinaryBackgroundAttempts();
            BeginBackgroundRecoveryAccounting();
            ResetBoostIdentity();
            long currentProcessCpuTicksResult = CurrentProcessCpuTicks();
            int targetPid;
            long targetBirth;
            string profileIdSnapshot;
            GameProfile profileSnapshot = null;
            lock (sync)
            {
                repCpu.Clear();
                repCreation.Clear();
                repProc.Clear();
                repSealed.Clear();
                ResetBackgroundFocusGame();
                repGame = game;
                repStart = Stopwatch.GetTimestamp();
                repPaviseCpuStart = currentProcessCpuTicksResult;
                repProfileId = ((activeDetection != null && activeDetection.Profile != null) ? activeDetection.Profile.Id : null);
                targetPid = activeDetection != null ? activeDetection.RendererPid : 0;
                targetBirth = activeDetection != null ? activeDetection.RendererCreation : 0L;
                profileIdSnapshot = repProfileId;
                if (activeDetection != null && activeDetection.Profile != null)
                {
                    profileSnapshot = activeDetection.Profile.Clone();
                }
            }
            bool benchSession = IsBenchProfileId(profileIdSnapshot);
            DisposeSessionThermalProbe();
            if (!benchSession)
            {
                Dictionary<string, string> settingsSnapshot;
                string settingsHash;
                SessionTelemetryStore.CaptureActiveSettings(profileSnapshot, Enabled, Preset == PerformancePreset.Competitive ? "competitive" : "smart", out settingsSnapshot, out settingsHash);
                SessionTelemetryRecorder.BeginSession(game, profileIdSnapshot, targetPid, targetBirth,
                    Preset == PerformancePreset.Competitive ? "competitive" : "smart", false, settingsSnapshot, settingsHash);
            }
            else
            {
                SessionTelemetryRecorder.DiscardSession();
            }
        }
        private void ReportUntrack(int pid)
        {
            lock (sync)
            {
                repCpu.Remove(pid);
                repCreation.Remove(pid);
                repProc.Remove(pid);
                repSealed.Remove(pid);
            }
        }
        private void ReportSeal(int pid)
        {
            long value;
            long value2;
            lock (sync)
            {
                if (!repCpu.TryGetValue(pid, out value))
                {
                    return;
                }
                repCreation.TryGetValue(pid, out value2);
                repCpu.Remove(pid);
                repCreation.Remove(pid);
            }
            long numericValue = 0L;
            long ticks;
            long creation;
            if (CpuTicks(pid, out ticks, out creation) && creation == value2 && ticks > value)
            {
                numericValue = ticks - value;
            }
            lock (sync)
            {
                long value3;
                repSealed.TryGetValue(pid, out value3);
                repSealed[pid] = value3 + numericValue;
            }
        }
        private void ReportTrack(int pid, string name)
        {
            lock (sync)
            {
                if (repGame == null || repCpu.ContainsKey(pid))
                {
                    return;
                }
            }
            long ticks;
            long creation;
            if (!CpuTicks(pid, out ticks, out creation))
            {
                return;
            }
            lock (sync)
            {
                if (!repCpu.ContainsKey(pid))
                {
                    repCpu[pid] = ticks;
                    repCreation[pid] = creation;
                    repProc[pid] = name;
                }
            }
        }
        private void ReportFinish()
        {
            core.ResetOrdinaryBackgroundAttempts();
            string repGameSnapshot;
            long repStartSnapshot;
            Dictionary<int, long> dictionary;
            Dictionary<int, string> dictionary2;
            Dictionary<int, long> dictionary3;
            Dictionary<int, long> dictionary4;
            long repPaviseCpuStartSnapshot;
            string repProfileIdSnapshot;
            bool benchSession;
            lock (sync)
            {
                repProfileIdSnapshot = repProfileId;
                benchSession = IsBenchProfileId(repProfileId);
                repGameSnapshot = repGame;
                if (repGameSnapshot != null) ResetBackgroundFocusGame();
                repStartSnapshot = repStart;
                dictionary = new Dictionary<int, long>(repCpu);
                dictionary2 = new Dictionary<int, string>(repProc);
                dictionary3 = new Dictionary<int, long>(repCreation);
                dictionary4 = new Dictionary<int, long>(repSealed);
                repPaviseCpuStartSnapshot = repPaviseCpuStart;
                repCpu.Clear();
                repCreation.Clear();
                repProc.Clear();
                repSealed.Clear();
                repGame = null;
                repPaviseCpuStart = 0L;
                repProfileId = null;
            }
            if (repGameSnapshot == null)
            {
                return;
            }
            TimeSpan timeSpan = TimeSpan.FromSeconds((double)(Stopwatch.GetTimestamp() - repStartSnapshot) / (double)Stopwatch.Frequency);
            foreach (KeyValuePair<int, long> item in dictionary)
            {
                long value;
                if (!dictionary4.TryGetValue(item.Key, out value))
                {
                    value = 0L;
                    dictionary4[item.Key] = 0L;
                }
                long ticks;
                long creation;
                long value2;
                if (CpuTicks(item.Key, out ticks, out creation) && dictionary3.TryGetValue(item.Key, out value2) && creation == value2)
                {
                    long remainingTicks = ticks - item.Value;
                    if (remainingTicks >= 0)
                    {
                        dictionary4[item.Key] = value + remainingTicks;
                    }
                }
            }
            long numericValue = 0L;
            long numericValue2 = 0L;
            string value3Snapshot = null;
            foreach (KeyValuePair<int, long> item2 in dictionary4)
            {
                numericValue += item2.Value;
                if (item2.Value > numericValue2)
                {
                    numericValue2 = item2.Value;
                    string value3;
                    if (dictionary2.TryGetValue(item2.Key, out value3))
                    {
                        value3Snapshot = value3;
                    }
                }
            }
            string repDoneText = Lang.F("rep.done", repGameSnapshot, FmtDur(timeSpan), dictionary4.Count, FmtCpu(numericValue));
            if (value3Snapshot != null && numericValue2 >= 10000000)
            {
                repDoneText += Lang.F("rep.top", value3Snapshot, FmtCpu(numericValue2));
            }
            long currentProcessCpuTicksResult = CurrentProcessCpuTicks();
            long cpuTicks = ((repPaviseCpuStartSnapshot > 0 && currentProcessCpuTicksResult >= repPaviseCpuStartSnapshot) ? (currentProcessCpuTicksResult - repPaviseCpuStartSnapshot) : 0);
            double averageCpuPercentResult = AverageCpuPercent(cpuTicks, timeSpan);
            repDoneText += Lang.F("rep.pavise.cpu", averageCpuPercentResult.ToString("0.00", CultureInfo.InvariantCulture));
            Logger.Info(() => Lang.T("log.gamemodesession.1") + repDoneText);
            RecordConfirmedPausedServices();
            DisposeSessionThermalProbe();
            // 台架的局不留对局简报 不算玩家的游戏记录
            if (!(timeSpan.TotalSeconds >= 60.0) || benchSession)
            {
                SessionTelemetryRecorder.DiscardSession();
                return;
            }
            try
            {
                Dictionary<string, string> finalSettings;
                string finalHash;
                GameProfile endProfile = null;
                List<GameProfile> currentProfiles = GetProfiles();
                if (currentProfiles != null)
                {
                    foreach (GameProfile p in currentProfiles)
                    {
                        if (!string.IsNullOrEmpty(repProfileIdSnapshot)
                            ? string.Equals(p.Id, repProfileIdSnapshot, StringComparison.OrdinalIgnoreCase)
                            : string.Equals(p.Name, repGameSnapshot, StringComparison.OrdinalIgnoreCase))
                        {
                            endProfile = p;
                            break;
                        }
                    }
                }
                SessionTelemetryStore.CaptureActiveSettings(endProfile, Enabled, Preset == PerformancePreset.Competitive ? "competitive" : "smart", out finalSettings, out finalHash);
                SessionTelemetryRecorder.CompleteAndSave(repGameSnapshot, timeSpan.TotalSeconds, dictionary4.Count, finalSettings, finalHash);
            }
            catch { }
            string repBriefText = Lang.F("rep.brief", repGameSnapshot, FmtDur(timeSpan), dictionary4.Count);
            try
            {
                Settings.SaveStr("LastSessionBrief", repBriefText);
            }
            catch
            {
            }
            Action<string> sessionBriefed = this.SessionBriefed;
            if (sessionBriefed != null)
            {
                try
                {
                    sessionBriefed(repBriefText);
                }
                catch
                {
                }
            }
            Action<string> sessionEnded = this.SessionEnded;
            if (sessionEnded == null)
            {
                return;
            }
            try
            {
                sessionEnded(repDoneText);
            }
            catch
            {
            }
        }
        internal static bool IsExitGraceChoice(int seconds)
        {
            if (seconds != 0 && seconds != 2 && seconds != 5 && seconds != 8 && seconds != 15)
            {
                return seconds == 30;
            }
            return true;
        }
        public bool TrySetExitGraceSeconds(int seconds)
        {
            if (!IsExitGraceChoice(seconds))
            {
                return false;
            }
            lock (sync)
            {
                if (stopping || !Settings.SaveStr("GameExitGraceSeconds", seconds.ToString(CultureInfo.InvariantCulture)))
                {
                    return false;
                }
                exitGraceSeconds = seconds;
            }
            KickGameDetectionNow();
            return true;
        }
        internal static bool ExitGraceElapsed(long since, long now, int seconds)
        {
            if (since > 0 && now >= since)
            {
                return now - since >= (long)seconds * 10000000L;
            }
            return false;
        }
        internal static bool IsTrustedPresetProcessPath(string name, string imagePath)
        {
            string imagePath2 = WhitelistRule.NormalizeImagePath(imagePath);
            if (imagePath2.Length == 0)
            {
                return false;
            }
            string folderPath2 = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            if (string.IsNullOrEmpty(folderPath2))
            {
                folderPath2 = "C:\\Windows";
            }
            folderPath2 = folderPath2.TrimEnd('\\');
            if (string.Equals(name, "explorer", StringComparison.OrdinalIgnoreCase) && WhitelistRule.PathEquals(imagePath2, Path.Combine(folderPath2, "explorer.exe")))
            {
                return true;
            }
            if (FamilyBoundary.UnderRoot(imagePath2, Path.Combine(folderPath2, "System32")) || FamilyBoundary.UnderRoot(imagePath2, Path.Combine(folderPath2, "SysWOW64")) || FamilyBoundary.UnderRoot(imagePath2, Path.Combine(folderPath2, "SystemApps")))
            {
                return true;
            }
            if (string.Equals(name, "wslservice", StringComparison.OrdinalIgnoreCase) || string.Equals(name, "vmmem", StringComparison.OrdinalIgnoreCase) || string.Equals(name, "vmmemwsl", StringComparison.OrdinalIgnoreCase))
            {
                string folderPath = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
                if (string.IsNullOrEmpty(folderPath))
                {
                    return false;
                }
                if (FamilyBoundary.UnderRoot(imagePath2, Path.Combine(folderPath, "WindowsApps")))
                {
                    return true;
                }
                if (string.Equals(name, "wslservice", StringComparison.OrdinalIgnoreCase))
                {
                    return WhitelistRule.PathEquals(imagePath2, Path.Combine(folderPath, "WSL", "wslservice.exe"));
                }
                return false;
            }
            return false;
        }
        private static Dictionary<int, long> CaptureStoppedProcessIdentity(IEnumerable<int> pids)
        {
            Dictionary<int, long> dictionary = new Dictionary<int, long>();
            if (pids == null)
            {
                return dictionary;
            }
            foreach (int pid in pids)
            {
                IntPtr intPtr = Native.OpenProcess(4096, false, pid);
                if (intPtr == IntPtr.Zero)
                {
                    if (Native.LastOpenProcessFailureWasNoSuchProcess())
                    {
                        dictionary[pid] = 0L;
                    }
                    continue;
                }
                try
                {
                    long creation;
                    long cpu;
                    ulong io;
                    if (Native.QueryProcessSample(intPtr, out creation, out cpu, out io) && creation > 0)
                    {
                        dictionary[pid] = creation;
                    }
                }
                finally
                {
                    Native.CloseHandle(intPtr);
                }
            }
            return dictionary;
        }
    }
}
