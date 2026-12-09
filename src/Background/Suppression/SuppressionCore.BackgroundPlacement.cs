using System;
using System.Collections.Generic;
using System.Threading;

namespace PaviseApp
{
    internal sealed partial class SuppressionCore
    {

        internal bool BackgroundAffinityPending
        {
            get
            {
                lock (sync)
                {
                    if (backgroundJobJournalPending || backgroundAffinityJobs.HasPending) return true;
                    foreach (Entry entry in map.Values) if (entry.BackgroundRestorePending) return true;
                    return false;
                }
            }
        }

        internal string BackgroundAffinityDetail()
        {
            lock (sync)
            {
                int jobs = 0, fallback = 0;
                HashSet<string> reasons = new HashSet<string>(StringComparer.Ordinal);
                foreach (Entry entry in map.Values)
                {
                    if (entry.SqueezeAff == 0 || !SqueezeOwnedBy(entry, SuppressReason.Background)) continue;
                    if (entry.BackgroundJobActive && VerifyBackgroundJob(entry)) jobs++;
                    else if (!entry.BackgroundJobPlacement && entry.BackgroundPlacementVerified) fallback++;
                    if (!string.IsNullOrEmpty(entry.BackgroundAffinityDetail)) reasons.Add(entry.BackgroundAffinityDetail);
                }
                return jobs == 0 && fallback == 0 && !BackgroundAffinityPending ? "" : "Job=" + jobs + "; process-fallback=" + fallback + (reasons.Count == 0 ? "" : "; " + string.Join("; ", new List<string>(reasons).ToArray()));
            }
        }

        internal bool StopBackgroundAffinityJobs()
        {
            lock (sync)
            {
                if (backgroundJobsStopCompleted) return FlushBackgroundJobJournalLocked(false);
                string reason;
                bool ok = backgroundAffinityJobs.Stop(out reason);
                backgroundJobsStopCompleted = ok;
                bool changed = false;
                foreach (Entry entry in map.Values)
                {
                    if (!entry.BackgroundJobPlacement) continue;
                    changed |= entry.BackgroundPlacementVerified || (ok ? entry.BackgroundJobActive || entry.BackgroundRestorePending || entry.SqueezeAff != 0 : !entry.BackgroundRestorePending);
                    entry.BackgroundPlacementVerified = false;
                    if (ok) { entry.BackgroundJobActive = false; entry.BackgroundRestorePending = false; entry.SqueezeAff = 0; }
                    else entry.BackgroundRestorePending = true;
                }
                return FlushBackgroundJobJournalLocked(changed) && ok;
            }
        }

        private bool FlushBackgroundJobJournalLocked(bool changed)
        {
            backgroundJobJournalPending |= changed;
            if (!backgroundJobJournalPending) return true;
            string phase = PerformanceTuning.RecoveryCycleSerial + "/" + EnforceBackgroundAffinity;
            FailureBudget budget;
            if (!backgroundJobJournalFailures.TryGetValue(phase, out budget))
                backgroundJobJournalFailures[phase] = budget = new FailureBudget();
            long now = DateTime.UtcNow.Ticks;
            if (budget.Failures >= 8 || now < budget.NotBefore)
            {
                ReportBackgroundJournalBudget(phase, budget);
                return false;
            }
            if (SaveJournalLocked(true)) return true;
            budget.Failures++;
            budget.NotBefore = budget.Failures >= 8 ? DateTime.MaxValue.Ticks : DateTime.UtcNow.AddSeconds(30).Ticks;
            ReportBackgroundJournalBudget(phase, budget);
            string message = Logger.Format("后台压制日志：阶段={0} 尝试={1}/8；保留日志债务", "Suppression background journal: phase={0} attempt={1}/8; journal debt retained", phase, budget.Failures);
            if (budget.Failures == 8) Logger.Error(message);
            else Logger.Info(message);
            return false;
        }

        private void ReportBackgroundJournalBudget(string phase, FailureBudget budget)
        {
            if (budget.Failures < 8) RecoveryAttemptTrace.DeferredUntil(budget.NotBefore);
            else RecoveryAttemptTrace.Exhausted(() => !backgroundJobJournalPending
                || PerformanceTuning.RecoveryCycleSerial + "/" + EnforceBackgroundAffinity != phase);
        }

