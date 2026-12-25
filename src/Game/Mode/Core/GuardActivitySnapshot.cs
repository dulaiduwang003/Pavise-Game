using System;
using System.Collections.Generic;

namespace PaviseApp
{
    internal sealed class GuardActivitySnapshot
    {
        internal readonly long Session;
        internal readonly KeyValuePair<int, long>[] Processes;
        internal readonly long CapturedTicks;
        internal readonly bool Pending;
        internal readonly long ForegroundVersion;
        internal readonly bool SmartSwitchedOut;
        internal readonly bool BackgroundReleasePending;
        internal readonly bool ActivityPending;

        internal GuardActivitySnapshot(long session, KeyValuePair<int, long>[] processes, bool pending = false,
            long foregroundVersion = 0, bool smartSwitchedOut = false, bool backgroundReleasePending = false, bool activityPending = false)
        {
            Session = session; Processes = processes ?? new KeyValuePair<int, long>[0];
            Pending = pending || activityPending; CapturedTicks = DateTime.UtcNow.Ticks;
            ForegroundVersion = foregroundVersion; SmartSwitchedOut = smartSwitchedOut; BackgroundReleasePending = backgroundReleasePending;
            ActivityPending = activityPending;
        }

        // 成功状态来自执行器回执 身份与存活检查复用已有扫描 界面不另行扫描
        internal static GuardActivitySnapshot Create(long session, ProcessSnapshot scan,
            IEnumerable<KeyValuePair<int, long>> receipts,
            long foregroundVersion = 0, bool smartSwitchedOut = false, bool backgroundReleasePending = false, bool activityPending = false)
        {
            if (scan == null || DateTime.UtcNow.Ticks - scan.TakenTicks > TimeSpan.FromSeconds(15).Ticks)
                return new GuardActivitySnapshot(session, null, true, foregroundVersion, smartSwitchedOut, backgroundReleasePending, activityPending);
            var byPid = new Dictionary<int, KeyValuePair<int, long>>();
            foreach (KeyValuePair<int, long> receipt in receipts)
            {
                ProcEntry live = scan.Find(receipt.Key);
                if (live == null || receipt.Value <= 0 || live.Creation != receipt.Value) continue;
                byPid[receipt.Key] = receipt;
            }
            var processes = new List<KeyValuePair<int, long>>(byPid.Values);
            processes.Sort((a, b) => a.Key.CompareTo(b.Key));
            return new GuardActivitySnapshot(session, processes.ToArray(), activityPending,
                foregroundVersion, smartSwitchedOut, backgroundReleasePending, activityPending);
        }

        internal string Summary
        {
            get
            {
                if (SmartSwitchedOut)
                    return BackgroundReleasePending
                        ? PerformancePolicy.Text("检测到切出游戏，正在释放后台压制…", "Game switched out; background release pending")
                        : PerformancePolicy.Text("检测到切出游戏，已释放后台压制", "Game switched out; background suppression released");
                if (Pending) return ActivityPending
                    ? PerformancePolicy.Text("后台压制状态待核验…", "Background suppression verification pending…")
                    : PerformancePolicy.Text("正在读取本局执行结果…", "Reading this session's actions…");
                return PerformancePolicy.Text("已压制 ", "Suppressed ") + Processes.Length
                    + PerformancePolicy.Text(" 个进程", " processes");
            }
        }

    }
}
