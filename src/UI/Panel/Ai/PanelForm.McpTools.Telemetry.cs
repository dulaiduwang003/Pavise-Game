using System;
using System.Collections.Generic;

namespace PaviseApp
{
    // 会话被动性能遥测 查询 对比与调优检查点回滚 MCP 工具
    internal partial class PanelForm
    {
        private IEnumerable<McpTool> McpTelemetryTools()
        {
            yield return new McpTool("get_session_telemetry",
                "Read recorded passive game session telemetry (FPS, 1% low, 0.1% low, stutters, DPC >1ms count, suppressed process/service counts, GPU/CPU thermal and power peaks, throttle flags, and active settings snapshot hash). Bounded to the latest 20 sessions.",
                new McpSchema().Str("id", "Session id from history, or 'latest' to return only the newest session.", false)
                    .Int("limit", "How many recent sessions to return when listing history (default 10, max 20).", false, 1, SessionTelemetryStore.MaxEntries)
                    .Str("game", "Optional game name or profile id filter.", false),
                true, args => McpGetSessionTelemetry(args.StrOr("id", null), args.IntOr("limit", 10), args.StrOr("game", null)));

            yield return new McpTool("compare_session_telemetry",
                "Compare two recorded game sessions (A/B diff): FPS, 1% low, 0.1% low, median frame time, stutters, DPC spikes, thermal/power deltas, and exact active settings delta. Defaults to comparing the two most recent sessions.",
                new McpSchema().Str("baseline_id", "Baseline session id (defaults to second newest session).", false)
                    .Str("candidate_id", "Candidate session id (defaults to newest session).", false),
                true, args => McpCompareSessionTelemetry(args.StrOr("baseline_id", null), args.StrOr("candidate_id", null)));

            yield return new McpTool("create_tuning_checkpoint",
                "Capture a local reversible checkpoint of Pavise's current global policy settings and all per-game overrides (with an optional label) before testing tuning changes.",
                new McpSchema().Str("label", "Optional human-readable label for this checkpoint.", false),
                false, args => McpCreateTuningCheckpoint(args.StrOr("label", null)));

            yield return new McpTool("rollback_tuning_checkpoint",
                "Deterministically restore reversible global settings and per-game overrides back to a previously created checkpoint (defaults to the most recent checkpoint).",
                new McpSchema().Str("checkpoint_id", "Checkpoint id from create_tuning_checkpoint (defaults to 'latest').", false)
                    .Str("game_id", "Optional game profile id to roll back only that game's overrides without touching global settings.", false),
                false, args => McpRollbackTuningCheckpoint(args.StrOr("checkpoint_id", "latest"), args.StrOr("game_id", null)));
        }

        private IEnumerable<McpResource> McpTelemetryResources()
        {
            yield return new McpResource(
                "pavise://sessions/latest",
                "Latest Game Session Telemetry",
                "Most recent recorded passive game session telemetry including FPS percentiles, stutters, DPC spikes, thermals, throttle flags, and active settings snapshot.",
                "application/json",
                delegate
                {
                    SessionTelemetryEntry latest = SessionTelemetryStore.Latest();
                    return McpMap("available", latest != null, "session", latest == null ? null : latest.ToMap());
                });

            yield return new McpResource(
                "pavise://sessions/history",
                "Game Session Telemetry History",
                "Bounded 20-entry JSON ring buffer of passive game session telemetry records.",
                "application/json",
                delegate
                {
                    List<SessionTelemetryEntry> all = SessionTelemetryStore.Load();
                    List<object> list = new List<object>(all.Count);
                    foreach (SessionTelemetryEntry entry in all) list.Add(entry.ToMap());
                    return McpMap("maxEntries", SessionTelemetryStore.MaxEntries, "count", list.Count, "sessions", list);
                });
        }