        // 首次收核先统一记账落盘一次 之后逐个收核不再各写一遍
        internal void PrepareSqueezes(IEnumerable<int> pids, ulong squeezeMask)
        {
            lock (sync)
            {
                if (BackgroundJobBackend || squeezeMask == 0) return;
                long now = DateTime.UtcNow.Ticks;
                List<Entry> prepared = new List<Entry>();
                foreach (int pid in pids)
                {
                    Entry entry;
                    if (!map.TryGetValue(pid, out entry) || !SqueezeOwnedBy(entry, SuppressReason.Background)
                        || entry.OrigPri == uint.MaxValue || !entry.Journaled || entry.Creation <= 0 || entry.SqueezeAff != 0
                        || entry.BackgroundJobPlacement || entry.BackgroundRestorePending || entry.AutomaticLayoutSets != null
                        || entry.SqueezeRefused || entry.GaveUp || now < entry.SqueezeRetryAt) continue;
                    ulong requested = squeezeMask & (entry.OrigAff == 0 ? allMask : entry.OrigAff);
                    ulong target = requested == 0 ? 0 : SuppressionAffinityPolicy.SqueezeTarget(requested, entry.OrigAff, entry.OrigCpuSets, allMask, CpuTopology.MultiGroup);
                    if (target == 0) continue;
                    entry.SqueezePrepared = target;
                    entry.SqueezePriorOwned = entry.BackgroundPlacementOwned;
                    entry.SqueezePriorApplied = entry.BackgroundApplied;
                    entry.SqueezePriorPrevious = entry.BackgroundPrevious;
                    entry.BackgroundPlacementOwned = true;
                    entry.BackgroundApplied = target;
                    prepared.Add(entry);
                }
                if (prepared.Count != 0 && !SaveJournalLocked(true)) RevertPreparedSqueezes(prepared);
            }
        }

        // 没收成的撤回记账 合并写一次
        internal void FinishSqueezes()
        {
            lock (sync)
            {
                if (RevertPreparedSqueezes(map.Values)) SaveJournalLocked();
            }
        }

        private static bool RevertPreparedSqueezes(IEnumerable<Entry> entries)
        {
            bool reverted = false;
            foreach (Entry entry in entries)
            {
                if (entry.SqueezePrepared == 0) continue;
                if (SqueezeStillPrepared(entry, entry.SqueezePrepared))
                {
                    entry.BackgroundPlacementOwned = entry.SqueezePriorOwned;
                    entry.BackgroundApplied = entry.SqueezePriorApplied;
                    entry.BackgroundPrevious = entry.SqueezePriorPrevious;
                    reverted = true;
                }
                entry.SqueezePrepared = 0;
            }
            return reverted;
        }

        private static bool SqueezeStillPrepared(Entry entry, ulong target)
        {
            return target != 0 && entry.SqueezePrepared == target && entry.SqueezeAff == 0 && !entry.BackgroundJobPlacement
                && !entry.BackgroundRestorePending && entry.BackgroundPlacementOwned && entry.BackgroundApplied == target;
        }

