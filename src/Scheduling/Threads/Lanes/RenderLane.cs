using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

namespace PaviseApp
{
    internal static partial class RenderLane
    {
        private enum RestoreResult
        {
            Failed,
            Restored,
            Released
        }

        internal struct Candidate
        {
            public int Tid;

            public long ThreadCreation;

            public double Share;

            public int ThreadCount;

            public SampleFailure Failure;

            public int NativeError;
        }

        internal enum PinOutcome
        {
            Pinned,
            Retryable,
            Fatal,
            Canceled
        }

        internal enum SampleFailure
        {
            None,
            NoCpuProgress,
            NoReadableThreads,
            ProcessUnavailable,
            ProcessGone,
            IdentityChanged
        }

        internal struct ThreadSample
        {
            public long Creation;

            public long CpuTicks;
        }

        internal const double MinDominantShare = 0.35;

        private const int SampleGapMs = 800;

        private const int MaxThreads = 512;

        private const int BatchWindows = 6;

        internal const int MaxIdentifyTries = 5;



        private const string ThreadBirthKey = "RenderLaneThreadBirthV1";

        private static readonly object sync = new object();

        private static readonly object operationGate = new object();

        private static readonly Dictionary<int, Func<bool>> recoveryAdmissions = new Dictionary<int, Func<bool>>();

        private static bool shutdownClosed;

        private static int lanePid;

        private static long laneCreation;

        private static int laneTid;

        private static long laneThreadCreation;

        private static int laneOriginalPriority;

        private static bool laneApplied;

        private static int laneGen;

        private static int trackPid;

        private static long trackCreation;

        private static int trackGen;

        private static int trackBatch;

        private static int gaveUpPid;

        private static long gaveUpCreation;

        public static bool IsActiveFor(int pid, long creation)
        {
            lock (sync)
            {
                return laneApplied && lanePid == pid && laneCreation == creation;
            }
        }

        public static LaneState StateFor(int pid, long creation)
        {
            lock (sync)
            {
                if (laneApplied && lanePid == pid && laneCreation == creation)
                {
                    return LaneState.Engaged;
                }
                if (PhaseStopped(pid, creation))
                {
                    return LaneState.Unavailable;
                }
                if (trackPid == pid && trackCreation == creation)
                {
                    return LaneState.Trying;
                }
                return LaneState.Idle;
            }
        }

        public static void EnsureForGame(int pid, long creation, string gameName)
        {
            EnsureForGame(pid, creation, gameName, null);
        }

        internal static void EnsureForGame(int pid, long creation, string gameName, Func<bool> admitted)
        {
            try { if (admitted != null && !admitted()) return; }
            catch { return; }
            if (ThreadPriorityReservation.HasProcess(pid, creation)) return;
            Thread thread;
            int scheduledGeneration;
            lock (sync)
            {
                if (shutdownClosed || pid <= 0 || (laneApplied && lanePid == pid && laneCreation == creation) || PhaseStopped(pid, creation) || (trackPid == pid && trackCreation == creation))
                {
                    return;
                }
                int gen = AdvanceGenerationLocked();
                scheduledGeneration = gen;
                recoveryAdmissions[gen] = admitted;
                workerPhases[gen] = LanePhase(pid, creation);
                trackPid = pid;
                trackCreation = creation;
                trackGen = gen;
                trackBatch = 0;
                thread = new Thread((ThreadStart)delegate
                {
                    Work(pid, creation, gameName, gen);
                });
                thread.IsBackground = true;
                thread.Name = "Pavise.RenderLane";
                thread.Priority = ThreadPriority.BelowNormal;
            }
            try { thread.Start(); }
            catch
            {
                lock (sync)
                {
                    string phase;
                    if (workerPhases.TryGetValue(scheduledGeneration, out phase)) stoppedPhases.Add(phase);
                    recoveryAdmissions.Remove(scheduledGeneration); workerPhases.Remove(scheduledGeneration);
                    if (trackGen == scheduledGeneration) { trackPid = 0; trackCreation = 0; trackGen = 0; }
                }
            }
        }

        private static bool GenAlive(int gen)
        {
            lock (sync)
            {
                return !shutdownClosed && gen == laneGen;
            }
        }

        private static int AdvanceGenerationLocked()
        {
            laneGen++;
            Monitor.PulseAll(sync);
            return laneGen;
        }

        private static bool WaitAlive(int ms, int gen)
        {
#if PAVISE_SELFTEST
            if (WaitForTest != null) return GenAlive(gen) && WaitForTest(ms, gen) && GenAlive(gen);
#endif
            lock (sync)
            {
                if (shutdownClosed || gen != laneGen) return false;
                // 只在代次改变时通知 到期仍要重新核验再继续采样
                Monitor.Wait(sync, ms);
                return !shutdownClosed && gen == laneGen;
            }
        }

