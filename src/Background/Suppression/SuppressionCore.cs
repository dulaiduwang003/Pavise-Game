using System;
using System.Collections.Generic;
using System.Threading;

namespace PaviseApp
{
    internal sealed partial class SuppressionCore
    {

        private sealed class FailureBudget
        {
            internal int Failures;
            internal long NotBefore;
        }

        private static string FailurePhaseIdentity(Entry entry, string action)
        {
            // 每轮每个条目都会拼一次 枚举取数值 不走枚举名的反射
            return action + "/" + PerformanceTuning.RecoveryCycleSerial + "/" + (int)entry.Level + "/"
                + (int)entry.AntiCheatLevel + "/" + (int)entry.BackgroundLevel + "/" + entry.RecoveryExitObserved;
        }

        private static FailureBudget FailureBudgetFor(Entry entry, string action)
        {
            string identity = FailurePhaseIdentity(entry, action);
            FailureBudget budget;
            if (!entry.FailureBudgets.TryGetValue(identity, out budget)) entry.FailureBudgets[identity] = budget = new FailureBudget();
            string prior;
            if (!entry.SelectedFailureBudgets.TryGetValue(action, out prior) || prior != identity)
            {
                entry.SelectedFailureBudgets[action] = identity;
                if (action == "restore") { entry.ProtectedRetries = budget.Failures; entry.NextRetryTicks = budget.NotBefore; }
                if (action == "layout") { entry.AutomaticLayoutFailures = budget.Failures; entry.AutomaticLayoutRetryAt = budget.NotBefore; }
                if (action == "reconcile") { entry.ReconcileFailures = budget.Failures; entry.NextReconcileTicks = budget.NotBefore; }
            }
            return budget;
        }

        private static void ReportFailureBudget(Entry entry, string action, FailureBudget budget)
        {
            if (budget.Failures < ProtectedBackoffMax) { RecoveryAttemptTrace.DeferredUntil(budget.NotBefore); return; }
            string phase = FailurePhaseIdentity(entry, action);
            RecoveryAttemptTrace.Exhausted(() => budget.Failures < ProtectedBackoffMax || FailurePhaseIdentity(entry, action) != phase);
        }

        private static bool RestoreBudgetBlocked(Entry entry, string action, bool respectDeadline)
        {
            FailureBudget budget = FailureBudgetFor(entry, action);
            if (budget.Failures < ProtectedBackoffMax && (!respectDeadline || DateTime.UtcNow.Ticks >= budget.NotBefore)) return false;
            ReportFailureBudget(entry, action, budget);
            return true;
        }

        private static void RecordFailureBudget(Entry entry, string action, bool completed, long notBefore)
        {
            FailureBudget budget = FailureBudgetFor(entry, action);
            if (completed) { budget.Failures = 0; budget.NotBefore = 0; return; }
            bool wasExhausted = budget.Failures >= ProtectedBackoffMax;
            budget.Failures = Math.Min(ProtectedBackoffMax, budget.Failures + 1);
            budget.NotBefore = budget.Failures >= ProtectedBackoffMax ? DateTime.MaxValue.Ticks : notBefore;
            ReportFailureBudget(entry, action, budget);
            if (action == "reconcile")
            {
                if (!wasExhausted && budget.Failures == ProtectedBackoffMax)
                {
                    SuccessLogBatch.FlushPending();
                    Logger.Error(() => Logger.Format("后台压制复核失败 目标={0}/{1} 阶段={2} 连续 {3} 次未能应用或验证进程设置",
                        "Suppression reconcile failed target={0}/{1} phase={2} process settings could not be applied or verified after {3} attempts",
                        entry.Name, entry.Creation, PerformanceTuning.RecoveryCycleSerial, budget.Failures));
                }
                return;
            }
            if (wasExhausted) return;
            SuccessLogBatch.FlushPending();
            string message = Logger.Format("后台压制 {0}：目标={1}/{2} 阶段={3} 尝试={4}/8；保留所有权", "Suppression {0}: target={1}/{2} phase={3} attempt={4}/8; ownership retained", action, entry.Name, entry.Creation, PerformanceTuning.RecoveryCycleSerial, budget.Failures);
            if (budget.Failures == ProtectedBackoffMax) Logger.Error(message);
            else Logger.Info(message);
        }