        public bool SetSqueeze(int pid, long creation, string name, ulong squeezeMask, SuppressReason reason, out bool changed)
        {
            changed = false;
            if (squeezeMask != 0 && reason == SuppressReason.AntiCheat)
            {
                return false;
            }
            if (squeezeMask != 0 && reason == SuppressReason.Background && (WeGameRuntimeProtection.IsProtectedRuntimeName(name) || PeripheralCatalog.IsInputAudioLike(name)))
            {
                return false;
            }
            if (reason != SuppressReason.AntiCheat && reason != SuppressReason.Background && squeezeMask != 0)
            {
                return false;
            }
            Entry entry;
            ulong squeezeAffValue;
            lock (sync)
            {
                if (!map.TryGetValue(pid, out entry) || !SqueezeOwnedBy(entry, reason) || entry.OrigPri == uint.MaxValue || !entry.Journaled || entry.Creation <= 0 || entry.Creation != creation || !SameName(entry.Name, name))
                {
                    return false;
                }
                // 协调目标只能收紧该进程的原范围 没有合法交集时撤回旧收核 其他后台字段保持原策略
                ulong requested = reason == SuppressReason.Background ? squeezeMask & (entry.OrigAff == 0 ? allMask : entry.OrigAff) : squeezeMask;
                squeezeAffValue = ((requested == 0) ? 0 : SuppressionAffinityPolicy.SqueezeTarget(requested, entry.OrigAff, entry.OrigCpuSets, allMask, CpuTopology.MultiGroup));
                if (squeezeMask != 0 && squeezeAffValue == 0)
                {
                    if (reason != SuppressReason.Background || entry.SqueezeAff == 0) return false;
                }
                if (squeezeAffValue != 0 && entry.AutomaticLayoutSets != null && !RestoreAutomaticLayoutLocked(pid, entry))
                {
                    return false;
                }
                if (reason == SuppressReason.Background)
                {
                    if (squeezeAffValue == 0 && entry.SqueezeAff != 0)
                    {
                        entry.BackgroundRestorePending = true;
                        entry.BackgroundPlacementVerified = false;
                    }
                    if (squeezeAffValue != 0 && entry.BackgroundRestorePending)
                    {
                        return false;
                    }
                }
                if (entry.SqueezeAff == squeezeAffValue && VerifyBackgroundJob(entry) && (reason != SuppressReason.Background || (!entry.BackgroundRestorePending && (entry.BackgroundPlacementVerified || squeezeAffValue == 0))))
                {
                    return true;
                }
                if (squeezeAffValue != 0 && (entry.SqueezeRefused || entry.GaveUp))
                {
                    return false;
                }
                if (squeezeAffValue != 0 && DateTime.UtcNow.Ticks < entry.SqueezeRetryAt)
                {
                    return false;
                }
                if (squeezeAffValue == 0)
                {
                    if (RestoreBudgetBlocked(entry, "squeeze-restore", true)) return false;
                }
            }
            IntPtr processHandle = Native.OpenProcess(12800, false, pid);
            if (processHandle == IntPtr.Zero)
            {
                NoteSqueezeAttempt(pid, entry, squeezeAffValue, false);
                return false;
            }
            bool ok = false;
            try
            {
                if (!SameProcess(processHandle, entry))
                {
                    return false;
                }
                lock (sync)
                {
                    Entry currentEntry;
                    if (!map.TryGetValue(pid, out currentEntry) || currentEntry != entry || !SqueezeOwnedBy(currentEntry, reason) || currentEntry.OrigPri == uint.MaxValue || currentEntry.Creation != creation)
                    {
                        return false;
                    }
                    ulong squeezeAff = currentEntry.SqueezeAff;
                    if (squeezeAffValue == 0)
                    {
                        if (RestoreBudgetBlocked(currentEntry, "squeeze-restore", true)) return false;
                    }
                    if (reason == SuppressReason.Background)
                    {
                        if (squeezeAffValue == 0 && !ReleaseBackgroundJob(currentEntry)) return false;
                        ulong mask;
                        if (!Native.TryQueryAffinity(processHandle, out mask))
                        {
                            return false;
                        }
                        ulong squeezeAffSnapshot = ((squeezeAff != 0) ? squeezeAff : currentEntry.OrigAff);
                        if (!currentEntry.BackgroundJobPlacement && !EnforceBackgroundAffinity && (mask != squeezeAffSnapshot || !Native.CpuSetsMatch(processHandle, currentEntry.OrigCpuSets ?? new uint[0])))
                        {
                            if (squeezeAff != 0)
                            {
                                currentEntry.SqueezeAff = 0uL;
                                currentEntry.SqueezeRefused = true;
                                currentEntry.BackgroundPlacementVerified = false;
                            }
                            currentEntry.BackgroundRestorePending = false;
                            return false;
                        }
                        ulong backgroundAppliedValue = ((squeezeAffValue != 0) ? squeezeAffValue : currentEntry.OrigAff);
                        if (backgroundAppliedValue == 0)
                        {
                            return false;
                        }
                        bool prepared = SqueezeStillPrepared(currentEntry, squeezeAffValue);
                        bool backgroundPlacementOwned = currentEntry.BackgroundPlacementOwned;
                        bool priorJobPlacement = currentEntry.BackgroundJobPlacement;
                        // 将恢复回执移交 Job 前 先恢复旧亲和性所有权
                        bool keepProcessBackend = !priorJobPlacement && (squeezeAff != 0 || !BackgroundJobBackend);
                        if (squeezeAffValue != 0 && (!keepProcessBackend || mask != backgroundAppliedValue))
                        {
                            string admissionReason;
                            if (!GameThreadAffinityAdmission.Check(processHandle, pid, creation, mask, out admissionReason))
                            {
                                SetBackgroundBackend(currentEntry, pid, "Forward affinity refused pid=" + pid + ": " + admissionReason);
                                return false;
                            }
                        }
                        ulong backgroundApplied = currentEntry.BackgroundApplied;
                        ulong backgroundPrevious = currentEntry.BackgroundPrevious;
                        currentEntry.BackgroundPlacementOwned = true;
                        currentEntry.BackgroundPrevious = ((squeezeAff != 0) ? squeezeAff : backgroundPrevious);
                        currentEntry.BackgroundApplied = backgroundAppliedValue;
                        if (squeezeAffValue != 0 && !keepProcessBackend)
                        {
                            currentEntry.BackgroundJobPlacement = true;
                            currentEntry.BackgroundJobs = backgroundAffinityJobs; currentEntry.BackgroundPid = pid;
                        }
                        currentEntry.SqueezePrepared = 0;
                        if (!prepared && !SaveJournalLocked(true))
                        {
                            currentEntry.BackgroundPlacementOwned = backgroundPlacementOwned;
                            currentEntry.BackgroundJobPlacement = priorJobPlacement;
                            currentEntry.BackgroundApplied = backgroundApplied;
                            currentEntry.BackgroundPrevious = backgroundPrevious;
                            return false;
                        }
                        bool affinitySet;
                        if (squeezeAffValue == 0 && currentEntry.BackgroundJobPlacement) affinitySet = true; // Job 释放过程已恢复本方值或保留外部状态
                        else if (squeezeAffValue != 0 && !keepProcessBackend)
                        {
                            string jobReason;
                            backgroundJobsStopCompleted = false;
                            // 外部守护调用可能在产生副作用后抛异常 未知证据必须先于调用保留
                            AccountBackgroundUnknownWrite(currentEntry);
                            affinitySet = backgroundAffinityJobs.Ensure(pid, creation, name, currentEntry.OrigAff, backgroundAppliedValue, out jobReason);
                            AccountBackgroundWrite(currentEntry, affinitySet || backgroundAffinityJobs.IsActive(pid, creation));
                            if (affinitySet)
                            {
                                currentEntry.BackgroundJobActive = true;
                                SetBackgroundBackend(currentEntry, pid, "Job affinity verified", true);
                            }
                            else if (GameThreadAffinityAdmission.IsRefusal(jobReason))
                            {
                                // 游戏自行设置放置而被拒绝时 阻止全部亲和性后端 并保留已有 Job 所有权
                                currentEntry.BackgroundJobActive = backgroundAffinityJobs.IsActive(pid, creation);
                                currentEntry.BackgroundRestorePending = backgroundAffinityJobs.HasPending;
                                currentEntry.BackgroundPlacementVerified = false;
                                SetBackgroundBackend(currentEntry, pid, "Job affinity refused: " + jobReason);
                                return false;
                            }
                            else if (backgroundAffinityJobs.HasPending || backgroundAffinityJobs.IsActive(pid, creation))
                            {
                                currentEntry.BackgroundRestorePending = true; currentEntry.BackgroundPlacementVerified = false;
                                SetBackgroundBackend(currentEntry, pid, "Job recovery pending: " + jobReason);
                                return false;
                            }
                            else
                            {
                                // 唯一一次备用进程亲和性写入前 先持久保存所有权移交
                                ulong currentMask;
                                if (!SameProcess(processHandle, currentEntry) || !Native.TryQueryAffinity(processHandle, out currentMask) || currentMask != mask)
                                { currentEntry.BackgroundRestorePending = true; currentEntry.BackgroundPlacementVerified = false; return false; }
                                string admissionReason;
                                if (!AdmitBackgroundProcessWrite(processHandle, pid, currentEntry, mask, backgroundAppliedValue, out currentMask, out admissionReason))
                                {
                                    SetBackgroundBackend(currentEntry, pid, "Process affinity refused: " + admissionReason);
                                    return false;
                                }
                                currentEntry.BackgroundJobPlacement = currentEntry.BackgroundJobActive = false;
                                if (!SaveJournalLocked(true)) { currentEntry.BackgroundJobPlacement = true; currentEntry.BackgroundRestorePending = true; return false; }
                                SetBackgroundBackend(currentEntry, pid, "Job unavailable (" + jobReason + "); process affinity fallback");
                                affinitySet = currentMask == backgroundAppliedValue || AccountBackgroundWrite(currentEntry, Native.SetProcessAffinityMask(processHandle, (UIntPtr)backgroundAppliedValue));
                            }
                        }
                        else if (squeezeAffValue != 0)
                        {
                            ulong currentMask; string admissionReason;
                            if (!AdmitBackgroundProcessWrite(processHandle, pid, currentEntry, mask, backgroundAppliedValue, out currentMask, out admissionReason))
                            {
                                SetBackgroundBackend(currentEntry, pid, "Process affinity refused: " + admissionReason);
                                return false;
                            }
                            affinitySet = currentMask == backgroundAppliedValue || AccountBackgroundWrite(currentEntry, Native.SetProcessAffinityMask(processHandle, (UIntPtr)backgroundAppliedValue));
                            if (affinitySet && squeezeAff == 0)
                            {
                                currentEntry.BackgroundPid = pid;
                                SetBackgroundBackend(currentEntry, pid, "Process affinity verified", true);
                            }
                        }
                        else affinitySet = Native.SetProcessAffinityMask(processHandle, (UIntPtr)backgroundAppliedValue);
                        bool tryQueryAffinity = Native.TryQueryAffinity(processHandle, out mask);
                        bool verified = affinitySet && ((squeezeAffValue == 0 && currentEntry.BackgroundJobPlacement) || (tryQueryAffinity && mask == backgroundAppliedValue));
                        currentEntry.BackgroundPlacementVerified = verified;
                        if (verified)
                        {
                            currentEntry.SqueezeAff = squeezeAffValue;
                            currentEntry.BackgroundRestorePending = false;
                            if (EnforceBackgroundAffinity)
                            {
                                ScheduleAfterApply(currentEntry, true, pid);
                            }
                            // 首次收核时写前那次落盘已经是 0 内容相同 不再写一遍
                            if (currentEntry.BackgroundPrevious != 0uL)
                            {
                                currentEntry.BackgroundPrevious = 0uL;
                                if (!SaveJournalLocked())
                                {
                                    currentEntry.BackgroundPrevious = squeezeAff;
                                }
                            }
                            changed = squeezeAff != squeezeAffValue;
                            ok = true;
                            return true;
                        }
                        if (squeezeAffValue != 0 && (!tryQueryAffinity || mask == backgroundAppliedValue))
                        {
                            currentEntry.SqueezeAff = squeezeAffValue;
                        }
                        return false;
                    }
                    if (currentEntry.BackgroundPlacementOwned)
                    {
                        currentEntry.BackgroundPlacementOwned = false;
                        if (!SaveJournalLocked())
                        {
                            currentEntry.BackgroundPlacementOwned = true;
                            return false;
                        }
                        currentEntry.BackgroundRestorePending = false;
                    }
                    currentEntry.SqueezeAff = squeezeAffValue;
                    bool applyThrottleSucceeded = ApplyThrottle(processHandle, currentEntry.Level, currentEntry.OrigPri, currentEntry.OrigAff, currentEntry.OrigCpuSets, AntiCheatThrottled(currentEntry), DesiredAffinityOf(currentEntry), false, currentEntry);
                    if (!applyThrottleSucceeded && squeezeAffValue != 0)
                    {
                        currentEntry.SqueezeAff = 0uL;
                        ulong origAff = ((currentEntry.OrigAff != 0) ? currentEntry.OrigAff : allMask);
                        if (!CpuTopology.MultiGroup && Native.QueryAffinity(processHandle) != origAff)
                        {
                            Native.SetProcessAffinityMask(processHandle, (UIntPtr)origAff);
                        }
                        return false;
                    }
                    currentEntry.SetApplied(applyThrottleSucceeded);
                    ScheduleAfterApply(currentEntry, applyThrottleSucceeded, pid);
                    changed = squeezeAff != currentEntry.SqueezeAff;
                    ok = applyThrottleSucceeded;
                    return applyThrottleSucceeded;
                }
            }
            finally
            {
                Native.CloseHandle(processHandle);
                NoteSqueezeAttempt(pid, entry, squeezeAffValue, ok);
            }
        }

