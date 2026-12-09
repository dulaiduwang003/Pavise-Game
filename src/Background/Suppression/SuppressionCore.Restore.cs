using System;
using System.Collections.Generic;

namespace PaviseApp
{
    internal sealed partial class SuppressionCore
    {

        private bool RestoreEntryValues(IntPtr handle, Entry entry)
        {
            if (RestoreBudgetBlocked(entry, "restore-values", false)) return false;
            bool restored = RestoreEntryValuesCore(handle, entry);
            RecordFailureBudget(entry, "restore-values", restored, 0);
            return restored;
        }

        private bool RestoreEntryValuesCore(IntPtr handle, Entry entry)
        {
            try
            {
                if (EntryIdentity(handle, entry) != 0)
                {
                    return false;
                }
                if (entry.ResourceJobOnlyIo) return ReleaseResourceJob(entry, entry.AccountingPid);
                // 资源 Job 锁住的 Idle 要先解开 优先级才写得回去 反作弊按它自己的逐字段回执恢复
                InheritedPriorities inherited = ReadInheritedPriorities(handle, entry);
                if (!RestoreBackgroundPlacement(handle, entry)) return false;
                if (!ReleaseJobBeforeProcessRestore(handle, entry, entry.AccountingPid, inherited)) return false;
                if (HasAntiCheatResources(entry)) return RestoreRecordedAntiCheatResources(handle, entry);
                if (!RestoreOrdinaryEntryValues(handle, entry)) return false;
                RestoreInheritedDescendants(entry.AccountingPid, entry, inherited);
                return true;
            }
            catch (Exception ex)
            {
                LastApplyError = ex.Message;
                return false;
            }
        }

        private static void StopEntry(Entry entry, bool restored, bool gone = false)
        {
            if (gone) ObserveBackgroundAccountingExit(entry);
            entry.GaveUp = true;
            entry.GaveUpRestored = restored;
            entry.SetApplied(false);
            entry.NextReconcileTicks = long.MaxValue;
        }

        public static bool RestoreValues(IntPtr h, uint pri, ulong aff, int io, int pg, ulong allMask)
        {
            return RestoreValues(h, pri, aff, io, pg, allMask, new uint[0]);
        }

        public static bool RestoreValues(IntPtr h, uint pri, ulong aff, int io, int pg, ulong allMask, uint[] cpuSets)
        {
            return RestoreValues(h, pri, aff, io, pg, allMask, cpuSets, -1, -1);
        }

        public static bool RestoreValues(IntPtr h, uint pri, ulong aff, int io, int pg, ulong allMask, uint[] cpuSets, int qosControl, int qosState)
        {
            return RestoreValues(h, pri, aff, io, pg, allMask, cpuSets, qosControl, qosState, -1);
        }

        public static bool RestoreValues(IntPtr h, uint pri, ulong aff, int io, int pg, ulong allMask, uint[] cpuSets, int qosControl, int qosState, int gpu)
        {
            return RestoreValues(h, pri, aff, io, pg, allMask, cpuSets, qosControl, qosState, gpu, -1);
        }

        public static bool RestoreValues(IntPtr h, uint pri, ulong aff, int io, int pg, ulong allMask, uint[] cpuSets, int qosControl, int qosState, int gpu, int boost)
        {
            return RestoreValues(h, pri, aff, io, pg, allMask, cpuSets, qosControl, qosState, gpu, boost, true);
        }

        public static bool RestoreValues(IntPtr h, uint pri, ulong aff, int io, int pg, ulong allMask, uint[] cpuSets, int qosControl, int qosState, int gpu, int boost, bool restorePlacement)
        {
            return RestoreValues(h, pri, aff, io, pg, allMask, cpuSets, qosControl, qosState, gpu, boost, restorePlacement, true);
        }

