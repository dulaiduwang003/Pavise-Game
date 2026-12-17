using System;
using System.Collections.Generic;
using System.Threading;

namespace PaviseApp
{
    // 策略 全局策略项 后台治理 电源计划 笔记本性能档 Game DVR 实验室 待机内存清理
    internal partial class PanelForm
    {
        private static readonly string[] McpLaboratoryKeys = { LaboratoryPower.EppKey, LaboratoryPower.IdleKey };

        private IEnumerable<McpTool> McpStrategyTools()
        {
            yield return new McpTool("list_global_policies",
                "Every global policy item in Pavise's policy catalog with its key, English title, value kind, valid values, saved global value, scope and execution state. "
                + "scope=global items can be changed with set_global_policy; scope=power_plan uses set_power_plan; scope=scene_mode uses set_scene_mode; "
                + "scope=per_game items are per-game settings (game tools). Retired items are omitted.",
                null, true, args => OnUi(() => McpGlobalPolicies()));

            yield return new McpTool("set_global_policy",
                "Change one global policy item (scope=global in list_global_policies), e.g. GmPauseUpdate, NvMaxPerf, NvShaderCache, GmSuppress (background governance), "
                + "AutoGlobalTimer (global timer resolution, needs administrator, boot configuration applies after restart) or GmStandbyCleanerV2 (standby memory cleaner). "
                + "Bool items take on/off (true/false, 1/0); enum and choice items take one of the listed values. Session items apply from the next game session.",
                new McpSchema().Str("key", "Policy key from list_global_policies.").Str("value", "New value: on/off for bool items, otherwise one of the item's choices."),
                false, args => McpSetGlobalPolicy(args.Str("key"), args.Str("value")));

            yield return new McpTool("get_strategy_settings",
                "Strategy settings outside the generic policy list: background governance, game power plan (current choice and every selectable plan), laptop vendor performance mode, "
                + "Game DVR off, laboratory items, standby memory cleaner (switch, thresholds, presets) and global timer resolution, each with its runtime state.",
                null, true, args => McpStrategySettings());

            yield return new McpTool("set_background_governance",
                "Turn background governance (GmSuppress) on or off. Same as the switch under the scene picker in the strategy panel. Applies to the current and next sessions. "
                + "While on, ordinary background processes get lower priorities and a Windows Job that confines them to the same 3 logical CPUs (efficiency cores first, never the game's pinned cores) "
                + "with a 10 MiB/s disk cap. Anti-cheat and protected processes never get a Job; the program switched to is released at once.",
                new McpSchema().Bool("enabled", "true to govern background processes during games."), false,
                args =>
                {
                    bool on = args.Bool("enabled");
                    return OnUi(() =>
                    {
                        McpSetBackgroundGovernance(on);
                        return McpMap("backgroundGovernance", PolicyResolver.RawGlobalValue(PolicyCatalog.KeySuppress) == "1", "status", gameMode.BackgroundGovernanceStatus);
                    });
                });

            yield return new McpTool("set_power_plan",
                "Choose the power plan Pavise uses during games: managed (recommended: it performed best in testing; Pavise creates and maintains its own plan with parameters matched to this CPU; it only uses a Windows plan as the starting template and is not Windows Ultimate Performance; get_strategy_settings shows the preset in powerPlan.managedPlan), off (don't switch) or the GUID of an existing Windows plan "
                + "from get_strategy_settings. Refused while a game session is running and on handheld PCs. Takes effect from the next game session.",
                new McpSchema().Str("plan", "managed, off, or an existing plan GUID."), false,
                args => McpSetPowerPlan(args.Str("plan")));

            yield return new McpTool("set_laptop_performance",
                "Turn the laptop vendor performance mode on or off (Lenovo SmartFan, ASUS via a running G-Helper, Clevo via InsydeDCHU). Only on laptops with a verified interface; "
                + "used during AC-powered game sessions when the power plan is not 'off'; the original mode is restored after the game.",
                new McpSchema().Bool("enabled", "true to switch to the vendor performance mode during games."), false,
                args => McpSetLaptopPerformance(args.Bool("enabled")));

            yield return new McpTool("set_game_dvr_off",
                "Turn 'Disable Game DVR and Xbox background recording' on or off. While on and the guard runs, Windows background recording, instant replay and recording hotkeys are off; "
                + "turning it off, stopping the guard or exiting restores them.",
                new McpSchema().Bool("enabled", "true to disable Game DVR while the guard runs."), false,
                args =>
                {
                    bool on = args.Bool("enabled");
                    return OnUi(() =>
                    {
                        if (!ApplyGameDvrSuppression(on)) throw new McpToolException("Saving the setting failed");
                        return McpMap("gameDvrOff", gameMode.KillGameDvr, "state", gameMode.AutomaticExecutionState("GameDvrOff"));
                    });
                });

            yield return new McpTool("set_windowed_optimizations",
                "Turn Windows 'Optimizations for windowed games' on or off (Windows 11 22H2 or later). Compatible DX10/11 windowed and borderless games switch to flip presentation; "
                + "restart the game afterwards. The Windows setting is written directly and stays after Pavise exits; other entries in the same setting are kept, "
                + "and uninstalling or clearing data restores the value from before Pavise changed it.",
                new McpSchema().Bool("enabled", "true to turn the optimization on."), false,
                args =>
                {
                    bool on = args.Bool("enabled");
                    return OnUi(() =>
                    {
                        if (!ApplyWindowedOptimization(on)) throw new McpToolException("Changing the Windows setting failed");
                        return McpWindowedState();
                    });
                });

            yield return new McpTool("set_nic_low_latency",
                "Apply low-latency settings to the active physical default-gateway adapter, or restore the recorded adapter. "
                + "Changing TCP and driver settings may briefly disconnect the network when the adapter reloads outside a match. "
                + "Requires administrator rights and explicit user confirmation for either action.",
                new McpSchema().Bool("enabled", "True to apply, false to restore originals.")
                    .Bool("confirmed", "True only after the user explicitly approves the network settings change."), false,
                args =>
                {
                    if (!args.Bool("confirmed")) throw new McpToolException("Explicit user confirmation required");
                    if (!elevated) throw new McpToolException("Requires Pavise to run as administrator");
                    bool on = args.Bool("enabled");
                    return OnUi(() =>
                    {
                        if (!ApplyNicLowLatency(on)) throw new McpToolException("Changing the network adapter settings failed");
                        return McpNicLowLatencyState();
                    });
                });

            yield return new McpTool("set_laboratory",
                "Change a laboratory item. LabEppYieldV1 (EPP power yield, AC laptops with a managed plan) takes on/off. "
                + "LabCpuIdleStrategyV1 takes default (follow the plan), threshold (raise deep-idle thresholds on AC) or disabled (disable CPU idle on AC; "
                + "only for manually overclocked platforms with a fixed all-core frequency, on stock CPUs and especially laptops it lowers boost clocks and FPS). Applied during game sessions and restored on exit.",
                new McpSchema().Str("key", "Laboratory key.", true, McpLaboratoryKeys).Str("value", "on/off, or default/threshold/disabled for LabCpuIdleStrategyV1."), false,
                args => McpSetLaboratory(args.Str("key"), args.Str("value")));

            yield return new McpTool("set_standby_cleaner",
                "Configure the standby memory cleaner (GmStandbyCleanerV2). During games it purges the standby list only when the standby list is at least list_mb and free memory is below free_mb, "
                + "checking every polling_ms. Optional preset (default 1024/1024/4000, conservative 2048/512/8000, aggressive 512/1536/2000) is applied first, then any explicit numbers. "
                + "Turning it on needs administrator rights and valid thresholds. Frequent purges drop file cache and can cause hitches.",
                new McpSchema().Bool("enabled", "Turn the cleaner on or off.", false)
                    .Str("preset", "Threshold preset.", false, new[] { "default", "conservative", "aggressive" })
                    .Int("list_mb", "Standby list threshold in MB (0-1048576).", false, 0, StandbyCleanerOptions.MaximumMegabytes)
                    .Int("free_mb", "Free memory threshold in MB (0-1048576).", false, 0, StandbyCleanerOptions.MaximumMegabytes)
                    .Int("polling_ms", "Polling interval in ms (250-300000).", false, StandbyCleanerOptions.MinimumPollingMilliseconds, StandbyCleanerOptions.MaximumPollingMilliseconds),
                false, McpSetStandbyCleaner);
        }