        private void NoteSqueezeAttempt(int pid, Entry entry, ulong target, bool ok)
        {
            if (target == 0)
            {
                lock (sync) RecordFailureBudget(entry, "squeeze-restore", ok, DateTime.UtcNow.AddSeconds(30).Ticks);
                return;
            }
            lock (sync)
            {
                Entry trackedEntry;
                if (!map.TryGetValue(pid, out trackedEntry) || trackedEntry != entry)
                {
                    return;
                }
                if (ok)
                {
                    // 成功读回或更换避让掩码不补回本身份已经消耗的失败次数
                    trackedEntry.SqueezeRetryAt = 0L;
                    return;
                }
                trackedEntry.SqueezeFailures++;
                trackedEntry.SqueezeRetryAt = DateTime.UtcNow.AddSeconds(30.0).Ticks;
                if (trackedEntry.SqueezeFailures >= 2)
                {
                    trackedEntry.SqueezeRefused = true;
                }
            }
        }

        private static bool RestoreBackgroundPlacement(IntPtr handle, Entry e)
        {
            if (e.BackgroundJobPlacement) return ReleaseBackgroundJob(e);
            if (e.AntiCheatPlacementExternal)
            {
                return true;
            }
            if (RestoreAutomaticLayoutValues(handle, e))
            {
                if (e.BackgroundPlacementOwned)
                {
                    if (CrashGuard.RestoreOwnedAffinity(handle, e.OrigAff, e.BackgroundApplied)
                        && CrashGuard.RestoreOwnedAffinity(handle, e.OrigAff, e.BackgroundPrevious))
                    {
                        return true;
                    }
                    return false;
                }
                return true;
            }
            return false;
        }

