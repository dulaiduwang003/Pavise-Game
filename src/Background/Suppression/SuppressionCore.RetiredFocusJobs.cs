using System;
using System.Collections.Generic;

namespace PaviseApp
{
    internal sealed partial class SuppressionCore
    {
        internal const string FocusJobPrefix = "Local\\Pavise.BackgroundFocusJob.V1.";

        private sealed class FocusJobReceipt
        {
            internal string Name;
            internal uint Priority;
            internal bool Disk, OrdinaryPriority;
        }

        // 重点压制已移除 只保留老版本留在日志里的限额释放
        private bool ReleaseFocusForEntry(Entry entry, int pid)
        {
            if (entry.FocusJob == null) return true;
            IResourceJobPlatform platform = ResourceJobPlatform;
            if (platform == null) return false;
            string reason;
            if (!RecoverFocusJob(platform, entry, pid, out reason, () => RearmRestoredOrdinaryFields(entry, OrdinaryFields.Priority)))
            {
                LogResourceJobReason("focus-release:" + reason, entry);
                return false;
            }
            return SaveBackgroundResourceCleanup();
        }

        internal void ReleaseRetiredResourceJobs()
        {
            lock (sync)
            {
                if (ResourceJobPlatform == null) return;
                bool changed = false;
                foreach (KeyValuePair<int, Entry> item in map)
                {
                    Entry entry = item.Value;
                    if (entry.FocusJob != null && ReleaseFocusForEntry(entry, item.Key)) changed = true;
                    if (entry.ResourceJobName == null || entry.ResourceJobOnlyIo || entry.ResourceJobRestoringProcess) continue;
                    if (ReleaseLegacyResourceJobLocked(entry, item.Key, false)) changed = true;
                }
                if (changed) SaveBackgroundResourceCleanup();
            }
        }

        private static bool RestoreFocusPriority(IResourceJobPlatform platform, Entry entry, int pid, Action rearmOrdinary = null)
        {
            FocusJobReceipt receipt = entry.FocusJob;
            if (receipt.Priority == 0) return true;
            bool restored;
            if (!platform.RestoreIdlePriority(pid, entry.Creation, receipt.Priority, out restored)) return false;
            if (restored && receipt.OrdinaryPriority && rearmOrdinary != null) rearmOrdinary();
            if (receipt.Priority != IdlePriorityClass) entry.OrdinaryPriorityOwned = false;
            receipt.Priority = 0;
            return true;
        }

        private static bool RecoverFocusJob(IResourceJobPlatform platform, Entry entry, int pid, out string reason, Action rearmOrdinary = null)
        {
            reason = "platform";
            if (platform == null) return false;
            FocusJobReceipt receipt = entry.FocusJob;
            int error;
            IntPtr job = platform.Open(receipt.Name, out error);
            if (job == IntPtr.Zero)
            {
                reason = "open:" + error;
                return false;
            }
            try
            {
                if (!platform.Clear(job, out reason)) return false;
                if (receipt.Disk && ClearResourceIo(platform, job, out reason)) receipt.Disk = false;
                if (!RestoreFocusPriority(platform, entry, pid, rearmOrdinary))
                { reason = "priority"; return false; }
                if (receipt.Disk) return false;
                entry.FocusJob = null;
                return true;
            }
            finally { platform.Close(job); }
        }

        private static bool ValidFocusJobName(string name)
        {
            Guid nonce;
            return name != null && name.StartsWith(FocusJobPrefix, StringComparison.Ordinal)
                && name.Length == FocusJobPrefix.Length + 32
                && Guid.TryParseExact(name.Substring(FocusJobPrefix.Length), "N", out nonce) && nonce != Guid.Empty;
        }
    }
}