        internal static bool RestoreValues(IntPtr h, uint pri, ulong aff, int io, int pg, ulong allMask, uint[] cpuSets, int qosControl, int qosState, int gpu, int boost, bool restorePlacement, bool restorePriority)
        {
            return RestoreValues(h, pri, aff, io, pg, allMask, cpuSets, qosControl, qosState, gpu, boost, restorePlacement, restorePriority, true);
        }

        internal static bool RestoreValues(IntPtr h, uint pri, ulong aff, int io, int pg, ulong allMask, uint[] cpuSets, int qosControl, int qosState, int gpu, int boost, bool restorePlacement, bool restorePriority, bool restorePage, bool restorePower = true, bool restoreIo = true)
        {
            bool placementRestored = !restorePlacement || Native.RestoreCpuSetsVerified(h, cpuSets);
            uint priSnapshot = ((pri == 0 || pri == uint.MaxValue) ? 32u : pri);
            if (restorePriority) placementRestored &= Native.SetPriorityClass(h, priSnapshot);
            ulong affSnapshot = ((aff != 0) ? aff : allMask);
            if (restorePlacement && !CpuTopology.MultiGroup && Native.QueryAffinity(h) != affSnapshot)
            {
                placementRestored &= Native.SetProcessAffinityMask(h, (UIntPtr)affSnapshot);
            }
            int ioSnapshot = ((io >= 0) ? io : 2);
            if (restoreIo) placementRestored &= Native.TrySetIoPriority(h, ioSnapshot);
            int pgSnapshot = ((pg >= 0) ? pg : 5);
            if (restorePage)
            {
                placementRestored &= Native.TrySetPagePriority(h, pgSnapshot);
            }
            if (restorePower && Native.PowerThrottlingSupported)
            {
                placementRestored &= Native.RestorePowerThrottling(h, qosControl, qosState);
            }
            if (boost >= 0)
            {
                if (Native.QueryBoostDisabled(h) != boost)
                {
                    placementRestored &= Native.TrySetBoostDisabled(h, boost == 1);
                }
                placementRestored &= Native.QueryBoostDisabled(h) == boost;
            }
            if (restorePriority) placementRestored &= Native.GetPriorityClass(h) == priSnapshot;
            if (restoreIo) placementRestored &= Native.QueryIoPriority(h) == ioSnapshot;
            if (restorePage) placementRestored &= Native.QueryPagePriority(h) == pgSnapshot;
            if (restorePlacement && !CpuTopology.MultiGroup)
            {
                placementRestored &= Native.QueryAffinity(h) == affSnapshot;
            }
            // 旧调用只有原值 不能据此推定当前不同值的所有者 未知读数也不能算恢复完成
            if (gpu >= 0) placementRestored &= GpuPriorityLease.Legacy(gpu).Restore(h, () => 0, () => true);
            return placementRestored;
        }

        private bool SaveGpuJournal()
        {
            lock (sync) return SaveBackgroundResourceCleanup();
        }

        private bool RestoreOrdinaryEntryValues(IntPtr handle, Entry entry)
        {
            return RestoreOrdinaryEntryValues(handle, entry, allMask, SaveGpuJournal,
                restored => RearmRestoredOrdinaryFields(entry, restored));
        }

        private bool ReleaseJobBeforeProcessRestore(IntPtr handle, Entry entry, int pid, InheritedPriorities inherited)
        {
            if (!entry.ResourceJobRestoringProcess && ReleaseResourceJob(entry, pid)) return true;
            if (entry.ResourceJobRestoringProcess)
            {
                FinishResourceJobProcessRestore(handle, entry, SaveGpuJournal, delegate
                {
                    RestoreInheritedDescendants(pid, entry, inherited);
                }, restored => RearmRestoredOrdinaryFields(entry, restored));
            }
            return false;
        }

