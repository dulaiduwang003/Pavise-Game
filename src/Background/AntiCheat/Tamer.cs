using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;

namespace PaviseApp
{
    // 对局中开启逐游戏开关时压制通过身份核验的 ACE 进程
    // 没有对局也没有在管对象时一直阻塞在唤醒事件上 不读进程快照 不查服务表 也不做别的周期系统调用
    internal class Tamer
    {
        private sealed class AcquireRequest
        {
            public int Pid;

            public string Name;

            public string Group;

            public long Birth;

            public int Session;

            public int ServicePid;

            public long ServiceBirth;


            public AcquireResult Result;

            public string FailureDetail;
        }

        internal const int OverflowSweepIntervalMs = 8000;

        internal const int FailedSweepRetryMs = 1000;

        internal const int SessionWaitMs = 8000;

        internal const int JobAuditIntervalMs = 30000;

        internal const int ProcessAuditIntervalMs = 5000;

        internal const int AdmissionAttemptLimit = 3;

        internal const int ObservationIntervalMs = 30000;

        // 暂停后还有恢复债务时的有限唤醒次数 用完后等下一次外部唤醒
        internal const int SuspendedWakeLimit = 12;

        private sealed class SweepRetryPhase
        {
            internal int Failures;
            internal long NotBefore;
            internal int CaptureFailures;
            internal long CaptureNotBefore;
        }
        private readonly Dictionary<string, SweepRetryPhase> sweepRetryPhases = new Dictionary<string, SweepRetryPhase>(StringComparer.Ordinal);
        private readonly Dictionary<int, long> sweepEventBirths = new Dictionary<int, long>();
        private readonly HashSet<string> sweepObservedEvents = new HashSet<string>(StringComparer.Ordinal);
        private long sweepEventPhase;
        private string sweepPhaseKey;
        private string sweepConfigurationKey;
        private SweepRetryPhase captureRetryPhase = new SweepRetryPhase();
        private ProcessSnapshot iterationSnapshot;
        private bool iterationCaptureAttempted;

        private ProcessSnapshot CaptureSweepSnapshot()
        {
            if (iterationCaptureAttempted) return iterationSnapshot;
            iterationCaptureAttempted = true;
            if (captureRetryPhase.CaptureFailures >= 3 || DateTime.UtcNow.Ticks < captureRetryPhase.CaptureNotBefore) return null;
            try { iterationSnapshot = CaptureProcesses(); } catch { iterationSnapshot = null; }
            if (iterationSnapshot == null)
            {
                captureRetryPhase.CaptureFailures++;
                captureRetryPhase.CaptureNotBefore = DateTime.UtcNow.AddMilliseconds(FailedSweepRetryMs).Ticks;
                Logger.Info(() => Logger.Format("反作弊引擎快照：尝试={0}/3；观察与扫描共用失败采样预算", "Anti-cheat engine snapshot: attempt={0}/3; failed capture shared by observation and sweep", captureRetryPhase.CaptureFailures));
            }
            else { captureRetryPhase.CaptureFailures = 0; captureRetryPhase.CaptureNotBefore = 0; }
            return iterationSnapshot;
        }

        private SweepRetryPhase SelectSweepRetryPhase(List<ProcessChange> changes, out bool changed)
        {
            Dictionary<string, string> active = BuildActive();
            if (changes != null)
            {
                foreach (ProcessChange change in changes)
                {
                    long birth;
                    string group;
                    AcquireRequest request;
                    if (change.Kind == ProcessChangeKind.Started)
                    {
                        if (string.IsNullOrEmpty(change.Name) || !active.TryGetValue(change.Name, out group)
                            || !TryBuildAcquireRequest(change.Pid, change.Name, group, out request) || request.Birth <= 0) continue;
                        birth = request.Birth;
                        sweepEventBirths[change.Pid] = birth;
                    }
                    else
                    {
                        if (!sweepEventBirths.TryGetValue(change.Pid, out birth))
                        {
                            string name = core.NameOf(change.Pid);
                            if (name == null || !active.ContainsKey(name)) continue;
                            birth = core.CreationOf(change.Pid);
                        }
                        if (birth <= 0 || IsPidCurrentlyAlive(change.Pid)) continue;
                        core.ObserveTargetExit(change.Pid, birth);
                    RemovePendingAdmission(change.Pid, birth);
                    admissionServiceReads.Remove(change.Pid + ":" + birth);
                    }
                    // 序号不能单独确认进程身份 重放通知不能补充预算
                    string identity = change.Pid + "/" + birth + "/" + change.Kind;
                    if (sweepObservedEvents.Add(identity)) sweepEventPhase++;
                }
            }
            var names = new List<string>(active.Keys);
            names.Sort(StringComparer.OrdinalIgnoreCase);
            string configuration = (governanceContextKey ?? "") + "\n" + string.Join("\n", names.ToArray());
            string key = configuration + "\nevent:" + sweepEventPhase;
            SweepRetryPhase previous;
            bool recovering = sweepPhaseKey != null && sweepRetryPhases.TryGetValue(sweepPhaseKey, out previous) && previous.Failures > 0;
            changed = configuration != sweepConfigurationKey || (recovering && key != sweepPhaseKey);
            sweepConfigurationKey = configuration;
            sweepPhaseKey = key;
            SweepRetryPhase phase;
            if (!sweepRetryPhases.TryGetValue(key, out phase)) sweepRetryPhases[key] = phase = new SweepRetryPhase();
            return phase;
        }

        private sealed class PendingAdmission
        {
            internal AcquireRequest Request;
            internal string BudgetKey;
            internal long Next;
        }
        private readonly Dictionary<string, PendingAdmission> pendingAdmissions = new Dictionary<string, PendingAdmission>(StringComparer.Ordinal);
        private readonly Dictionary<string, int> admissionAttempts = new Dictionary<string, int>(StringComparer.Ordinal);
        private int admissionGeneration, observedAdmissionGeneration;
        private string admissionContext;

        private void RefreshPendingAdmissionSession()
        {
            int generation = Interlocked.CompareExchange(ref admissionGeneration, 0, 0);
            if (generation == observedAdmissionGeneration && admissionContext == governanceContextKey) return;
            pendingAdmissions.Clear();
            observedAdmissionGeneration = generation;
            admissionContext = governanceContextKey;
        }

        private void RemovePendingAdmission(int pid, long birth)
        { pendingAdmissions.Remove(pid + ":" + birth); }

