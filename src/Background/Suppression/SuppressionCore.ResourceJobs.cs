using System;
using System.Collections.Generic;
using System.Threading;

namespace PaviseApp
{
    internal sealed partial class SuppressionCore
    {
        internal const string ResourceJobPrefix = "Local\\Pavise.BackgroundJob.V1.";

        // 产品启动时注入 空着表示不用资源 Job
        internal static IResourceJobPlatform ResourceJobPlatform;

        // 游戏模式每轮下发 后台治理关着时不用资源 Job
        private bool resourceJobsEnabled;
        private ulong resourceJobAffinity;
        private bool resourceJobInsufficientSafeCores;
        private HashSet<int> resourceJobExempt = new HashSet<int>();
        private string resourceJobSummaryLogged;

        private sealed class ResourceJob
        {
            internal string Name;
            internal IntPtr Job;
            internal int Pid;
            internal long Creation;
            // 只记录已核验的限制 部分写入的恢复责任由日志里的 Job 名称保留
            internal ResourceJobLimits Applied;
            internal long AcceptedIoBandwidth;
            internal bool SkipIo;
            internal bool Unusable, Preparing;

            internal bool Matches(ResourceJobLimits want)
            {
                return Applied != null && Applied.Affinity == want.Affinity
                    && (SkipIo || AcceptedIoBandwidth == want.IoBandwidth);
            }
        }

        // 按进程保留 Job 恢复后 Job 留空 同一进程下一局直接复用 进程退出后才关句柄
        private readonly Dictionary<int, ResourceJob> resourceJobs = new Dictionary<int, ResourceJob>();
        private readonly HashSet<string> resourceJobReasonsLogged = new HashSet<string>(StringComparer.Ordinal);
        private int resourceJobPruneCounter;

        internal static bool ValidResourceJobName(string name)
        {
            int pid; long creation;
            return TryReadResourceJobIdentity(name, out pid, out creation);
        }

        private static bool TryReadResourceJobIdentity(string name, out int pid, out long creation)
        {
            pid = 0;
            creation = 0;
            if (name == null || !name.StartsWith(ResourceJobPrefix, StringComparison.Ordinal)) return false;
            string tail = name.Substring(ResourceJobPrefix.Length);
            string[] parts = tail.Split('.');
            Guid nonce;
            return parts.Length == 3 && parts[0].Length == 32 && Guid.TryParseExact(parts[0], "N", out nonce) && nonce != Guid.Empty
                && int.TryParse(parts[1], out pid) && pid > 4 && long.TryParse(parts[2], out creation) && creation > 0;
        }

        private static bool ResourceJobIdentityMatches(string name, int pid, long creation)
        {
            int jobPid; long jobCreation;
            return TryReadResourceJobIdentity(name, out jobPid, out jobCreation) && jobPid == pid && jobCreation == creation;
        }

        // 每轮下发资源限额和进程豁免
        internal void SetResourceJobPolicy(bool enabled, ulong affinity, ICollection<int> exempt, bool insufficientSafeCores = false)
        {
            lock (sync)
            {
                if (enabled != resourceJobsEnabled || affinity != resourceJobAffinity)
                    Logger.Info(Logger.Format("后台资源 Job：启用={0} 后台核心=0x{1}", "Background resource Job: enabled={0} background cores=0x{1}",
                        enabled, affinity.ToString("X")));
                resourceJobsEnabled = enabled;
                resourceJobAffinity = affinity;
                resourceJobInsufficientSafeCores = insufficientSafeCores;
                if (!enabled) resourceJobSummaryLogged = null;
                resourceJobExempt = exempt == null ? new HashSet<int>() : new HashSet<int>(exempt);
                ReconcileResourceJobsLocked();
            }
        }

        // 游戏范围或预留变化时当场更新 Job
        internal void SetResourceJobAffinity(ulong affinity, bool insufficientSafeCores = false)
        {
            lock (sync)
            {
                if (affinity == resourceJobAffinity && insufficientSafeCores == resourceJobInsufficientSafeCores) return;
                Logger.Info(Logger.Format("后台资源 Job：后台核心=0x{0}", "Background resource Job: background cores=0x{0}", affinity.ToString("X")));
                resourceJobAffinity = affinity;
                resourceJobInsufficientSafeCores = insufficientSafeCores;
                ReconcileResourceJobsLocked();
            }
        }