        private static void Work(int pid, long creation, string gameName, int gen)
        {
            try
            {
                WorkLoop(pid, creation, gameName, gen);
            }
            catch
            {
                GiveUp(pid, creation, gen);
            }
            finally
            {
                lock (sync)
                {
                    recoveryAdmissions.Remove(gen);
                    workerPhases.Remove(gen);
                    if (trackGen == gen)
                    {
                        trackPid = 0;
                        trackCreation = 0L;
                        trackGen = 0;
                    }
                }
            }
        }

        private static void WorkLoop(int pid, long creation, string gameName, int gen)
        {
            LaneJudge laneJudge = new LaneJudge();
            int processedCount = 0;
            string pinFault = null;
            Action<string> recordPinFault = detail =>
            {
                if (pinFault == null) Logger.Info(detail);
                pinFault = detail;
            };
            while (GenAlive(gen))
            {
                bool pinnedNow;
                lock (sync)
                {
                    pinnedNow = laneApplied && lanePid == pid && laneCreation == creation;
                }
                if (!pinnedNow)
                {
                    processedCount++;
                    lock (sync)
                    {
                        if (trackGen == gen)
                        {
                            trackBatch = processedCount;
                        }
                    }
                    bool logThis = processedCount == 1 || processedCount >= 5;
                    if (!IdentifyBatch(pid, creation, gameName, gen, laneJudge, logThis, out pinnedNow, recordPinFault))
                    {
                        break;
                    }
                    if (!pinnedNow)
                    {
                        if (laneJudge.GaveUp)
                        {
                            GiveUp(pid, creation, gen, pinFault);
                            break;
                        }
                        if (processedCount >= 5)
                        {
                            GiveUp(pid, creation, gen, pinFault);
                            break;
                        }
                        if (!WaitAlive(60000, gen))
                        {
                            break;
                        }
                    }
                    else pinFault = null;
                }
                else if (!WaitAlive(30000, gen) || !VerifyOnce(pid, creation, gameName, gen, laneJudge))
                {
                    break;
                }
            }
        }

        private static bool IdentifyBatch(int pid, long creation, string gameName, int gen, LaneJudge judge, bool logThis, out bool pinnedNow, Action<string> recordPinFault)
        {
            pinnedNow = false;
            int processedCount = 0;
            Candidate candidate = default(Candidate);
            Candidate status = default(Candidate);
            bool weakCandidateObserved = false;
            int identifyBatchValue = 0;
            long numericValue = 0L;
            judge.ResetCandidate();
            for (int i = 0; i < BatchWindows; i++)
            {
                if (!GenAlive(gen))
                {
                    return false;
                }
                Candidate best;
                double watchShare;
                if (!TryIdentifyProcess(pid, creation, 0, out best, out watchShare))
                {
                    processedCount++;
                    status = best;
                    judge.ResetCandidate();
                    if (best.Failure == SampleFailure.ProcessGone || best.Failure == SampleFailure.IdentityChanged)
                    {
                        if (GenAlive(gen))
                        {
                            Logger.Info(SampleFailureText(pid, best));
                        }
                        return false;
                    }
                    if (best.Failure != SampleFailure.NoCpuProgress)
                    {
                        processedCount = BatchWindows;
                        break;
                    }
                    continue;
                }
                if (best.Tid != identifyBatchValue || best.ThreadCreation != numericValue)
                {
                    judge.ResetCandidate();
                }
                identifyBatchValue = best.Tid;
                numericValue = best.ThreadCreation;
                candidate = best;
                if (best.Share < 0.35)
                {
                    weakCandidateObserved = true;
                }
                if (judge.Observe(best.Tid, best.Share, 0.0) == LaneDecision.Pin)
                {
                    switch (TryPin(pid, creation, best, gameName, gen, logThis, recordPinFault))
                    {
                    case PinOutcome.Pinned:
                        pinnedNow = true;
                        return true;
                    case PinOutcome.Fatal:
                        GiveUp(pid, creation, gen);
                        return false;
                    case PinOutcome.Canceled:
                        return false;
                    default:
                        judge.PinFailed();
                        break;
                    }
                }
            }
            if (!GenAlive(gen))
            {
                return false;
            }
            if (logThis)
            {
                if (processedCount >= BatchWindows)
                {
                    Logger.Info(SampleFailureText(pid, status));
                }
                else if (weakCandidateObserved || candidate.Tid != 0)
                {
                    Logger.Info(Lang.T("log.renderlane.3") + (gameName ?? "?") + Lang.T("log.renderlane.4") + (candidate.Share * 100.0).ToString("F0") + Lang.T("log.renderlane.5") + candidate.ThreadCount + Lang.T("log.renderlane.6"));
                }
            }
            return true;
        }

        private static PinOutcome TryPin(int pid, long creation, Candidate best, string gameName, int gen, bool logThis, Action<string> recordPinFault = null)
        {
#if PAVISE_SELFTEST
            if (PinCandidateForTest != null)
                lock (ThreadPriorityReservation.Gate)
                    return RunPinMutation(gen, () => PinCandidateForTest(pid, creation, best, gen));
#endif
            lock (ThreadPriorityReservation.Gate)
            return RunPinMutation(gen, () => TryPinLocked(pid, creation, best, gameName, gen, logThis, recordPinFault));
        }

