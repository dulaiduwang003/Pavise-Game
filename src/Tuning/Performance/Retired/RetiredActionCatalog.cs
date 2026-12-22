using System;

namespace PaviseApp
{
    // 所有已下架、可能留下系统改动的功能 PerformanceActionStore 靠这张表认出已下架功能的恢复记录
    internal static class RetiredActionCatalog
    {
        internal static readonly RetiredAction[] All = new RetiredAction[]
        {
            RetiredRegistryAction.ForegroundQuantum,
            RetiredRegistryAction.NtfsLastAccess,
            new RetiredVisualEffects(),
            new RetiredNvBackgroundFps(),
            new RetiredDefenderExclusion(),
            new RetiredDefenderSession(),
            new RetiredShortNames(),
            RetiredNicLowLatency.Instance,
            RetiredGameMitigations.Instance,
            RetiredAceSuppression.Instance,
            // 下面这些很早就下架了 旧版每次启动都丢弃记录 不会再有残留 只清记录
            new RetiredRecordOnly("AutoGameMitigationsV1"),
            new RetiredRecordOnly("AutoOpenGlThreadsV1"),
            new RetiredRecordOnly("EnvStorageIdleV1"),
            new RetiredRecordOnly("EnvStorageRuntimeV1"),
            new RetiredRecordOnly("EnvStorageD3ColdV1"),
            new RetiredRecordOnly("EnvPrivacyBackgroundGlobalV1")
        };

#if PAVISE_SELFTEST
        // 自检替换整张表 不碰真实系统
        internal static RetiredAction[] ForTest;
#endif

        internal static RetiredAction[] Current
        {
            get
            {
#if PAVISE_SELFTEST
                if (ForTest != null) return ForTest;
#endif
                return All;
            }
        }

        internal static RetiredAction Find(string id)
        {
            foreach (RetiredAction action in Current)
                if (string.Equals(action.Id, id, StringComparison.Ordinal)) return action;
            return null;
        }
    }
}