        internal void ObserveTargetExit(int pid, long birth)
        {
            lock (sync)
            {
                Entry entry;
                if (!map.TryGetValue(pid, out entry) || entry.Creation != birth || entry.RecoveryExitObserved) return;
                entry.RecoveryExitObserved = true;
                FailureBudgetFor(entry, "restore");
                FailureBudgetFor(entry, "layout");
            }
        }

        private sealed class Entry
        {
            internal readonly Dictionary<string, FailureBudget> FailureBudgets = new Dictionary<string, FailureBudget>();
            internal readonly Dictionary<string, string> SelectedFailureBudgets = new Dictionary<string, string>();
            internal bool RecoveryExitObserved;
            internal bool AffinityPrepareInFlight;
            internal AntiCheatResourceState AntiCheatResources;
            internal bool AntiCheatResourceRemovalPending;
            internal bool AntiCheatResourceJournalPending;
            internal int AntiCheatPid;
            public string Name;

            public string ImagePath;

            public string FailureTarget;

            public string Group;

            internal SuppressionCore CountOwner;
            internal int AccountingPid;
            internal long AccountingExitedBirth;
            internal bool AccountingForwardEffects;
            internal bool AccountingForwardEffectsUnknown;
            internal BackgroundRecoveryLedger.Ticket BackgroundRecoveryTicket;

            internal void SetGroup(string value)
            {
                bool changed = (Reasons & SuppressReason.AntiCheat) != 0 && !SameName(Group ?? "", value ?? "");
                Group = value;
                if (changed && CountOwner != null) CountOwner.InvalidateGroupCounts();
            }

            internal void SetOriginalPriority(uint value)
            {
                bool changed = (Reasons & SuppressReason.AntiCheat) != 0 && Applied && (OrigPri == uint.MaxValue) != (value == uint.MaxValue);
                if (OrigPri == uint.MaxValue && value != uint.MaxValue)
                {
                    BackgroundRecoveryTicket = null;
                    AccountingForwardEffects = false;
                    AccountingForwardEffectsUnknown = false;
                }
                OrigPri = value;
                if (changed && CountOwner != null) CountOwner.InvalidateGroupCounts();
            }

            internal void SetApplied(bool value)
            {
                bool changed = (Reasons & SuppressReason.AntiCheat) != 0 && OrigPri != uint.MaxValue && Applied != value;
                Applied = value;
                if (CountOwner != null) CountOwner.EnsureBackgroundAccountingLocked(AccountingPid, this);
                if (changed && CountOwner != null) CountOwner.InvalidateGroupCounts();
            }

            internal void SetReasons(SuppressReason value)
            {
                bool changed = (Reasons & SuppressReason.AntiCheat) != (value & SuppressReason.AntiCheat);
                SuppressReason previous = Reasons;
                Reasons = value;
                if (CountOwner != null) CountOwner.AccountBackgroundReasonsLocked(this, previous);
                if (changed && CountOwner != null) CountOwner.InvalidateGroupCounts();
            }

            public uint OrigPri;
            public bool OrdinaryValues, OrdinaryPriorityOwned, OrdinaryTimerOwned, OrdinaryOwnershipJournalPending;

            // 上次核对时的进程 CPU 时间和时刻 用来判断被改回普通档的进程是否仍在大量占用 CPU
            public long ReapplyCpu, ReapplyTicks;
            public OrdinaryFields OrdinaryResnapshot;

            public ulong OrigAff;

            public int OrigIo = -1;

            public int OrigPg = -1;

            public uint[] OrigCpuSets;

            public uint[] AutomaticLayoutSets;

            public bool AutomaticLayoutYielded;

            public bool AutomaticLayoutRestoring;

            public int AutomaticLayoutFailures;