        // 关闭治理和退局时用 老版本日志里的限额一并解除
        internal void ReleaseResourceJobs()
        {
            SetResourceJobPolicy(false, 0, null);
        }

        private void ReconcileResourceJobsLocked()
        {
            IResourceJobPlatform platform = ResourceJobPlatform;
            if (platform == null) return;
            bool changed = false;
            foreach (KeyValuePair<int, Entry> item in map)
            {
                Entry entry = item.Value;
                if (entry.ResourceJobOnlyIo || entry.ResourceJobRestoringProcess) continue;
                ResourceJobLimits want = DesiredResourceLimits(entry, item.Key);
                if (want != null && (entry.ResourceJobName == null || LiveResourceJob(entry, item.Key)))
                {
                    // 已压住的进程当场按新要求补上或重写 还没压成的等逐进程写入成功后再加
                    if (entry.Applied) EnsureResourceJob(entry, item.Key);
                    continue;
                }
                ResourceJob job;
                bool tracked = resourceJobs.TryGetValue(item.Key, out job) && job.Creation == entry.Creation;
                if (entry.ResourceJobName == null && (!tracked || job.Applied == null)) continue;
                if (ReleaseOrdinaryResourceJobLocked(entry, item.Key, false)) changed = true;
            }
            if (changed) SaveBackgroundResourceCleanup();
        }

        private enum ResourceJobKind { None, Exempt, AntiCheat, Governed }

        private ResourceJobLimits DesiredResourceLimits(Entry e, int pid)
        {
            if (ClassifyResourceJob(e, pid) != ResourceJobKind.Governed) return null;
            // 只有原来需要收核或核心候选不足、须单独限盘的后台才创建 Job。
            ulong affinity = resourceJobInsufficientSafeCores || AffinityOwnedElsewhere(e) ? 0 : resourceJobAffinity;
            if (!resourceJobInsufficientSafeCores && affinity == 0) return null;
            return new ResourceJobLimits
            {
                Affinity = affinity,
                IoBandwidth = BackgroundGovernancePolicy.IoBandwidth
            };
        }

        // 只有压到 Isolated 的普通后台才进 Job 本来就不压的进程不会走到这里
        private ResourceJobKind ClassifyResourceJob(Entry e, int pid)
        {
            if (!resourceJobsEnabled || ResourceJobPlatform == null || e == null) return ResourceJobKind.None;
            if ((e.Reasons & SuppressReason.Background) == 0 || e.BackgroundLevel < SuppressionLevel.Isolated) return ResourceJobKind.None;
            // 白名单反作弊组保护的进程不进资源 Job
            if (BuiltinProtectionCatalog.IsAntiCheatProtected(e.Name, null)) return ResourceJobKind.AntiCheat;
            // 切到前台的程序和它的整个家族不进 Job
            return resourceJobExempt.Contains(pid) ? ResourceJobKind.Exempt : ResourceJobKind.Governed;
        }

        // 每轮扫描后的一行汇总 内容没变就不重复记
        internal void LogResourceJobSummary()
        {
            string line;
            lock (sync)
            {
                if (!resourceJobsEnabled || ResourceJobPlatform == null) { resourceJobSummaryLogged = null; return; }
                int affinity = 0, diskOnly = 0, antiCheat = 0, exempt = 0, unusable = 0;
                foreach (KeyValuePair<int, Entry> item in map)
                {
                    ResourceJobKind kind = ClassifyResourceJob(item.Value, item.Key);
                    if (kind == ResourceJobKind.AntiCheat) antiCheat++;
                    else if (kind == ResourceJobKind.Exempt) exempt++;
                    ResourceJob job;
                    if (!resourceJobs.TryGetValue(item.Key, out job) || job.Creation != item.Value.Creation) continue;
                    if (job.Unusable) { unusable++; continue; }
                    if (job.Applied == null) continue;
                    if (job.Applied.Affinity != 0) affinity++;
                    else if (job.AcceptedIoBandwidth != 0) diskOnly++;
                }
                line = Logger.Format("后台资源 Job 汇总：限核心={0} 仅限磁盘={1} 反作弊跳过={2} 豁免={3} 未生效={4}",
                    "Background resource Job summary: affinity={0} disk-only={1} skipped-anticheat={2} exempt={3} unusable={4}",
                    affinity, diskOnly, antiCheat, exempt, unusable);
                if (resourceJobInsufficientSafeCores)
                    line += Logger.Text("；安全候选不足 3 个逻辑核，取消 Job 绑核", "; fewer than 3 safe logical processors, Job affinity disabled");
                if (line == resourceJobSummaryLogged) return;
                resourceJobSummaryLogged = line;
            }
            Logger.Info(line);
        }