        private void TrackPendingAdmission(AcquireRequest request, AntiCheatAffinityGameContext context, string reason)
        {
            if (request == null) return;
            string key = request.Pid + ":" + request.Birth;
            if (context == null || !IsGroupEnabled(request.Group) || request.ServicePid <= 0 || request.ServiceBirth <= 0)
            { pendingAdmissions.Remove(key); return; }
            if (reason == "image-path-unavailable")
            {
                pendingAdmissions.Remove(key);
                GovernanceRead image = GovernanceReadOf(request.ServicePid, request.ServiceBirth);
                if (!image.ImageAdmissionWarned)
                {
                    image.ImageAdmissionWarned = true;
                    Logger.Warn(Logger.Format("反作弊服务映像路径不可用，跳过准入：目标={0} 进程编号={1}/{2} 服务编号={3}/{4}",
                        "Anti-cheat service image path unavailable; admission skipped: target={0} pid={1}/{2} servicePid={3}/{4}",
                        request.Name, request.Pid, request.Birth, request.ServicePid, request.ServiceBirth));
                }
                return;
            }
            if (reason != "running-services-unavailable" && reason != "process-not-in-running-services")
            { pendingAdmissions.Remove(key); return; }
            foreach (string old in new List<string>(pendingAdmissions.Keys))
                if (pendingAdmissions[old].Request.Pid == request.Pid && old != key) pendingAdmissions.Remove(old);
            string serviceKey = request.ServicePid + ":" + request.ServiceBirth;
            GovernanceRead read = GovernanceReadOf(request.ServicePid, request.ServiceBirth);
            admissionServiceReads[serviceKey] = read;
            int attempts;
            string budgetKey = context.Key + "|" + key;
            admissionAttempts.TryGetValue(budgetKey, out attempts);
            if (attempts >= AdmissionAttemptLimit)
            {
                if (pendingAdmissions.Remove(key) && read.ServiceFailures > 0)
                    Logger.Warn(Logger.Format("反作弊服务表未核实，已停止准入重试：目标={0} 进程编号={1}/{2} 服务编号={3}/{4} 尝试={5}/{6} 查询失败={7} 原因={8}",
                        "Anti-cheat service table unverified; admission retries stopped: target={0} pid={1}/{2} servicePid={3}/{4} attempt={5}/{6} queryFailures={7} reason={8}",
                        request.Name, request.Pid, request.Birth, request.ServicePid, request.ServiceBirth, attempts, AdmissionAttemptLimit, read.ServiceFailures, reason));
                return;
            }
            if (pendingAdmissions.ContainsKey(key)) return;
            if (attempts == 0) admissionAttempts[budgetKey] = 1;
            sweepEventBirths[request.Pid] = request.Birth;
            pendingAdmissions[key] = new PendingAdmission { Request = request, BudgetKey = budgetKey,
                Next = DateTime.UtcNow.AddMilliseconds(ProcessAuditIntervalMs).Ticks };
        }

        private void RetryPendingAdmissions()
        {
            long now = DateTime.UtcNow.Ticks;
            var requests = new List<AcquireRequest>();
            foreach (string key in new List<string>(pendingAdmissions.Keys))
            {
                PendingAdmission pending = pendingAdmissions[key];
                if (now < pending.Next) continue;
                AcquireRequest request = pending.Request;
                string name; long birth; int session;
                if (!IsGroupEnabled(request.Group) || !ReadGovernanceIdentity(request.Pid, out name, out birth, out session)
                    || birth != request.Birth || !string.Equals(name, request.Name, StringComparison.OrdinalIgnoreCase))
                { pendingAdmissions.Remove(key); continue; }
                int attempts = admissionAttempts[pending.BudgetKey];
                if (attempts >= AdmissionAttemptLimit) { pendingAdmissions.Remove(key); continue; }
                admissionAttempts[pending.BudgetKey] = attempts + 1;
                pending.Next = now + TimeSpan.FromMilliseconds(ProcessAuditIntervalMs).Ticks;
                GovernanceRead read = GovernanceReadOf(request.ServicePid, request.ServiceBirth);
                if ((read.Services == null || read.Services.Count == 0) && read.ServiceQueries + read.ServiceFailures < AdmissionAttemptLimit
                    && now >= read.LastServiceQuery + TimeSpan.FromMilliseconds(ProcessAuditIntervalMs).Ticks)
                { read.Services = null; read.NextServiceQuery = 0; }
                requests.Add(request);
            }
            ApplyBatch(requests, null);
        }

        private long PendingAdmissionDeadline(long otherwise)
        {
            foreach (PendingAdmission pending in pendingAdmissions.Values)
                if (pending.Next < otherwise) otherwise = pending.Next;
            return otherwise;
        }

        private readonly object sync = new object();

        private readonly object engineSync = new object();

        private readonly Dictionary<string, bool> enabled = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        private volatile Dictionary<string, bool> forwardEnabled = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);

        private readonly object eventSync = new object();

        private readonly List<ProcessChange> pendingChanges = new List<ProcessChange>();

        private readonly AutoResetEvent kick = new AutoResetEvent(true);

        private readonly SuppressionCore core;

        private readonly int selfPid;

        private readonly int selfSession;

        private volatile bool stopping;

        private readonly Dictionary<int, long> recordedProcesses = new Dictionary<int, long>();

        private int processEventsAvailable;

        private long panicUntilUtcTicks;

        private int fullSweepRequested = 1;

        private int overflowSweepRequested;

        // 工作线程每轮结束时发布 不需要进程变化时通知直接丢弃 不唤醒线程
        private volatile bool listening = true;

        private volatile HashSet<int> relevantPids = new HashSet<int>();

        private int suspendedWakes;

        private int loopIterations;

        private Thread worker;

        internal Func<AntiCheatAffinityGameContext> AffinityGameContext;
        internal Func<long> AuditTicks = delegate { return DateTime.UtcNow.Ticks; };
        // 当前对局 为空表示不在对局 false 表示对局中没开压制 true 表示开了 未接入时保持手动控制 供隔离测试使用
        internal Func<bool?> SessionChoice;
        // 测试接缝 生产中就是系统快照和 SCM 服务表
        internal Func<ProcessSnapshot> CaptureProcesses = ProcessSnapshotSource.Capture;
        internal Func<List<KeyValuePair<string, int>>> QueryServices = SvcQuery.RunningServices;
        private AntiCheatAffinityRuntime affinityRuntime;
        internal Action AceCoreMarkersChanged;

        private sealed class AceCoreMarkers
        {
            internal readonly string Session, Jobs;
            internal readonly ulong Mask;
            internal AceCoreMarkers(string session, ulong mask, string jobs) { Session = session; Mask = mask; Jobs = jobs; }
        }

        private volatile AceCoreMarkers aceCoreMarkers = new AceCoreMarkers(null, 0, "");

        internal ulong ReadVerifiedAceCoreMask(string session)
        {
            AceCoreMarkers placement = aceCoreMarkers;
            return placement.Session == session ? placement.Mask : 0;
        }

        private void PublishAceCoreMarkers(AntiCheatAffinityGameContext context, List<AntiCheatAffinityTarget> targets = null)
        {
            string session = context == null ? null : context.Key;
            ulong mask = context == null ? 0 : affinityRuntime.VerifiedAceCoreMask(session);
            List<string> jobs = new List<string>();
            if (context != null)
                foreach (AntiCheatAffinityTarget target in targets)
                    if (string.Equals(target.Group, "ACE", StringComparison.OrdinalIgnoreCase) && core.AntiCheatJobLocked(target.Pid, target.Birth))
                        jobs.Add(target.Key);
            jobs.Sort(StringComparer.Ordinal);
            string membership = string.Join(";", jobs);
            AceCoreMarkers previous = aceCoreMarkers;
            if (previous.Session == session && previous.Mask == mask && previous.Jobs == membership) return;
            aceCoreMarkers = new AceCoreMarkers(session, mask, membership);
            Action changed = AceCoreMarkersChanged;
            if (changed != null) changed();
        }
        private bool affinityFastWake;
        private long nextAuditTicks;
        private int auditResetRequested;
        private string auditLayoutKey;
        private readonly Dictionary<string, long> nextTargetAudits = new Dictionary<string, long>(StringComparer.Ordinal);
        private bool affinityShutdownOk = true;
        private string governanceContextKey;

        internal const int ContextWakeLimit = 30;

        private int contextWakes;

        internal int LoopIterations { get { return Interlocked.CompareExchange(ref loopIterations, 0, 0); } }

        internal int ServiceQueries { get { return Interlocked.CompareExchange(ref serviceQueryCount, 0, 0); } }

        public bool Paused
        {
            get
            {
                lock (sync)
                {
                    foreach (AcGroup group in AntiCheatCatalog.Groups)
                    {
                        bool on;
                        if (group.Suppressible && enabled.TryGetValue(group.Key, out on) && on) return false;
                    }
                    return true;
                }
            }
        }