        private List<object> McpGlobalPolicies()
        {
            var list = new List<object>();
            using (PolicyResolver.BeginReadScope())
            using (Lang.Override(Lang.English))
            {
                foreach (PolicyItem item in PolicyCatalog.All)
                {
                    if (PerformancePolicy.IsRetired(item.Key)) continue;
                    string scope = McpPolicyScope(item.Key);
                    list.Add(McpMap(
                        "key", item.Key,
                        "title", Lang.T(item.LangKey),
                        "kind", item.Kind == PolicyValueKind.Bool ? "bool" : item.Kind == PolicyValueKind.Enum ? "enum" : "choice",
                        "choices", item.Kind == PolicyValueKind.Bool ? new[] { "on", "off" } : item.Choices,
                        "value", McpPolicyValue(item),
                        "default", item.Kind == PolicyValueKind.Bool ? (item.Fallback == "1" ? "on" : "off") : item.Fallback,
                        "scope", scope,
                        "supported", ManualPolicySupported(item.Key),
                        "state", gameMode.AutomaticExecutionState(item.Key)));
                }
            }
            return list;
        }

        // 提优范围的全局默认仍可通过 MCP 设置
        private static string McpPolicyScope(string key)
        {
            if (IsManualPolicyCard(key) || key == PolicyCatalog.KeyBoostScope || key == PolicyCatalog.KeySuppress
                || key == PolicyCatalog.KeyGlobalTimer || key == PolicyCatalog.KeyStandbyCleaner) return "global";
            if (key == PolicyCatalog.KeyPowerPlan) return "power_plan";
            if (key == PolicyCatalog.KeyPreset) return "scene_mode";
            return "per_game";
        }