        private static PinOutcome RunGenerationMutation(int gen, Func<PinOutcome> action)
        {
            lock (operationGate)
            {
                if (!GenAlive(gen))
                {
                    return PinOutcome.Canceled;
                }
                return action();
            }
        }

        private static PinOutcome RunPinMutation(int gen, Func<PinOutcome> pin)
        {
            return RunGenerationMutation(gen, delegate
            {
                if (!RestoreLaneLocked())
                {
                    return PinOutcome.Retryable;
                }
                return (!GenAlive(gen)) ? PinOutcome.Canceled : pin();
            });
        }

        private static PinOutcome TryPinLocked(int pid, long creation, Candidate best, string gameName, int gen, bool logThis, Action<string> recordPinFault)
        {
            IntPtr h = Native.OpenThread(3072, false, best.Tid);
            if (h == IntPtr.Zero)
            {
                int lastWin32Error = Marshal.GetLastWin32Error();
                if (lastWin32Error == 87)
                {
                    if (logThis)
                    {
                        Logger.Info(() => Lang.T("log.renderlane.changed"));
                    }
                    return PinOutcome.Retryable;
                }
                Logger.Error(() => Logger.Format("{0} 系统错误码={1}", "{0} Win32={1}", Lang.T("log.renderlane.7"), lastWin32Error));
                return PinOutcome.Fatal;
            }
            try
            {
                long creation2;
                long exit;
                long kernel;
                long user;
                if (Native.QueryThreadOwnerPid(h) != pid || !ProcessAlive(pid, creation) || !Native.GetThreadTimes(h, out creation2, out exit, out kernel, out user) || exit != 0 || creation2 != best.ThreadCreation)
                {
                    if (logThis)
                    {
                        Logger.Info(() => Lang.T("log.renderlane.changed"));
                    }
                    return PinOutcome.Retryable;
                }
                return TryPinPriorityLocked(pid, creation, best, gameName, gen, logThis, () => Native.GetThreadPriority(h), (int priority) => Native.SetThreadPriority(h, priority), recordPinFault);
            }
            finally
            {
                Native.CloseHandle(h);
            }
        }

        private static PinOutcome TryPinPriorityLocked(int pid, long creation, Candidate best, string gameName, int gen, bool logThis, Func<int> readPriority, Func<int, bool> setPriority, Action<string> recordPinFault = null)
        {
            if (!RecoveryAdmissionAllowed(gen)) return PinOutcome.Canceled;
            if (ThreadPriorityReservation.Contains(pid, creation, best.Tid, best.ThreadCreation)) return PinOutcome.Canceled;
            // 渲染亲和性的固定线程提优还持有这条线程时先归还原值 归还不了就下轮再试
            if (!RenderPinPriority.ReleaseFor(pid, creation, best.Tid, best.ThreadCreation)) return PinOutcome.Retryable;
            int readPriorityResult = readPriority();
            if (readPriorityResult == int.MaxValue)
            {
                if (logThis)
                {
                    Logger.Info(() => Lang.T("log.renderlane.8"));
                }
                return PinOutcome.Retryable;
            }
            if (readPriorityResult >= 2)
            {
                if (logThis)
                {
                    Logger.Info(() => Lang.T("log.renderlane.3") + (gameName ?? "?") + Lang.T("log.renderlane.9"));
                }
                return PinOutcome.Fatal;
            }
            string expected = JournalLine(pid, creation, best.Tid, readPriorityResult);
            if (!SaveJournal(pid, creation, best.Tid, best.ThreadCreation, readPriorityResult))
            {
                ReportPinFault(recordPinFault, logThis, () => Lang.T("log.renderlane.10"));
                return PinOutcome.Retryable;
            }
            BindLaneRecoveryOwner();
            if (!RecoveryAdmissionAllowed(gen))
            {
                ClearJournal(expected);
                return PinOutcome.Canceled;
            }
            if (!setPriority(2))
            {
                if (RestorePriorityVerified(readPriority, setPriority, readPriorityResult))
                {
                    ClearJournal(expected);
                }
                ReportPinFault(recordPinFault, logThis, () => Logger.Text("渲染线程优先级写入失败", "Render-thread priority write failed"));
                return PinOutcome.Retryable;
            }
            int readPriorityResult2 = readPriority();
            if (readPriorityResult2 != 2)
            {
                if (RestorePriorityVerified(readPriority, setPriority, readPriorityResult))
                {
                    ClearJournal(expected);
                }
                ReportPinFault(recordPinFault, logThis, () => Logger.Format("渲染线程优先级回读不符 读值={0}", "Render-thread priority read-back mismatch value={0}", readPriorityResult2));
                return PinOutcome.Retryable;
            }
            bool canceled = !RecoveryAdmissionAllowed(gen);
            lock (sync)
            {
                canceled = canceled || shutdownClosed || gen != laneGen;
                if (!canceled)
                {
                    lanePid = pid;
                    laneCreation = creation;
                    laneTid = best.Tid;
                    laneThreadCreation = best.ThreadCreation;
                    laneOriginalPriority = readPriorityResult;
                    laneApplied = true;
                }
            }
            if (canceled)
            {
                if (RestorePriorityVerified(readPriority, setPriority, readPriorityResult))
                {
                    ClearJournal(expected);
                }
                if (logThis)
                {
                    Logger.Info(() => Logger.Text("渲染线程接管在写入期间被撤销", "Render-thread takeover was revoked during the priority write"));
                }
                return PinOutcome.Canceled;
            }
            Logger.Success(() => Lang.T("log.renderlane.15") + (gameName ?? "?") + Lang.T("log.renderlane.16") + best.Tid + Lang.T("log.renderlane.17") + (best.Share * 100.0).ToString("F0") + Lang.T("log.renderlane.5") + best.ThreadCount + Lang.T("log.renderlane.18") + readPriorityResult + " " + 2);
            return PinOutcome.Pinned;
        }