        public bool ProcessEventsAvailable
        {
            get
            {
                return Interlocked.CompareExchange(ref processEventsAvailable, 0, 0) != 0;
            }
            set
            {
                int setProcessEventsAvailableValue = (value ? 1 : 0);
                if (Interlocked.Exchange(ref processEventsAvailable, setProcessEventsAvailableValue) != setProcessEventsAvailableValue)
                {
                    Poke();
                }
            }
        }

        public Tamer(SuppressionCore core)
        {
            this.core = core;
            using (System.Diagnostics.Process process = System.Diagnostics.Process.GetCurrentProcess())
            {
                selfPid = process.Id;
                try
                {
                    selfSession = process.SessionId;
                }
                catch
                {
                    selfSession = -1;
                }
            }
            // 启动时一律不压制 等对局按游戏开关开启
            foreach (AcGroup acGroup in AntiCheatCatalog.Groups)
            {
                enabled[acGroup.Key] = false;
            }
            forwardEnabled = new Dictionary<string, bool>(enabled, StringComparer.OrdinalIgnoreCase);
            core.AntiCheatForwardAdmission = delegate(string group, SuppressionLevel level)
            {
                bool on;
                return !stopping && DateTime.UtcNow.Ticks >= Interlocked.Read(ref panicUntilUtcTicks)
                    && group != null && forwardEnabled.TryGetValue(group, out on) && on
                    && level == AntiCheatModes.Level;
            };
        }

        public bool IsGroupEnabled(string key)
        {
            lock (sync)
            {
                bool value;
                return enabled.TryGetValue(key, out value) && value;
            }
        }

        public bool PanicRestore()
        {
            Interlocked.Exchange(ref panicUntilUtcTicks, DateTime.UtcNow.AddSeconds(4.0).Ticks);
            RevokeRuntimeWrites();
            Interlocked.Exchange(ref fullSweepRequested, 1);
            kick.Set();
            lock (engineSync)
            {
                return ReleaseAll(Lang.T("t.gamemode.42"));
            }
        }

        public void SetGroupEnabled(string key, bool on)
        {
            if (SetGroupEnabledCore(key, on)) Poke();
        }

        // 工作线程同步对局开关时直接调用 不唤醒自己 本轮按新开关接着执行
        private bool SetGroupEnabledCore(string key, bool on)
        {
            AcGroup acGroup = Array.Find(AntiCheatCatalog.Groups, (AcGroup g) => string.Equals(g.Key, key, StringComparison.OrdinalIgnoreCase));
            if (acGroup != null && acGroup.Suppressible)
            {
                if (!on)
                {
                    // 先发布只读资格快照 再撤销旧代 之后的周期不能借旧资格重新准入
                    lock (sync)
                    {
                        var next = new Dictionary<string, bool>(enabled, StringComparer.OrdinalIgnoreCase);
                        next[key] = false;
                        forwardEnabled = next;
                    }
                    RevokeRuntimeWrites(key);
                }
                bool changed;
                lock (sync)
                {
                    bool previous;
                    changed = !enabled.TryGetValue(key, out previous) || previous != on;
                    enabled[key] = on;
                    forwardEnabled = new Dictionary<string, bool>(enabled, StringComparer.OrdinalIgnoreCase);
                }
                if (changed) Interlocked.Exchange(ref auditResetRequested, 1);
                if (changed) Interlocked.Increment(ref admissionGeneration);
                if (changed) Logger.Info(() => Logger.Format("反作弊分组 {0} {1}", "Anti-cheat group {0} {1}", key, (on ? Logger.Text("开启压制", "suppression on") : Logger.Text("关闭压制", "suppression off"))));
                return true;
            }
            return false;
        }

        public int GroupState(string key)
        {
            if (Paused)
            {
                return 0;
            }
            lock (sync)
            {
                bool currentEnabled;
                if (!enabled.TryGetValue(key, out currentEnabled) || !currentEnabled)
                {
                    return 0;
                }
            }
            int throttled;
            int protectedCnt;
            core.AntiCheatGroupCountsCached(key, out throttled, out protectedCnt);
            if (throttled <= 0)
            {
                return 2;
            }
            return 1;
        }

        public void Start()
        {
            worker = new Thread(Loop);
            worker.IsBackground = true;
            worker.Start();
        }

        public bool Stop()
        {
            stopping = true;
            RevokeRuntimeWrites();
            kick.Set();
            Thread thread = worker;
            if (thread != null)
            {
                if (thread != Thread.CurrentThread)
                {
                    return thread.Join(6000) && affinityShutdownOk;
                }
                return false;
            }
            return true;
        }

        private void RevokeRuntimeWrites(string group = null)
        {
            core.RevokeAntiCheatRuntimeWrites(group);
            AntiCheatAffinityRuntime runtime = affinityRuntime;
            if (runtime != null) runtime.RevokeGroup(group);
        }

        public void Poke()
        {
            Interlocked.Exchange(ref fullSweepRequested, 1);
            Interlocked.Exchange(ref suspendedWakes, 0);
            listening = true;
            kick.Set();
        }

        public void NotifyProcessChanges(ProcessChangeBatch batch)
        {
            if (batch == null || !listening)
            {
                return;
            }
            bool queued = false;
            lock (eventSync)
            {
                if (batch.Overflowed)
                {
                    pendingChanges.Clear();
                    Interlocked.Exchange(ref overflowSweepRequested, 1);
                    queued = true;
                }
                else
                {
                    var relevant = new List<ProcessChange>();
                    foreach (ProcessChange processChange in batch.Changes)
                    {
                        if (processChange != null && processChange.Pid > 0 && RelevantChange(processChange))
                        {
                            relevant.Add(processChange);
                        }
                    }
                    if (pendingChanges.Count + relevant.Count > 512)
                    {
                        pendingChanges.Clear();
                        Interlocked.Exchange(ref overflowSweepRequested, 1);
                        queued = true;
                    }
                    else if (relevant.Count > 0)
                    {
                        pendingChanges.AddRange(relevant);
                        queued = true;
                    }
                }
            }
            if (queued) kick.Set();
        }

        // 只有反作弊进程的启动 以及本方在管或刚见过的进程的退出 才需要处理
        private bool RelevantChange(ProcessChange change)
        {
            if (!string.IsNullOrEmpty(change.Name) && AntiCheatCatalog.IsKnownProcess(change.Name)) return true;
            return change.Kind == ProcessChangeKind.Stopped && relevantPids.Contains(change.Pid);
        }