            public long AutomaticLayoutRetryAt;

            public ulong SqueezeAff;

            public bool BackgroundPlacementOwned;

            // 本轮收核已统一落盘的目标 以及没收成时要撤回的原记账
            public ulong SqueezePrepared, SqueezePriorApplied, SqueezePriorPrevious;
            public bool SqueezePriorOwned;

            // 后台 Job 回执继续独占亲和性恢复所有权 中性化后也不提前转交
            public bool BackgroundJobPlacement, BackgroundJobActive;
            public int BackgroundPid;
            public GameAffinityJobLease BackgroundJobs;
            // 资源 Job 写了限制时记它的名字 跟着日志落盘 崩溃后按名字解除
            public string ResourceJobName;
            internal FocusJobReceipt FocusJob;
            public bool ResourceJobMayHaveIo;
            // 优先级锁已解除后先归还进程字段 归还完成的回执只负责磁盘限额
            public bool ResourceJobRestoringProcess, ResourceJobOnlyIo;
            // 本方开始压这个进程的时间 用 FILETIME 只有之后新建的子孙才可能继承到被压的值 崩溃恢复载入的条目为 0
            public long PressedSince;
            public string BackgroundAffinityDetail;

            // Reasons 清空后及持久日志中 仍保留反作弊放置所有权
            public bool AntiCheatPlacementExternal;

            public bool LegacyPlacementDebt;

            public bool BackgroundPlacementVerified;

            public bool BackgroundRestorePending;

            // 仅保留到已释放的后台所有权完成恢复或重新应用
            public bool BackgroundReleaseDebt;

            public ulong BackgroundApplied;

            public ulong BackgroundPrevious;


            public bool SqueezeRefused;

            public int SqueezeFailures;

            public long SqueezeRetryAt;

            public bool GaveUp;

            public bool GaveUpRestored;

            public int OrigGpu = -1;

            public GpuPriorityLease GpuLease = new GpuPriorityLease();

            public int OrigQoSControl = -1;

            public int OrigQoSState = -1;

            public int OrigBoost = -1;

            public long Creation;

            public SuppressionLevel Level;

            public SuppressionLevel AntiCheatLevel;

            public SuppressionLevel BackgroundLevel;

            public bool Applied;

            public SuppressReason Reasons;

            public int ProtectedRetries;

            public long NextRetryTicks;

            public long NextReconcileTicks;

            public int ReconcileFailures;

            public int FastReconcileRemaining;

            // 这个进程已经用掉的快速复查轮数 程序反复改回设置时 不再每 4 秒重压一次
            public int FastReconcileArms;

            public long AntiCheatCorrectionWindow;

            public int AntiCheatCorrections;

            public bool Journaled;

            public bool RestoreInFlight;
        }

        internal enum RestoreResult
        {
            Restored,
            Gone,
            Protected
        }

        internal const string SelfProtectedDetail = "self-protected";

        public const string StateFileName = "Pavise.suppression.state";

        internal const string FailureAction = "BackgroundSuppression";


        private const int ProtectedBackoffMax = 8;





        private static readonly IAutomaticLayoutPlatform automaticLayoutPlatform = new AutomaticLayoutPlatform();

        private readonly object sync = new object();

        private readonly object batchGate = new object();

        private readonly Dictionary<int, Entry> map = new Dictionary<int, Entry>();

        private readonly GameAffinityJobLease backgroundAffinityJobs = new GameAffinityJobLease();
        private bool backgroundJobJournalPending;
        private bool backgroundJobsStopCompleted;
        private readonly Dictionary<string, FailureBudget> backgroundJobJournalFailures = new Dictionary<string, FailureBudget>();

        private ulong throttleMask;

        private readonly ulong allMask;

        private readonly string journalPath;

        private bool marked;

        private int batchDepth;

        private int journalDefer;

        private bool batchJournalDirty;

        private readonly Dictionary<int, string> batchApply = new Dictionary<int, string>();

        private readonly Dictionary<int, bool> batchApplyResults = new Dictionary<int, bool>();