        private static bool RecoveryAdmissionAllowed(int gen)
        {
            Func<bool> admitted;
            lock (sync)
            {
                if (shutdownClosed || gen != laneGen) return false;
                recoveryAdmissions.TryGetValue(gen, out admitted);
            }
            try { return admitted == null || admitted() && GenAlive(gen); }
            catch { return false; }
        }

        private static void ReportPinFault(Action<string> recordPinFault, bool logThis, Func<string> detail)
        {
            if (recordPinFault != null) recordPinFault(detail());
            else if (logThis) Logger.Info(detail);
        }

        private static bool VerifyOnce(int pid, long creation, string gameName, int gen, LaneJudge judge)
        {
            int laneTidSnapshot;
            long threadCreation;
            int original;
            lock (sync)
            {
                if (!laneApplied || lanePid != pid || laneCreation != creation)
                {
                    return true;
                }
                laneTidSnapshot = laneTid;
                threadCreation = laneThreadCreation;
                original = laneOriginalPriority;
            }
            Candidate best;
            double watchShare;
            if (!TryIdentifyProcess(pid, creation, laneTidSnapshot, out best, out watchShare))
            {
                return ProcessAlive(pid, creation);
            }
            if (judge.Observe(best.Tid, best.Share, watchShare) != LaneDecision.Unpin)
            {
                return true;
            }
            lock (operationGate)
            {
                if (!GenAlive(gen))
                {
                    return false;
                }
                if (!RestoreLaneLocked())
                {
                    Logger.Info(() => Lang.T("log.renderlane.21") + laneTidSnapshot + Lang.T("log.renderlane.22"));
                    GiveUp(pid, creation, gen);
                    return false;
                }
                lock (sync)
                {
                    if (gen == laneGen && laneApplied && lanePid == pid && laneCreation == creation)
                    {
                        laneApplied = false;
                        lanePid = 0;
                        laneCreation = 0L;
                        laneTid = 0;
                        laneThreadCreation = 0L;
                    }
                }
                if (!ClearJournal(JournalLine(pid, creation, laneTidSnapshot, original)))
                {
                    return false;
                }
                Logger.Info(() => Lang.T("log.renderlane.25") + laneTidSnapshot + Lang.T("log.renderlane.26") + best.Tid + Lang.T("log.renderlane.17") + (best.Share * 100.0).ToString("F0") + "%");
                if (judge.GaveUp)
                {
                    Logger.Error(() => Lang.T("log.renderlane.27") + (gameName ?? "?") + Lang.T("log.renderlane.28"));
                    GiveUp(pid, creation, gen);
                    return false;
                }
                return true;
            }
        }

        private static bool ProcessAlive(int pid, long creation)
        {
            try
            {
                using (Process process = Process.GetProcessById(pid))
                {
                    return creation <= 0 || process.StartTime.ToFileTimeUtc() == creation;
                }
            }
            catch
            {
                return false;
            }
        }

        private static void GiveUp(int pid, long creation, int gen, string pinFault = null)
        {
            bool newlyStopped = false;
            lock (sync)
            {
                if (!shutdownClosed && gen == laneGen)
                {
                    gaveUpPid = pid;
                    gaveUpCreation = creation;
                    string phase;
                    newlyStopped = stoppedPhases.Add(workerPhases.TryGetValue(gen, out phase) ? phase : LanePhase(pid, creation));
                }
            }
            if (newlyStopped && pinFault != null)
                Logger.Error(Logger.Format("渲染线程接管已停止 进程编号={0} 原因={1}", "Render-thread takeover stopped pid={0} reason={1}", pid, pinFault));
        }

        internal static bool ReleaseExcept(int keepPid, long keepCreation)
        {
            lock (operationGate)
            {
                lock (sync)
                {
                    if (keepPid > 0 && ((trackPid == keepPid && trackCreation == keepCreation) || (laneApplied && lanePid == keepPid && laneCreation == keepCreation)) && (!laneApplied || (lanePid == keepPid && laneCreation == keepCreation)))
                    {
                        return true;
                    }
                }
                return ReleaseLocked();
            }
        }