        private void Loop()
        {
            Logger.Log("ACE 压制引擎启动", "ACE suppression engine starting");
            affinityRuntime = new AntiCheatAffinityRuntime(core.PrepareAntiCheatAffinity, CheckAffinityAdmission)
            {
                BeforeRestore = delegate(int pid, long birth) { return core.ReleaseAntiCheatJob(pid, birth); },
                ForwardAdmission = delegate(AntiCheatAffinityTarget target, int maximumPhysicalCores)
                {
                    bool on;
                    return !stopping && DateTime.UtcNow.Ticks >= Interlocked.Read(ref panicUntilUtcTicks)
                        && target != null && target.Group != null && forwardEnabled.TryGetValue(target.Group, out on) && on
                        && maximumPhysicalCores == AntiCheatModes.CoreLimit;
                }
            };
            long nextFullSweepTicks = 0L;
            long nextOverflowSweepTicks = 0L;
            long nextObservationTicks = 0L;
            long failedSweepRetryNotBefore = 0L;
            bool wasInSession = false;
            while (!stopping)
            {
                Interlocked.Increment(ref loopIterations);
                bool suspended = true;
                bool engineWork = true;
                bool periodicSweep = false;
                try
                {
                    lock (engineSync)
                    {
                        long ticks = DateTime.UtcNow.Ticks;
                        bool panicCooldown = ticks < Interlocked.Read(ref panicUntilUtcTicks);
                        List<ProcessChange> changes = DrainProcessChanges();
                        bool fullSweep = false;
                        bool overflowSweep = false;
                        bool phaseChanged = false;
                        bool inSession = SyncSession();
                        RefreshGovernanceSession();
                        RefreshPendingAdmissionSession();
                        SweepRetryPhase retryPhase = SelectSweepRetryPhase(changes, out phaseChanged);
                        captureRetryPhase = retryPhase;
                        iterationSnapshot = null;
                        iterationCaptureAttempted = false;
                        iterationServices = null;
                        iterationServicesRead = false;
                        // 只读观察只在对局中做 对局开始时一次 之后跟着已有的唤醒最多每 30 秒一次
                        if (inSession && (!wasInSession || ticks >= nextObservationTicks))
                        {
                            nextObservationTicks = ticks + TimeSpan.FromMilliseconds(ObservationIntervalMs).Ticks;
                            try { ObserveRecordOnlyProcesses(CaptureSweepSnapshot()); } catch { }
                        }
                        wasInSession = inSession;
                        suspended = Paused || panicCooldown;
                        periodicSweep = inSession && (SessionChoice == null || governanceContextKey != null);
                        if (!suspended) RetryPendingAdmissions();
                        if (!suspended)
                        {
                            failedSweepRetryNotBefore = retryPhase.NotBefore;
                            if (phaseChanged) nextFullSweepTicks = retryPhase.NotBefore;
                            fullSweep = Interlocked.Exchange(ref fullSweepRequested, 0) != 0;
                            overflowSweep = Interlocked.Exchange(ref overflowSweepRequested, 0) != 0;
                        }
                        if (suspended)
                        {
                            // 没有在管对象和恢复债务时不必释放 空闲时不碰任何进程
                            if (HasEngineWork())
                            {
                                string reason = !Paused ? Logger.Text("紧急恢复冷却", "emergency restore cooldown")
                                    : inSession ? Logger.Text("当前对局已关闭 ACE 压制", "ACE suppression disabled for the current match")
                                    : Logger.Text("当前没有受管对局", "no managed match is active");
                                ReleaseAll(reason);
                            }
                        }
                        // 只有执行失败才消耗阶段预算 Poke 不能重置预算或截止时间
                        else if (retryPhase.Failures < 3 && ticks >= failedSweepRetryNotBefore
                            && (phaseChanged || (fullSweep && retryPhase.Failures == 0) || ((periodicSweep || retryPhase.Failures > 0) && ticks >= nextFullSweepTicks) || (overflowSweep && ticks >= nextOverflowSweepTicks)))
                        {
                            bool sweepSucceeded = false;
                            try
                            {
                                sweepSucceeded = Sweep();
                            }
                            finally
                            {
                                if (sweepSucceeded)
                                {
                                    failedSweepRetryNotBefore = 0L;
                                    retryPhase.Failures = 0;
                                    retryPhase.NotBefore = 0L;
                                    nextFullSweepTicks = DateTime.UtcNow.AddMilliseconds(FullSweepInterval(ProcessEventsAvailable)).Ticks;
                                    if (overflowSweep)
                                    {
                                        nextOverflowSweepTicks = DateTime.UtcNow.AddMilliseconds(8000.0).Ticks;
                                    }
                                }
                                else
                                {
                                    if (overflowSweep)
                                    {
                                        Interlocked.Exchange(ref overflowSweepRequested, 1);
                                    }
                                    retryPhase.Failures++;
                                    failedSweepRetryNotBefore = retryPhase.Failures >= 3 ? DateTime.MaxValue.Ticks : DateTime.UtcNow.AddMilliseconds(FailedSweepRetryMs).Ticks;
                                    retryPhase.NotBefore = failedSweepRetryNotBefore;
                                    string message = Logger.Format("反作弊引擎扫描恢复：阶段={0} 尝试={1}/3; {2}", "Anti-cheat engine sweep restore: phase={0} attempt={1}/3; {2}", sweepPhaseKey, retryPhase.Failures, (retryPhase.Failures >= 3 ? Logger.Text("已停止主动重试，进程事件继续运行", "further retries stopped; process events keep running") : "backoff"));
                                    if (retryPhase.Failures >= 3) Logger.Warn(message);
                                    else Logger.Info(message);
                                    nextFullSweepTicks = failedSweepRetryNotBefore;
                                    // 快照失败后 将已取出的事件重新入队 交给有界队列按原预算重试
                                    if (changes != null && changes.Count > 0)
                                        NotifyProcessChanges(new ProcessChangeBatch(changes.ToArray(), false));
                                }
                            }
                        }
                        else
                        {
                            if (overflowSweep)
                            {
                                Interlocked.Exchange(ref overflowSweepRequested, 1);
                            }
                            try
                            {
                                HandleProcessChanges(changes);
                            }
                            catch
                            {
                                // 使用完整快照校正部分批次 不立即自唤醒重放
                                Interlocked.Exchange(ref overflowSweepRequested, 1);
                                if (ticks >= failedSweepRetryNotBefore)
                                    failedSweepRetryNotBefore = DateTime.UtcNow.AddMilliseconds(FailedSweepRetryMs).Ticks;
                                retryPhase.NotBefore = failedSweepRetryNotBefore;
                                nextFullSweepTicks = failedSweepRetryNotBefore;
                                throw;
                            }
                        }
                        SyncAffinity(suspended);
                        engineWork = HasEngineWork();
                        PublishListening(inSession || !suspended || engineWork);
                    }
                    Logger.RepeatedRecovered("Tamer");
                }
                catch (Exception ex)
                {
                    Logger.RepeatedWarn("Tamer", Logger.Format("反作弊压制异常 {0}: {1}", "Anti-cheat suppression exception {0}: {1}", ex.GetType().Name, ex.Message), -1L);
                    engineWork = HasEngineWork();
                }
                int millisecondsTimeout;
                if (suspended)
                {
                    contextWakes = 0;
                    // 暂停时只为结清恢复债务做有限次数的退避唤醒 没有债务就一直等外部唤醒
                    int wakes = Interlocked.CompareExchange(ref suspendedWakes, 0, 0);
                    if (!engineWork || wakes >= SuspendedWakeLimit) millisecondsTimeout = Timeout.Infinite;
                    else
                    {
                        Interlocked.Increment(ref suspendedWakes);
                        millisecondsTimeout = (int)Math.Min(30000L, 1000L << Math.Min(wakes, 5));
                    }
                }
                else
                {
                    Interlocked.Exchange(ref suspendedWakes, 0);
                    if (!engineWork) millisecondsTimeout = ContextWait();
                    else
                    {
                        long now = DateTime.UtcNow.Ticks;
                        long due = nextAuditTicks > 0 ? nextAuditTicks : now + TimeSpan.FromMilliseconds(ProcessAuditIntervalMs).Ticks;
                        due = PendingAdmissionDeadline(due);
                        if (failedSweepRetryNotBefore > now && failedSweepRetryNotBefore < DateTime.MaxValue.Ticks && failedSweepRetryNotBefore < due) due = failedSweepRetryNotBefore;
                        if (Interlocked.CompareExchange(ref overflowSweepRequested, 0, 0) != 0)
                        {
                            long overflowDue = Math.Max(nextOverflowSweepTicks, failedSweepRetryNotBefore);
                            if (overflowDue > now && overflowDue < due) due = overflowDue;
                        }
                        millisecondsTimeout = (int)Math.Min(int.MaxValue, Math.Max(1L, (due - now + 9999) / 10000));
                    }
                    long sweepDeadline = Math.Max(nextFullSweepTicks, failedSweepRetryNotBefore);
                    if (periodicSweep && sweepDeadline > 0L && sweepDeadline < DateTime.MaxValue.Ticks)
                    {
                        int sweepTimeout = (int)Math.Min(int.MaxValue, Math.Max(1L, (sweepDeadline - DateTime.UtcNow.Ticks + 9999) / 10000));
                        if (millisecondsTimeout == Timeout.Infinite || sweepTimeout < millisecondsTimeout)
                            millisecondsTimeout = sweepTimeout;
                    }
                }
                kick.WaitOne(millisecondsTimeout);
            }
            affinityShutdownOk = ReleaseAll(Lang.T("t.gamemode.53"));
            if (affinityRuntime != null) affinityShutdownOk = affinityRuntime.Shutdown() && affinityShutdownOk;
        }

