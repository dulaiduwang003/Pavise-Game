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

        private readonly HashSet<string> resourceJobReasonsLogged = new HashSet<string>(StringComparer.Ordinal);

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
            return entry.FocusJob == null;
        }

        private bool PrepareResourceJob(Entry entry, int pid)
        {
            lock (sync)
            {
                if (entry.ResourceJobOnlyIo || entry.ResourceJobRestoringProcess) return false;
                if (!ReleaseFocusForEntry(entry, pid)) return false;
                if (entry.ResourceJobName == null) return true;
                return ReleaseLegacyResourceJobLocked(entry, pid, false) && SaveBackgroundResourceCleanup();
            }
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

    }
}