        private static Dictionary<string, object> McpGetSessionTelemetry(string id, int limit, string gameFilter)
        {
            if (!string.IsNullOrEmpty(id))
            {
                SessionTelemetryEntry found = SessionTelemetryStore.Find(id);
                return McpMap("found", found != null, "session", found == null ? null : found.ToMap());
            }
            List<SessionTelemetryEntry> all = SessionTelemetryStore.Load();
            List<object> filtered = new List<object>();
            foreach (SessionTelemetryEntry entry in all)
            {
                if (!string.IsNullOrEmpty(gameFilter)
                    && !string.Equals(entry.Game, gameFilter, StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(entry.ProfileId, gameFilter, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                filtered.Add(entry.ToMap());
                if (filtered.Count >= limit) break;
            }
            return McpMap(
                "maxEntries", SessionTelemetryStore.MaxEntries,
                "count", filtered.Count,
                "latest", filtered.Count > 0 ? filtered[0] : null,
                "sessions", filtered);
        }

        private static Dictionary<string, object> McpCompareSessionTelemetry(string baselineId, string candidateId)
        {
            List<SessionTelemetryEntry> all = SessionTelemetryStore.Load();
            SessionTelemetryEntry candidate = string.IsNullOrEmpty(candidateId)
                ? (all.Count > 0 ? all[0] : null)
                : SessionTelemetryStore.Find(candidateId);
            SessionTelemetryEntry baseline = string.IsNullOrEmpty(baselineId)
                ? (all.Count > 1 ? all[1] : null)
                : SessionTelemetryStore.Find(baselineId);
            if (baseline == null)
            {
                throw new McpToolException(string.IsNullOrEmpty(baselineId)
                    ? "At least two recorded game sessions are required to compare without specifying baseline_id"
                    : "Baseline session not found: " + baselineId);
            }
            if (candidate == null)
            {
                throw new McpToolException(string.IsNullOrEmpty(candidateId)
                    ? "No recorded game sessions found"
                    : "Candidate session not found: " + candidateId);
            }
            return SessionTelemetryStore.Compare(baseline, candidate);
        }

        private Dictionary<string, object> McpCreateTuningCheckpoint(string label)
        {
            TuningCheckpoint cp = OnUi(() => TuningCheckpointStore.Capture(gameMode, label));
            return McpMap("checkpoint", cp.ToSummaryMap());
        }

        private Dictionary<string, object> McpRollbackTuningCheckpoint(string checkpointId, string gameIdFilter)
        {
            return OnUi(() =>
            {
                TuningCheckpointHost host = new TuningCheckpointHost
                {
                    SetGuard = on =>
                    {
                        ApplyGuardSwitch(on);
                        return gameMode.Enabled == on;
                    },
                    SetPreset = preset =>
                    {
                        if (!gameMode.TrySetPreset(preset)) return false;
                        UpdateModePresentation(true);
                        SyncAllToggles();
                        return true;
                    },
                    SetPowerPlan = planId =>
                    {
                        PowerPlanChoice choice = ApplyPowerPlan(planId);
                        return choice == PowerPlanChoice.Applied ? null : ("Power plan restore status: " + choice);
                    },
                    SetLaptopPerformance = on =>
                    {
                        if (!gameMode.LaptopPerformance.SupportKnown) gameMode.LaptopPerformance.RefreshSupport();
                        if (!gameMode.LaptopPerformance.Supported) return "Laptop performance mode is not supported on this PC";
                        return ApplyLaptopPerformance(on) ? null : "Saving laptop performance preference failed";
                    },
                    SetGameDvrOff = on => ApplyGameDvrSuppression(on),
                    SetGlobalTimer = on =>
                    {
                        if (!elevated) return "Requires Pavise to run as administrator";
                        return ApplyEnvironmentPerformanceOption(PolicyCatalog.KeyGlobalTimer, on)
                            ? null : "Failed to restore global timer setting";
                    },
                    SetStandbyCleanerOptions = options => ApplyStandbyCleanerOptions(options),
                    SetStandbyCleanerEnabled = on => ApplyStandbyCleanerEnabled(on),
                    SetLaboratory = (key, val) => SaveLaboratoryPreference(key, val),
                    SetManualPolicy = (item, val) => SaveManualPolicy(item, val),
                    SetBackgroundGovernance = on => ApplyBackgroundGovernance(on)
                };
                TuningCheckpointRollbackResult res;
                try
                {
                    res = TuningCheckpointStore.Rollback(checkpointId, gameIdFilter, gameMode, host);
                }
                catch (InvalidOperationException ex)
                {
                    throw new McpToolException(ex.Message);
                }
                UpdateModePresentation(true);
                SyncAllToggles();
                RefreshGames();
                RefreshAutomationPage();
                RefreshStrategyControls();
                if (curPage == pageCoreScheduling) SyncCorePage();
                if (!string.IsNullOrEmpty(criticalThreadProfile)) ReloadCriticalThreadEditor(criticalThreadProfile);
                return res.ToMap();
            });
        }
    }
}