        private readonly Dictionary<int, string> batchApplyErrors = new Dictionary<int, string>();

        private long applyOperations;

        [ThreadStatic]
        private static string lastApplyError;

        private int lastThrottledCount;

        private readonly Dictionary<string, int[]> lastGroupCounts = new Dictionary<string, int[]>(StringComparer.OrdinalIgnoreCase);
        private long groupCountsVersion;
        private long publishedGroupCountsVersion = -1;

        private void InvalidateGroupCounts()
        {
            Interlocked.Increment(ref groupCountsVersion);
        }

        private static bool SameCountContribution(Entry first, Entry second)
        {
            bool a = first != null && (first.Reasons & SuppressReason.AntiCheat) != 0;
            bool b = second != null && (second.Reasons & SuppressReason.AntiCheat) != 0;
            return a == b && (!a || (SameName(first.Group ?? "", second.Group ?? "")
                && (first.OrigPri != uint.MaxValue && first.Applied) == (second.OrigPri != uint.MaxValue && second.Applied)));
        }

        private void SetEntryLocked(int pid, Entry entry)
        {
            Entry previous;
            map.TryGetValue(pid, out previous);
            bool changed = !SameCountContribution(previous, entry);
            if (previous != null) previous.CountOwner = null;
            map[pid] = entry;
            entry.CountOwner = this;
            entry.AccountingPid = pid;
            EnsureBackgroundAccountingLocked(pid, entry);
            if (changed) InvalidateGroupCounts();
        }

        private void RemoveEntryLocked(int pid)
        {
            Entry previous;
            if (!map.TryGetValue(pid, out previous)) return;
            map.Remove(pid);
            previous.CountOwner = null;
            if (!SameCountContribution(previous, null)) InvalidateGroupCounts();
        }

        private static readonly Dictionary<string, long> protectedLogTimes = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);

        internal bool EnforceBackgroundAffinity;

        // 默认使用进程亲和性与恢复日志 避免为每个普通后台目标启动独立守护
        internal bool BackgroundJobBackend = false;

        internal bool BackgroundReleasePending
        {
            get
            {
                lock (sync)
                {
                    if (backgroundJobJournalPending || backgroundAffinityJobs.HasPending) return true;
                    foreach (Entry entry in map.Values)
                        if ((entry.Reasons & SuppressReason.Background) != 0 || entry.BackgroundReleaseDebt || entry.BackgroundRestorePending
                            || (entry.Reasons == SuppressReason.None && entry.BackgroundPlacementOwned)) return true;
                    return false;
                }
            }
        }

        public string LastApplyError
        {
            get
            {
                return lastApplyError;
            }
            private set
            {
                lastApplyError = value;
            }
        }

        public ulong ThrottleMask
        {
            get
            {
                return throttleMask;
            }
        }

        internal long ApplyOperations
        {
            get
            {
                return Interlocked.Read(ref applyOperations);
            }
        }

        public SuppressionCore()
            : this(null)
        {
        }

        public SuppressionCore(string statePath)
        {
            throttleMask = CpuTopology.ThrottleMask;
            allMask = CpuTopology.AllMask;
            journalPath = statePath;
            RemoveRetiredOrdinaryAttempts(statePath);
            LoadJournal();
        }

        private static void RemoveRetiredOrdinaryAttempts(string statePath)
        {
            if (string.IsNullOrEmpty(statePath)) return;
            foreach (string suffix in new[] { ".once", ".once.tmp", ".once.stale.bak" })
            {
                try { System.IO.File.Delete(statePath + suffix); }
                catch (System.IO.DirectoryNotFoundException) { }
                catch (Exception error) { Logger.LogFailure(Lang.T("log.suppressioncorerecovery.2"), error); }
            }
        }

        public bool HasReason(int pid, SuppressReason reason)
        {
            lock (sync)
            {
                Entry entry;
                return map.TryGetValue(pid, out entry) && (entry.Reasons & reason) != 0;
            }
        }