        private static bool VerifyBackgroundJob(Entry entry)
        {
            if (!entry.BackgroundJobPlacement) return true;
            if (!entry.BackgroundJobActive) return !entry.BackgroundRestorePending;
            string reason = "job-owner-unavailable";
            if (entry.BackgroundJobs != null && entry.BackgroundJobs.Verify(entry.BackgroundPid, entry.Creation, entry.SqueezeAff, out reason)) return true;
            entry.BackgroundPlacementVerified = false; entry.BackgroundRestorePending = true;
            SetBackgroundBackend(entry, entry.BackgroundPid, "Job recovery pending: " + reason);
            return false;
        }

        private static bool ReleaseBackgroundJob(Entry entry)
        {
            if (!entry.BackgroundJobPlacement) return true;
            string reason;
            bool released = entry.BackgroundJobs != null
                ? entry.BackgroundJobs.Release(entry.BackgroundPid, entry.Creation, out reason)
                : GameAffinityJobLease.Recover(out reason) && GameAffinityJobLease.TargetRecoverySettled(entry.BackgroundPid, entry.Creation, out reason);
            if (!released)
            {
                entry.BackgroundRestorePending = true; entry.BackgroundPlacementVerified = false;
                SetBackgroundBackend(entry, entry.BackgroundPid, "Job recovery pending: " + reason);
                return false;
            }
            entry.BackgroundJobActive = false; entry.BackgroundRestorePending = false; entry.BackgroundPlacementVerified = false;
            return true;
        }

        private static bool AdmitBackgroundProcessWrite(IntPtr process, int pid, Entry entry, ulong expected, ulong target, out ulong current, out string reason)
        {
            current = 0; reason = null;
            if (!SameProcess(process, entry) || !Native.TryQueryAffinity(process, out current) || current != expected)
            { reason = GameThreadAffinityAdmission.RefusalPrefix + "process-changed"; return false; }
            return current == target || GameThreadAffinityAdmission.Check(process, pid, entry.Creation, current, out reason);
        }

        private static void SetBackgroundBackend(Entry entry, int pid, string detail, bool verifiedSuccess = false)
        {
            if (entry.BackgroundAffinityDetail == detail) return;
            entry.BackgroundAffinityDetail = detail;
            if (verifiedSuccess)
            {
                SuccessLogBatch.Record("background-affinity-verified", entry.Name, pid, entry.Creation, detail);
                return;
            }
            SuccessLogBatch.FlushPending();
            // 准入拒绝时尚未建立 Job 回执 目标身份直接取本次调用 不能依赖 BackgroundPid
            Logger.Info(Logger.Format("后台亲和性 {0} 进程编号={1} {2}", "BACKGROUND AFFINITY {0} pid={1} {2}", entry.Name, pid, detail));
        }