        private static bool FinishResourceJobProcessRestore(IntPtr handle, Entry entry, Func<bool> checkpoint, Action descendants,
            Action<OrdinaryFields> fieldsRestored = null)
        {
            if (HasAntiCheatResources(entry) || !checkpoint() || !RestoreBackgroundPlacement(handle, entry)) return false;
            if (entry.OrdinaryValues)
            {
                if (descendants != null) descendants();
                if (!RestoreOrdinaryEntryValues(handle, entry, CpuTopology.AllMask, checkpoint, fieldsRestored)) return false;
                entry.ResourceJobRestoringProcess = false;
                entry.ResourceJobOnlyIo = true;
                return checkpoint();
            }
            // 卸下优先级锁后旧磁盘限额可能仍在 只归还留在本方压制值上的字段
            // 中途退出后从这个阶段重入 用户后来设置的值继续保留
            uint priority = Native.GetPriorityClass(handle);
            if (priority == 0) return false;
            if (priority == IdlePriorityClass && entry.OrigPri != priority
                && (!Native.SetPriorityClass(handle, entry.OrigPri) || Native.GetPriorityClass(handle) != entry.OrigPri)) return false;
            int io = Native.QueryIoPriority(handle), page = Native.QueryPagePriority(handle);
            if (io < 0 || page < 0) return false;
            if (io == 0 && entry.OrigIo >= 0 && entry.OrigIo != io
                && (!Native.TrySetIoPriority(handle, entry.OrigIo) || Native.QueryIoPriority(handle) != entry.OrigIo)) return false;
            if (page == 1 && entry.OrigPg >= 0 && entry.OrigPg != page
                && (!Native.TrySetPagePriority(handle, entry.OrigPg) || Native.QueryPagePriority(handle) != entry.OrigPg)) return false;
            // QoS 读回可能滞后 先用本次记下的受压值归还子孙的继承字段
            if (descendants != null) descendants();
            if (entry.OrigBoost == 0)
            {
                int disabled = Native.QueryBoostDisabled(handle);
                if (disabled < 0 || (disabled == 1 && (!Native.TrySetBoostDisabled(handle, false) || Native.QueryBoostDisabled(handle) != 0))) return false;
            }
            if (Native.PowerThrottlingSupported && entry.OrigQoSControl >= 0 && entry.OrigQoSState >= 0)
            {
                int control, state;
                if (!Native.TryQueryPowerThrottling(handle, out control, out state)) return false;
                if (control == state && (control == 1 || control == 5) && (control != entry.OrigQoSControl || state != entry.OrigQoSState)
                    && (!Native.RestorePowerThrottling(handle, entry.OrigQoSControl, entry.OrigQoSState)
                        || !Native.TryQueryPowerThrottling(handle, out control, out state)
                        || control != entry.OrigQoSControl || state != entry.OrigQoSState)) return false;
            }
            if (!entry.GpuLease.Restore(handle, () => Native.QueryProcessIdentityState(handle, entry.Creation), checkpoint)) return false;
            entry.ResourceJobRestoringProcess = false;
            entry.ResourceJobOnlyIo = true;
            return checkpoint();
        }

        private static bool RestoreOrdinaryEntryValues(IntPtr handle, Entry entry, ulong mask, Func<bool> checkpoint,
            Action<OrdinaryFields> fieldsRestored = null)
        {
            if (entry.SoftCpuSets != null && !entry.SoftCpuSetsYielded)
            {
                uint[] currentSets = Native.QueryCpuSets(handle);
                if (currentSets == null)
                {
                    return false;
                }
                if (!Native.CpuSetsMatch(handle, entry.OrigCpuSets ?? new uint[0]) && !SameCpuSets(currentSets, entry.SoftCpuSets))
                {
                    entry.SoftCpuSetsYielded = true;
                    entry.SoftCpuSets = null;
                }
            }
            bool restored = RestoreValues(handle, entry.OrigPri, entry.OrigAff, entry.OrigIo, entry.OrigPg, mask,
                entry.OrigCpuSets, entry.OrigQoSControl, entry.OrigQoSState, -1, entry.OrigBoost, RestorePlacement(entry),
                !entry.OrdinaryValues, true, !entry.OrdinaryValues);
            if (entry.OrdinaryValues)
            {
                OrdinaryFields fields = OrdinaryFields.None;
                restored &= RestoreOrdinaryPriority(handle, entry, ref fields);
                restored &= RestoreOrdinaryPower(handle, entry, ref fields);
                if (fields != OrdinaryFields.None && fieldsRestored != null) fieldsRestored(fields);
            }
            bool gpuRestored = entry.GpuLease.Restore(handle, () => Native.QueryProcessIdentityState(handle, entry.Creation), checkpoint);
            if (restored)
            {
                entry.SoftCpuSets = null;
                entry.SoftCpuSetsYielded = false;
            }
            if (restored && gpuRestored && entry.OrdinaryValues)
            {
                entry.OrdinaryPriorityOwned = false;
                entry.OrdinaryTimerOwned = false;
                entry.OrdinaryOwnershipJournalPending = false;
            }
            return restored && gpuRestored;
        }