        public bool IsThrottled(int pid)
        {
            lock (sync)
            {
                Entry entry;
                return map.TryGetValue(pid, out entry) && entry.OrigPri != uint.MaxValue && entry.Applied;
            }
        }

        public SuppressionLevel LevelOf(int pid)
        {
            lock (sync)
            {
                Entry entry;
                return map.TryGetValue(pid, out entry) ? entry.Level : SuppressionLevel.None;
            }
        }

        public SuppressionLevel LevelOf(int pid, SuppressReason reason)
        {
            lock (sync)
            {
                Entry entry;
                if (!map.TryGetValue(pid, out entry))
                {
                    return SuppressionLevel.None;
                }
                SuppressionLevel suppressionLevel = SuppressionLevel.None;
                if ((reason & SuppressReason.AntiCheat) != 0)
                {
                    suppressionLevel = entry.AntiCheatLevel;
                }
                if ((reason & SuppressReason.Background) != 0 && entry.BackgroundLevel > suppressionLevel)
                {
                    suppressionLevel = entry.BackgroundLevel;
                }
                return suppressionLevel;
            }
        }

        public bool AnyWith(SuppressReason reason)
        {
            lock (sync)
            {
                foreach (KeyValuePair<int, Entry> item in map)
                {
                    if ((item.Value.Reasons & reason) != 0)
                    {
                        return true;
                    }
                }
            }
            return false;
        }

        public string NameOf(int pid)
        {
            lock (sync)
            {
                Entry entry;
                return map.TryGetValue(pid, out entry) ? entry.Name : null;
            }
        }

        internal string PathOf(int pid)
        {
            lock (sync)
            {
                Entry entry;
                return map.TryGetValue(pid, out entry) ? entry.ImagePath : null;
            }
        }

        public long CreationOf(int pid)
        {
            lock (sync)
            {
                Entry entry;
                return map.TryGetValue(pid, out entry) ? entry.Creation : 0;
            }
        }

        public List<int> PidsWith(SuppressReason reason)
        {
            List<int> pids = new List<int>();
            lock (sync)
            {
                foreach (KeyValuePair<int, Entry> item in map)
                {
                    if ((item.Value.Reasons & reason) != 0)
                    {
                        pids.Add(item.Key);
                    }
                }
                return pids;
            }
        }

        internal KeyValuePair<int, long>[] CaptureAppliedActivity()
        {
            lock (sync)
            {
                var result = new List<KeyValuePair<int, long>>();
                foreach (KeyValuePair<int, Entry> item in map)
                    if (item.Value.Reasons != SuppressReason.None && item.Value.OrigPri != uint.MaxValue
                        && item.Value.Applied && !item.Value.RestoreInFlight)
                        result.Add(new KeyValuePair<int, long>(item.Key, item.Value.Creation));
                return result.ToArray();
            }
        }

        public int CountThrottled(SuppressReason reason)
        {
            if (!Monitor.TryEnter(sync, 15))
            {
                return Volatile.Read(ref lastThrottledCount);
            }
            try
            {
                int count = CountThrottledLocked(reason);
                if (reason == SuppressReason.Background) Volatile.Write(ref lastThrottledCount, count);
                return count;
            }
            finally
            {
                Monitor.Exit(sync);
            }
        }

        public int ThrottledCountCached()
        {
            return Volatile.Read(ref lastThrottledCount);
        }

        private int CountThrottledLocked(SuppressReason reason)
        {
            int processedCount = 0;
            foreach (KeyValuePair<int, Entry> item in map)
            {
                if ((item.Value.Reasons & reason) != 0 && item.Value.OrigPri != uint.MaxValue && item.Value.Applied)
                {
                    processedCount++;
                }
            }
            return processedCount;
        }

        private void RefreshThrottledCacheLocked()
        {
            Volatile.Write(ref lastThrottledCount, CountThrottledLocked(SuppressReason.Background));
        }