        private static string McpPolicyValue(PolicyItem item)
        {
            if (item.Key == PolicyCatalog.KeyGlobalTimer) return PerformancePolicy.EnvironmentPreference(item.Key) ? "on" : "off";
            if (item.Key == PolicyCatalog.KeyPowerPlan) return PowerPlan.EffectivePlanId;
            string raw = PolicyResolver.RawGlobalValue(item.Key);
            if (item.Kind == PolicyValueKind.Bool) return raw == "1" ? "on" : "off";
            return raw;
        }

        private object McpSetGlobalPolicy(string key, string value)
        {
            PolicyItem item = PolicyCatalog.ItemOf(key);
            if (item == null) throw new McpToolException("Unknown policy key; see list_global_policies");
            if (PerformancePolicy.IsRetired(key)) throw new McpToolException("This policy is retired");
            string scope = McpPolicyScope(key);
            if (scope == "power_plan") throw new McpToolException("Use set_power_plan to choose the game power plan");
            if (scope == "scene_mode") throw new McpToolException("Use set_scene_mode to switch between Smart and Competitive");
            if (scope != "global") throw new McpToolException("Per-game setting; change it on the game instead");
            if (key == PolicyCatalog.KeyStandbyCleaner)
            {
                bool enable = McpSwitchValue(value);
                return OnUi(() => { McpApplyStandbyEnabled(enable); return McpStandbyState(); });
            }
            return OnUi(() =>
            {
                if (key == PolicyCatalog.KeySuppress)
                {
                    McpSetBackgroundGovernance(McpSwitchValue(value));
                }
                else if (key == PolicyCatalog.KeyGlobalTimer)
                {
                    if (!elevated) throw new McpToolException("Requires Pavise to run as administrator");
                    if (!ApplyEnvironmentPerformanceOption(key, McpSwitchValue(value))) throw new McpToolException("Saving the setting failed");
                }
                else
                {
                    string canonical = McpPolicyCanonical(item, value);
                    if (canonical != "0" && canonical != "off" && !ManualPolicySupported(key)) throw new McpToolException("Not supported on this PC");
                    if (!SaveManualPolicy(item, canonical)) throw new McpToolException("Saving the setting failed");
                }
                using (PolicyResolver.BeginReadScope())
                    return McpMap("key", key, "value", McpPolicyValue(item), "state", gameMode.AutomaticExecutionState(key));
            });
        }