        private bool HasEngineWork()
        {
            AntiCheatAffinityRuntime runtime = affinityRuntime;
            return pendingAdmissions.Count != 0 || core.AnyWith(SuppressReason.AntiCheat) || core.AntiCheatResourceRecoveryPending
                || (runtime != null && runtime.PendingRecovery);
        }

        private void PublishListening(bool value)
        {
            var pids = new HashSet<int>(core.PidsWith(SuppressReason.AntiCheat));
            foreach (int pid in sweepEventBirths.Keys) pids.Add(pid);
            foreach (PendingAdmission pending in pendingAdmissions.Values) pids.Add(pending.Request.Pid);
            relevantPids = pids;
            listening = value;
        }

        internal static int AuditInterval(bool jobLocked)
        { return jobLocked ? JobAuditIntervalMs : ProcessAuditIntervalMs; }

        private void SyncAffinity(bool suspended)
        {
            AntiCheatAffinityGameContext context = suspended ? null : GovernanceContext();
            string layout = context == null ? "" : context.Key + "/" + context.Group + "/" + context.ProtectedMask + "/" + context.GameDomainMask + "/" + context.AvoidMask;
            bool resetAudits = Interlocked.Exchange(ref auditResetRequested, 0) != 0;
            if (layout != auditLayoutKey || resetAudits) { auditLayoutKey = layout; nextTargetAudits.Clear(); }
            long now = AuditTicks();
            Dictionary<string, string> activeGroups = BuildActive();
            List<AntiCheatAffinityTarget> targets = new List<AntiCheatAffinityTarget>();
            HashSet<int> pausedTargets = new HashSet<int>(), deferredTargets = new HashSet<int>();
            HashSet<string> current = new HashSet<string>(StringComparer.Ordinal);
            HashSet<int> audited = new HashSet<int>();
            foreach (int pid in core.PidsWith(SuppressReason.AntiCheat))
            {
                string name = core.NameOf(pid), group;
                long birth = core.CreationOf(pid);
                string key = pid + ":" + birth;
                AcquireRequest retained = new AcquireRequest { Pid = pid, Name = name, Birth = birth };
                if (suspended || name == null || !activeGroups.TryGetValue(name, out group))
                {
                    core.Release(pid, SuppressReason.AntiCheat);
                    continue;
                }
                current.Add(key);
                long due;
                if (nextTargetAudits.TryGetValue(key, out due) && now < due)
                {
                    targets.Add(new AntiCheatAffinityTarget { Pid = pid, Birth = birth, Name = name, Group = group });
                    deferredTargets.Add(pid);
                    continue;
                }
                audited.Add(pid);
                if (RetainedGovernanceUnknown(retained, context))
                {
                    if (affinityRuntime.MaintainsTarget(pid, birth))
                    {
                        targets.Add(new AntiCheatAffinityTarget { Pid = pid, Birth = birth, Name = name, Group = group });
                        pausedTargets.Add(pid);
                    }
                    continue;
                }
                if (CheckGovernanceAdmission(retained, context) != null)
                { core.Release(pid, SuppressReason.AntiCheat); current.Remove(key); continue; }
                if (!suspended && birth > 0 && name != null)
                    core.Reconcile(pid, name, SuppressReason.AntiCheat, true);
                if (birth > 0 && (core.IsThrottled(pid) || affinityRuntime.MaintainsTarget(pid, birth)) && name != null && activeGroups.TryGetValue(name, out group))
                {
                    targets.Add(new AntiCheatAffinityTarget { Pid = pid, Birth = birth, Name = name, Group = group });
                    if (core.AntiCheatJobLocked(pid, birth)) deferredTargets.Add(pid);
                }
            }
            if (targets.Count == 0) context = null;
            affinityRuntime.Tick(context, targets, AntiCheatModes.CoreLimit, pausedTargets, deferredTargets);
            core.RetryAntiCheatResourceRecovery();
            AntiCheatAffinityView[] views = affinityRuntime.Views;
            foreach (AntiCheatAffinityTarget target in targets)
            {
                if (!audited.Contains(target.Pid) || pausedTargets.Contains(target.Pid)) continue;
                ulong mask = 0;
                foreach (AntiCheatAffinityView view in views)
                    if (view.Pid == target.Pid && view.Birth == target.Birth && view.VerifiedMask != 0)
                    { mask = view.VerifiedMask; break; }
                core.EnsureAntiCheatJob(target.Pid, target.Birth, mask);
            }
            PublishAceCoreMarkers(context, targets);
            nextAuditTicks = 0;
            foreach (string key in new List<string>(nextTargetAudits.Keys))
                if (!current.Contains(key)) nextTargetAudits.Remove(key);
            foreach (int pid in core.PidsWith(SuppressReason.AntiCheat))
            {
                long birth = core.CreationOf(pid);
                string key = pid + ":" + birth;
                long due;
                if (audited.Contains(pid) || !nextTargetAudits.TryGetValue(key, out due))
                    nextTargetAudits[key] = due = now + TimeSpan.FromMilliseconds(AuditInterval(core.AntiCheatJobLocked(pid, birth))).Ticks;
                if (nextAuditTicks == 0 || due < nextAuditTicks) nextAuditTicks = due;
            }
            affinityFastWake = false;
        }

        private AntiCheatAffinityGameContext GovernanceContext()
        {
            try { return AffinityGameContext == null ? null : AffinityGameContext(); }
            catch { return null; }
        }

        // 对局开始时按游戏开关开启全部可压制分组 实际只压本局在运行且通过核验的那些
        // 退局 游戏退出或关掉开关时撤销本方写入并恢复 返回是否在对局中
        private bool SyncSession()
        {
            Func<bool?> provider = SessionChoice;
            if (provider == null) return !Paused;
            bool? choice;
            try { choice = provider(); }
            catch { choice = null; }
            bool on = choice.HasValue && choice.Value;
            foreach (AcGroup group in AntiCheatCatalog.Groups)
                if (group.Suppressible && on != IsGroupEnabled(group.Key)) SetGroupEnabledCore(group.Key, on);
            return choice.HasValue;
        }

        private void RefreshGovernanceSession()
        {
            AntiCheatAffinityGameContext context = GovernanceContext();
            string key = context == null ? null : context.Key;
            if (key == governanceContextKey) return;
            governanceContextKey = key;
            contextWakes = 0;
            Interlocked.Exchange(ref fullSweepRequested, 1);
        }