        internal bool ReleaseAllBackgroundAffinityJobs()
        {
            lock (sync)
            {
                bool needed = backgroundAffinityJobs.HasActive || backgroundAffinityJobs.HasPending;
                foreach (Entry entry in map.Values)
                    if (entry.BackgroundJobPlacement && (entry.BackgroundJobActive || entry.BackgroundRestorePending || entry.SqueezeAff != 0)) needed = true;
                if (!needed) return FlushBackgroundJobJournalLocked(false);
                string reason;
                bool ok = backgroundAffinityJobs.ReleaseAll(out reason);
                bool changed = false;
                foreach (Entry entry in map.Values)
                {
                    if (!entry.BackgroundJobPlacement) continue;
                    bool active = entry.BackgroundJobActive, pending = entry.BackgroundRestorePending, verified = entry.BackgroundPlacementVerified;
                    ulong squeeze = entry.SqueezeAff;
                    if (!ReleaseBackgroundJob(entry)) { ok = false; continue; }
                    entry.SqueezeAff = 0;
                    changed |= active != entry.BackgroundJobActive || pending != entry.BackgroundRestorePending || verified != entry.BackgroundPlacementVerified || squeeze != entry.SqueezeAff;
                }
                return FlushBackgroundJobJournalLocked(changed) && ok;
            }
        }

        private void DetectBackgroundPlacementChange(IntPtr handle, Entry e)
        {
            ulong mask;
            if (!EnforceBackgroundAffinity && !e.BackgroundRestorePending && e.BackgroundPlacementOwned && !e.SqueezeRefused && (e.Reasons & SuppressReason.AntiCheat) == 0 && (!Native.TryQueryAffinity(handle, out mask) || mask != ((e.SqueezeAff == 0) ? e.OrigAff : e.SqueezeAff) || !Native.CpuSetsMatch(handle, e.OrigCpuSets ?? new uint[0])))
            {
                e.SqueezeRefused = true;
                e.SqueezeAff = 0uL;
                e.BackgroundPlacementVerified = false;
            }
        }

        private static bool SqueezeOwnedBy(Entry e, SuppressReason reason)
        {
            if (e.AntiCheatPlacementExternal || reason == SuppressReason.AntiCheat)
            {
                return false;
            }
            bool valuesMatch = (e.Reasons & SuppressReason.AntiCheat) != 0;
            if (!valuesMatch)
            {
                return (e.Reasons & SuppressReason.Background) != 0;
            }
            return false;
        }

        public int ClearSqueezes(SuppressReason reason)
        {
            List<KeyValuePair<int, Entry>> entriesToClear = new List<KeyValuePair<int, Entry>>();
            lock (sync)
            {
                foreach (KeyValuePair<int, Entry> item in map)
                {
                    if ((item.Value.SqueezeAff != 0 || (reason == SuppressReason.Background && item.Value.BackgroundRestorePending)) && SqueezeOwnedBy(item.Value, reason))
                    {
                        entriesToClear.Add(item);
                    }
                }
            }
            int processedCount = 0;
            foreach (KeyValuePair<int, Entry> pending in entriesToClear)
            {
                bool changed;
                SetSqueeze(pending.Key, pending.Value.Creation, pending.Value.Name, 0uL, reason, out changed);
                if (changed)
                {
                    processedCount++;
                }
            }
            return processedCount;
        }

        public int SqueezedCount(SuppressReason reason, bool verifiedOnly = true)
        {
            int processedCount = 0;
            lock (sync)
            {
                foreach (KeyValuePair<int, Entry> item in map)
                {
                    if (verifiedOnly && reason == SuppressReason.Background) VerifyBackgroundJob(item.Value);
                    if ((item.Value.SqueezeAff != 0 || (reason == SuppressReason.Background && item.Value.BackgroundRestorePending)) && SqueezeOwnedBy(item.Value, reason) && (!verifiedOnly || reason != SuppressReason.Background || (item.Value.BackgroundPlacementVerified && !item.Value.BackgroundRestorePending)))
                    {
                        processedCount++;
                    }
                }
                return processedCount;
            }
        }

        public bool IsSqueezed(int pid)
        {
            lock (sync)
            {
                Entry entry;
                return map.TryGetValue(pid, out entry) && VerifyBackgroundJob(entry) && entry.SqueezeAff != 0 && !entry.BackgroundRestorePending && (!entry.BackgroundPlacementOwned || entry.BackgroundPlacementVerified);
            }
        }

        internal bool HasSoftCpuSets(int pid)
        {
            lock (sync)
            {
                Entry entry;
                return map.TryGetValue(pid, out entry) && entry.SoftCpuSets != null && entry.SoftCpuSets.Length > 0 && !entry.SoftCpuSetsYielded;
            }
        }

        internal int SoftCpuSetsCount()
        {
            lock (sync)
            {
                int count = 0;
                foreach (Entry entry in map.Values)
                {
                    if (entry.SoftCpuSets != null && entry.SoftCpuSets.Length > 0 && !entry.SoftCpuSetsYielded)
                    {
                        count++;
                    }
                }
                return count;
            }
        }