        private void RefreshGroupCountsLocked()
        {
            long version = Interlocked.Read(ref groupCountsVersion);
            if (version == publishedGroupCountsVersion) return;
            Dictionary<string, int[]> groupCounts = new Dictionary<string, int[]>(StringComparer.OrdinalIgnoreCase);
            foreach (KeyValuePair<int, Entry> item in map)
            {
                if ((item.Value.Reasons & SuppressReason.AntiCheat) != 0)
                {
                    string key = item.Value.Group ?? "";
                    int[] counts;
                    if (!groupCounts.TryGetValue(key, out counts))
                    {
                        counts = (groupCounts[key] = new int[2]);
                    }
                    if (item.Value.OrigPri == uint.MaxValue || !item.Value.Applied)
                    {
                        counts[1]++;
                    }
                    else
                    {
                        counts[0]++;
                    }
                }
            }
            lock (lastGroupCounts)
            {
                foreach (KeyValuePair<string, int[]> group in groupCounts)
                {
                    lastGroupCounts[group.Key] = group.Value;
                }
                foreach (string groupKey in new List<string>(lastGroupCounts.Keys))
                {
                    if (!groupCounts.ContainsKey(groupKey))
                    {
                        lastGroupCounts[groupKey] = new int[2];
                    }
                }
            }
            publishedGroupCountsVersion = version;
        }

        public void AntiCheatGroupCountsCached(string groupKey, out int throttled, out int protectedCnt)
        {
            if (Monitor.TryEnter(sync))
            {
                try { RefreshGroupCountsLocked(); }
                finally { Monitor.Exit(sync); }
            }
            int antiCheatGroupCountsCachedValue = 0;
            int antiCheatGroupCountsCachedValue2 = 0;
            lock (lastGroupCounts)
            {
                int[] counts;
                if (lastGroupCounts.TryGetValue(groupKey ?? "", out counts))
                {
                    antiCheatGroupCountsCachedValue = counts[0];
                    antiCheatGroupCountsCachedValue2 = counts[1];
                }
            }
            throttled = antiCheatGroupCountsCachedValue;
            protectedCnt = antiCheatGroupCountsCachedValue2;
        }

        public void AntiCheatGroupCounts(string groupKey, out int throttled, out int protectedCnt)
        {
            int processedCount = 0;
            int processedCount2 = 0;
            string key = groupKey ?? "";
            if (!Monitor.TryEnter(sync, 15))
            {
                lock (lastGroupCounts)
                {
                    int[] counts;
                    if (lastGroupCounts.TryGetValue(key, out counts))
                    {
                        processedCount = counts[0];
                        processedCount2 = counts[1];
                    }
                }
                throttled = processedCount;
                protectedCnt = processedCount2;
                return;
            }
            try
            {
                foreach (KeyValuePair<int, Entry> item in map)
                {
                    if ((item.Value.Reasons & SuppressReason.AntiCheat) != 0 && SameName(item.Value.Group, groupKey))
                    {
                        if (item.Value.OrigPri == uint.MaxValue || !item.Value.Applied)
                        {
                            processedCount2++;
                        }
                        else
                        {
                            processedCount++;
                        }
                    }
                }
                lock (lastGroupCounts)
                {
                    lastGroupCounts[key] = new int[2] { processedCount, processedCount2 };
                }
                // 直接查询区分 null 和空值 完整缓存会将二者合并
                if (string.IsNullOrEmpty(groupKey)) publishedGroupCountsVersion = -1;
            }
            finally
            {
                Monitor.Exit(sync);
            }
            throttled = processedCount;
            protectedCnt = processedCount2;
        }

        private static bool ShouldLogProtected(string name)
        {
            long ticks = DateTime.UtcNow.Ticks;
            lock (protectedLogTimes)
            {
                string key = name ?? "";
                long lastLoggedAt;
                if (protectedLogTimes.TryGetValue(key, out lastLoggedAt) && ticks - lastLoggedAt < TimeSpan.FromMinutes(10.0).Ticks)
                {
                    return false;
                }
                protectedLogTimes[key] = ticks;
                return true;
            }
        }
    }
}
