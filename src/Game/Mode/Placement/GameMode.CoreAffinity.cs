using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace PaviseApp
{
    internal partial class GameMode
    {
#if PAVISE_SELFTEST
        internal Func<bool> CoreEngageForTest;
        internal Func<int, IntPtr> CorePlacementOpenForTest;
        internal Func<IntPtr, ulong?> CoreAffinityReadForTest;

        internal bool ProbeStopIsolationWorker() { return StopCoreIsolation(); }

        internal void ProbeBeginAutoCores(AutoCorePlan plan)
        {
            corePlan = plan;
            coreObservationOnly = false;
            corePreset = PerformancePreset.Competitive;
            coreAllowed = true;
            corePolicyCheckTicks = AutoCores.NowTicks;
            coreGovernor = NewCoreGovernor();
            ResetCoreWatch();
        }

        internal AutoCoreGovernor ProbeGovernor { get { return coreGovernor; } }

        internal bool ProbeCoreEngaged { get { return coreEngaged; } }

        internal bool ProbeExclusivePlacement(IntPtr handle, int pid, long creation, ulong original, ulong target)
        {
            RendererTestForeground = delegate { return pid; };
            uint[] ids = Native.QueryCpuSets(handle);
            if (ids == null) return false;
            CrashGuard.MarkBoostProcess(pid, creation, Native.ImageName(handle), Native.NORMAL_PRIORITY_CLASS, original, 2, -1, ids);
            gameBoost[pid] = new Snap { Creation = creation, Aff = original, CpuSets = ids, Name = "core-test-child" };
            var pass = new BoostPass { Exclusive = true, DesiredMask = target,
                RendererPid = pid, RendererCreation = creation, RendererName = "core-test-child" };
            string text; bool verified;
            return ApplyPlacementStage(handle, pid, pass, true, true, out text, out verified) && verified;
        }

        internal bool ProbeSharedPlacement(IntPtr handle, int pid, long creation, ulong original)
        {
            gameBoost[pid] = new Snap { Creation = creation, Aff = original, CpuSets = new uint[0], Name = Native.ImageName(handle) };
            var pass = new BoostPass { DesiredMask = allMask, RendererPid = pid, RendererCreation = creation };
            string text; bool verified;
            return ApplyPlacementStage(handle, pid, pass, true, true, out text, out verified) && verified;
        }

        internal bool ProbePinExclusive(IntPtr handle, int pid, long creation, ulong original, ulong target)
        {
            if (!CrashGuard.MarkBoostProcess(pid, creation, Native.ImageName(handle), Native.NORMAL_PRIORITY_CLASS,
                original, 2, -1, Native.QueryCpuSets(handle))) return false;
            var snap = new Snap { Creation = creation, Aff = original, Name = "core-test-child" };
            var pass = new BoostPass { Exclusive = true, DesiredMask = target,
                RendererPid = pid, RendererCreation = creation, RendererName = "core-test-child" };
            return PinExclusive(handle, pid, pass, snap);
        }

        internal bool ProbeRestoreHardPin(int pid)
        {
            return RestoreHardPin(pid);
        }
#endif
        private bool ReleaseExclusive()
        {
            bool coreEngagedSnapshot = coreEngaged;
            exclusiveAuditRetry.Reset();
            exclusiveAuditDeferred = false;
            coreAffinityVerified = false;
            ClearBackgroundSqueezes();
            coreEngaged = false;
            bool stopCoreIsolationSucceeded = StopCoreIsolation();
            bool restoreAllHardPinsSucceeded = RestoreAllHardPins();
            corePinPending = !restoreAllHardPinsSucceeded;
            if ((!stopCoreIsolationSucceeded || !restoreAllHardPinsSucceeded) && coreGovernor != null && coreGovernor.Blocked == null)
            {
                coreGovernor.Block("schedule.auto.pending");
            }
            if (coreEngagedSnapshot)
            {
                if (stopCoreIsolationSucceeded && restoreAllHardPinsSucceeded)
                    Logger.Success(() => Lang.T("log.autocore.released"));
                else Logger.Warn(() => Lang.T("log.autocore.releasepending"));
            }
            if (stopCoreIsolationSucceeded)
            {
                return restoreAllHardPinsSucceeded;
            }
            return false;
        }
        private bool ExclusiveDrifted(int pid, BoostPass pass, out ulong observed, out bool unreadable)
        {
            observed = 0uL;
            unreadable = false;
            if (!pass.Exclusive || !coreEngaged || CpuTopology.MultiGroup || stopping)
            {
                return false;
            }
            long nowTicks = AutoCores.NowTicks;
            if (nowTicks - exclusiveCheckTicks < 10000000)
            {
                return false;
            }
            exclusiveCheckTicks = nowTicks;
            exclusiveAuditDeferred = false;
            lock (sync)
            {
                if (placementGaveUp.Contains(pid))
                {
                    return false;
                }
                HardPin value = null;
                int exclusiveDriftedValue;
                switch ((gamePlacement.ContainsKey(pid) && hardPins.TryGetValue(pid, out value) && value.Pid == pid && value.Creation == pass.RendererCreation) ? HardPinHandleStateOf(value) : HardPinHandleState.Unknown)
                {
                case HardPinHandleState.Gone:
                    return false;
                case HardPinHandleState.Match:
                    string jobReason;
                    if (value.JobBound && !coreAffinityJobs.Verify(pid, value.Creation, pass.DesiredMask, out jobReason))
                    {
                        corePlacementEvidence = "pid=" + pid + " stage=job-audit reason=" + jobReason;
                        exclusiveDriftedValue = 0;
                        break;
                    }
                    exclusiveDriftedValue = (ReadCoreAffinity(value.RestoreHandle, out observed) ? 1 : 0);
                    if (exclusiveDriftedValue == 0)
                    {
                        int error = Marshal.GetLastWin32Error();
                        exclusiveAuditDeferred = DeferExclusiveAuditFailure(pass, "audit-read", error);
                    }
                    break;
                default:
                    corePlacementEvidence = "pid=" + pid + " creation=" + pass.RendererCreation + " stage=audit-identity-or-ownership-unavailable";
                    exclusiveDriftedValue = 0;
                    break;
                }
                bool affinityReadable = (byte)exclusiveDriftedValue != 0;
                RecordCoreAffinity(pass.DesiredMask, observed, affinityReadable);
                if (coreAffinityVerified) exclusiveAuditRetry.Reset();
                unreadable = !affinityReadable;
                return !affinityReadable || !coreAffinityVerified;
            }
        }
        private bool ReadCoreAffinity(IntPtr handle, out ulong observed)
        {
#if PAVISE_SELFTEST
            if (CoreAffinityReadForTest != null)
            {
                ulong? value = CoreAffinityReadForTest(handle);
                observed = value.GetValueOrDefault();
                return value.HasValue && observed != 0;
            }
#endif
            return Native.TryQueryAffinity(handle, out observed);
        }
        private bool DeferExclusiveAuditFailure(BoostPass pass, string stage, int error)
        {
            coreAffinityVerified = false;
            bool retry = exclusiveAuditRetry.ShouldRetry(error, AutoCores.NowTicks);
            corePlacementEvidence = "pid=" + pass.RendererPid + " creation=" + pass.RendererCreation
                + Logger.Text(" 步骤=", " stage=") + stage + " win32=" + error + " target=0x" + pass.DesiredMask.ToString("X")
                + Logger.Text(" 尝试=", " attempt=") + exclusiveAuditRetry.Failures + "/3 action=" + (retry ? "retry" : "stop");
            string line = Logger.Format("游戏亲和性维护 {0}", "Game affinity maintenance {0}", corePlacementEvidence);
            if (!retry) Logger.Warn(line);
            else Logger.Info(line);
            return retry;
        }
        private void RecordCoreAffinity(ulong expected, ulong observed, bool readable)
        {
            coreAffinityObserved = (readable ? observed : 0);
            coreAffinityRead = readable;
            coreAffinityVerified = readable && ManualAffinityMatches(observed, expected);
        }
        internal static bool ManualAffinityMatches(ulong observed, ulong expected)
        {
            if (expected != 0)
            {
                return observed == expected;
            }
            return false;
        }
        private bool PlacementChangedOutside(IntPtr h, Snap original, out ulong observed, out bool unreadable)
        {
            observed = 0uL;
            unreadable = false;
            if (CpuTopology.MultiGroup)
            {
                return false;
            }
            ulong aff = ((original.Aff != 0) ? original.Aff : allMask);
            if (!Native.TryQueryAffinity(h, out observed))
            {
                unreadable = true;
                return false;
            }
            if (observed != aff)
            {
                return true;
            }
            if (coreManual != null)
            {
                return false;
            }
            uint[] cpuSets = Native.QueryCpuSets(h);
            if (cpuSets == null)
            {
                unreadable = true;
                return false;
            }
            return !CoreThreadPlacement.Same(cpuSets, original.CpuSets ?? new uint[0]);
        }
        private bool HoldExclusive(int pid, BoostPass pass, ulong observed)
        {
            switch (WriteBackExclusive(pid, pass, true))
            {
            case ExclusiveWriteBack.Busy:
            case ExclusiveWriteBack.Deferred:
                return false;
            case ExclusiveWriteBack.Failed:
                YieldExclusive(pid, observed);
                return false;
            default:
            {
                int exclusiveWriteBacksSnapshot = ++exclusiveWriteBacks;
                if (exclusiveWriteBacksSnapshot <= 3 || exclusiveWriteBacksSnapshot % 20 == 0)
                {
                    Logger.Info(() => Logger.Format("其他程序改动了游戏亲和性 读回 0x{0} 已改回 0x{1} 本局第 {2} 次", "Another program changed the game's affinity (read back 0x{0}); written back to 0x{1}, {2} times this session", observed.ToString("X"), pass.DesiredMask.ToString("X"), exclusiveWriteBacksSnapshot));
                }
                return true;
            }
            }
        }
        private ExclusiveWriteBack WriteBackExclusive(int pid, BoostPass pass, bool retryMaintenance = false)
        {
            if (stopping || pass == null || !pass.Exclusive || CpuTopology.MultiGroup || pass.DesiredMask == 0)
            {
                return ExclusiveWriteBack.Failed;
            }
            if (!Monitor.TryEnter(criticalProcessGate, 0))
            {
                return ExclusiveWriteBack.Busy;
            }
            try
            {
                lock (sync)
                {
                    HardPin value;
                    if (CorePending || placementGaveUp.Contains(pid) || !hardPins.TryGetValue(pid, out value)
                        || value.RestoreRequested || value.RestoreInFlight || value.Creation != pass.RendererCreation
                        || value.AppliedAffinity != pass.DesiredMask || HardPinHandleStateOf(value) != 0)
                    {
                        return ExclusiveWriteBack.Failed;
                    }
                    if (value.JobBound)
                    {
                        string jobReason;
                        bool verified = coreAffinityJobs.Verify(pid, value.Creation, pass.DesiredMask, out jobReason);
                        RecordCoreAffinity(pass.DesiredMask, verified ? pass.DesiredMask : 0, verified);
                        if (!verified) corePlacementEvidence = "pid=" + pid + " stage=job-audit reason=" + jobReason;
                        return verified ? ExclusiveWriteBack.Written : ExclusiveWriteBack.Failed;
                    }
                    ulong currentMask;
                    if (!Native.TryQueryAffinity(value.RestoreHandle, out currentMask)) return ExclusiveWriteBack.Failed;
                    if (currentMask == pass.DesiredMask)
                    {
                        RecordCoreAffinity(pass.DesiredMask, currentMask, true);
                        return ExclusiveWriteBack.Written;
                    }
                    string threadReason;
                    if (!GameThreadAffinityAdmission.CheckProcessOnly(value.RestoreHandle, pid, value.Creation, currentMask, out threadReason))
                    {
                        corePlacementEvidence = "pid=" + pid + " stage=thread-affinity-refused reason=" + threadReason;
                        return ExclusiveWriteBack.Failed;
                    }
                    bool setProcessAffinityMaskSucceeded = Native.SetProcessAffinityMask(value.RestoreHandle, (UIntPtr)pass.DesiredMask);
                    int writeError = setProcessAffinityMaskSucceeded ? 0 : Marshal.GetLastWin32Error();
                    ulong mask;
                    bool tryQueryAffinity = Native.TryQueryAffinity(value.RestoreHandle, out mask);
                    int readError = tryQueryAffinity ? 0 : Marshal.GetLastWin32Error();
                    RecordCoreAffinity(pass.DesiredMask, mask, tryQueryAffinity);
                    if (!setProcessAffinityMaskSucceeded || !tryQueryAffinity || mask != pass.DesiredMask)
                    {
                        if (!retryMaintenance) return ExclusiveWriteBack.Failed;
                        return DeferExclusiveAuditFailure(pass, !setProcessAffinityMaskSucceeded ? "audit-write" : (!tryQueryAffinity ? "audit-write-readback" : "audit-write-mismatch"), !setProcessAffinityMaskSucceeded ? writeError : readError)
                            ? ExclusiveWriteBack.Deferred : ExclusiveWriteBack.Failed;
                    }
                    exclusiveAuditRetry.Reset();
                    return ExclusiveWriteBack.Written;
                }
            }
            finally
            {
                Monitor.Exit(criticalProcessGate);
            }
        }
        private void YieldExclusive(int pid, ulong observed)
        {
            long numericValue = 0L;
            bool jobOwned = false;
            lock (sync)
            {
                HardPin pin;
                jobOwned = hardPins.TryGetValue(pid, out pin) && coreAffinityJobs.HasLease(pid, pin.Creation);
            }
            // 进程恢复必须在对应锁内 等待关键线程恢复之后进行
            if (jobOwned && !RestoreHardPin(pid))
            {
                BlockAutoCores("schedule.auto.pending");
                return;
            }
            lock (sync)
            {
                placementGaveUp.Add(pid);
                gamePlacement.Remove(pid);
                Snap value;
                if (gameBoost.TryGetValue(pid, out value))
                {
                    value.PlacementYielded = true;
                    gameBoost[pid] = value;
                    numericValue = value.Creation;
                }
            }
            if (numericValue > 0)
            {
                CrashGuard.YieldBoostPlacement(pid, numericValue);
            }
            ForgetHardPin(pid);
            coreAffinityVerified = false;
            if (coreManual != null)
            {
                corePlacementStopReason = "schedule.auto.external";
            }
            coreEngaged = false;
            AutoCoreGovernor autoCoreGovernor = coreGovernor;
            if (autoCoreGovernor != null)
            {
                autoCoreGovernor.Block("schedule.auto.external");
            }
            if (!StopCoreIsolation() && autoCoreGovernor != null)
            {
                autoCoreGovernor.Block("schedule.auto.pending");
            }
            Logger.Warn(() => string.Format(Lang.T("log.autocore.external"), observed.ToString("X")));
        }
        private bool PinExclusive(IntPtr h, int pid, BoostPass pass, Snap original)
        {
            pass.PlacementUntouched = false;
            if (!Monitor.TryEnter(criticalProcessGate, 0))
            {
                LogCorePlacement(pass, "placement-gate-busy", 0, h);
                pass.PlacementUntouched = true;
                return false;
            }
            try
            {
                if (!PrepareCriticalThreadProcessMaskMutation(pid, original.Creation))
                {
                    LogCorePlacement(pass, "thread-recovery", 0, h);
                    return false;
                }
                return PinExclusiveLocked(h, pid, pass, original);
            }
            finally
            {
                Monitor.Exit(criticalProcessGate);
            }
        }
        private bool PinExclusiveLocked(IntPtr h, int pid, BoostPass pass, Snap original)
        {
            if (CpuTopology.MultiGroup || original.Aff == 0 || pass.DesiredMask == 0 || (pass.DesiredMask & ~allMask) != 0 || (coreManual == null && (pass.DesiredMask & ~original.Aff) != 0))
            {
                LogCorePlacement(pass, "affinity-range", 0, h);
                return false;
            }
            string threadAdmissionReason;
            // 手动范围按进程身份和原始范围准入 不要求线程清点完整
            if (!GameThreadAffinityAdmission.CheckProcessOnly(h, pid, original.Creation, original.Aff, out threadAdmissionReason))
            {
                LogCorePlacement(pass, threadAdmissionReason, 0, h);
                return false;
            }
            NoteOverriddenThreadPlacement(pass, pid, original);
            IntPtr intPtr = DuplicateRestoreHandle(h);
            if (intPtr == IntPtr.Zero)
            {
                LogCorePlacement(pass, "restore-handle", Marshal.GetLastWin32Error(), h);
                return false;
            }
            bool retained = false;
            bool verified = false;
            try
            {
                ulong mask;
                lock (sync)
                {
                    if (stopping) return false;
                    if (!Native.TryQueryAffinity(h, out mask))
                    {
                        LogCorePlacement(pass, "read-original", Marshal.GetLastWin32Error(), h);
                        return false;
                    }
                    if (mask != original.Aff)
                    {
                        LogCorePlacement(pass, "original-changed", 0, h);
                        return false;
                    }
                    // 改变亲和性前 将恢复所有权从旧声明移交给 Job 回执
                    if (!CrashGuard.TrackBoostAffinity(pid, original.Creation, 0uL))
                    {
                        LogCorePlacement(pass, "journal", 0, h);
                        return false;
                    }
                    // Job 后端可能改变目标前 先保留句柄
                    if (!RememberHardPin(pid, original.Creation, original.Aff, pass.DesiredMask, intPtr)) return false;
                    hardPins[pid].JobRecoveryOnly = true;
                    retained = true;
                }
                string jobReason;
                coreAffinityJobs.ThreadRecoveryRoot = CriticalThreadStoreRoot;
                bool jobBound = coreAffinityJobs.Ensure(pid, original.Creation, pass.RendererName, original.Aff, pass.DesiredMask, out jobReason);
                lock (sync)
                {
                    HardPin pin;
                    if (hardPins.TryGetValue(pid, out pin) && pin.Creation == original.Creation)
                    {
                        pin.JobBound = jobBound;
                        if (pin.RestoreRequested || pin.RestoreInFlight) return false;
                    }
                }
                if (stopping || coreAffinityJobs.HasPending || (!jobBound && coreAffinityJobs.IsActive(pid, original.Creation)))
                {
                    LogCorePlacement(pass, "job-recovery", 0, h, jobReason);
                    return false;
                }
                if (!jobBound)
                {
                    // 游戏自定义线程放置被拒绝时 也禁止退回进程亲和性方案
                    if (GameThreadAffinityAdmission.IsRefusal(jobReason))
                    {
                        LogCorePlacement(pass, jobReason, 0, h);
                        return false;
                    }
                    ulong fallbackMask;
                    if (!Native.TryQueryAffinity(h, out fallbackMask)
                        || !GameThreadAffinityAdmission.CheckProcessOnly(h, pid, original.Creation, fallbackMask, out threadAdmissionReason))
                    {
                        LogCorePlacement(pass, threadAdmissionReason ?? GameThreadAffinityAdmission.RefusalPrefix + "process-mask-unreadable", 0, h);
                        return false;
                    }
                    Logger.Warn(Logger.Format("游戏亲和性 Job 保护不可用，进程编号={0} 原因={1}；使用进程亲和性维护", "Game affinity Job protection unavailable pid={0} reason={1}; using process-affinity maintenance", pid, jobReason));
                    // Job 结清后 先移交恢复所有权 再执行备用进程亲和性写入
                    lock (sync)
                    {
                        HardPin fallbackPin;
                        if (stopping || !hardPins.TryGetValue(pid, out fallbackPin) || fallbackPin.Creation != original.Creation
                            || fallbackPin.RestoreRequested || fallbackPin.RestoreInFlight
                            || !CrashGuard.TrackBoostAffinity(pid, original.Creation, pass.DesiredMask))
                        {
                            LogCorePlacement(pass, "fallback-journal", 0, h);
                            return false;
                        }
                        fallbackPin.JobRecoveryOnly = false;
                        if (fallbackMask != pass.DesiredMask && !Native.SetProcessAffinityMask(h, (UIntPtr)pass.DesiredMask))
                        {
                            LogCorePlacement(pass, "set-affinity", Marshal.GetLastWin32Error(), h);
                            return false;
                        }
                    }
                }
                exclusiveWriteBacks = 0;
                exclusiveAuditRetry.Reset();
                bool readable = Native.TryQueryAffinity(h, out mask);
                int readError = readable ? 0 : Marshal.GetLastWin32Error();
                verified = readable && mask == pass.DesiredMask;
                if (verified && jobBound) verified = coreAffinityJobs.Verify(pid, original.Creation, pass.DesiredMask, out jobReason);
                RecordCoreAffinity(pass.DesiredMask, mask, readable);
                coreAffinityVerified = verified;
                if (!verified) LogCorePlacement(pass, readable ? "readback-mismatch" : "readback", readError, h, jobBound ? jobReason : null);
                return verified;
            }
            finally
            {
                if (!retained) Native.CloseHandle(intPtr);
                else if (!verified) RestoreHardPin(pid);
            }
        }
        private bool EngageIsolation(int pid, BoostPass pass)
        {
            if (stopping || coreManual == null)
            {
                return false;
            }
            if (!coreManual.Isolation)
            {
                coreEngaged = true;
                return true;
            }
#if PAVISE_SELFTEST
            if (CoreEngageForTest != null)
            {
                lock (coreIsolationGate)
                {
                    if (coreEngaged && CoreIsolationClient.State == "schedule.isolation.active") return true;
                    bool isolatedForTest = CoreEngageForTest();
                    CoreIsolationClient.State = isolatedForTest ? "schedule.isolation.active" : "schedule.isolation.idle";
                    if (isolatedForTest)
                    {
                        coreEngaged = true;
                        Logger.Success(() => string.Format(Lang.T("log.autocore.engaged"), CpuTopology.DescribeMask((corePlan != null) ? corePlan.Exclusive : pass.DesiredMask)));
                        return true;
                    }
                }
                StopCoreIsolation();
                return false;
            }
#endif
            lock (coreIsolationGate)
            {
            if (coreEngaged && CoreIsolationClient.State == "schedule.isolation.active")
            {
                return true;
            }
            if (coreIsolation == null)
            {
                coreIsolation = new CoreIsolationClient();
            }
            if (coreIsolation.Ensure((corePlan != null) ? corePlan.Exclusive : pass.DesiredMask, pid, pass.RendererCreation, pass.DesiredMask, true))
            {
                coreEngaged = true;
                Logger.Success(() => string.Format(Lang.T("log.autocore.engaged"), CpuTopology.DescribeMask((corePlan != null) ? corePlan.Exclusive : pass.DesiredMask)));
                return true;
            }
            }
            StopCoreIsolation();
            return false;
        }
        private bool StopCoreIsolation()
        {
            coreAffinityVerified = false;
            bool result = StopCoreRefinement();
            ClearBackgroundSqueezes();
            coreEngaged = false;
            lock (coreIsolationGate)
            {
            bool isolationStopped = coreIsolation == null || coreIsolation.Stop();
            if (isolationStopped)
            {
                coreIsolation = null;
            }
            if (isolationStopped && !coreBackgroundPending)
            {
                return result;
            }
            return false;
            }
        }
        private bool PlacementMatches(IntPtr h, BoostPass pass, out bool unreadable, out ulong observed)
        {
            unreadable = false;
            observed = 0uL;
            if (h == IntPtr.Zero || pass == null)
            {
                return false;
            }
            if (!pass.Exclusive && pass.DesiredMask == allMask)
            {
                return true;
            }
            if (pass.DesiredMask == 0 || (pass.DesiredMask & ~allMask) != 0 || CpuTopology.MultiGroup || pass.RendererPid <= 0 || pass.RendererCreation <= 0)
            {
                return false;
            }
            if (!Native.TryQueryAffinity(h, out observed))
            {
                observed = 0uL;
                unreadable = true;
                return false;
            }
            return observed == pass.DesiredMask;
        }
        private static HardPinHandleState HardPinHandleStateOf(HardPin pin)
        {
            if (pin == null || pin.RestoreHandle == IntPtr.Zero)
            {
                return HardPinHandleState.Unknown;
            }
            uint processId = GetProcessId(pin.RestoreHandle);
            if (processId != 0 && processId != (uint)pin.Pid)
            {
                return HardPinHandleState.Mismatch;
            }
            if (!Native.StillActive(pin.RestoreHandle))
            {
                return HardPinHandleState.Gone;
            }
            long creation;
            long cpu;
            ulong io;
            if (!Native.QueryProcessSample(pin.RestoreHandle, out creation, out cpu, out io))
            {
                return HardPinHandleState.Unknown;
            }
            if (processId == 0 || creation != pin.Creation)
            {
                return HardPinHandleState.Mismatch;
            }
            return HardPinHandleState.Match;
        }
        private bool RememberHardPin(int pid, long creation, ulong originalAffinity, ulong appliedAffinity, IntPtr restoreHandle)
        {
            if (pid <= 0 || creation <= 0 || originalAffinity == 0 || restoreHandle == IntPtr.Zero)
            {
                return false;
            }
            lock (sync)
            {
                HardPin value;
                if (hardPins.TryGetValue(pid, out value))
                {
                    if (value.RestoreRequested || value.RestoreInFlight || (value.Creation != creation && coreAffinityJobs.HasLease(pid, value.Creation)))
                    {
                        RequestHardPinRestoreLocked(value);
                        return false;
                    }
                    if (value.Creation == creation && value.RestoreHandle != IntPtr.Zero)
                    {
                        Native.CloseHandle(restoreHandle);
                        return true;
                    }
                    hardPins.Remove(pid);
                    if (value.RestoreHandle != IntPtr.Zero)
                    {
                        Native.CloseHandle(value.RestoreHandle);
                    }
                }
                hardPins[pid] = new HardPin
                {
                    Pid = pid,
                    Creation = creation,
                    OriginalAffinity = originalAffinity,
                    AppliedAffinity = appliedAffinity,
                    RestoreHandle = restoreHandle
                };
                return true;
            }
        }
        private void ForgetHardPin(int pid)
        {
            bool restore = false;
            lock (sync)
            {
                HardPin value;
                if (hardPins.TryGetValue(pid, out value))
                {
                    if (value.RestoreInFlight || value.RestoreRequested || coreAffinityJobs.HasLease(pid, value.Creation))
                    {
                        RequestHardPinRestoreLocked(value);
                        restore = true;
                    }
                    else
                    {
                        hardPins.Remove(pid);
                        if (value.RestoreHandle != IntPtr.Zero) Native.CloseHandle(value.RestoreHandle);
                    }
                }
            }
            if (restore && !Monitor.IsEntered(sync)) RestoreHardPin(pid);
        }
        private void RunIndependentCorePlacement(BoostPass pass)
        {
            RunIndependentCorePlacementImpl(pass);
        }
        private void RunIndependentCorePlacementImpl(BoostPass pass)
        {
            if (coreRangeUnrestricted || coreManual == null || pass == null || !pass.Exclusive || CorePending || stopping)
            {
                return;
            }
            IntPtr intPtr = IntPtr.Zero;
            try
            {
                ulong observed;
                bool unreadable;
                if (ExclusiveDrifted(pass.RendererPid, pass, out observed, out unreadable))
                {
                    if (!unreadable)
                    {
                        corePlacementEvidence = "pid=" + pass.RendererPid + " creation=" + pass.RendererCreation + " stage=audit-mismatch actual=0x" + observed.ToString("X") + " target=0x" + pass.DesiredMask.ToString("X");
                    }
                    if (unreadable)
                    {
                        if (!exclusiveAuditDeferred) BlockAutoCores("schedule.auto.affinityread");
                    }
                    else
                    {
                        HoldExclusive(pass.RendererPid, pass, observed);
                    }
                }
                else
                {
                    if (coreEngaged)
                    {
                        return;
                    }
                    if (RendererForegroundPid() != pass.RendererPid)
                    {
                        if (coreGovernor != null)
                        {
                            ApplyAutoCoreStep(coreGovernor.Pause());
                        }
                        return;
                    }
                    if (PlacementRetryWaiting(pass.RendererPid, AutoCores.NowTicks))
                    {
                        return;
                    }
#if PAVISE_SELFTEST
                    if (CorePlacementOpenForTest != null) intPtr = CorePlacementOpenForTest(pass.RendererPid);
                    else
#endif
                    intPtr = Native.OpenAffinityProcess(pass.RendererPid);
                    int error = ((intPtr == IntPtr.Zero) ? Marshal.GetLastWin32Error() : 0);
                    if (intPtr == IntPtr.Zero)
                    {
                        LogCorePlacement(pass, "open", error, intPtr);
                        BlockAutoCores(PlacementFailureReason(pass));
                        return;
                    }
                    long currentCreation;
                    if (!VerifyRendererIdentity(intPtr, pass.RendererPid, pass, out currentCreation))
                    {
                        LogCorePlacement(pass, "identity", 0, intPtr);
                        BlockAutoCores("schedule.auto.identity");
                        return;
                    }
                    uint granted;
                    if (Native.TryQueryGrantedAccess(intPtr, out granted) && (granted & 0x200) == 0)
                    {
                        LogCorePlacement(pass, "access-grant", 0, intPtr, "required=PROCESS_SET_INFORMATION(0x200)");
                        BlockAutoCores(PlacementFailureReason(pass));
                        return;
                    }
                    bool needPlacement = true;
                    bool known;
                    lock (sync)
                    {
                        known = gameBoost.ContainsKey(pass.RendererPid);
                    }
                    HandlePidReuse(pass.RendererPid, currentCreation, ref known, ref needPlacement);
                    bool newlyTracked;
                    bool gpuOk;
                    if (!CaptureAndTrack(intPtr, pass.RendererPid, currentCreation, pass, known, out newlyTracked, out gpuOk, false))
                    {
                        LogCorePlacement(pass, "snapshot", 0, intPtr);
                        BlockAutoCores("schedule.auto.capture");
                        return;
                    }
                    string placementText;
                    bool placementVerified;
                    if (!ApplyPlacementStage(intPtr, pass.RendererPid, pass, true, newlyTracked, out placementText, out placementVerified))
                    {
                        BlockAutoCores("schedule.auto.capture");
                    }
                    if (placementVerified)
                    {
                        LogCorePlacement(pass, "verified", 0, intPtr);
                    }
                }
            }
            catch (Exception ex)
            {
                LogCorePlacement(pass, "exception", 0, intPtr, ex.GetType().Name);
                Logger.Info(Logger.Format("自动选核放置异常，进程编号={0} 类型={1}", "AutoCore placement exception pid={0} type={1}", pass.RendererPid, ex.GetType().Name));
                BlockAutoCores(PlacementFailureReason(pass));
            }
            finally
            {
                if (intPtr != IntPtr.Zero)
                {
                    Native.CloseHandle(intPtr);
                }
                pass.Exclusive = coreGovernor != null && coreGovernor.Exclusive && !CorePending;
                if (!pass.Exclusive)
                {
                    pass.DesiredMask = allMask;
                }
                PublishAutoCores(pass.RendererName);
            }
        }
        private int overriddenThreadNotePid;
        private long overriddenThreadNoteCreation;
        // 每个进程仅记录一次写前清点 不包含之后新增的线程分配
        private void NoteOverriddenThreadPlacement(BoostPass pass, int pid, Snap original)
        {
            if (overriddenThreadNotePid == pid && overriddenThreadNoteCreation == original.Creation)
            {
                return;
            }
            overriddenThreadNotePid = pid;
            overriddenThreadNoteCreation = original.Creation;
            int custom, unreadable;
            if (GameThreadAffinityAdmission.Survey(pid, original.Aff, out custom, out unreadable) && (custom > 0 || unreadable > 0))
            {
                // 绑定照常完成 这是提示 显式记为信息 免得文本里的无法读取被定成失败
                Logger.Info(string.Format(Lang.T("log.autocore.threadoverride"), pass.RendererName, custom, unreadable));
            }
        }
        internal const int PlacementAttemptLimit = 3;
        private readonly ProcessActionFailureBudget corePlacementTransientBudget = new ProcessActionFailureBudget();
        private int corePlacementRetryPid;
        private long corePlacementRetryTicks;
        // 锁占用和线程变动属于写前失败 每个进程身份最多尝试三次 第一次失败后隔 5 秒再试 第二次隔 15 秒 配置或会话切换不补次数
        private bool DeferTransientPlacement(BoostPass pass, long creation, long nowTicks)
        {
            if (pass == null || !pass.PlacementUntouched || creation <= 0)
            {
                return false;
            }
            int attempts = corePlacementTransientBudget.Failed(pass.RendererPid, creation, "", "placement-transient");
            if (attempts >= PlacementAttemptLimit)
            {
                return false;
            }
            int delaySeconds = attempts == 1 ? 5 : 15;
            lock (sync)
            {
                corePlacementRetryPid = pass.RendererPid;
                corePlacementRetryTicks = nowTicks + delaySeconds * TimeSpan.TicksPerSecond;
            }
            Logger.Info(() => string.Format(Lang.T("log.autocore.deferred"), attempts, PlacementAttemptLimit, pass.PlacementStage, delaySeconds));
            return true;
        }
        private bool PlacementRetryWaiting(int pid, long nowTicks)
        {
            lock (sync)
            {
                return corePlacementRetryPid == pid && nowTicks < corePlacementRetryTicks;
            }
        }
        private void LogCorePlacement(BoostPass pass, string stage, int error, IntPtr handle)
        {
            LogCorePlacement(pass, stage, error, handle, null);
        }
        private void LogCorePlacement(BoostPass pass, string stage, int error, IntPtr handle, string detail)
        {
            pass.PlacementStage = stage;
            pass.PlacementError = error;
            uint granted;
            string toStringOffset = (Native.TryQueryGrantedAccess(handle, out granted) ? ("0x" + granted.ToString("X")) : "unknown");
            ulong mask;
            string toStringOffset2 = ((handle != IntPtr.Zero && Native.TryQueryAffinity(handle, out mask)) ? ("0x" + mask.ToString("X")) : "unknown");
            ulong numericValue = 0uL;
            lock (sync)
            {
                Snap value;
                if (gameBoost.TryGetValue(pass.RendererPid, out value))
                {
                    numericValue = value.Aff;
                }
            }
            corePlacementEvidence = "pid=" + pass.RendererPid + " creation=" + pass.RendererCreation + Logger.Text(" 步骤=", " stage=") + stage + " win32=" + error + " granted=" + toStringOffset + " original=0x" + numericValue.ToString("X") + " actual=" + toStringOffset2 + " target=0x" + pass.DesiredMask.ToString("X") + " cachedBoostRestriction=" + pass.WriteDenied
                + (string.IsNullOrEmpty(detail) ? "" : " detail=" + detail)
                + (stage == "verified" ? "" : Logger.Text(" 说明=", " note=") + Lang.T(CorePlacementFailureReason(stage, error)))
                + (stage != "verified" && error == 0 ? Logger.Text("；win32=0 表示此步骤未记录原生错误码，不代表成功", "; win32=0 means this stage recorded no native error code; it does not mean success") : "");
        }
        private static string PlacementFailureReason(BoostPass pass)
        {
            return CorePlacementFailureReason(pass.PlacementStage, pass.PlacementError);
        }
        // 分类只解释已得到的证据 不把访问失败推断成反作弊拦截 也不改变准入或恢复决策
        internal static string CorePlacementFailureReason(string stage, int error)
        {
            string reason = stage ?? "";
            const string prefix = GameThreadAffinityAdmission.RefusalPrefix;
            if (reason.StartsWith(prefix, StringComparison.Ordinal))
            {
                string code = reason.Substring(prefix.Length).Split(':')[0];
                switch (code)
                {
                case "custom-mask": return "schedule.auto.threadmask";
                case "custom-cpu-sets": return "schedule.auto.threadcpusets";
                case "thread-set-unstable": return "schedule.auto.threadunstable";
                case "thread-access": return "schedule.auto.threadaccess";
                case "group-unsupported": return "schedule.auto.unsupported";
                case "process-unconfirmed":
                case "process-changed": return "schedule.auto.identity";
                case "process-mask-unreadable": return "schedule.auto.affinityread";
                default: return "schedule.auto.threadunconfirmed";
                }
            }
            if ((reason == "open" || reason == "access" || reason == "set-affinity") && error == 5)
                return "schedule.auto.accessdenied";
            switch (reason)
            {
            case "access-grant": return "schedule.auto.processrights";
            case "open":
            case "access": return "schedule.auto.placementunavailable";
            case "placement-gate-busy": return "schedule.auto.placementbusy";
            case "thread-recovery":
            case "job-recovery": return "schedule.auto.placementrecovery";
            case "original-changed": return "schedule.auto.originalchanged";
            case "readback-mismatch": return "schedule.auto.placementmismatch";
            case "exception": return "schedule.auto.placementexception";
            case "identity": return "schedule.auto.identity";
            case "fallback-journal":
            case "snapshot": return "schedule.auto.capture";
            }
            switch (stage)
            {
            case "affinity-range":
                return "schedule.auto.affinityrange";
            case "journal":
                return "schedule.auto.capture";
            case "restore-handle":
                return "schedule.auto.restorehandle";
            case "read-original":
            case "read-placement":
            case "readback":
                return "schedule.auto.affinityread";
            case "set-affinity":
                return "schedule.auto.affinitywrite";
            default:
                return "schedule.auto.placement";
            }
        }
        private bool ApplyPlacementStage(IntPtr h, int pid, BoostPass pass, bool needPlacement, bool newlyTracked, out string placementText, out bool placementVerified)
        {
            placementText = "";
            placementVerified = false;
            bool unreadable = false;
            ulong observed = 0uL;
            if (!needPlacement)
            {
                placementVerified = PlacementMatches(h, pass, out unreadable, out observed);
                if (pass.Exclusive && !placementVerified && !unreadable)
                {
                    bool canReassert;
                    lock (sync)
                    {
                        canReassert = !placementGaveUp.Contains(pid) && gameBoost.ContainsKey(pid);
                    }
                    if (canReassert)
                    {
                        placementVerified = HoldExclusive(pid, pass, observed);
                    }
                }
                return true;
            }
            if (pass.Exclusive && RendererForegroundPid() != pid)
            {
                if (coreGovernor != null)
                {
                    ApplyAutoCoreStep(coreGovernor.Pause());
                }
                PublishAutoCores(pass.RendererName);
                return true;
            }
            Snap value;
            lock (sync)
            {
                if (!gameBoost.TryGetValue(pid, out value))
                {
                    return false;
                }
            }
            if (pass.Exclusive)
            {
                bool unreadable2;
                bool placementChangedOutsideSucceeded = PlacementChangedOutside(h, value, out observed, out unreadable2);
                if (unreadable2)
                {
                    LogCorePlacement(pass, "read-placement", 0, h);
                    BlockAutoCores("schedule.auto.affinityread");
                    return true;
                }
                if (placementChangedOutsideSucceeded)
                {
                    YieldExclusive(pid, observed);
                    return true;
                }
            }
            bool mayApplyPlacement = true;
            if (pass.Exclusive)
            {
                bool affinitySet = mayApplyPlacement && PinExclusive(h, pid, pass, value);
                if (!affinitySet && DeferTransientPlacement(pass, value.Creation, AutoCores.NowTicks))
                {
                    return true;
                }
                if (!affinitySet && pass.PlacementStage == "set-affinity" && pass.PlacementError == 5)
                {
                    if (!Native.TryQueryAffinity(h, out observed) || observed != value.Aff)
                    {
                        BlockAutoCores("schedule.auto.affinityread");
                    }
                    else if (!CrashGuard.TrackBoostAffinity(pid, value.Creation, 0uL))
                    {
                        BlockAutoCores("schedule.auto.capture");
                    }
                    else
                    {
                        BlockAutoCores(PlacementFailureReason(pass));
                    }
                    return true;
                }
                placementVerified = affinitySet && PlacementMatches(h, pass, out unreadable, out observed);
                string failureReason = ((!placementVerified) ? PlacementFailureReason(pass) : ((!EngageIsolation(pid, pass)) ? "schedule.auto.failed" : null));
                if (failureReason != null)
                {
                    placementVerified = false;
                    BlockAutoCores(failureReason);
                    if (coreGovernor == null)
                    {
                        ReleaseExclusive();
                    }
                    return true;
                }
                placementVerified = PlacementMatches(h, pass, out unreadable, out observed);
                RecordCoreAffinity(pass.DesiredMask, observed, !unreadable);
                if (!placementVerified && !unreadable && WriteBackExclusive(pid, pass) == ExclusiveWriteBack.Written)
                {
                    placementVerified = true;
                }
                if (!placementVerified)
                {
                    if (unreadable)
                    {
                        BlockAutoCores("schedule.auto.affinityread");
                    }
                    else
                    {
                        YieldExclusive(pid, observed);
                    }
                    return true;
                }
                placementText = Lang.T("t.gamemodeboost.18") + CpuTopology.CountSetBits(pass.DesiredMask) + Lang.T("t.gamemodeboost.16");
            }
            else
            {
                placementText = Lang.T("t.gamemodeboost.17");
                placementVerified = PlacementMatches(h, pass, out unreadable, out observed);
                if (!placementVerified)
                {
                    mayApplyPlacement = false;
                }
            }
            int failureCount = 0;
            bool gaveUpNow = false;
            bool firstFailure = false;
            lock (sync)
            {
                if (mayApplyPlacement)
                {
                    gamePlacement[pid] = pass.DesiredMask;
                    placementFail.Remove(pid);
                    placementGaveUp.Remove(pid);
                }
                else
                {
                    gamePlacement.Remove(pid);
                    placementFail.TryGetValue(pid, out failureCount);
                    failureCount++;
                    if (failureCount >= 3)
                    {
                        placementFail.Remove(pid);
                        gaveUpNow = placementGaveUp.Add(pid);
                    }
                    else
                    {
                        placementFail[pid] = failureCount;
                        firstFailure = failureCount == 1;
                    }
                }
            }
            if (gaveUpNow || (!mayApplyPlacement && firstFailure))
            {
                if (gaveUpNow) Logger.Error(() => PlacementFailureLine(pass.RendererName, pid, unreadable, true));
                else Logger.Info(() => PlacementFailureLine(pass.RendererName, pid, unreadable, false));
            }
            if (!newlyTracked && mayApplyPlacement)
            {
                var placementLine = placementText;
                Logger.Info(() => Logger.Format("{0}{1} 进程编号 {2}{3}", "{0}{1} pid {2}{3}", Lang.T("log.gamemodeboost.19"), pass.RendererName, pid, placementLine));
            }
            if (pass.Exclusive && placementVerified && mayApplyPlacement)
            {
                Logger.Info(Logger.Format("游戏落核已核验，进程编号={0} 创建时间={1} 掩码=0x{2} 来源={3} 名称={4}", "GAME placement verified pid={0} birth={1} mask=0x{2} source={3} name={4}", pid, pass.RendererCreation, pass.DesiredMask.ToString("X"), (coreManual != null ? "manual" : "auto"), pass.RendererName));
            }
            return true;
        }

    }
}