        public static bool Release()
        {
            lock (operationGate)
            {
                return ReleaseLocked();
            }
        }

        internal static bool ReleaseForFrameCoordination()
        {
            lock (operationGate)
            {
                return ReleaseLocked(true);
            }
        }

        internal static bool ReleaseReservedPriority()
        {
            lock (ThreadPriorityReservation.Gate)
            lock (operationGate)
            {
                int target;
                long created;
                int tid;
                long threadBirth;
                lock (sync)
                {
                    target = lanePid;
                    created = laneCreation;
                    tid = laneTid;
                    threadBirth = laneThreadCreation;
                }
                if (ThreadPriorityReservation.Contains(target, created, tid, threadBirth)) return ReleaseLocked();
                string raw;
                if (!Settings.TryLoadStr("RenderLane", out raw)) return false;
                if (raw.Length == 0) return true;
                int original;
                if (!ParseJournal(raw, out target, out created, out tid, out original) || !ReadThreadBirth(raw, out threadBirth)) return false;
                return !ThreadPriorityReservation.Contains(target, created, tid, threadBirth) || ReleaseLocked();
            }
        }

        internal static bool CloseForShutdown(int timeoutMs)
        {
            if (timeoutMs < 0)
            {
                return false;
            }
            lock (sync)
            {
                shutdownClosed = true;
                AdvanceGenerationLocked();
            }
            if (Monitor.IsEntered(operationGate) || !Monitor.TryEnter(operationGate, timeoutMs))
            {
                return false;
            }
            try
            {
                return ReleaseLocked();
            }
            catch
            {
                return false;
            }
            finally
            {
                Monitor.Exit(operationGate);
            }
        }

        private static bool ReleaseLocked(bool handOffToFrame = false)
        {
            int releasedGeneration;
            lock (sync)
            {
                releasedGeneration = AdvanceGenerationLocked();
                trackPid = (trackGen = (trackBatch = 0));
                trackCreation = 0L;
                gaveUpPid = 0;
                gaveUpCreation = 0L;
            }
            return RestoreLaneLocked(handOffToFrame) && (!handOffToFrame || GenAlive(releasedGeneration));
        }

        private static bool RestoreLaneLocked(bool verifyRecovery = false)
        {
            if (!laneApplied && !HasResidue()) { SettleLaneRecovery(); return true; }
            BindLaneRecoveryOwner();
            // 空闲路径刚读过主收据 实际恢复后再读一次 确认写入结果才交给呈现线程
            return RunLaneRecovery(RestoreLaneCore) && (!verifyRecovery || !HasResidue());
        }

        private static bool RestoreLaneCore()
        {
            bool laneAppliedSnapshot;
            int pid;
            long creation;
            int laneTidSnapshot;
            long threadCreation;
            int laneOriginalPrioritySnapshot;
            lock (sync)
            {
                laneAppliedSnapshot = laneApplied;
                pid = lanePid;
                creation = laneCreation;
                laneTidSnapshot = laneTid;
                threadCreation = laneThreadCreation;
                laneOriginalPrioritySnapshot = laneOriginalPriority;
            }
            if (!laneAppliedSnapshot)
            {
                return HealFromCrashCore();
            }
            RestoreResult restoreResult = RestoreThread(pid, creation, laneTidSnapshot, threadCreation, laneOriginalPrioritySnapshot);
            bool restoreSucceeded = restoreResult != RestoreResult.Failed;
            if (restoreSucceeded)
            {
                lock (sync)
                {
                    laneApplied = false;
                    lanePid = 0;
                    laneCreation = 0L;
                    laneTid = 0;
                    laneThreadCreation = 0L;
                }
                restoreSucceeded = ClearJournal(JournalLine(pid, creation, laneTidSnapshot, laneOriginalPrioritySnapshot));
                Logger.Log(() => (restoreResult == RestoreResult.Restored) ? (Lang.T("log.renderlane.19") + laneTidSnapshot + Lang.T("log.renderlane.20") + laneOriginalPrioritySnapshot) : ReleasedLine(laneTidSnapshot));
            }
            else
            {
                Logger.Info(() => Lang.T("log.renderlane.21") + laneTidSnapshot + Lang.T("log.renderlane.22"));
            }
            return restoreSucceeded;
        }

        public static bool HasResidue()
        {
            string value;
            if (Settings.TryLoadStr("RenderLane", out value))
            {
                return value.Length > 0;
            }
            return true;
        }

        public static void HealFromCrash()
        {
            lock (operationGate)
            {
                HealFromCrashLocked();
            }
        }

        private static bool HealFromCrashLocked()
        {
            return RestoreLaneLocked();
        }