        private uint RestorablePressedPriority(IntPtr handle, Entry entry)
        {
            return !entry.OrdinaryValues || entry.OrdinaryPriorityOwned || FocusPriorityStillOwned(entry)
                ? Native.GetPriorityClass(handle) : 0u;
        }

        private static bool RestoreOrdinaryPriority(IntPtr handle, Entry entry, ref OrdinaryFields restored)
        {
            if (!entry.OrdinaryPriorityOwned || entry.OrigPri == 0 || entry.OrigPri == IdlePriorityClass) return true;
            uint current = Native.GetPriorityClass(handle);
            if (current == 0) return false;
            if (current == IdlePriorityClass)
            {
                if (!Native.SetPriorityClass(handle, entry.OrigPri) || Native.GetPriorityClass(handle) != entry.OrigPri) return false;
                restored |= OrdinaryFields.Priority;
            }
            entry.OrdinaryPriorityOwned = false;
            return true;
        }

        private static bool RestoreOrdinaryPower(IntPtr handle, Entry entry, ref OrdinaryFields restored)
        {
            if (!Native.PowerThrottlingSupported) return true;
            int control, state;
            if (!Native.TryQueryPowerThrottling(handle, out control, out state)) return false;
            int mask = BackgroundEcoMatches(control, state) ? 1 : 0;
            bool timerStillOwned = entry.OrdinaryTimerOwned && (control & 4) != 0 && (state & 4) != 0;
            if (timerStillOwned) mask |= 4;
            else entry.OrdinaryTimerOwned = false;
            int desiredControl = (control & ~mask) | (Math.Max(0, entry.OrigQoSControl) & mask);
            int desiredState = (state & ~mask) | (Math.Max(0, entry.OrigQoSState) & mask);
            if (control != desiredControl || state != desiredState)
            {
                if (!Native.RestorePowerThrottling(handle, desiredControl, desiredState)
                    || !ConfirmEcoState(() => Native.TryQueryPowerThrottling(handle, out control, out state)
                        && (control & mask) == (desiredControl & mask) && (state & mask) == (desiredState & mask),
                        () => System.Threading.Thread.Sleep(1))) return false;
                if (timerStillOwned && ((desiredControl & 4) == 0 || (desiredState & 4) == 0))
                    restored |= OrdinaryFields.Timer;
            }
            entry.OrdinaryTimerOwned = false;
            return true;
        }