        internal bool SyncSoftBackgroundCpuSets(IEnumerable<Tuple<int, long, string>> candidates, HashSet<int> exemptPids, uint[] targetCpuSets)
        {
            uint[] normalizedTarget = NormalizeCpuSetIds(targetCpuSets);
            if (normalizedTarget == null || normalizedTarget.Length == 0)
            {
                return RestoreSoftCpuSets();
            }
            var wanted = new Dictionary<int, Tuple<long, string>>();
            if (candidates != null)
            {
                foreach (Tuple<int, long, string> item in candidates)
                {
                    if (item == null || item.Item1 <= 0 || item.Item2 <= 0 || string.IsNullOrEmpty(item.Item3)) continue;
                    if (exemptPids != null && exemptPids.Contains(item.Item1)) continue;
                    wanted[item.Item1] = Tuple.Create(item.Item2, item.Item3);
                }
            }
            var toRestore = new List<Tuple<int, Entry>>();
            var toApply = new List<Tuple<int, long, string, Entry>>();
            lock (sync)
            {
                foreach (KeyValuePair<int, Entry> pair in map)
                {
                    Entry entry = pair.Value;
                    if (entry.SoftCpuSets == null) continue;
                    Tuple<long, string> match;
                    bool keep = wanted.TryGetValue(pair.Key, out match)
                        && CanHoldSoftCpuSetsLocked(entry, match.Item1, match.Item2);
                    if (!keep)
                    {
                        toRestore.Add(Tuple.Create(pair.Key, entry));
                    }
                }
                foreach (KeyValuePair<int, Tuple<long, string>> pair in wanted)
                {
                    Entry entry;
                    if (!map.TryGetValue(pair.Key, out entry)) continue;
                    if (!CanHoldSoftCpuSetsLocked(entry, pair.Value.Item1, pair.Value.Item2)) continue;
                    if (entry.OrigPri == uint.MaxValue || !entry.Journaled) continue;
                    if (entry.SoftCpuSets == null && SameCpuSets(entry.OrigCpuSets, normalizedTarget)) continue;
                    toApply.Add(Tuple.Create(pair.Key, entry.Creation, entry.Name, entry));
                }
            }
            bool allClean = true;
            bool journalChanged = false;
            foreach (Tuple<int, Entry> item in toRestore)
            {
                bool entryChanged;
                if (!RestoreSoftCpuSetsForEntry(item.Item1, item.Item2, out entryChanged))
                {
                    allClean = false;
                }
                if (entryChanged) journalChanged = true;
            }
            foreach (Tuple<int, long, string, Entry> item in toApply)
            {
                bool entryChanged;
                if (!ApplyOrReconcileSoftCpuSetsForEntry(item.Item1, item.Item2, item.Item3, item.Item4, normalizedTarget, out entryChanged))
                {
                    allClean = false;
                }
                if (entryChanged) journalChanged = true;
            }
            if (journalChanged)
            {
                lock (sync)
                {
                    if (!SaveJournalLocked(true)) allClean = false;
                }
            }
            return allClean;
        }

        internal bool RestoreSoftCpuSets()
        {
            var targets = new List<Tuple<int, Entry>>();
            lock (sync)
            {
                foreach (KeyValuePair<int, Entry> pair in map)
                {
                    if (pair.Value.SoftCpuSets != null)
                    {
                        targets.Add(Tuple.Create(pair.Key, pair.Value));
                    }
                }
            }
            if (targets.Count == 0) return true;
            bool allRestored = true;
            bool journalChanged = false;
            foreach (Tuple<int, Entry> item in targets)
            {
                bool entryChanged;
                if (!RestoreSoftCpuSetsForEntry(item.Item1, item.Item2, out entryChanged))
                {
                    allRestored = false;
                }
                if (entryChanged) journalChanged = true;
            }
            if (journalChanged)
            {
                lock (sync)
                {
                    if (!SaveJournalLocked(true)) allRestored = false;
                }
            }
            return allRestored;
        }