        // 对局刚开始时上下文还没稳定 只做有限次数的唤醒等它就绪
        private int ContextWait()
        {
            if (SessionChoice == null || governanceContextKey != null) return Timeout.Infinite;
            if (contextWakes < ContextWakeLimit) return contextWakes++ < 10 ? 1000 : ProcessAuditIntervalMs;
            if (contextWakes == ContextWakeLimit)
            {
                contextWakes++;
                Logger.Error("游戏上下文未就绪 已停止等待 本局未压制 ACE",
                    "Stopped waiting for the game context because it was not ready. ACE suppression was not applied this session.");
            }
            return Timeout.Infinite;
        }

        private sealed class GovernanceRead
        {
            internal List<KeyValuePair<string, int>> Services;
            internal int ServiceQueries, ServiceFailures;
            internal long NextServiceQuery, LastServiceQuery;
            internal string Path;
            internal int PathFailures;
            internal long NextPathRead;
            internal bool ImageAdmissionWarned;
        }

        private readonly Dictionary<string, GovernanceRead> governanceReads = new Dictionary<string, GovernanceRead>(StringComparer.Ordinal);
        private readonly Dictionary<string, GovernanceRead> admissionServiceReads = new Dictionary<string, GovernanceRead>(StringComparer.Ordinal);

        private List<KeyValuePair<string, int>> iterationServices;

        private bool iterationServicesRead;

        private int serviceQueryCount;

        private GovernanceRead GovernanceReadOf(int pid, long birth)
        {
            string key = pid.ToString(CultureInfo.InvariantCulture) + ":" + birth.ToString(CultureInfo.InvariantCulture);
            GovernanceRead read;
            if (admissionServiceReads.TryGetValue(key, out read)) return read;
            if (!governanceReads.TryGetValue(key, out read))
            {
                if (governanceReads.Count >= 256) PruneGovernanceReads(null);
                governanceReads[key] = read = new GovernanceRead();
            }
            return read;
        }

        private void PruneGovernanceReads(ProcessSnapshot snapshot)
        {
            if (snapshot == null) { governanceReads.Clear(); return; }
            var live = new HashSet<string>(StringComparer.Ordinal);
            foreach (ProcEntry entry in snapshot.Entries)
                live.Add(entry.Pid.ToString(CultureInfo.InvariantCulture) + ":" + entry.Creation.ToString(CultureInfo.InvariantCulture));
            foreach (string key in new List<string>(governanceReads.Keys))
                if (!live.Contains(key)) governanceReads.Remove(key);
        }

        // 服务表只在出现尚未核验的反作弊服务候选时读取 一轮最多读一次 结果按进程编号和创建时间缓存
        // 服务启动候选每五秒核验 缺席和读取失败共用三次准入预算
        private List<KeyValuePair<string, int>> ServicesFor(int pid, long birth)
        {
            if (pid <= 0 || birth <= 0) return null;
            GovernanceRead read = GovernanceReadOf(pid, birth);
            long now = DateTime.UtcNow.Ticks;
            if (admissionServiceReads.ContainsKey(pid + ":" + birth)
                && (read.ServiceQueries + read.ServiceFailures >= AdmissionAttemptLimit
                    || now < read.LastServiceQuery + TimeSpan.FromMilliseconds(ProcessAuditIntervalMs).Ticks)) return read.Services;
            bool recheck = read.Services != null && read.Services.Count == 0 && read.ServiceQueries < 2 && now >= read.NextServiceQuery;
            if (read.Services != null && !recheck) return read.Services;
            if (read.ServiceFailures >= 3 || now < read.NextServiceQuery) return read.Services;
            if (!iterationServicesRead)
            {
                iterationServicesRead = true;
                Interlocked.Increment(ref serviceQueryCount);
                Func<List<KeyValuePair<string, int>>> query = QueryServices;
                try { iterationServices = query == null ? null : query(); }
                catch { iterationServices = null; }
            }
            read.LastServiceQuery = now;
            if (iterationServices == null)
            {
                read.ServiceFailures++;
                read.NextServiceQuery = now + TimeSpan.FromMilliseconds(ProcessAuditIntervalMs).Ticks;
                Logger.Info(Logger.Format("反作弊服务表读取失败：进程编号={0} 失败次数={1}", "Anti-cheat service table read failed: pid={0} failures={1}", pid, read.ServiceFailures));
                return read.Services;
            }
            var rows = new List<KeyValuePair<string, int>>();
            foreach (KeyValuePair<string, int> service in iterationServices) if (service.Value == pid) rows.Add(service);
            read.ServiceQueries++;
            read.Services = rows;
            read.NextServiceQuery = rows.Count == 0 && read.ServiceQueries < 2 ? now + TimeSpan.FromSeconds(5).Ticks : long.MaxValue;
            return rows;
        }

        // 映像路径按进程编号和创建时间缓存 读失败最多三次
        private string GovernanceImageOf(int pid, long birth)
        {
            GovernanceRead read = GovernanceReadOf(pid, birth);
            if (read.Path != null) return read.Path;
            long now = DateTime.UtcNow.Ticks;
            if (read.PathFailures >= 3 || now < read.NextPathRead) return null;
            string path = null;
            try { path = ReadGovernanceImage(pid, birth); } catch { path = null; }
            if (string.IsNullOrEmpty(path))
            {
                read.PathFailures++;
                read.NextPathRead = now + TimeSpan.FromSeconds(2 * read.PathFailures).Ticks;
                Logger.Info(Logger.Format("反作弊映像路径读取失败：进程编号={0} 尝试={1}/3", "Anti-cheat image path read failed: pid={0} attempt={1}/3", pid, read.PathFailures));
                return null;
            }
            return read.Path = path;
        }

        // 会话 0 的服务以 SYSTEM 运行 不开调试权限读不到映像路径 也写不进资源字段
        private static string ReadGovernanceImage(int pid, long birth)
        {
            Native.TryEnableDebugPrivilege();
            IntPtr process = Native.OpenProcess(0x1000, false, pid);
            if (process == IntPtr.Zero) return null;
            try { return Native.QueryProcessIdentityState(process, birth) == 0 ? Native.ImagePath(process) : null; }
            finally { Native.CloseHandle(process); }
        }

        private static bool ReadGovernanceIdentity(int pid, out string name, out long birth, out int session)
        {
            name = null; birth = 0; session = -1;
            IntPtr process = Native.OpenProcess(0x101000, false, pid);
            if (process == IntPtr.Zero) return false;
            try
            {
                long cpu; ulong io;
                if (!Native.QueryProcessSample(process, out birth, out cpu, out io) || birth <= 0) return false;
                if (!Native.TryGetLiveProcessSessionId(process, pid, out session)) return false;
                name = Native.ImageName(process);
                return !string.IsNullOrEmpty(name);
            }
            catch { return false; }
            finally { Native.CloseHandle(process); }
        }

        // 已纳管对象读取暂时失败不等于退出或失去资格 暂停写入 待原身份和服务表可核验后继续
        private bool RetainedGovernanceUnknown(AcquireRequest request, AntiCheatAffinityGameContext context)
        {
            if (context == null || request == null || request.Birth <= 0) return false;
            if (context.GameAncestors == null) return true;
            IntPtr process = Native.OpenProcess(0x101000, false, request.Pid);
            if (process == IntPtr.Zero) return !Native.LastOpenProcessFailureWasNoSuchProcess();
            try
            {
                int state = Native.QueryProcessIdentityState(process, request.Birth);
                if (state != 0) return state < 0;
                string name; long birth; int session;
                if (!ReadGovernanceIdentity(request.Pid, out name, out birth, out session)) return true;
                // 会话 0 服务的服务表和映像路径都是缓存值 已核验过的不再读取 读不到时暂停写入
                return session == 0 && (ServicesFor(request.Pid, request.Birth) == null || GovernanceImageOf(request.Pid, request.Birth) == null);
            }
            finally { Native.CloseHandle(process); }
        }