        // 亲和性已归收核 自动布局或老版本放置时不加核心限制 两边不互相改写
        private static bool AffinityOwnedElsewhere(Entry e)
        {
            return e.BackgroundJobPlacement || e.AntiCheatPlacementExternal || e.BackgroundPlacementOwned || e.SqueezeAff != 0
                || e.SqueezeRefused || e.AutomaticLayoutSets != null || e.AutomaticLayoutYielded || e.AutomaticLayoutRestoring;
        }

        // 核对时用 本方记得的限制和档位要的一致才算匹配 Job 的限制只有持有写权限的句柄能改 目标自己改不了
        private bool ResourceJobMatches(Entry entry, int pid)
        {
            if (entry.ResourceJobOnlyIo || entry.ResourceJobRestoringProcess) return false;
            if (ResourceJobPlatform == null) return entry.ResourceJobName == null;
            ResourceJob job;
            bool tracked = resourceJobs.TryGetValue(pid, out job) && job.Creation == entry.Creation;
            ResourceJobLimits want = DesiredResourceLimits(entry, pid);
            if (want == null) return entry.ResourceJobName == null && (!tracked || job.Applied == null);
            if (!tracked) return false;
            if (job.Unusable) return true;
            return job.Matches(want);
        }

        private bool LiveResourceJob(Entry entry, int pid)
        {
            ResourceJob job;
            return resourceJobs.TryGetValue(pid, out job) && job.Job != IntPtr.Zero && !job.Unusable
                && job.Creation == entry.Creation && job.Name == entry.ResourceJobName;
        }

        // 逐进程写入前调用 不再需要的限额和只靠日志找回的 Job 先解除 解除不了就不写 免得核心限制挡住亲和性写回
        private bool PrepareResourceJob(Entry entry, int pid)
        {
            lock (sync)
            {
                if (entry.ResourceJobOnlyIo || entry.ResourceJobRestoringProcess) return false;
                if (DesiredResourceLimits(entry, pid) != null && (entry.ResourceJobName == null || LiveResourceJob(entry, pid))) return true;
                ResourceJob job;
                bool tracked = resourceJobs.TryGetValue(pid, out job) && job.Creation == entry.Creation;
                if (entry.ResourceJobName == null && (!tracked || job.Applied == null)) return true;
                return ReleaseOrdinaryResourceJobLocked(entry, pid, false) && SaveBackgroundResourceCleanup();
            }
        }