        // 按目录给出的取值严格校验 目录的 Canonical 会把未知值退回默认值 这里不接受
        private static string McpPolicyCanonical(PolicyItem item, string value)
        {
            if (item.Kind == PolicyValueKind.Bool) return McpSwitchValue(value) ? "1" : "0";
            string trimmed = (value ?? "").Trim();
            foreach (string choice in item.Choices)
            {
                if (string.Equals(choice, trimmed, StringComparison.OrdinalIgnoreCase)) return PolicyCatalog.Canonical(item.Key, choice);
            }
            throw new McpToolException("Invalid value; valid values: " + string.Join(", ", item.Choices));
        }

        private static bool McpSwitchValue(string value)
        {
            switch ((value ?? "").Trim().ToLowerInvariant())
            {
                case "on": case "true": case "1": case "yes": case "enabled": return true;
                case "off": case "false": case "0": case "no": case "disabled": return false;
                default: throw new McpToolException("Invalid value; use on or off");
            }
        }

        private void McpSetBackgroundGovernance(bool on)
        {
            if (!PreferenceEditsAllowed) throw new McpToolException("Pavise is busy restoring or resetting; try again later");
            if (!ApplyBackgroundGovernance(on)) throw new McpToolException("Saving the setting failed");
        }

        private Dictionary<string, object> McpStrategySettings()
        {
            McpEnsureLaptopSupport(false);
            return OnUi(() =>
            {
                using (PolicyResolver.BeginReadScope())
                {
                    LaboratoryEppAvailability epp = LaboratoryEppEligibility.Current;
                    var laboratory = new Dictionary<string, object>(StringComparer.Ordinal);
                    foreach (string key in McpLaboratoryKeys)
                    {
                        string value = key == LaboratoryPower.IdleKey
                            ? LaboratorySelection.CanonicalIdle(Settings.LoadStr(key, "default"))
                            : Settings.Load(key, false) ? "on" : "off";
                        laboratory[key] = McpMap("value", value, "state", gameMode.Laboratory.State(key));
                    }
                    laboratory["eppAvailable"] = epp != null && epp.Available;
                    if (epp != null && !epp.Available) laboratory["eppUnavailableReason"] = epp.Detail;
                    LaptopPerformanceCoordinator laptop = gameMode.LaptopPerformance;
                    return McpMap(
                        "backgroundGovernance", McpMap("enabled", PolicyResolver.RawGlobalValue(PolicyCatalog.KeySuppress) == "1",
                            "status", gameMode.BackgroundGovernanceStatus, "editable", PreferenceEditsAllowed),
                        "powerPlan", McpPowerPlanState(),
                        "laptopPerformance", McpMap("supportKnown", laptop.SupportKnown, "supported", laptop.Supported, "enabled", laptop.Enabled,
                            "state", laptop.State, "detail", laptop.Detail),
                        "gameDvrOff", McpMap("enabled", gameMode.KillGameDvr, "state", gameMode.AutomaticExecutionState("GameDvrOff")),
                        "windowedOptimizations", McpWindowedState(),
                        "nicLowLatency", McpNicLowLatencyState(),
                        "laboratory", laboratory,
                        "standbyCleaner", McpStandbyState(),
                        "globalTimer", McpMap("enabled", PerformancePolicy.EnvironmentPreference(PolicyCatalog.KeyGlobalTimer),
                            "state", gameMode.AutomaticExecutionState(PolicyCatalog.KeyGlobalTimer), "detail", gameMode.GlobalTimerResolutionDetail),
                        "administrator", elevated);
                }
            });
        }

        // 按系统里的实际值报告 字段不存在时按系统默认
        private static Dictionary<string, object> McpWindowedState()
        {
            WindowedOptimization windowed = WindowedOptimization.Current;
            bool on;
            bool readable = windowed.TryReadState(out on);
            return McpMap("supported", windowed.Supported, "readable", readable, "enabled", readable && on, "changedByPavise", windowed.HasResidue);
        }

        private static Dictionary<string, object> McpNicLowLatencyState()
        {
            bool owned = NicLowLatencyTweak.OwnsState;
            bool pending = NicLowLatencyTweak.RestorePending;
            bool enabled = !pending && (owned || Settings.Load(NicLowLatencyTweak.PreferenceKey, false));
            return McpMap("enabled", enabled, "changedByPavise", owned, "restorePending", pending);
        }

