using System;
using System.Collections.Generic;

namespace PaviseApp
{
    internal enum ConfigurationPresetKind { Recommended, Extreme }

    internal sealed class ConfigurationPresetEntry
    {
        internal readonly string Key;
        internal readonly string TitleKey;
        internal readonly PerformanceRestartScope RestartScope;
        internal readonly string RecommendedValue, ExtremeValue;
        internal readonly SystemEnhancementPart? Enhancement;

        internal ConfigurationPresetEntry(string key, string titleKey, string recommended, string extreme,
            PerformanceRestartScope restartScope, SystemEnhancementPart? enhancement)
        {
            Key = key;
            TitleKey = titleKey;
            RecommendedValue = recommended;
            ExtremeValue = extreme;
            RestartScope = restartScope;
            Enhancement = enhancement;
        }

        internal string Title { get { return Lang.T(TitleKey); } }
        internal bool RestartRequired { get { return RestartScope != PerformanceRestartScope.None; } }
        internal string Value(ConfigurationPresetKind preset)
        {
            return preset == ConfigurationPresetKind.Extreme ? ExtremeValue : RecommendedValue;
        }
    }

    internal static class ConfigurationPresetCatalog
    {
        internal const string Power = "PowerPlanChoice";
        internal const string GameDvr = "GameDvrOff";
        internal const string Windowed = "WindowedOptimizations";

        internal static readonly ConfigurationPresetKind[] Presets =
            { ConfigurationPresetKind.Recommended, ConfigurationPresetKind.Extreme };

        // 顺序就是确认和应用顺序 空值表示此预设不设置这一项
        private static readonly ConfigurationPresetEntry[] Entries = BuildEntries();

        private static ConfigurationPresetEntry[] BuildEntries()
        {
            var entries = new List<ConfigurationPresetEntry>
            {
                Entry(PolicyCatalog.KeySuppress, "background.governance.title", "on", "on"),
                Entry(PolicyCatalog.KeyBoost, "gm.scheduling.resources.title", "on", "on"),
                Entry(PolicyCatalog.KeyThreadBoost, "auto.threadboost", "on", "on"),
                Entry(Power, "plan.pick.title", "managed", "managed"),
                Entry(GameDvr, "config.preset.gameDvr", "off", "off"),
                Entry(Windowed, "env.windowed", "on", "on", PerformanceRestartScope.ProcessRestart)
            };
            foreach (SystemEnhancementPart part in PerformanceTuning.SystemEnhancementParts)
            {
                string key = Lang.SystemEnhancementKey(part.ToString());
                string recommended = part == SystemEnhancementPart.KernelAutologgers ? null : "on";
                entries.Add(new ConfigurationPresetEntry(key, key + ".title", recommended, "on", PerformanceRestartScope.SystemRestart, part));
            }
            entries.AddRange(new[]
            {
                Entry(PolicyCatalog.KeyPauseUpdate, "gm.pausewu", null, "on"),
                Entry(LaboratoryPower.IdleKey, "config.preset.lab.cpuIdle", null, "threshold"),
                // 恒定节拍只进极限预设 写启动配置 需重启
                Entry(PolicyCatalog.KeyTimerTick, "set.timertick", null, "on", PerformanceRestartScope.SystemRestart)
            });
            return entries.ToArray();
        }

        private static ConfigurationPresetEntry Entry(string key, string titleKey, string recommended, string extreme,
            PerformanceRestartScope restartScope = PerformanceRestartScope.None)
        {
            return new ConfigurationPresetEntry(key, titleKey, recommended, extreme, restartScope, null);
        }

        internal static ConfigurationPresetEntry Find(string key) { return Array.Find(Entries, entry => entry.Key == key); }

        internal static IEnumerable<ConfigurationPresetEntry> For(ConfigurationPresetKind preset)
        {
            if (Array.IndexOf(Presets, preset) < 0) throw new ArgumentOutOfRangeException("preset");
            foreach (ConfigurationPresetEntry entry in Entries)
                if (entry.Value(preset) != null) yield return entry;
        }

        // 预设里的 NVIDIA 项只在游戏会用到 NVIDIA 显卡时出现和执行 撤销记录仍按完整目录读取
        internal static bool VendorVisible(string key)
        {
            return PolicyCatalog.VendorOptionVisible(key);
        }

        internal static IEnumerable<ConfigurationPresetEntry> Shown(ConfigurationPresetKind preset)
        {
            foreach (ConfigurationPresetEntry entry in For(preset))
                if (VendorVisible(entry.Key)) yield return entry;
        }

        internal static string Name(ConfigurationPresetKind preset)
        {
            return Lang.T(preset == ConfigurationPresetKind.Extreme ? "config.preset.extreme" : "config.preset.recommended");
        }

        internal static bool IsPerGame(string key)
        {
            return key == PolicyCatalog.KeyBoost || key == PolicyCatalog.KeyThreadBoost;
        }
    }
}