        // 逐进程写入都成功后调用 加不进 Job 只记原因 照旧算压制成功
        private void EnsureResourceJob(Entry e, int pid)
        {
            IResourceJobPlatform platform = ResourceJobPlatform;
            if (platform == null || pid <= 4 || e.Creation <= 0 || !Monitor.IsEntered(sync)) return;
            ResourceJobLimits want = DesiredResourceLimits(e, pid);
            if (want == null) return;
            PruneResourceJobs(platform);
            ResourceJob job;
            if (resourceJobs.TryGetValue(pid, out job) && job.Creation != e.Creation)
            {
                platform.Close(job.Job);
                resourceJobs.Remove(pid);
                job = null;
            }
            // 只靠日志找回的 Job 要先按原名恢复 新 Job 不能覆盖它的回执
            if (e.ResourceJobName != null && (job == null || e.ResourceJobName != job.Name)) return;
            if (job != null && (job.Preparing || job.Unusable || job.Matches(want))) return;
            IntPtr process = platform.OpenTarget(pid, e.Creation);
            if (process == IntPtr.Zero) { MarkResourceJobUnusable(e, pid, job, "process-access"); return; }
            try
            {
                if (!platform.SameSession(process) && !WindowsMaintenanceCatalog.AllowsResourceJob(e.Name)) { MarkResourceJobUnusable(e, pid, job, "other-session"); return; }
                if (job == null)
                {
                    string name = ResourceJobPrefix + Guid.NewGuid().ToString("N") + "." + pid + "." + e.Creation;
                    string reason;
                    IntPtr handle = platform.CreateAnchored(name, process, out reason);
                    if (handle == IntPtr.Zero)
                    {
                        MarkResourceJobUnusable(e, pid, null, reason ?? "create");
                        return;
                    }
                    job = new ResourceJob { Name = name, Job = handle, Pid = pid, Creation = e.Creation };
                    resourceJobs[pid] = job;
                }
                string previousName = e.ResourceJobName;
                bool previousDisk = e.ResourceJobMayHaveIo;
                bool applyDisk = !job.SkipIo && job.AcceptedIoBandwidth != want.IoBandwidth;
                IntPtr target = process;
                process = IntPtr.Zero;
                // 已有回执足以恢复 换核直接写入
                if (job.Applied != null && previousName == job.Name && !applyDisk)
                {
                    ApplyPreparedResourceJob(platform, job, e, pid, target, want, previousDisk, false);
                    return;
                }
                e.ResourceJobName = job.Name;
                e.ResourceJobMayHaveIo = previousDisk || applyDisk;
                job.Preparing = true;
                // Job 名字和磁盘回执先落盘 再写限额 崩溃后才能按名字解除
                CommitBackgroundResource(
                    () => ApplyPreparedResourceJob(platform, job, e, pid, target, want, previousDisk, applyDisk),
                    () =>
                    {
                        job.Preparing = false;
                        if (e.ResourceJobName == job.Name)
                        {
                            e.ResourceJobName = previousName;
                            e.ResourceJobMayHaveIo = previousDisk;
                        }
                        LogResourceJobReason("journal", e);
                        platform.Close(target);
                        SaveBackgroundResourceCleanup();
                    });
            }
            catch (Exception error)
            {
                NoteResourceJobFailure(e, job, "exception:" + error.GetType().Name);
            }
            finally { if (process != IntPtr.Zero) platform.Close(process); }
        }

        private void ApplyPreparedResourceJob(IResourceJobPlatform platform, ResourceJob job, Entry entry, int pid,
            IntPtr process, ResourceJobLimits limits, bool previousDisk, bool applyDisk)
        {
            job.Preparing = false;
            try
            {
                Entry live;
                ResourceJobLimits want = DesiredResourceLimits(entry, pid);
                if (!map.TryGetValue(pid, out live) || live != entry || entry.ResourceJobName != job.Name
                    || want == null || want.Affinity != limits.Affinity
                    || want.IoBandwidth != limits.IoBandwidth) return;
                entry.ResourceJobMayHaveIo = previousDisk;
                if (job.Applied == null || job.Applied.Affinity != limits.Affinity)
                {
                    ulong previousAffinity = entry.ResourceJobAffinity;
                    job.Applied = null;
                    // 核验解除前保留亲和性归属
                    if (limits.Affinity != 0) entry.ResourceJobAffinity = limits.Affinity;
                    string failure;
                    if (!platform.Apply(job.Job, process, limits, out failure))
                    {
                        string clearFailure;
                        job.AcceptedIoBandwidth = 0;
                        if (ClearResourceLimits(platform, job.Job, entry, out clearFailure))
                        {
                            entry.ResourceJobName = null;
                            DropResourceJobAffinity(entry);
                            SaveBackgroundResourceCleanup();
                        }
                        NoteResourceJobFailure(entry, job, failure ?? "apply");
                        return;
                    }
                    job.Applied = limits;
                    if (limits.Affinity == 0 && previousAffinity != 0)
                    {
                        DropResourceJobAffinity(entry);
                        ulong originalAffinity = DesiredAffinityOf(entry);
                        if (originalAffinity != previousAffinity && Native.QueryAffinity(process) == previousAffinity
                            && (!AccountBackgroundWrite(entry, Native.SetProcessAffinityMask(process, (UIntPtr)originalAffinity))
                                || Native.QueryAffinity(process) != originalAffinity)
                            && resourceJobReasonsLogged.Add("restore-process-affinity"))
                            Logger.Warn(Logger.Format("后台 Job 已解除绑核，等待复查原亲和性：进程={0}",
                                "Background Job affinity cleared; original process affinity awaits reconciliation: process={0}", entry.Name));
                    }
                }
                if (applyDisk) ApplyResourceIo(platform, job, entry, limits.IoBandwidth, previousDisk);
            }
            catch (Exception error)
            {
                NoteResourceJobFailure(entry, job, "exception:" + error.GetType().Name);
            }
            finally { platform.Close(process); }
        }