        private Dictionary<string, object> McpPowerPlanState()
        {
            var choices = new List<object>();
            if (!PowerPlan.HandheldBypass)
            {
                choices.Add(McpMap("id", "managed", "name", "Pavise managed plan (recommended, performs best in testing; Pavise's own plan tuned for this CPU; not Windows Ultimate Performance)"));
                choices.Add(McpMap("id", "off", "name", "Don't switch"));
                foreach (PowerPlanEntry plan in PowerPlan.ListUserPlans()) choices.Add(McpMap("id", plan.Id.ToString(), "name", plan.Name));
            }
            return McpMap("selected", PowerPlan.EffectivePlanId, "handheld", PowerPlan.HandheldBypass, "managedPlan", PowerPlan.ManagedPlanSummary(),
                "lockedInGame", gameMode.IsActive && gameMode.Enabled, "choices", choices);
        }

        private object McpSetPowerPlan(string plan)
        {
            string requested = (plan ?? "").Trim();
            return OnUi(() =>
            {
                string id = requested.ToLowerInvariant();
                if (id != "managed" && id != "off")
                {
                    Guid guid;
                    if (!Guid.TryParse(requested, out guid)) throw new McpToolException("Invalid plan; use managed, off or a plan GUID");
                    PowerPlanEntry match = PowerPlan.ListUserPlans().Find(entry => entry.Id == guid);
                    if (match == null) throw new McpToolException("Unknown power plan GUID; see get_strategy_settings");
                    id = match.Id.ToString();
                }
                switch (ApplyPowerPlan(id))
                {
                    case PowerPlanChoice.Handheld: throw new McpToolException("Handheld PC: Windows and the vendor software manage power plans");
                    case PowerPlanChoice.Locked: throw new McpToolException("Locked while a game is running");
                    case PowerPlanChoice.Failed: throw new McpToolException("Saving the power plan failed");
                }
                return McpPowerPlanState();
            });
        }

        // 机型接口要在后台探测 还没探测过时在 MCP 线程里探一次 探测中则等它结束
        private void McpEnsureLaptopSupport(bool wait)
        {
            if (gameMode.LaptopPerformance.SupportKnown) return;
            if (Interlocked.CompareExchange(ref laptopPerformanceProbeBusy, 1, 0) == 0)
            {
                try { gameMode.LaptopPerformance.RefreshSupport(); }
                catch (Exception error) { Logger.Info(Logger.Format("笔记本性能档可用性： {0}", "Laptop profile availability: {0}", error.GetType().Name)); }
                finally { Interlocked.Exchange(ref laptopPerformanceProbeBusy, 0); }
                try { OnUi(() => RefreshStrategyControls()); }
                catch (McpToolException) { }
                return;
            }
            for (int i = 0; wait && i < 100 && Volatile.Read(ref laptopPerformanceProbeBusy) != 0; i++) Thread.Sleep(100);
        }

        private object McpSetLaptopPerformance(bool on)
        {
            McpEnsureLaptopSupport(true);
            return OnUi(() =>
            {
                LaptopPerformanceCoordinator laptop = gameMode.LaptopPerformance;
                if (!laptop.SupportKnown) throw new McpToolException("Laptop interface detection is still running; try again shortly");
                if (!laptop.Supported) throw new McpToolException("Not supported on this PC");
                if (!ApplyLaptopPerformance(on)) throw new McpToolException("Saving the setting failed");
                return McpMap("enabled", laptop.Enabled, "state", laptop.State, "detail", laptop.Detail);
            });
        }

        private object McpSetLaboratory(string key, string value)
        {
            if (Array.IndexOf(McpLaboratoryKeys, key) < 0) throw new McpToolException("Unknown laboratory key");
            string stored;
            if (key == LaboratoryPower.IdleKey)
            {
                stored = (value ?? "").Trim().ToLowerInvariant();
                if (stored != "default" && stored != "threshold" && stored != "disabled") throw new McpToolException("Invalid value; use default, threshold or disabled");
            }
            else stored = McpSwitchValue(value) ? "1" : "0";
            return OnUi(() =>
            {
                if (key == LaboratoryPower.EppKey && stored == "1")
                {
                    LaboratoryEppAvailability epp = LaboratoryEppEligibility.Current;
                    if (epp == null || !epp.Available) throw new McpToolException("Not supported on this PC" + (epp == null ? "" : ": " + epp.Detail));
                }
                bool unchanged = key == LaboratoryPower.IdleKey
                    ? LaboratorySelection.CanonicalIdle(Settings.LoadStr(key, "default")) == stored
                    : Settings.Load(key, false) == (stored == "1");
                if (!unchanged && !SaveLaboratoryPreference(key, stored)) throw new McpToolException("Saving the setting failed");
                RefreshAutomationPage();
                return McpMap("key", key, "value", key == LaboratoryPower.IdleKey ? stored : stored == "1" ? "on" : "off",
                    "state", gameMode.Laboratory.State(key));
            });
        }

