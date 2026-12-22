using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace PaviseApp
{
    internal partial class GameMode
    {

        private void ApplyGameTweaks(IntPtr h, int pid, BoostPass pass, bool needTweak)
        {
            if (!needTweak) return;
            NvGamePlan plan = NvGamePlan.ForAutomatic(pass.NvMaxPerf, pass.NvMaxPerf && Native.OnAcPower(), pass.NvRebar, pass.NvRebarLarge);
            string targetPath;
            lock (sync) targetPath = activeDetection == null ? pass.ActionTarget : activeDetection.RendererPath;
            NvSessionAttempt attempt = NvDriverRetry.BeginSessionAttempt(targetPath ?? pass.RendererName, pid, pass.RendererCreation, plan.AutomaticKey);
            if (attempt == null) return;
            try
            {
                string imagePath = Native.ImagePath(h);
                if (string.IsNullOrEmpty(imagePath)) { NvDriverRetry.CompleteSessionAttempt(attempt); return; }
                QueueNvSessionPlan(imagePath, plan, attempt);
            }
            catch (Exception error)
            {
                NvDriverRetry.CompleteSessionAttempt(attempt);
                Logger.RepeatedInfo("nv-session-prepare", Logger.Format("NVIDIA 游戏配置准备失败： {0}", "NVIDIA game profile preparation failed: {0}", error.Message), -1L);
            }
        }

#if PAVISE_SELFTEST
        internal int NvSessionAppliesForTest;
#endif
        private void ApplySessionNvPlan(string imagePath, NvGamePlan nvPlan, NvSessionAttempt attempt)
        {
#if PAVISE_SELFTEST
            Interlocked.Increment(ref NvSessionAppliesForTest);
#endif
            attempt.Failed = false;
            try
            {
                lock (driverStageGate)
                {
                    lock (sync)
                    {
                        if (gameSessionStarts != attempt.Session
                            || !NvTweakTargetCurrentLocked(attempt.Pid, attempt.Birth, attempt.Generation)) return;
                        // 只凭 GPU 入场的对局不写驱动配置
                        if (activeDetection != null && activeDetection.RendererGpuOnlyConfirmed) { attempt.Processed = true; return; }
                    }
                    NvDrsTweaks.BeginAutomaticSession(attempt.Session);
                    string oldReceipt;
                    if (nvPlan.Empty && Settings.TryLoadStr("NvDrs_" + Path.GetFileName(imagePath), out oldReceipt) && oldReceipt.Length == 0)
                    {
                        attempt.Processed = true;
                        return;
                    }
                    attempt.Failed = true;
                    bool retry;
                    List<string> failed = ApplyNvGamePlan(imagePath, nvPlan, out retry, -1L);
                    if (!nvPlan.Empty) HandleNvTweakOutcome(failed, nvPlan);
                    attempt.Processed = true;
                    attempt.Failed = retry || (failed != null && failed.Count > 0);
                    attempt.Satisfied = !attempt.Failed && failed != null && failed.Count == 0 && NvDrsTweaks.PlanSatisfied(imagePath, nvPlan);
                }
            }
            catch (Exception error)
            {
                attempt.Failed = true;
                Logger.RepeatedInfo("nv-session-apply", Logger.Format("NVIDIA 游戏配置应用失败： {0}", "NVIDIA game profile apply failed: {0}", error.Message), -1L);
            }
        }

        private bool Deactivate(string reason, bool quiet)
        {
            if (sessionRecoveryCaptured && sessionRecoveryRoutes != null && !sessionRecoveryRoutes.Complete && !active)
                return RetrySessionRecoveryRoutes(reason);
            using (BeginSessionRecoveryCapture())
            {
                RecoveryRouteSet owner = recoveryCaptureRoutes;
                bool restored = DeactivateCore(reason, quiet);
                if (!object.ReferenceEquals(owner, sessionRecoveryRoutes) || owner.Session != Interlocked.Read(ref gameSessionStarts)) return false;
                sessionRecoveryCaptured = true;
                residueNextTryTicks = sessionRecoveryRoutes.Next;
                return restored;
            }
        }

        private bool DeactivateCore(string reason, bool quiet)
        {
            BackgroundRecoveryLedger recoveryAccounting = CaptureBackgroundRecoveryAccounting();
            // 较慢的会话恢复开始前 先撤销排队的电源操作
            powerSessionEnding = true;
            InvalidatePowerPlanSession();
            RevokeCriticalThreadIntent("Deactivate");
            bool runSessionRecoveryRouteSucceeded = RunSessionRecoveryRoute("critical", () => StopCriticalThreads(0, "Deactivate"));
            EndAutomationEvidence();
            ResetSessionForeground();
            InvalidateStandbyCleanerWork();
            EndEnglishInputSession();
            bool inputCleanupComplete = RunRecoveryWait("input-worker", RestoreEndedEnglishInput);
            InvalidateRendererHandoff();
            bool reportClean = RunSessionRecoveryRoute("report-finish", delegate { ReportFinish(); return true; });
            RunSessionRecoveryRoute("power-overlay", () => !PowerOverlay.HasResidue || PowerOverlay.Restore());
            RunSessionRecoveryRoute("selfyield", delegate { SelfYield.Release(); return !SelfYield.HasResidue; });
            bool ended;
            lock (sync)
            {
                ended = active;
                active = false;
                FrameGenerationService.Request(null, 0, 0);
                activeGame = null;
                firstSweep = true;
            }
            FrameCaptureReservation.OnGameEnded();
            if (ended) NotifyCorePlacementChanged();
            Laboratory.Sync();
            sessionPolicy = null;
            lock (sync)
            {
                coreSessionPolicy = null;
                criticalSessionPreference = null;
            }
            EndBoostScopeSession();
            RunSessionRecoveryRoute("render-pin-priority", RenderPinPriority.Release);
            bool aceRestored = RunSessionRecoveryRoute("ace-suppression", AceSuppression.Release);
            bool runSessionRecoveryRouteSucceeded2 = RunSessionRecoveryRoute("guard", delegate
            {
                if (enabled && !stopping && !ProfileStoreSaveFailed) { SyncGameDvr(); return !GuardSchedulingRecoveryPending; }
                return RestoreGuardScheduling();
            });
            gameGoneSinceTicks = 0L;
            ResetBoostIdentity();
            Interlocked.Exchange(ref boostFirstStampTicks, 0L);
            Interlocked.Exchange(ref nvTweakRetryAtTicks, 0L);
            ResetNvApplyAttempts();
            if (!quiet)
            {
                preStagedNvPath = null;
            }
            bool runSessionRecoveryRouteSucceeded3 = RunSessionRecoveryRoute("unboost", () => UnboostGames());
            FrameCoordination.FinishCaptureFailures();
            EndAutoCores();
            slowEnvAtTicks = 0L;
            int deactivateCoreValue = 0;
            bool runSessionRecoveryRouteSucceeded4 = RunSessionRecoveryRoute("background", delegate
            {
                lock (familyPolicyGate)
                {
                    core.BeginBackgroundJournalRound();
                    bool restored = false;
                    try
                    {
                        core.ReleaseResourceJobs();
                        List<int> list = core.PidsWith(SuppressReason.Background);
                        deactivateCoreValue += core.ReleaseReason(SuppressReason.Background);
                        foreach (int item in list) if (core.IsThrottled(item)) return false;
                        // 宽限期里已提前释放但没恢复成的进程不在上面的列表里 以实际恢复债务为准
                        if (core.BackgroundReleasePending) return false;
                        restored = true;
                        return true;
                    }
                    finally
                    {
                        bool cleanupPending;
                        core.EndBackgroundJournalRound(false, out cleanupPending);
                        if (restored && cleanupPending)
                            Logger.Warn(Logger.Text("后台进程已恢复；恢复回执清理未完成，回执仍保留", "Background processes restored; receipt cleanup did not complete, receipts retained"));
                    }
                }
            });
            bool restoreEnvSucceeded = RestoreEnv();
            ClearEnvRetryState();
            if (runSessionRecoveryRouteSucceeded3)
            {
                CrashGuard.ClearBoost();
            }
            int deactivateCoreValueOffset = deactivateCoreValue + gracePreReleased;
            gracePreReleased = 0;
            if (!quiet || deactivateCoreValueOffset > 0)
            {
                LogBackgroundRecoveryAccounting(reason, recoveryAccounting);
            }
            lock (sync)
            {
                activeDetection = null;
                transitionProbeRendererPid = 0;
                transitionProbeRendererCreation = 0L;
                QueueOglSyncAfterSessionLocked();
            }
            ClearSticky();
            NotifyExtensionSession(false);
            bool runRecoveryWaitSucceeded = RunRecoveryWait("standby-worker", () => standbyCleaner == null || standbyCleaner.Drain(0));
            bool verified = RunSessionRecoveryRoute("verify", () => EnvRestoreCompleted(true) && !SelfYield.HasResidue, "*");
            bool recoveryComplete = runSessionRecoveryRouteSucceeded3 && restoreEnvSucceeded && runSessionRecoveryRouteSucceeded4 && runRecoveryWaitSucceeded && inputCleanupComplete && runSessionRecoveryRouteSucceeded2 && runSessionRecoveryRouteSucceeded && reportClean && verified && aceRestored && !SelfYield.HasResidue;
            // 有界重试耗尽后才报告失败 仍在排队的重试保持恢复中状态
            RecoveryRouteSet captured = recoveryCaptureRoutes;
            bool retrying = !recoveryComplete && CapturingSessionRecovery && captured != null && captured.RetryScheduled;
            RecordAutomation("session", recoveryComplete ? "restored" : (retrying ? "restoring" : "restore-failed"));
            return recoveryComplete;
        }

        private bool RetryDeactivate(string reason)
        {
            if (sessionRecoveryCaptured && sessionRecoveryRoutes != null && !sessionRecoveryRoutes.Complete)
            {
                RefreshSessionRecoveryIntents();
                if (DateTime.UtcNow.Ticks < residueNextTryTicks) return false;
                return RetrySessionRecoveryRoutes(reason);
            }
            return Deactivate(reason, true);
        }

        private void SyncGameNvDelivery()
        {
            InitializeGameNvDeliveryMetadata();
            if (IsActive || stopping) return;
            string key;
            lock (gameNvGate)
            {
                if (gameNvRecoveryStopped || gameNvRootClear || !NvDriverRetry.BeginLegacyRecovery(out key)) return;
            }
            bool restored = false;
            try
            {
                GameNvWorkerQueue.TryQueue(QueueLegacyNvWorker, delegate
                {
                    try { RestoreLegacyGameNvCore(); restored = true; }
                    catch (Exception error) { Logger.Info(Logger.Format("旧 NVIDIA 配置等待恢复： {0}", "Legacy NVIDIA recovery pending: {0}", error.Message)); }
                }, delegate { NvDriverRetry.CompleteLegacyRecovery(key, restored); });
            }
            catch (Exception error) { Logger.Info(Logger.Format("旧 NVIDIA 配置恢复入队失败： {0}", "Legacy NVIDIA recovery queue failed: {0}", error.Message)); }
        }

        private bool RestoreLegacyGameNv()
        {
            string key;
            lock (gameNvGate)
            {
                if (gameNvRecoveryChecked && gameNvRootClear) return true;
                if (!NvDriverRetry.BeginLegacyRecovery(out key)) return false;
            }
            bool restored = false;
            try { RestoreLegacyGameNvCore(); restored = true; return true; }
            catch (Exception error) { Logger.Info(Logger.Format("旧 NVIDIA 配置等待恢复： {0}", "Legacy NVIDIA recovery pending: {0}", error.Message)); return false; }
            finally { NvDriverRetry.CompleteLegacyRecovery(key, restored); }
        }

        internal static IDictionary<int, double> SampleRendererGpu(ProcessActionFailureBudget budget, GameDetection candidate,
            Func<bool> canceled, Func<IDictionary<int, double>> sample)
        {
            if (canceled() || !budget.Allowed(candidate.RendererPid, candidate.RendererCreation, candidate.RendererPath, "gpu")) return null;
            IDictionary<int, double> result = null;
            try { result = sample(); return result; }
            finally
            {
                if (!canceled()) RecordRendererCaptureResult(budget, candidate, "gpu", result != null, "capture");
            }
        }

        internal static PresentActivitySample FinishRendererPresent(ProcessActionFailureBudget budget, GameDetection candidate,
            PresentActivityCapture capture, string failure, Func<bool> canceled = null)
        {
            PresentActivitySample sample = capture != null ? capture.Finish() : PresentActivitySample.Unavailable(failure);
            if (failure == "budget-exhausted" || (canceled != null && canceled())) return sample;
            // 诊断读数只随告警写一次 探测结论行沿用原有的失败文本
            RecordRendererCaptureResult(budget, candidate, "present", sample.Valid,
                sample.Diagnostics.Length == 0 ? sample.Failure : sample.Failure + Logger.Text(" 诊断[", " diagnostics[") + sample.Diagnostics + "]");
            return sample;
        }

        internal static void RecordRendererCaptureResult(ProcessActionFailureBudget budget, GameDetection candidate,
            string stage, bool succeeded, string failure)
        {
            if (!budget.Allowed(candidate.RendererPid, candidate.RendererCreation, candidate.RendererPath, stage)) return;
            // 成功观察只说明本轮可用 不能退还同一进程身份已经消耗的采集失败次数
            if (!succeeded)
            {
                int count = budget.Failed(candidate.RendererPid, candidate.RendererCreation, candidate.RendererPath, stage);
                string line = Logger.Format("渲染进程 {0} 探测失败={1} 进程编号={2} 原因={3}{4}", "Renderer {0} probe failure={1} pid={2} reason={3}{4}", stage, count, candidate.RendererPid, failure, (count >= 3 ? Logger.Format("；该通道改为退避 约 {0} 秒后再试", "; channel backing off, next try in about {0}s", (int)ProcessActionFailureBudget.Backoff(count).TotalSeconds) : ""));
                if (count == 3) Logger.Warn(line);
                else Logger.Info(line);
            }
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GetProcessTimes(IntPtr handle, out long creation, out long exit, out long kernel, out long user);

    }
}