        private RestoreResult RestoreOne(int pid, Entry e)
        {
            if (!e.ResourceJobOnlyIo && !ReleaseBackgroundJob(e)) return RestoreResult.Protected;
            IntPtr restoreHandle = Native.OpenProcess(12800, false, pid);
            if (restoreHandle == IntPtr.Zero)
            {
                IntPtr queryHandle = Native.OpenProcess(4096, false, pid);
                if (queryHandle == IntPtr.Zero)
                {
                    if (!Native.LastOpenProcessFailureWasNoSuchProcess())
                    {
                        return RestoreResult.Protected;
                    }
                    return RestoreResult.Gone;
                }
                try
                {
                    if (!Native.StillActive(queryHandle))
                    {
                        return RestoreResult.Gone;
                    }
                    string observedName = Native.ImageName(queryHandle);
                    if (observedName != null && !SameName(observedName, e.Name))
                    {
                        return RestoreResult.Gone;
                    }
                    long creation;
                    long cpu;
                    ulong io;
                    if (e.Creation > 0 && Native.QueryProcessSample(queryHandle, out creation, out cpu, out io) && creation != e.Creation)
                    {
                        return RestoreResult.Gone;
                    }
                    return RestoreResult.Protected;
                }
                finally
                {
                    Native.CloseHandle(queryHandle);
                }
            }
            try
            {
                if (!Native.StillActive(restoreHandle))
                {
                    return RestoreResult.Gone;
                }
                if (e.Creation <= 0)
                {
                    return RestoreResult.Protected;
                }
                if (e.Name != null)
                {
                    string currentName = Native.ImageName(restoreHandle);
                    if (currentName == null)
                    {
                        return RestoreResult.Protected;
                    }
                    if (!SameName(currentName, e.Name))
                    {
                        return RestoreResult.Gone;
                    }
                }
                if (e.Creation > 0)
                {
                    long creation2;
                    long cpu2;
                    ulong io2;
                    if (!Native.QueryProcessSample(restoreHandle, out creation2, out cpu2, out io2))
                    {
                        return RestoreResult.Protected;
                    }
                    if (creation2 != e.Creation)
                    {
                        return RestoreResult.Gone;
                    }
                }
                if (e.ResourceJobOnlyIo)
                    return ReleaseResourceJob(e, pid) ? RestoreResult.Restored : RestoreResult.Protected;
                // 资源 Job 锁住的 Idle 要先解开 优先级才写得回去 写回前记下被压的值 用来认出继承了它的子孙
                InheritedPriorities inherited = ReadInheritedPriorities(restoreHandle, e);
                if (RestoreBackgroundPlacement(restoreHandle, e) && ReleaseJobBeforeProcessRestore(restoreHandle, e, pid, inherited) && (HasAntiCheatResources(e) ? RestoreRecordedAntiCheatResources(restoreHandle, e)
                    : RestoreOrdinaryEntryValues(restoreHandle, e)))
                {
                    RestoreInheritedDescendants(pid, e, inherited);
                    return RestoreResult.Restored;
                }
                return (!Native.StillActive(restoreHandle)) ? RestoreResult.Gone : RestoreResult.Protected;
            }
            finally
            {
                Native.CloseHandle(restoreHandle);
            }
        }

        private static bool SameProcess(IntPtr h, Entry e)
        {
            if (e.Creation <= 0)
            {
                return false;
            }
            if (e.Name != null)
            {
                string processName = Native.ImageName(h);
                if (processName == null || !SameName(processName, e.Name))
                {
                    return false;
                }
            }
            if (e.Creation > 0)
            {
                long creation;
                long cpu;
                ulong io;
                if (!Native.QueryProcessSample(h, out creation, out cpu, out io))
                {
                    return false;
                }
                if (creation != e.Creation)
                {
                    return false;
                }
            }
            return true;
        }

        private static bool SameName(string a, string b)
        {
            return string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        }

        internal static bool FullyBlockedDetail(string detail)
        {
            if (detail != null && detail.Contains("priority-write") && detail.Contains("io-write"))
            {
                return detail.Contains("page-write");
            }
            return false;
        }

        internal static bool SnapshotMatchesCurrent(IntPtr h, uint pri, ulong aff, int io, int pg, uint[] cpuSets, int qosControl, int qosState, int gpu, int boost)
        {
            return SnapshotMatchesCurrent(h, pri, aff, io, pg, cpuSets, qosControl, qosState, gpu, boost, true);
        }

