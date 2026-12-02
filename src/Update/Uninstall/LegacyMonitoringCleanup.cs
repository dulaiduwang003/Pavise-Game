using System;
using System.Threading;

namespace PaviseApp
{
    internal static class LegacyMonitoringCleanup
    {
        internal const string RetiredWorkloadVerdictPrefix = "WorkloadWideVerdictV1:";
        private static int queued;
        // 旧版监控装过 RTSS 时留下的所有权回执也一并清掉 RTSS 本身不再由 Pavise 卸载
        private static readonly string[] RetiredPreferences = {
            "RtssInstallationOwnerV1",
            "PerfMonitorEnabledV1", "PerfMonitorEnabledV2", "GameRunReportsEnabledV1",
            "PerfMonitorDisplayIntervalMsV2", "PerfMonitorTextStyleV2", "PerfMonitorColorsV1",
            "PerfMonitorLayoutV1", "PerfMonitorMetricsV1", "PerfMonitorIntervalMsV1",
            "PerfMonitorAppearanceV1", "PerfMonitorHotkeyV1"
        };

        internal static void Start()
        {
            if (Interlocked.Exchange(ref queued, 1) != 0) return;
            ThreadPool.QueueUserWorkItem(delegate {
                try
                {
                    foreach (string key in RetiredPreferences) Settings.TryRemove(key, false);
                    string[] verdicts;
                    if (Settings.TryLoadStoredNames(RetiredWorkloadVerdictPrefix, out verdicts))
                        foreach (string key in verdicts) Settings.TryRemove(key, false);
                }
                catch (Exception error) { Logger.Warn(Logger.Format("旧组件清理保留回执： {0}", "Legacy component cleanup retained its receipt: {0}", error.GetType().Name)); }
            });
        }
    }
}
