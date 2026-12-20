using System;

namespace PaviseApp
{
    internal static class PerformancePolicy
    {
        internal const string VersionKey = "AutomaticPolicyV1";

        internal static bool IsRetired(string key)
        {
            switch (key)
            {
            default:
                if (!ThreadBoostSelection.IsLegacy(key))
                {
                    return IsRetiredSceneRule(key);
                }
                break;
            case "AmdAntiLag":
            // 「显卡最高性能」是游戏卡片里的逐游戏开关 旧的全局值在启动时迁移
            case "NvMaxPerf":
            // 旧的着色器缓存无上限值不读取 已写入的驱动项按恢复记录还原
            case "NvShaderCache":
            case "GmGpuPowerMax":
            case "GmWsTrimV1":
            case "GmLaptopPerfV1":
            case "GmIdlePolicyV1":
            case "GmPauseServices":
            case "AutoLaptopPerformanceV1":
            case "AutoBackgroundCoreLayoutV1":
            case "GmBoostMemoryV1":
            case "GmDwmBoost":
                break;
            }
            return true;
        }

        internal static bool IsRetiredSceneRule(string key)
        {
            if (key != "GmAggressive")
            {
                return key == "GmAdaptiveEscalateV1";
            }
            return true;
        }

        internal static bool IsEnvironment(string key)
        {
            switch (key)
            {
            default:
                return key == "GmStandbyCleanerV2";
            case "AutoTimerTick":
            case "AutoGlobalTimer":
                return true;
            }
        }

        internal static bool IsIndependentManual(string key)
        {
            switch (key)
            {
            case "EnvCpuMitigationsV1":
            case "EnvAudioIdleV1":
            case PerformanceActionCatalog.MultimediaProfile:
            case "EnvVbsDisabledV1":
            case "AutoTimerTick":
            case "AutoGlobalTimer":
                return true;
            default:
                return false;
            }
        }

        internal static bool EnvironmentPreference(string key)
        {
            // 已下线的永远不再想要 现有的恢复流程会把留下的改动还原
            if (IsRetired(key))
            {
                return false;
            }
            bool value;
            if (Settings.TryLoadStoredBool(key, out value))
            {
                return value;
            }
            if (key == "AutoTimerTick")
            {
                return TimerTickTweak.OwnsState;
            }
            if (key != "AutoGlobalTimer")
            {
                return false;
            }
            return GlobalTimerResTweak.OwnsState;
        }

        internal static bool IsIntent(string key)
        {
            switch (key)
            {
            default:
                return key == "GameDisableFullscreenOptimizationsV1" || key == PolicyCatalog.KeyGameControlFlowGuard || key == PolicyCatalog.KeyGameCetShadowStack;
            case "PerformancePreset":
            case "GmAutoCoresV2":
            case "GameFamilyBackground":
            case "GameNvRebarV1":
            case PolicyCatalog.KeyGameNvMaxPerf:
            case PolicyCatalog.KeyGameFrameGeneration:
            case PolicyCatalog.KeyGameFrameMultiplier:
            case PolicyCatalog.KeyGameAceSuppression:
                return true;
            }
        }

        internal static bool IsGamePriorityOption(string key)
        {
            switch (key)
            {
            default:
                return key == "GmBoostGpuV1";
            case "GmBoostCpuV1":
            case "GmBoostIoV1":
                return true;
            }
        }

        // 智能和竞技在游戏前台时都按完整范围治理 带窗口的应用也纳入 区别只在切出游戏时智能释放 竞技保留
        // 智能切出时整轮释放 不再扫描 所以完整范围只在游戏前台期间生效
        internal static bool SceneUsesWideBackgroundScope(PerformancePreset mode)
        {
            return mode == PerformancePreset.Standard || PresetValue.IsCompetitive(mode);
        }

        internal static bool SceneTunesProcessor(PerformancePreset mode)
        {
            return mode == PerformancePreset.Standard || mode == PerformancePreset.Competitive;
        }

        internal static string Text(string zh, string en)
        {
            return Lang.Text(zh, en);
        }

        internal static string Resolve(string key, Func<string, string> raw)
        {
            if (key == null)
            {
                return null;
            }
            if (IsRetired(key))
            {
                if (key != "GmThreadBoostStrategyV1")
                {
                    return "0";
                }
                return "off";
            }
            if (IsGamePriorityOption(key))
            {
                return Resolve("GmBoost", raw);
            }
            if (key == "GmAwake") return "1";
            // 下载暂停与自动维护限制都随对局写入 退局恢复 由后台治理统一控制 不单独保存开关
            if (key == "GmPauseDl" || key == "GmPauseMaintenanceV1") return PolicyResolver.GlobalValue("GmSuppress") == "1" ? Resolve("GmSuppress", raw) : "0";
            if (key == "PowerPlanOn")
            {
                if (!PowerPlan.NoSwitchSelected)
                {
                    return "1";
                }
                return "0";
            }
            if (IsEnvironment(key))
            {
                if (!EnvironmentPreference(key))
                {
                    return "0";
                }
                return "1";
            }
            return raw(key);
        }

        internal static string Reason(string key)
        {
            return Text("按您的手动选择和适用条件执行，恢复规则保持不变", "Follows your manual choice and eligibility conditions; restoration rules are unchanged");
        }
    }
}
