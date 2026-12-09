using System;
using System.Collections.Generic;

namespace PaviseApp
{
    internal sealed class PolicySnapshot
    {
        private readonly Dictionary<string, string> values;
        private readonly bool gameSchedulingRuleOff;
        // 逐游戏快照 全局快照不套用逐游戏的默认值
        private readonly bool gameScoped;

        public readonly string ProfileId;

        public readonly string ProfileName;

        internal readonly ManualCorePlan ManualCores;

        public int OverrideCount
        {
            get
            {
                return (values == null ? 0 : values.Count) + (ManualCores == null ? 0 : 1);
            }
        }

        public bool IsGlobal
        {
            get
            {
                return OverrideCount == 0;
            }
        }

        public PerformancePreset Preset
        {
            get
            {
                int result;
                if (!int.TryParse(ValueOf("PerformancePreset"), out result))
                {
                    return PerformancePreset.Standard;
                }
                return PresetValue.From(result);
            }
        }

        public bool SuppressBackground
        {
            get
            {
                if (PolicyResolver.GlobalValue("GmSuppress") == "1")
                {
                    return On("GmSuppress");
                }
                return false;
            }
        }

        // 性能优先级（GmBoost）只有逐游戏开关 默认开 没有在深度调优里单独关掉的游戏都开着 不读全局保存值
        public bool BoostGame
        {
            get
            {
                return GameSwitchOn(PolicyCatalog.KeyBoost);
            }
        }

        public uint GameCpuPriorityClass
        {
            get { return ValueOf(PolicyCatalog.KeyGameCpuPriorityClass) == "realtime" ? Native.REALTIME_PRIORITY_CLASS : Native.HIGH_PRIORITY_CLASS; }
        }

        // 只看这款游戏单独保存的值 没有保存过 或不是某款游戏的快照时 按开处理
        private bool GameSwitchOn(string key)
        {
            string value;
            if (!gameScoped || values == null || !values.TryGetValue(key, out value)) return true;
            return key == ThreadBoostSelection.Key ? ThreadBoostSelection.IsOn(value) : value == "1";
        }

        public bool GameSchedulingOn
        {
            get
            {
                // 总开关关闭时 导入的逐游戏开启值也不能重新放行运行期控制
                return !gameSchedulingRuleOff && PolicyResolver.GlobalValue(PolicyCatalog.KeyGameScheduling) == "1" && On(PolicyCatalog.KeyGameScheduling);
            }
        }

        public bool WideBackgroundScope
        {
            get
            {
                if (SuppressBackground)
                {
                    return PerformancePolicy.SceneUsesWideBackgroundScope(Preset);
                }
                return false;
            }
        }

        public bool ProcessorTuning
        {
            get
            {
                if (PowerPlanOn)
                {
                    return PerformancePolicy.SceneTunesProcessor(Preset);
                }
                return false;
            }
        }

        public bool ThreadBoostOn
        {
            get
            {
                // 游戏线程提优和性能优先级一样 只有逐游戏开关 默认开
                return GameSwitchOn(ThreadBoostSelection.Key);
            }
        }

        public bool RenderLane
        {
            get
            {
                return ThreadBoostOn;
            }
        }

        public bool FrameCoordinationOn
        {
            get
            {
                return ThreadBoostOn;
            }
        }

        public bool PowerPlanOn
        {
            get
            {
                return !PowerPlan.NoSwitchSelected;
            }
        }

        public bool StandbyCleaner
        {
            get
            {
                return On("GmStandbyCleanerV2");
            }
        }

        public bool PauseDownloads
        {
            get
            {
                return SuppressBackground;
            }
        }

        public bool PauseUpdate
        {
            get
            {
                return On("GmPauseUpdate");
            }
        }

        public bool PauseMaintenance
        {
            get
            {
                return SuppressBackground;
            }
        }

        public bool PauseServices
        {
            get
            {
                return false;
            }
        }

        public bool Awake
        {
            get
            {
                return true;
            }
        }

        public bool AutoCoresAllowed
        {
            get
            {
                if (ManualCores != null)
                {
                    return On("GmAutoCoresV2");
                }
                return false;
            }
        }

        public bool GpuPowerMax
        {
            get
            {
                return false;
            }
        }

        public bool NvMaxPerf
        {
            get
            {
                return On("NvMaxPerf");
            }
        }

        public bool NvShaderCacheMax
        {
            get
            {
                return On("NvShaderCache");
            }
        }