        private bool RestoreSoftCpuSetsForEntry(int pid, Entry entry, out bool changedJournal)
        {
            changedJournal = false;
            IntPtr h = Native.OpenProcess(12800, false, pid);
            if (h == IntPtr.Zero)
            {
                IntPtr query = Native.OpenProcess(4096, false, pid);
                if (query != IntPtr.Zero)
                {
                    bool alive = false;
                    try { alive = Native.StillActive(query); }
                    finally { Native.CloseHandle(query); }
                    if (alive) return false;
                }
                lock (sync)
                {
                    Entry currentEntry;
                    if (map.TryGetValue(pid, out currentEntry) && currentEntry == entry && entry.SoftCpuSets != null)
                    {
                        entry.SoftCpuSets = null;
                        changedJournal = true;
                    }
                }
                return true;
            }
            try
            {
                if (!SameProcess(h, entry))
                {
                    lock (sync)
                    {
                        Entry currentEntry;
                        if (map.TryGetValue(pid, out currentEntry) && currentEntry == entry && entry.SoftCpuSets != null)
                        {
                            entry.SoftCpuSets = null;
                            changedJournal = true;
                        }
                    }
                    return true;
                }
                uint[] expectedOrig = entry.OrigCpuSets ?? new uint[0];
                uint[] current = Native.QueryCpuSets(h);
                if (current == null) return false;
                if (Native.CpuSetsMatch(h, expectedOrig))
                {
                    lock (sync)
                    {
                        Entry currentEntry;
                        if (map.TryGetValue(pid, out currentEntry) && currentEntry == entry && entry.SoftCpuSets != null)
                        {
                            entry.SoftCpuSets = null;
                            changedJournal = true;
                        }
                    }
                    return true;
                }
                if (entry.SoftCpuSets != null && !SameCpuSets(current, entry.SoftCpuSets))
                {
                    lock (sync)
                    {
                        Entry currentEntry;
                        if (map.TryGetValue(pid, out currentEntry) && currentEntry == entry)
                        {
                            entry.SoftCpuSetsYielded = true;
                            entry.SoftCpuSets = null;
                            changedJournal = true;
                        }
                    }
                    return true;
                }
                if (Native.RestoreCpuSetsVerified(h, expectedOrig))
                {
                    lock (sync)
                    {
                        Entry currentEntry;
                        if (map.TryGetValue(pid, out currentEntry) && currentEntry == entry && entry.SoftCpuSets != null)
                        {
                            entry.SoftCpuSets = null;
                            changedJournal = true;
                        }
                    }
                    return true;
                }
                return false;
            }
            finally
            {
                Native.CloseHandle(h);
            }
        }

        private bool ApplyOrReconcileSoftCpuSetsForEntry(int pid, long creation, string name, Entry entry, uint[] targetCpuSets, out bool changedJournal)
        {
            changedJournal = false;
            IntPtr h = Native.OpenProcess(12800, false, pid);
            if (h == IntPtr.Zero) return false;
            try
            {
                if (!SameProcess(h, entry)) return true;
                uint[] current = Native.QueryCpuSets(h);
                if (current == null) return false;
                uint[] expectedOrig = entry.OrigCpuSets ?? new uint[0];
                if (entry.SoftCpuSets != null)
                {
                    if (!SameCpuSets(current, entry.SoftCpuSets))
                    {
                        lock (sync)
                        {
                            Entry currentEntry;
                            if (map.TryGetValue(pid, out currentEntry) && currentEntry == entry)
                            {
                                entry.SoftCpuSetsYielded = true;
                                entry.SoftCpuSets = null;
                                changedJournal = true;
                            }
                        }
                        return true;
                    }
                    if (SameCpuSets(entry.SoftCpuSets, targetCpuSets))
                    {
                        return true;
                    }
                }
                else if (!Native.CpuSetsMatch(h, expectedOrig))
                {
                    lock (sync)
                    {
                        Entry currentEntry;
                        if (map.TryGetValue(pid, out currentEntry) && currentEntry == entry && CanHoldSoftCpuSetsLocked(entry, creation, name))
                        {
                            entry.SoftCpuSetsYielded = true;
                            changedJournal = true;
                        }
                    }
                    return true;
                }
                uint[] prevSoft;
                lock (sync)
                {
                    Entry currentEntry;
                    if (!map.TryGetValue(pid, out currentEntry) || currentEntry != entry || !CanHoldSoftCpuSetsLocked(entry, creation, name) || !entry.Journaled)
                    {
                        return true;
                    }
                    prevSoft = entry.SoftCpuSets;
                    entry.SoftCpuSets = (uint[])targetCpuSets.Clone();
                    if (!SaveJournalLocked(true))
                    {
                        entry.SoftCpuSets = prevSoft;
                        return false;
                    }
                }
                bool applied = Native.TrySetCpuSets(h, targetCpuSets) && Native.CpuSetsMatch(h, targetCpuSets);
                if (!applied)
                {
                    Native.RestoreCpuSetsVerified(h, prevSoft ?? expectedOrig);
                    lock (sync)
                    {
                        Entry currentEntry;
                        if (map.TryGetValue(pid, out currentEntry) && currentEntry == entry)
                        {
                            entry.SoftCpuSets = prevSoft;
                            SaveJournalLocked(true);
                        }
                    }
                    return false;
                }
                return true;
            }
            finally
            {
                Native.CloseHandle(h);
            }
        }

        private static bool CanHoldSoftCpuSetsLocked(Entry entry, long creation, string name)
        {
            return entry.Creation == creation && SameName(entry.Name, name)
                && (entry.Reasons & SuppressReason.Background) != 0
                && !AntiCheatThrottled(entry)
                && !entry.SoftCpuSetsYielded
                && !entry.BackgroundPlacementOwned && !entry.BackgroundJobPlacement
                && !entry.AntiCheatPlacementExternal && entry.AutomaticLayoutSets == null
                && !entry.LegacyPlacementDebt && !entry.RestoreInFlight;
        }

        private static uint[] NormalizeCpuSetIds(uint[] ids)
        {
            if (ids == null || ids.Length == 0) return null;
            var unique = new List<uint>();
            var seen = new HashSet<uint>();
            foreach (uint id in ids)
            {
                if (id != 0u && seen.Add(id))
                {
                    unique.Add(id);
                }
            }
            return unique.Count == 0 ? null : unique.ToArray();
        }

    }
}