        // 核心限制解除后进程亲和性还停在 Job 的核上 尽快复查一次 按原值写回
        private static void DropResourceJobAffinity(Entry entry)
        {
            if (entry.ResourceJobAffinity == 0) return;
            entry.ResourceJobAffinity = 0;
            entry.NextReconcileTicks = 0;
        }

        private void ApplyResourceIo(IResourceJobPlatform platform, ResourceJob job, Entry entry, long bandwidth, bool previouslyOwned)
        {
            entry.ResourceJobMayHaveIo = true;
            if (bandwidth != 0)
            {
                string reason;
                try
                {
                    if (platform.SetIoBandwidth(job.Job, bandwidth, out reason))
                    {
                        job.AcceptedIoBandwidth = bandwidth;
                        return;
                    }
                }
                catch (Exception error)
                {
                    previouslyOwned = true;
                    reason = "exception:" + error.GetType().Name;
                }
                job.SkipIo = true;
                if (resourceJobReasonsLogged.Add("disk-limit:" + reason))
                    Logger.Info(Logger.Format("后台磁盘限速已跳过：进程={0} 原因={1}；其余限额照旧", "Background disk cap skipped: process={0} reason={1}; other limits retained", entry.Name, reason));
            }
            // 磁盘解除失败需保留回执与旧值，下一轮继续核对。
            string clearReason;
            if ((previouslyOwned || bandwidth == 0) && !ClearResourceIo(platform, job.Job, out clearReason))
            {
                if (resourceJobReasonsLogged.Add("disk-restore:" + clearReason))
                    Logger.Warn(Logger.Format("后台磁盘限速未能解除：进程={0} 原因={1}；保留恢复记录",
                        "Background disk cap restore incomplete: process={0} reason={1}; restore record kept", entry.Name, clearReason));
                return;
            }
            job.AcceptedIoBandwidth = 0;
            entry.ResourceJobMayHaveIo = false;
            SaveBackgroundResourceCleanup();
        }

        // 清空这个进程的资源 Job 限制 没有限制或进程已退出都算完成
        private bool ReleaseResourceJob(Entry entry, int pid)
        {
            lock (sync) return ReleaseOrdinaryResourceJobLocked(entry, pid, true);
        }

        private bool ReleaseOrdinaryResourceJobLocked(Entry e, int pid, bool restoreProcess)
        {
            ResourceJob job;
            bool tracked = resourceJobs.TryGetValue(pid, out job) && job.Creation == e.Creation;
            if (e.ResourceJobName == null && (!tracked || job.Applied == null)) return true;
            IResourceJobPlatform platform = ResourceJobPlatform;
            if (platform == null) return false;
            string reason;
            if (tracked && job.Job != IntPtr.Zero && (e.ResourceJobName == null || job.Name == e.ResourceJobName))
            {
                e.ResourceJobName = job.Name;
                job.Applied = null;
                job.AcceptedIoBandwidth = 0;
                if (!ClearResourceLimits(platform, job.Job, e, out reason, restoreProcess))
                {
                    if (platform.Probe(pid, e.Creation) == 1) { e.ResourceJobName = null; DropResourceJobAffinity(e); return true; }
                    LogResourceJobReason("release:" + reason, e);
                    return false;
                }
                e.ResourceJobName = null;
                DropResourceJobAffinity(e);
                return true;
            }
            if (!ClearResourceJobByName(platform, e, pid, out reason, restoreProcess))
            {
                LogResourceJobReason("release:" + reason, e);
                return false;
            }
            e.ResourceJobName = null;
            DropResourceJobAffinity(e);
            return true;
        }