        private object McpSetStandbyCleaner(McpArgs args)
        {
            bool hasOptions = args.Has("preset") || args.Has("list_mb") || args.Has("free_mb") || args.Has("polling_ms");
            if (!hasOptions && !args.Has("enabled")) throw new McpToolException("Nothing to change; pass enabled, preset or thresholds");
            string preset = args.StrOr("preset", null);
            int? list = args.Has("list_mb") ? args.Int("list_mb") : (int?)null;
            int? free = args.Has("free_mb") ? args.Int("free_mb") : (int?)null;
            int? polling = args.Has("polling_ms") ? args.Int("polling_ms") : (int?)null;
            bool? enabled = args.Has("enabled") ? args.Bool("enabled") : (bool?)null;
            return OnUi(() =>
            {
                if (hasOptions)
                {
                    StandbyCleanerOptions start = preset == "conservative" ? StandbyCleanerOptions.Conservative
                        : preset == "aggressive" ? StandbyCleanerOptions.Aggressive
                        : preset == "default" ? StandbyCleanerOptions.Default
                        : gameMode.StandbyCleaningOptions ?? StandbyCleanerOptions.Default;
                    var options = new StandbyCleanerOptions(list ?? start.ListMegabytes, free ?? start.FreeMegabytes, polling ?? start.PollingMilliseconds);
                    if (!options.IsValid) throw new McpToolException("Invalid thresholds");
                    if (!ApplyStandbyCleanerOptions(options)) throw new McpToolException("Saving the thresholds failed");
                }
                if (enabled.HasValue) McpApplyStandbyEnabled(enabled.Value);
                return McpStandbyState();
            });
        }

        // 开启前的检查与环境页确认框之前的检查相同 MCP 不弹确认
        private void McpApplyStandbyEnabled(bool on)
        {
            if (on && !elevated) throw new McpToolException("Requires Pavise to run as administrator");
            if (on && !gameMode.StandbyCleaningOptionsValid) throw new McpToolException("Saved thresholds are invalid; set preset or thresholds first");
            if (!ApplyStandbyCleanerEnabled(on)) throw new McpToolException("Saving the setting failed");
        }

        private Dictionary<string, object> McpStandbyState()
        {
            StandbyCleanerOptions options = gameMode.StandbyCleaningOptions;
            string preset = "custom";
            if (options != null)
            {
                foreach (KeyValuePair<string, StandbyCleanerOptions> known in new[] {
                    new KeyValuePair<string, StandbyCleanerOptions>("default", StandbyCleanerOptions.Default),
                    new KeyValuePair<string, StandbyCleanerOptions>("conservative", StandbyCleanerOptions.Conservative),
                    new KeyValuePair<string, StandbyCleanerOptions>("aggressive", StandbyCleanerOptions.Aggressive) })
                {
                    if (known.Value.ListMegabytes == options.ListMegabytes && known.Value.FreeMegabytes == options.FreeMegabytes
                        && known.Value.PollingMilliseconds == options.PollingMilliseconds) preset = known.Key;
                }
            }
            return McpMap(
                "enabled", gameMode.StandbyCleanerEnabled,
                "optionsValid", gameMode.StandbyCleaningOptionsValid,
                "preset", preset,
                "listMegabytes", options == null ? (object)null : options.ListMegabytes,
                "freeMegabytes", options == null ? (object)null : options.FreeMegabytes,
                "pollingMilliseconds", options == null ? (object)null : options.PollingMilliseconds,
                "state", gameMode.AutomaticExecutionState(PolicyCatalog.KeyStandbyCleaner));
        }
    }
}