        private static bool HealFromCrashCore()
        {
            string value;
            if (!Settings.TryLoadStr("RenderLane", out value))
            {
                return false;
            }
            if (value.Length == 0)
            {
                return true;
            }
            int pid;
            long creation;
            int tid;
            int original;
            long threadCreation;
            if (!ParseJournal(value, out pid, out creation, out tid, out original) || !ReadThreadBirth(value, out threadCreation))
            {
                return false;
            }
            RestoreResult restoreResult = RestoreThread(pid, creation, tid, threadCreation, original);
            if (restoreResult == RestoreResult.Failed)
            {
                return false;
            }
            bool result = ClearJournal(value);
            Logger.Log(() => (restoreResult == RestoreResult.Restored) ? (Lang.T("log.renderlane.23") + tid + Lang.T("log.renderlane.24") + original) : ReleasedLine(tid));
            return result;
        }

        private static RestoreResult RestoreThread(int pid, long creation, int tid, long threadCreation, int original)
        {
            string value;
            if (!Settings.TryLoadStr("RenderLane", out value))
            {
                return RestoreResult.Failed;
            }
#if PAVISE_SELFTEST
            if (RestoreThreadForTest != null)
                return RestoreThreadForTest(pid, creation, tid, original) ? RestoreResult.Restored : RestoreResult.Failed;
#endif
            if (pid <= 0 || creation <= 0 || tid <= 0)
            {
                return RestoreResult.Failed;
            }
            try
            {
                using (Process process = Process.GetProcessById(pid))
                {
                    if (creation > 0 && process.StartTime.ToFileTimeUtc() != creation)
                    {
                        return RestoreResult.Released;
                    }
                }
            }
            catch (ArgumentException)
            {
                return RestoreResult.Released;
            }
            catch
            {
                return RestoreResult.Failed;
            }
            IntPtr intPtr = Native.OpenThread(3072, false, tid);
            if (intPtr == IntPtr.Zero)
            {
                if (Marshal.GetLastWin32Error() != 87)
                {
                    return RestoreResult.Failed;
                }
                return RestoreResult.Released;
            }
            try
            {
                int threadOwnerPid = Native.QueryThreadOwnerPid(intPtr);
                if (threadOwnerPid < 0)
                {
                    return RestoreResult.Failed;
                }
                if (threadOwnerPid != pid)
                {
                    return RestoreResult.Released;
                }
                if (threadCreation > 0)
                {
                    long creation2;
                    long exit;
                    long kernel;
                    long user;
                    if (!Native.GetThreadTimes(intPtr, out creation2, out exit, out kernel, out user))
                    {
                        return RestoreResult.Failed;
                    }
                    if (creation2 != threadCreation || exit != 0)
                    {
                        return RestoreResult.Released;
                    }
                }
                int threadPriority = Native.GetThreadPriority(intPtr);
                if (threadPriority == int.MaxValue)
                {
                    return RestoreResult.Failed;
                }
                if (threadPriority == original)
                {
                    return RestoreResult.Restored;
                }
                if (threadPriority != 2)
                {
                    return RestoreResult.Released;
                }
                if (threadCreation <= 0)
                {
                    return RestoreResult.Failed;
                }
                return (Native.SetThreadPriority(intPtr, original) && Native.GetThreadPriority(intPtr) == original) ? RestoreResult.Restored : RestoreResult.Failed;
            }
            finally
            {
                Native.CloseHandle(intPtr);
            }
        }

        private static string JournalLine(int pid, long creation, int tid, int original)
        {
            return pid + "|" + creation + "|" + tid + "|" + original;
        }

        private static bool SaveJournal(int pid, long creation, int tid, long threadCreation, int original)
        {
            string value;
            if (!Settings.TryLoadStr("RenderLane", out value) || value.Length != 0)
            {
                return false;
            }
            string journalLineResult = JournalLine(pid, creation, tid, original);
            if (SaveThreadBirth(journalLineResult, threadCreation) && Settings.SaveStr("RenderLane", journalLineResult) && Settings.TryLoadStr("RenderLane", out value))
            {
                return value == journalLineResult;
            }
            return false;
        }

        private static bool SaveThreadBirth(string line, long threadCreation)
        {
            string threadCreationOffset = ((threadCreation > 0) ? (line + "|" + threadCreation) : "");
            string value;
            if (Settings.SaveStr("RenderLaneThreadBirthV1", threadCreationOffset) && Settings.TryLoadStr("RenderLaneThreadBirthV1", out value))
            {
                return value == threadCreationOffset;
            }
            return false;
        }

        private static bool ReadThreadBirth(string line, out long threadCreation)
        {
            threadCreation = 0L;
            string value;
            if (!Settings.TryLoadStr("RenderLaneThreadBirthV1", out value))
            {
                return false;
            }
            string lineOffset = line + "|";
            long result;
            if (value.StartsWith(lineOffset, StringComparison.Ordinal) && long.TryParse(value.Substring(lineOffset.Length), out result) && result > 0)
            {
                threadCreation = result;
            }
            return true;
        }

        private static string ReleasedLine(int tid)
        {
            return Lang.T("log.renderlane.21") + tid + Logger.Text(" 已结束或优先级已被外部改动，未写回原值", " ended or had its priority changed externally; the original value was not written back");
        }