        private static bool SnapshotMatchesCurrent(IntPtr h, uint pri, ulong aff, int io, int pg, uint[] cpuSets, int qosControl, int qosState, int gpu, int boost, bool placement)
        {
            if (!SnapshotMatchesCurrent(h, pri, aff, io, pg, cpuSets, qosControl, qosState, gpu, placement))
            {
                return false;
            }
            if (boost >= 0)
            {
                int boostDisabled = Native.QueryBoostDisabled(h);
                if (boostDisabled != boost)
                {
                    return false;
                }
            }
            return true;
        }

        internal static bool SnapshotMatchesCurrent(IntPtr h, uint pri, ulong aff, int io, int pg, uint[] cpuSets, int qosControl, int qosState, int gpu)
        {
            return SnapshotMatchesCurrent(h, pri, aff, io, pg, cpuSets, qosControl, qosState, gpu, true);
        }

        private static bool SnapshotMatchesCurrent(IntPtr h, uint pri, ulong aff, int io, int pg, uint[] cpuSets, int qosControl, int qosState, int gpu, bool placement)
        {
            if (pri == 0 || pri == uint.MaxValue || io < 0 || pg < 0)
            {
                return false;
            }
            if (Native.GetPriorityClass(h) != pri)
            {
                return false;
            }
            if (Native.QueryIoPriority(h) != io)
            {
                return false;
            }
            if (Native.QueryPagePriority(h) != pg)
            {
                return false;
            }
            if (placement && !CpuTopology.MultiGroup && Native.QueryAffinity(h) != aff)
            {
                return false;
            }
            if (placement && !Native.CpuSetsMatch(h, cpuSets ?? new uint[0]))
            {
                return false;
            }
            int controlMask;
            int stateMask;
            if (qosControl >= 0 && Native.PowerThrottlingSupported && (!Native.TryQueryPowerThrottling(h, out controlMask, out stateMask) || controlMask != qosControl || stateMask != qosState))
            {
                return false;
            }
            int cls;
            if (gpu >= 0 && (Native.D3DKMTGetProcessSchedulingPriorityClass(h, out cls) != 0 || cls != gpu))
            {
                return false;
            }
            return true;
        }

        private bool TryNeutralizeUnwritableLocked(IntPtr h, int pid, Entry e)
        {
            if (HasAntiCheatResources(e) && AntiCheatThrottled(e)) return false;
            if (e == null || e.OrigPri == uint.MaxValue)
            {
                return false;
            }
            if (!FullyBlockedDetail(LastApplyError))
            {
                return false;
            }
            if (Native.PowerThrottlingSupported)
            {
                Native.RestorePowerThrottling(h, e.OrigQoSControl, e.OrigQoSState);
            }
            if (e.OrigBoost == 0)
            {
                Native.TrySetBoostDisabled(h, false);
            }
            if (!e.GpuLease.Restore(h, () => EntryIdentity(h, e), () => SaveGpuJournal())) return false;
            if (!EntrySnapshotMatches(h, e))
            {
                return false;
            }
            CompleteBackgroundRestoration(e.BackgroundRecoveryTicket, RestoreResult.Restored);
            e.SetOriginalPriority(uint.MaxValue);
            e.SetApplied(false);
            e.NextRetryTicks = 0L;
            PersistJournalLocked();
            bool markSucceeded = SelfProtectedRoster.Mark(e.Name);
            if (markSucceeded || ShouldLogProtected(e.Name + "-unwritable"))
            {
                Logger.Info(() => Logger.Format("{0}{1} 进程编号 {2}{3}{4}", "{0}{1} pid {2}{3}{4}", Lang.T("log.suppressioncoreapply.1"), e.Name, pid, Lang.T("log.suppressioncoreapply.2"), (markSucceeded ? Lang.T("log.suppressioncoreapply.3") : "")));
            }
            return true;
        }

        private bool TryRestore(int pid, Entry e, bool respectBackoff)
        {
            RestoreResult result;
            return TryRestore(pid, e, respectBackoff, out result);
        }