        private static bool ClearResourceIo(IResourceJobPlatform platform, IntPtr job, out string reason)
        {
            try { return platform.SetIoBandwidth(job, 0, out reason); }
            catch (Exception error) { reason = "clear-io:" + error.GetType().Name; return false; }
        }

        private static bool ClearResourceLimits(IResourceJobPlatform platform, IntPtr job, Entry entry, out string reason, bool restoreProcess = true)
        {
            reason = null;
            if (!entry.ResourceJobOnlyIo && !platform.Clear(job, out reason)) return false;
            if (entry.ResourceJobMayHaveIo && !ClearResourceIo(platform, job, out reason))
            {
                if (!entry.ResourceJobOnlyIo && restoreProcess) entry.ResourceJobRestoringProcess = true;
                return false;
            }
            entry.ResourceJobMayHaveIo = false;
            return true;
        }

        // 崩溃恢复和日志载入的条目没有内存里的句柄 按名字重开
        private static bool ClearResourceJobByName(IResourceJobPlatform platform, Entry entry, int pid, out string reason, bool restoreProcess = true)
        {
            reason = null;
            string name = entry.ResourceJobName;
            long creation = entry.Creation;
            if (!ResourceJobIdentityMatches(name, pid, creation))
            { reason = "invalid-name"; return false; }
            int error;
            IntPtr job = platform.Open(name, out error);
            if (job == IntPtr.Zero)
            {
                // 名字不在了 目标已经退出就没有残留 目标还活着说明锚点丢了 限制只能等目标退出
                if (platform.Probe(pid, creation) == 1) return true;
                reason = "open:" + error;
                return false;
            }
            try { return ClearResourceLimits(platform, job, entry, out reason, restoreProcess); }
            finally { platform.Close(job); }
        }

        private void NoteResourceJobFailure(Entry e, ResourceJob job, string reason)
        {
            if (job != null) job.Unusable = true;
            LogResourceJobReason(reason, e);
        }

        private void MarkResourceJobUnusable(Entry e, int pid, ResourceJob job, string reason)
        {
            if (job == null)
            {
                job = new ResourceJob { Pid = pid, Creation = e.Creation };
                resourceJobs[pid] = job;
            }
            NoteResourceJobFailure(e, job, reason);
        }

        // 同一原因只记一次 剩下的进程照旧只调优先级
        private void LogResourceJobReason(string reason, Entry e)
        {
            string key = reason ?? "unknown";
            int colon = key.IndexOf(':');
            string family = colon > 0 ? key.Substring(0, colon) : key;
            if (!resourceJobReasonsLogged.Add(family)) return;
            Logger.Info(Logger.Format("后台资源 Job 未生效 该进程只调优先级：原因={0} 进程={1}", "Background resource Job not applied; this process keeps priority-only governance: reason={0} process={1}", key, (e != null ? e.Name : "?")));
        }

        // 进程退出后 Job 里已经没有进程 限制写着也不影响谁 只需关掉本方句柄
        private void PruneResourceJobs(IResourceJobPlatform platform)
        {
            if (++resourceJobPruneCounter < 64 && resourceJobs.Count < 512) return;
            resourceJobPruneCounter = 0;
            List<int> gone = new List<int>();
            foreach (KeyValuePair<int, ResourceJob> item in resourceJobs)
            {
                Entry e;
                bool governed = map.TryGetValue(item.Key, out e) && e.Creation == item.Value.Creation;
                if (!governed && platform.Probe(item.Key, item.Value.Creation) == 1) gone.Add(item.Key);
            }
            foreach (int pid in gone)
            {
                platform.Close(resourceJobs[pid].Job);
                resourceJobs.Remove(pid);
            }
        }
    }
}