        private string CheckGovernanceAdmission(AcquireRequest request, AntiCheatAffinityGameContext context)
        {
            if (context == null || context.GameAncestors == null) return "game-ancestry-unavailable";
            if (request == null || request.Birth <= 0) return "process-identity-unavailable";
            string name; long birth; int session;
            if (!ReadGovernanceIdentity(request.Pid, out name, out birth, out session)
                || birth != request.Birth || !string.Equals(name, request.Name, StringComparison.OrdinalIgnoreCase))
                return "process-identity-changed";
            request.Session = session;
            string reason;
            if (session == 0)
            {
                request.ServicePid = request.Pid; request.ServiceBirth = birth;
                return ServiceAdmission(name, request.Pid, birth, context);
            }
            ProcEntry service;
            if (!AntiCheatAffinityEligibility.TryAceClientService(context.Processes, name, request.Pid, birth, session,
                context.GameAncestors, out service, out reason)) return reason;
            string serviceName; long serviceBirth; int serviceSession;
            if (!ReadGovernanceIdentity(service.Pid, out serviceName, out serviceBirth, out serviceSession)
                || serviceBirth != service.Creation || serviceSession != service.Session
                || !string.Equals(serviceName, service.Name, StringComparison.OrdinalIgnoreCase)) return "service-identity-changed";
            request.ServicePid = service.Pid; request.ServiceBirth = serviceBirth;
            return ServiceAdmission(serviceName, service.Pid, serviceBirth, context);
        }

        // 先查不需要系统调用的条件 再按缓存读映像路径 最后才查服务表 游戏目录自带的组件不会触发服务表读取
        private string ServiceAdmission(string name, int pid, long birth, AntiCheatAffinityGameContext context)
        {
            string reason;
            if (!AntiCheatAffinityEligibility.ServiceCandidate(name, pid, 0, context.GameAncestors, out reason)) return reason;
            if (!AntiCheatAffinityEligibility.InstalledImage(name, GovernanceImageOf(pid, birth), out reason)) return reason;
            return AntiCheatAffinityEligibility.Eligible(name, pid, 0, ServicesFor(pid, birth), context.GameAncestors, out reason) ? null : reason;
        }

        private string CheckAffinityAdmission(AntiCheatAffinityTarget target, AntiCheatAffinityGameContext context)
        {
            try
            {
                if (target == null) return "process-identity-unavailable";
                if (!IsGroupEnabled(target.Group)) return "group-disabled";
                // 真正施加核心限制前再次核验客户端 父服务和创建时间 避免只在扫描时放行
                return CheckGovernanceAdmission(new AcquireRequest { Pid = target.Pid, Birth = target.Birth, Name = target.Name }, context);
            }
            catch { return "service-identity-unavailable"; }
        }

        internal static int FullSweepInterval(bool eventsAvailable)
        {
            if (!eventsAvailable)
            {
                return 8000;
            }
            return 60000;
        }

        private List<ProcessChange> DrainProcessChanges()
        {
            lock (eventSync)
            {
                if (pendingChanges.Count == 0)
                {
                    return null;
                }
                List<ProcessChange> pendingChangesSnapshot = new List<ProcessChange>(pendingChanges);
                pendingChanges.Clear();
                pendingChangesSnapshot.Sort((ProcessChange left, ProcessChange right) => left.Sequence.CompareTo(right.Sequence));
                return pendingChangesSnapshot;
            }
        }

        private void HandleProcessChanges(List<ProcessChange> changes)
        {
            if (changes == null || changes.Count == 0)
            {
                return;
            }
            Dictionary<string, string> textsByName = BuildActive();
            Dictionary<int, AcquireRequest> requestsByPid = new Dictionary<int, AcquireRequest>();
            HashSet<int> pids = new HashSet<int>();
            HashSet<int> pidsWithSnapshot = new HashSet<int>(core.PidsWith(SuppressReason.AntiCheat));
            foreach (ProcessChange change in changes)
            {
                string text;
                AcquireRequest request;
                if (change.Kind == ProcessChangeKind.Stopped)
                {
                    if ((pidsWithSnapshot.Contains(change.Pid) || requestsByPid.ContainsKey(change.Pid)) && !IsPidCurrentlyAlive(change.Pid))
                    {
                        requestsByPid.Remove(change.Pid);
                        pids.Add(change.Pid);
                        pidsWithSnapshot.Remove(change.Pid);
                    }
                }
                else if (!string.IsNullOrEmpty(change.Name) && textsByName.TryGetValue(change.Name, out text) && TryBuildAcquireRequest(change.Pid, change.Name, text, out request))
                {
                    pids.Remove(change.Pid);
                    requestsByPid[change.Pid] = request;
                }
            }
            ApplyBatch(new List<AcquireRequest>(requestsByPid.Values), new List<int>(pids));
        }

        private static bool IsPidCurrentlyAlive(int pid)
        {
            IntPtr processHandle = Native.OpenProcess(4096, false, pid);
            if (processHandle == IntPtr.Zero)
            {
                return !Native.LastOpenProcessFailureWasNoSuchProcess();
            }
            try
            {
                return true;
            }
            finally
            {
                Native.CloseHandle(processHandle);
            }
        }

        private Dictionary<string, string> BuildActive()
        {
            Dictionary<string, string> textsByKey = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            lock (sync)
            {
                foreach (AcGroup acGroup in AntiCheatCatalog.Groups)
                {
                    bool currentEnabled;
                    if (acGroup.Suppressible && enabled.TryGetValue(acGroup.Key, out currentEnabled) && currentEnabled)
                    {
                        foreach (string key in acGroup.Procs)
                        {
                            textsByKey[key] = acGroup.Key;
                        }
                    }
                }
                return textsByKey;
            }
        }

        internal int ObserveRecordOnlyProcesses(ProcessSnapshot snapshot)
        {
            if (snapshot == null)
            {
                return 0;
            }
            HashSet<int> pids = new HashSet<int>();
            int processedCount = 0;
            foreach (ProcEntry procEntry in snapshot.Entries)
            {
                if (procEntry.Pid <= 0 || procEntry.Pid == selfPid || procEntry.Creation <= 0 || selfSession < 0 || (procEntry.Session != selfSession && procEntry.Session != 0))
                {
                    continue;
                }
                AcGroup acGroup = AntiCheatCatalog.RecordOnlyGroupOf(procEntry.Name);
                if (acGroup != null)
                {
                    pids.Add(procEntry.Pid);
                    long recordedProcesse;
                    if (!recordedProcesses.TryGetValue(procEntry.Pid, out recordedProcesse) || recordedProcesse != procEntry.Creation)
                    {
                        recordedProcesses[procEntry.Pid] = procEntry.Creation;
                        Logger.Info(Logger.Format("反作弊只记录 {0} · {1} PID {2} · 未执行压制", "Anti-cheat record only {0} · {1} PID {2} · not suppressed", acGroup.Name, procEntry.Name, procEntry.Pid));
                        processedCount++;
                    }
                }
            }
            foreach (int observedPid in new List<int>(recordedProcesses.Keys))
            {
                if (!pids.Contains(observedPid))
                {
                    recordedProcesses.Remove(observedPid);
                }
            }
            return processedCount;
        }