        private bool TryRestore(int pid, Entry e, out RestoreResult result)
        {
            return TryRestore(pid, e, false, out result);
        }

        private bool TryRestore(int pid, Entry e, bool respectBackoff, out RestoreResult result)
        {
            result = RestoreResult.Protected;
            BackgroundRecoveryLedger.Ticket recoveryTicket;
            lock (sync)
            {
                Entry currentEntry;
                if (RestoreBudgetBlocked(e, "restore", false)) return false;
                if (!map.TryGetValue(pid, out currentEntry) || !object.ReferenceEquals(currentEntry, e) || e.Reasons != 0 || e.RestoreInFlight)
                {
                    RecoveryAttemptTrace.DeferredFor(TimeSpan.FromSeconds(1));
                    return false;
                }
                if (respectBackoff && DateTime.UtcNow.Ticks < e.NextRetryTicks)
                {
                    RecoveryAttemptTrace.DeferredUntil(e.NextRetryTicks);
                    return false;
                }
                e.RestoreInFlight = true;
                recoveryTicket = e.BackgroundRecoveryTicket;
            }
            try
            {
                return TryRestoreOwned(pid, e, recoveryTicket, out result);
            }
            finally
            {
                lock (sync)
                {
                    e.RestoreInFlight = false;
                }
            }
        }

        private bool TryRestoreOwned(int pid, Entry e, BackgroundRecoveryLedger.Ticket recoveryTicket, out RestoreResult result)
        {
            RestoreResult restoreOutcome = (result = ((!e.GaveUpRestored) ? RestoreOne(pid, e) : RestoreResult.Restored));
            bool restored = false;
            lock (sync)
            {
                Entry currentEntry;
                if (map.TryGetValue(pid, out currentEntry) && currentEntry == e)
                {
                    if (restoreOutcome == RestoreResult.Gone && HasAntiCheatResources(e)
                        && !ClearAntiCheatJob(e, () => SaveAntiCheatResourceJournal(e)))
                        restoreOutcome = result = RestoreResult.Protected;
                    if (e.Reasons == SuppressReason.None)
                    {
                        if (restoreOutcome != RestoreResult.Protected)
                        {
                            RemoveEntryLocked(pid);
                            if (HasAntiCheatResources(e) && !SaveJournalLocked(true))
                            {
                                SetEntryLocked(pid, e); e.AntiCheatResourceRemovalPending = true;
                                restoreOutcome = result = RestoreResult.Protected;
                            }
                        }
                    }
                    else if (restoreOutcome == RestoreResult.Restored)
                    {
                        restored = true;
                    }
                }
                TryClearMarkLocked();
                RefreshThrottledCacheLocked();
                if (!restored) CompleteBackgroundRestoration(recoveryTicket, restoreOutcome);
            }
            if (restored)
            {
                IntPtr processHandle = Native.OpenProcess(12800, false, pid);
                bool applied = false;
                if (processHandle != IntPtr.Zero)
                {
                    try
                    {
                        applied = ReapplyReleasedEntry(processHandle, e, pid);
                    }
                    finally
                    {
                        Native.CloseHandle(processHandle);
                    }
                }
                lock (sync)
                {
                    Entry entryToRestore;
                    if (map.TryGetValue(pid, out entryToRestore) && entryToRestore == e)
                    {
                        entryToRestore.SetApplied(applied);
                        ScheduleAfterApply(entryToRestore, applied, pid);
                        RefreshThrottledCacheLocked();
                    }
                }
                return false;
            }
            switch (restoreOutcome)
            {
            case RestoreResult.Protected:
                lock (sync)
                {
                    Entry restoredEntry;
                    if (!map.TryGetValue(pid, out restoredEntry) || restoredEntry != e)
                    {
                        break;
                    }
                    if (e.ProtectedRetries == 0 && ShouldLogProtected(e.Name))
                    {
                        Logger.Info(() => Logger.Format("{0}{1} 进程编号 {2}{3}", "{0}{1} pid {2}{3}", Lang.T("log.suppressioncore.1"), e.Name, pid, Lang.T("log.suppressioncore.2")));
                    }
                    if (e.ProtectedRetries < 8)
                    {
                        e.ProtectedRetries++;
                    }
                    if (e.ProtectedRetries >= 8)
                    {
                        e.NextRetryTicks = DateTime.MaxValue.Ticks;
                        if (ShouldLogProtected(e.Name + "-parked"))
                        {
                            Logger.Warn(() => Logger.Format("{0}{1} 进程编号 {2}{3}", "{0}{1} pid {2}{3}", Lang.T("log.suppressioncore.1"), e.Name, pid, Lang.T("log.suppressioncore.3")));
                        }
                        break;
                    }
                    int restoreOwnedValue = 8;
                    for (int i = 1; i < e.ProtectedRetries; i++)
                    {
                        restoreOwnedValue *= 2;
                        if (restoreOwnedValue >= 300)
                        {
                            break;
                        }
                    }
                    if (restoreOwnedValue > 300)
                    {
                        restoreOwnedValue = 300;
                    }
                    e.NextRetryTicks = DateTime.UtcNow.AddSeconds(restoreOwnedValue).Ticks;
                }
                break;
            case RestoreResult.Restored:
                if (e.ProtectedRetries > 0)
                {
                    SuccessLogBatch.Record("restored", e.Name, pid, e.Creation,
                        "previousFailures=" + e.ProtectedRetries + Logger.Text(" 处理器组=", " group=") + e.Group);
                }
                break;
            }
            lock (sync) RecordFailureBudget(e, "restore", restoreOutcome != RestoreResult.Protected, e.NextRetryTicks);
            return restoreOutcome == RestoreResult.Restored;
        }