        public bool NvRebar
        {
            get
            {
                return On("GameNvRebarV1") || NvRebarLarge;
            }
        }

        public bool NvRebarLarge
        {
            get
            {
                return ValueOf("GameNvRebarV1") == "2";
            }
        }

        public bool NvLowLatency
        {
            get
            {
                return On(PolicyCatalog.KeyGameLowLatency);
            }
        }

        public string NvDlssMode
        {
            get
            {
                return "off";
            }
        }

        public bool AmdAntiLag
        {
            get
            {
                return false;
            }
        }

        public bool AmdAfmf
        {
            get
            {
                return false;
            }
        }

        public bool GlobalTimerLease
        {
            get
            {
                return On("AutoGlobalTimer");
            }
        }

        public bool EffSuppress
        {
            get
            {
                return SuppressBackground;
            }
        }

        public bool BackgroundSoftCpuSets
        {
            get
            {
                return PolicyResolver.GlobalValue(PolicyCatalog.KeyBackgroundSoftCpuSets) == "1";
            }
        }

        public bool EffBackgroundSoftCpuSets
        {
            get
            {
                return EffSuppress && BackgroundSoftCpuSets;
            }
        }

        public bool EffBoost
        {
            get
            {
                return BoostGame;
            }
        }

        public bool EffLane
        {
            get
            {
                return RenderLane;
            }
        }

        internal PolicySnapshot(GameProfile profile)
        {
            if (profile == null)
            {
                return;
            }
            gameScoped = true;
            CriticalThreadRule savedSchedulingRule = PolicyResolver.StoredSchedulingRule(profile);
            gameSchedulingRuleOff = savedSchedulingRule == null || !savedSchedulingRule.PinsRenderThread;
            ManualCores = ManualCorePlan.Parse(ManualCorePlan.Raw(profile));
            Dictionary<string, string> overrides = profile.Overrides;
            if (overrides.ContainsKey("GmRenderLane") || overrides.ContainsKey("FrameCoordination"))
            {
                // 旧开关迁移会改字典 只在这个分支复制档案
                overrides = new Dictionary<string, string>(overrides, StringComparer.Ordinal);
                if (!ThreadBoostSelection.MigrateOverrides(overrides)) overrides[ThreadBoostSelection.Key] = ThreadBoostSelection.Off;
            }
            foreach (KeyValuePair<string, string> saved in overrides)
            {
                PolicyItem item = PolicyCatalog.ItemOf(saved.Key);
                if (item == null || item.Key == "PerformancePreset" || item.Key == "PowerPlanOn") continue;
                if (values == null) values = new Dictionary<string, string>(StringComparer.Ordinal);
                values.Add(item.Key, PolicyCatalog.Canonical(item.Key, saved.Value) ?? item.Fallback);
            }
            ProfileId = profile.Id;
            ProfileName = profile.Name;
        }

        public bool HasOverride(string key)
        {
            if (key == ManualCorePlan.Key) return ManualCores != null;
            return key != null && values != null && values.ContainsKey(key);
        }

        public string ValueOf(string key)
        {
            if (key == null)
            {
                return null;
            }
            if (PerformancePolicy.IsRetired(key))
            {
                return "0";
            }
            string resolveResult = PerformancePolicy.Resolve(key, RawValueOf);
            if (resolveResult != null)
            {
                return resolveResult;
            }
            PolicyItem policyItem = PolicyCatalog.ItemOf(key);
            if (policyItem != null)
            {
                return policyItem.Fallback;
            }
            return null;
        }

        internal string RawValueOf(string key)
        {
            if (PerformancePolicy.IsRetired(key))
            {
                return "0";
            }
            if (key == "PowerPlanOn")
            {
                return PolicyResolver.RawGlobalValue(key);
            }
            string value;
            if (values == null || !values.TryGetValue(key, out value))
            {
                // 渲染线程亲和性逐游戏默认关闭 没有显式开启值的游戏不继承全局值 全局值只是总开关 由 GameSchedulingOn 另行核对
                if (gameScoped && key == PolicyCatalog.KeyGameScheduling) return "0";
                // 性能优先级和游戏线程提优没有全局开关 没单独保存过就是默认开
                if (key == PolicyCatalog.KeyBoost || key == ThreadBoostSelection.Key) return PolicyCatalog.ItemOf(key).Fallback;
                return PolicyResolver.RawGlobalValue(key);
            }
            return value;
        }

        private bool On(string key)
        {
            return ValueOf(key) == "1";
        }
    }
}
