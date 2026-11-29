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

        private sealed class FocusIndividualAnchor
        {
            internal string Name;
            internal IntPtr Handle;
            internal long Creation;
        }

        // 单进程重点压制解除后仍留在 Job，同一实例可复用。进程退出后关闭句柄。
        private readonly Dictionary<int, FocusIndividualAnchor> focusIndividualAnchors = new Dictionary<int, FocusIndividualAnchor>();
        private readonly HashSet<string> resourceJobReasonsLogged = new HashSet<string>(StringComparer.Ordinal);
        private int resourceJobJoined, resourceJobFallbacks, resourceJobPruneCounter;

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

        private bool ResourceJobMatches(Entry entry, int pid)
        {
            if (entry.ResourceJobName != null || entry.ResourceJobOnlyIo || entry.ResourceJobRestoringProcess) return false;
            if (ResourceJobPlatform != null && IsFocusTarget(entry, pid)) return FocusResourceJobMatches(entry, pid);
            return entry.FocusJob == null;
        }

        private bool PrepareResourceJob(Entry entry, int pid)
        {
            lock (sync)
            {
                if (entry.ResourceJobOnlyIo || entry.ResourceJobRestoringProcess) return false;
                // 退出重点名单时先解开 Idle 锁，再交回普通优先级策略。
                if (!IsFocusTarget(entry, pid) && !ReleaseFocusForEntry(entry, pid)) return false;
                if (entry.ResourceJobName == null) return true;
                return ReleaseLegacyResourceJobLocked(entry, pid, false) && SaveBackgroundResourceCleanup();
            }
        }

        private void EnsureResourceJob(Entry entry, int pid)
        {
            IResourceJobPlatform platform = ResourceJobPlatform;
            if (platform == null || pid <= 4 || entry.Creation <= 0 || !Monitor.IsEntered(sync)) return;
            if (IsFocusTarget(entry, pid)) EnsureFocusResourceJob(platform, entry, pid);
        }

        private bool ReleaseResourceJob(Entry entry, int pid)
        {
            lock (sync) return ReleaseFocusForEntry(entry, pid) & ReleaseLegacyResourceJobLocked(entry, pid, true);
        }

        private bool ReleaseLegacyResourceJobLocked(Entry entry, int pid, bool restoreProcess)
        {
            if (entry.ResourceJobName == null) return true;
            IResourceJobPlatform platform = ResourceJobPlatform;
            if (platform == null) return false;
            string reason;
            if (!ClearResourceJobByName(platform, entry, pid, out reason, restoreProcess))
            {
                LogResourceJobReason("release:" + reason, entry);
                return false;
            }
            entry.ResourceJobName = null;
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

        // 同一原因只记一次 剩下的进程照旧逐进程写入
        private void LogResourceJobReason(string reason, Entry e)
        {
            string key = reason ?? "unknown";
            int colon = key.IndexOf(':');
            string family = colon > 0 ? key.Substring(0, colon) : key;
            if (!resourceJobReasonsLogged.Add(family)) return;
            Logger.Info(Logger.Format("后台资源 Job 退回逐进程写入：原因={0} 进程={1}", "Background resource Job fell back to per-process writes: reason={0} process={1}", key, (e != null ? e.Name : "?")));
        }

        private void PruneFocusIndividualAnchors(IResourceJobPlatform platform)
        {
            if (focusIndividualAnchors.Count == 0) return;
            if (++resourceJobPruneCounter < 64 && focusIndividualAnchors.Count < 512) return;
            resourceJobPruneCounter = 0;
            var gone = new List<int>();
            foreach (KeyValuePair<int, FocusIndividualAnchor> item in focusIndividualAnchors)
            {
                if (focusIndividualJobs.ContainsKey(item.Key)) continue;
                Entry entry;
                bool governed = map.TryGetValue(item.Key, out entry) && entry.Creation == item.Value.Creation;
                if (!governed && platform.Probe(item.Key, item.Value.Creation) == 1) gone.Add(item.Key);
            }
            foreach (int pid in gone)
            {
                platform.Close(focusIndividualAnchors[pid].Handle);
                focusIndividualAnchors.Remove(pid);
            }
        }

        // 对局摘要用 加入 Job 的进程数和退回逐进程的次数
        internal string ResourceJobSummary()
        {
            lock (sync)
            {
                if (ResourceJobPlatform == null || (resourceJobJoined == 0 && resourceJobFallbacks == 0)) return "";
                int active = 0, diskAccepted = 0, diskSkipped = 0;
                foreach (IEnumerable<FocusResourceJob> jobs in new IEnumerable<FocusResourceJob>[] { focusResourceJobs.Values, focusIndividualJobs.Values })
                {
                    foreach (FocusResourceJob job in jobs)
                    {
                        if (!job.Active) continue;
                        active++;
                        if (job.DiskOwned) diskAccepted++;
                        if (job.SkipDisk) diskSkipped++;
                    }
                }
                return Logger.Text(" 资源Job 生效=", " resourceJob active=") + active + Logger.Text(" 累计加入=", " joined=") + resourceJobJoined + Logger.Text(" 退回逐进程=", " perProcessFallbacks=") + resourceJobFallbacks
                    + Logger.Text(" 磁盘限速请求已接受=", " diskCapAccepted=") + diskAccepted + Logger.Text(" 磁盘限速已跳过=", " diskCapSkipped=") + diskSkipped;
            }
        }
    }
}