        private static bool RestorePriorityVerified(Func<int> readPriority, Func<int, bool> setPriority, int original)
        {
            int current = readPriority();
            if (current == Native.THREAD_PRIORITY_ERROR_RETURN) return false;
            // 游戏自己改过的优先级要保留 只回退本通道写入的值
            if (current != Native.THREAD_PRIORITY_HIGHEST) return true;
            return setPriority(original) && readPriority() == original;
        }

        private static bool ClearJournal(string expected)
        {
            string value;
            if (!Settings.TryLoadStr("RenderLane", out value))
            {
                return false;
            }
            if (value.Length == 0)
            {
                return true;
            }
            if (value != expected)
            {
                return false;
            }
            if (!Settings.SaveStr("RenderLane", "") || !Settings.TryLoadStr("RenderLane", out value) || value.Length != 0)
            {
                return false;
            }
            Settings.SaveStr("RenderLaneThreadBirthV1", "");
            return true;
        }

        internal static bool ParseJournal(string raw, out int pid, out long creation, out int tid, out int original)
        {
            pid = 0;
            creation = 0L;
            tid = 0;
            original = 0;
            if (string.IsNullOrEmpty(raw))
            {
                return false;
            }
            string[] rawParts = raw.Split('|');
            if (rawParts.Length == 4 && int.TryParse(rawParts[0], out pid) && pid > 0 && long.TryParse(rawParts[1], out creation) && int.TryParse(rawParts[2], out tid) && tid > 0)
            {
                return int.TryParse(rawParts[3], out original);
            }
            return false;
        }

        internal static bool TryIdentify(int pid, out Candidate best)
        {
            double watchShare;
            return TryIdentifyProcess(pid, 0L, 0, out best, out watchShare);
        }

        internal static bool TryIdentify(int pid, int watchTid, out Candidate best, out double watchShare)
        {
            return TryIdentifyProcess(pid, 0L, watchTid, out best, out watchShare);
        }

        internal static bool TryIdentifyProcess(int pid, long creation, int watchTid, out Candidate best, out double watchShare)
        {
#if PAVISE_SELFTEST
            if (SampleForTest != null)
            {
                SampleResult result = SampleForTest(pid, creation, watchTid);
                best = result.Best; watchShare = result.WatchShare; return result.Success;
            }
#endif
            best = default(Candidate);
            watchShare = 0.0;
            Dictionary<int, ThreadSample> dictionary = new Dictionary<int, ThreadSample>();
            if (!SampleThreads(pid, creation, dictionary, out best))
            {
                return false;
            }
            Thread.Sleep(SampleGapMs);
            Dictionary<int, ThreadSample> dictionary2 = new Dictionary<int, ThreadSample>();
            if (!SampleThreads(pid, creation, dictionary2, out best))
            {
                return false;
            }
            return SelectCandidate(dictionary, dictionary2, watchTid, out best, out watchShare);
        }

        internal static bool SelectCandidate(Dictionary<int, ThreadSample> first, Dictionary<int, ThreadSample> second, int watchTid, out Candidate best, out double watchShare)
        {
            best = new Candidate
            {
                ThreadCount = second.Count,
                Failure = SampleFailure.NoCpuProgress
            };
            watchShare = 0.0;
            long numericValue = 0L;
            long numericValue2 = -1L;
            long numericValue3 = 0L;
            foreach (KeyValuePair<int, ThreadSample> item in second)
            {
                ThreadSample value;
                if (!first.TryGetValue(item.Key, out value) || value.Creation != item.Value.Creation)
                {
                    continue;
                }
                long remainingCpuTicks = item.Value.CpuTicks - value.CpuTicks;
                if (remainingCpuTicks > 0)
                {
                    numericValue += remainingCpuTicks;
                    if (remainingCpuTicks > numericValue2)
                    {
                        numericValue2 = remainingCpuTicks;
                        best.Tid = item.Key;
                        best.ThreadCreation = item.Value.Creation;
                    }
                    if (watchTid == item.Key)
                    {
                        numericValue3 = remainingCpuTicks;
                    }
                }
            }
            if (best.Tid == 0 || numericValue <= 0)
            {
                return false;
            }
            best.Failure = SampleFailure.None;
            best.Share = (double)numericValue2 / (double)numericValue;
            if (watchTid != 0)
            {
                watchShare = (double)numericValue3 / (double)numericValue;
            }
            return true;
        }