        internal void RetryAntiCheatResourceRecovery()
        {
            var pending = new List<KeyValuePair<int, Entry>>();
            lock (sync)
                foreach (KeyValuePair<int, Entry> item in map)
                    if (HasAntiCheatResources(item.Value) && item.Value.Reasons == SuppressReason.None
                        && !RestoreBudgetBlocked(item.Value, "restore", true)) pending.Add(item);
            foreach (KeyValuePair<int, Entry> item in pending) TryRestore(item.Key, item.Value, true);
        }

        public void RetryPending()
        {
            using (SuccessLogBatch.Begin("suppression-recovery cycle=" + PerformanceTuning.RecoveryCycleSerial))
                RetryPendingCore();
        }

        private void RetryPendingCore()
        {
            List<KeyValuePair<int, Entry>> pendingRestores = null;
            long ticks = DateTime.UtcNow.Ticks;
            lock (sync)
            {
                foreach (KeyValuePair<int, Entry> item in map)
                {
                    if (item.Value.Reasons == SuppressReason.None && !RestoreBudgetBlocked(item.Value, "restore", true) && ticks >= item.Value.NextRetryTicks)
                    {
                        if (pendingRestores == null)
                        {
                            pendingRestores = new List<KeyValuePair<int, Entry>>();
                        }
                        pendingRestores.Add(item);
                    }
                }
            }
            if (pendingRestores == null)
            {
                return;
            }
            foreach (KeyValuePair<int, Entry> pending in pendingRestores)
            {
                if (TryRestore(pending.Key, pending.Value, true) && pending.Value.ProtectedRetries == 0)
                {
                    SuccessLogBatch.Record("restored", pending.Value.Name, pending.Key, pending.Value.Creation,
                        "previousFailures=0 group=" + pending.Value.Group);
                }
            }
        }

        private void TryClearMarkLocked()
        {
            PersistJournalLocked();
            if (!marked)
            {
                return;
            }
            foreach (KeyValuePair<int, Entry> item in map)
            {
                if (item.Value.OrigPri != uint.MaxValue)
                {
                    return;
                }
            }
            marked = false;
            CrashGuard.ReleaseThrottle(throttleMask);
        }

    }
}