        private bool Sweep()
        {
            Dictionary<string, string> textsByName = BuildActive();
            HashSet<int> sweepValues = new HashSet<int>();
            HashSet<int> pidsWithSnapshot = new HashSet<int>(core.PidsWith(SuppressReason.AntiCheat));
            List<AcquireRequest> acquireRequests = new List<AcquireRequest>();
            if (textsByName.Count > 0)
            {
                ProcessSnapshot processSnapshot;
                try
                {
                    processSnapshot = CaptureSweepSnapshot();
                }
                catch
                {
                    processSnapshot = null;
                }
                if (processSnapshot == null)
                {
                    return false;
                }
                PruneGovernanceReads(processSnapshot);
                foreach (ProcEntry procEntry in processSnapshot.Entries)
                {
                    int candidatePid = -1;
                    try
                    {
                        candidatePid = procEntry.Pid;
                        string name = procEntry.Name;
                        if (candidatePid != selfPid)
                        {
                            int session = procEntry.Session;
                            string text;
                            if (textsByName.TryGetValue(name, out text) && selfSession >= 0 && (session == selfSession || session == 0))
                            {
                                sweepValues.Add(candidatePid);
                                acquireRequests.Add(new AcquireRequest
                                {
                                    Pid = candidatePid,
                                    Name = name,
                                    Group = text,
                                    Birth = procEntry.Creation
                                });
                            }
                        }
                    }
                    catch
                    {
                        if (candidatePid > 0 && pidsWithSnapshot.Contains(candidatePid))
                        {
                            sweepValues.Add(candidatePid);
                        }
                    }
                }
            }
            List<int> exitedPids = new List<int>();
            foreach (int currentPidsWithSnapshot in pidsWithSnapshot)
            {
                if (!sweepValues.Contains(currentPidsWithSnapshot))
                {
                    exitedPids.Add(currentPidsWithSnapshot);
                }
            }
            ApplyBatch(acquireRequests, exitedPids);
            return true;
        }

        private bool TryBuildAcquireRequest(int pid, string expectedName, string group, out AcquireRequest request)
        {
            request = null;
            if (pid == selfPid) return false;
            string name; long birth; int session;
            if (!ReadGovernanceIdentity(pid, out name, out birth, out session)
                || !string.Equals(name, expectedName, StringComparison.OrdinalIgnoreCase)
                || selfSession < 0 || (session != selfSession && session != 0)) return false;
            request = new AcquireRequest { Pid = pid, Name = name, Group = group, Birth = birth };
            return true;
        }

        private void ApplyBatch(List<AcquireRequest> acquisitions, List<int> releases)
        {
            int acquisitionsCount = ((acquisitions != null) ? acquisitions.Count : 0);
            int releasesCount = ((releases != null) ? releases.Count : 0);
            if (acquisitionsCount == 0 && releasesCount == 0)
            {
                return;
            }
            SuppressionCore.BatchResult batchResult = null;
            AntiCheatAffinityGameContext context = GovernanceContext();
            core.BeginBatch();
            try
            {
                if (acquisitions != null)
                {
                    foreach (AcquireRequest acquisition in acquisitions)
                    {
                        try
                        {
                            string blocked = !IsGroupEnabled(acquisition.Group) ? "group-disabled"
                                : CheckGovernanceAdmission(acquisition, context);
                            if (blocked != null)
                            {
                                TrackPendingAdmission(acquisition, context, blocked);
                                if (IsGroupEnabled(acquisition.Group) && core.HasReason(acquisition.Pid, SuppressReason.AntiCheat)
                                    && RetainedGovernanceUnknown(acquisition, context))
                                { acquisition.Result = AcquireResult.AlreadyProtected; continue; }
                                core.Release(acquisition.Pid, SuppressReason.AntiCheat);
                                acquisition.Result = AcquireResult.AlreadyProtected;
                                continue;
                            }
                            RemovePendingAdmission(acquisition.Pid, acquisition.Birth);
                            acquisition.Result = core.Acquire(acquisition.Pid, acquisition.Name, SuppressReason.AntiCheat, acquisition.Group, AntiCheatModes.Level, acquisition.Birth);
                        }
                        catch
                        {
                            acquisition.Result = AcquireResult.ApplyFailed;
                        }
                    }
                }
                if (releases != null)
                {
                    foreach (int release in releases)
                    {
                        try
                        {
                            string trackedName = core.NameOf(release), group;
                            Dictionary<string, string> groups = BuildActive();
                            if (trackedName != null && groups.TryGetValue(trackedName, out group)
                                && RetainedGovernanceUnknown(new AcquireRequest { Pid = release, Birth = core.CreationOf(release), Name = trackedName }, context)) continue;
                            core.Release(release, SuppressReason.AntiCheat);
                        }
                        catch
                        {
                        }
                    }
                }
            }
            finally
            {
                batchResult = core.EndBatch();
            }
            if (acquisitions == null)
            {
                return;
            }
            foreach (AcquireRequest acquisition2 in acquisitions)
            {
                if ((acquisition2.Result == AcquireResult.NewlyThrottled || acquisition2.Result == AcquireResult.AlreadyThrottled) && (batchResult == null || !batchResult.WasApplied(acquisition2.Pid)))
                {
                    string failureDetailValue = ((batchResult != null) ? batchResult.FailureOf(acquisition2.Pid) : "batch-missing");
                    if (failureDetailValue == "self-protected")
                    {
                        acquisition2.Result = AcquireResult.NewlyProtected;
                        acquisition2.FailureDetail = failureDetailValue;
                    }
                    else
                    {
                        acquisition2.Result = AcquireResult.ApplyFailed;
                        acquisition2.FailureDetail = failureDetailValue;
                    }
                }
                LogAcquireResult(acquisition2);
            }
        }

        private void LogAcquireResult(AcquireRequest request)
        {
            if (request.Result == AcquireResult.NewlyThrottled)
            {
                string evidence;
                if (core.TryReadAntiCheatEvidence(request.Pid, request.Birth, out evidence))
                    Logger.Success(() => Logger.Format("压制 {0} 进程编号 {1} | {2}", "Suppress {0} pid {1} | {2}", request.Name, request.Pid, evidence));
                else
                    Logger.Info(Logger.Format("反作弊压制后的状态未能核验：{0} 进程编号={1}；{2}", "Anti-cheat post-suppression state could not be verified: {0} pid={1}; {2}", request.Name, request.Pid, evidence));
            }
            else if (request.Result == AcquireResult.NewlyProtected && request.FailureDetail != "self-protected")
            {
                Logger.Info(() => Logger.Format("打开 {0} 进程编号 {1} 未压制：句柄受内核保护", "Open {0} pid {1} not suppressed: handle is kernel-protected", request.Name, request.Pid));
            }
            else if (request.Result == AcquireResult.ApplyFailed)
            {
                Logger.Info(() => Logger.Format("压制 {0} 进程编号 {1} 未完全生效{2} 已保留快照 将按退避计划重试", "Suppress {0} pid {1} not fully applied{2}; snapshot kept, will try again per the backoff plan", request.Name, request.Pid, (string.IsNullOrEmpty(request.FailureDetail) ? "" : (Logger.Text(" 失败环节 ", " failed step ") + request.FailureDetail))));
            }
        }

        private bool ReleaseAll(string reason)
        {
            PublishAceCoreMarkers(null);
            pendingAdmissions.Clear();
            if (!core.ReleaseAntiCheatJobs()) return false;
            bool affinityRestored = affinityRuntime == null || affinityRuntime.Stop();
            int settled = core.ReleaseReason(SuppressReason.AntiCheat);
            core.RetryAntiCheatResourceRecovery();
            nextTargetAudits.Clear(); nextAuditTicks = 0;
            if (settled > 0)
            {
                Logger.Info(() => Logger.Format("ACE 压制停止 原因={0} 已结清的进程记录数={1}", "ACE suppression stopped reason={0} settledProcessCount={1}", reason, settled));
            }
            return affinityRestored && !core.AnyWith(SuppressReason.AntiCheat) && !core.AntiCheatResourceRecoveryPending;
        }
    }
}