        private static bool SampleThreads(int pid, long creation, Dictionary<int, ThreadSample> into, out Candidate status)
        {
            status = new Candidate
            {
                Failure = SampleFailure.NoReadableThreads
            };
            try
            {
                ThreadTimes threadTimes = ProcessSnapshotSource.SampleThreads(pid, creation, 0);
                if (threadTimes != null)
                {
                    for (int i = 0; i < threadTimes.Ids.Length && i < 512; i++)
                    {
                        if (threadTimes.Ids[i] > 0 && threadTimes.Ids[i] <= int.MaxValue && threadTimes.Created[i] > 0)
                        {
                            into[(int)threadTimes.Ids[i]] = new ThreadSample
                            {
                                Creation = threadTimes.Created[i],
                                CpuTicks = threadTimes.Cpu[i]
                            };
                        }
                    }
                    return into.Count > 0;
                }
                using (Process process = Process.GetProcessById(pid))
                {
                    if (creation > 0 && process.StartTime.ToFileTimeUtc() != creation)
                    {
                        status.Failure = SampleFailure.IdentityChanged;
                        return false;
                    }
                    int sampleThreadsValue = 0;
                    foreach (ProcessThread thread in process.Threads)
                    {
                        using (thread)
                        {
                            if (++sampleThreadsValue > 512)
                            {
                                break;
                            }
                            ReadAccessibleThread(pid, thread.Id, 0L, into, ref status);
                            continue;
                        }
                    }
                    return into.Count > 0;
                }
            }
            catch (ArgumentException)
            {
                status.Failure = SampleFailure.ProcessGone;
            }
            catch (InvalidOperationException)
            {
                status.Failure = SampleFailure.ProcessGone;
            }
            catch (Win32Exception ex3)
            {
                status.Failure = SampleFailure.ProcessUnavailable;
                status.NativeError = ex3.NativeErrorCode;
            }
            catch
            {
                status.Failure = SampleFailure.ProcessUnavailable;
            }
            return false;
        }

        private static void ReadAccessibleThread(int pid, int tid, long expectedCreation, Dictionary<int, ThreadSample> into, ref Candidate status)
        {
            IntPtr intPtr = Native.OpenThread(2048, false, tid);
            if (intPtr == IntPtr.Zero)
            {
                status.NativeError = Marshal.GetLastWin32Error();
                return;
            }
            try
            {
                if (Native.QueryThreadOwnerPid(intPtr) == pid)
                {
                    long creation;
                    long exit;
                    long kernel;
                    long user;
                    if (!Native.GetThreadTimes(intPtr, out creation, out exit, out kernel, out user))
                    {
                        status.NativeError = Marshal.GetLastWin32Error();
                    }
                    else if (expectedCreation <= 0 || creation == expectedCreation)
                    {
                        into[tid] = new ThreadSample
                        {
                            Creation = creation,
                            CpuTicks = kernel + user
                        };
                    }
                }
            }
            finally
            {
                Native.CloseHandle(intPtr);
            }
        }

        private static string SampleFailureText(int pid, Candidate status)
        {
            string message = ((status.Failure == SampleFailure.NoCpuProgress) ? "idle" : ((status.Failure == SampleFailure.ProcessGone) ? "exited" : ((status.Failure == SampleFailure.IdentityChanged) ? "identity" : ((status.Failure == SampleFailure.ProcessUnavailable) ? "process" : "threads"))));
            return Lang.T("log.renderlane.sample." + message) + " PID " + pid + ((status.NativeError == 0) ? "" : (" Win32=" + status.NativeError));
        }

#if PAVISE_SELFTEST
        internal struct SampleResult
        {
            public bool Success;
            public Candidate Best;
            public double WatchShare;
        }

        internal static Func<int, long, int, int, bool> RestoreThreadForTest;
        internal static Func<int, int, bool> WaitForTest;
        internal static Func<int, long, Candidate, int, PinOutcome> PinCandidateForTest;
        internal static Func<int, long, int, SampleResult> SampleForTest;

        internal static void RunWorkerForTest(int pid, long creation)
        {
            int gen;
            lock (sync) { gen = AdvanceGenerationLocked(); trackPid = pid; trackCreation = creation; trackGen = gen; }
            Work(pid, creation, "retry-test", gen);
        }

        internal static PinOutcome TryPinForTest(int pid, long creation, int tid, int gen,
            Func<int> readPriority, Func<int, bool> setPriority)
        {
            if (readPriority == null || setPriority == null)
                throw new ArgumentException("In-memory thread priority access is required");
            return RunPinMutation(gen, delegate
            {
                return TryPinPriorityLocked(pid, creation,
                    new Candidate { Tid = tid, Share = 0.8, ThreadCount = 2 },
                    "in-memory", gen, false, readPriority, setPriority);
            });
        }

        internal static int ShutdownGenerationForTest { get { lock (sync) return laneGen; } }

        internal static bool RunShutdownMutationForTest(int gen, Func<bool> action)
        {
            return RunGenerationMutation(gen, delegate
            {
                return action != null && action() ? PinOutcome.Pinned : PinOutcome.Canceled;
            }) == PinOutcome.Pinned;
        }

        internal static void ResetShutdownForTest()
        {
            lock (operationGate)
            lock (sync)
            {
                shutdownClosed = false;
                AdvanceGenerationLocked();
                laneApplied = false;
                lanePid = laneTid = laneOriginalPriority = 0;
                laneCreation = laneThreadCreation = 0;
                trackPid = trackGen = trackBatch = gaveUpPid = 0;
                trackCreation = gaveUpCreation = 0;
                RestoreThreadForTest = null;
                WaitForTest = null; PinCandidateForTest = null; SampleForTest = null;
            }
        }
#endif
    }
}
