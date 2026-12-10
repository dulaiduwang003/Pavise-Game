using System;
using System.Collections.Generic;

namespace PaviseApp
{
    internal partial class PanelForm
    {
        private IEnumerable<McpTool> McpCheckpointTools()
        {
            yield return new McpTool("create_tuning_checkpoint",
                "Save a local checkpoint of supported global and per-game Pavise tuning preferences, including per-game boost scope.",
                new McpSchema().Str("label", "Optional label, up to 100 characters.", false), false,
                args => OnUi(() => McpCreateTuningCheckpoint(args.StrOr("label", ""))));
            yield return new McpTool("rollback_tuning_checkpoint",
                "Restore supported preferences from a checkpoint and report any settings that could not be restored. A game id limits changes to that game.",
                new McpSchema().Str("checkpoint_id", "Checkpoint id or latest (default).", false)
                    .Str("game_id", "Optional game profile id.", false), false,
                args => OnUi(() => McpRollbackTuningCheckpoint(args.StrOr("checkpoint_id", "latest"), args.StrOr("game_id", null))));
        }

        private object McpCreateTuningCheckpoint(string label)
        {
            if (!PreferenceEditsAllowed) throw new McpToolException("Pavise is busy restoring or resetting; try again later");
            label = label.Trim();
            if (label.Length > 100) throw new McpToolException("Checkpoint label must be at most 100 characters");
            List<TuningCheckpointGame> games;
            if (!gameMode.TryReadCheckpointGames(out games)) throw new McpToolException("Game preferences could not be read");
            var globals = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (CheckpointPreference setting in CheckpointPreferences())
            {
                string value = setting.Read();
                if (value == null) throw new McpToolException("Preference could not be read: " + setting.Key);
                globals.Add(setting.Key, value);
            }
            TuningCheckpoint saved;
            if (!new TuningCheckpointStore(Paths.Data).TryCreate(label, globals, games, out saved))
                throw new McpToolException("Could not save tuning checkpoint");
            return McpMap("checkpoint", McpMap("id", saved.Id, "label", saved.Label, "createdUtc", saved.CreatedUtc,
                "globalCount", globals.Count, "gameCount", games.Count));
        }

        private object McpRollbackTuningCheckpoint(string id, string gameId)
        {
            if (!PreferenceEditsAllowed) throw new McpToolException("Pavise is busy restoring or resetting; try again later");
            if (gameId != null && string.IsNullOrWhiteSpace(gameId)) throw new McpToolException("Game id must not be empty");
            TuningCheckpoint checkpoint;
            if (!new TuningCheckpointStore(Paths.Data).TryFind(id, out checkpoint)) throw new McpToolException("Could not read tuning checkpoints");
            if (checkpoint == null) throw new McpToolException("Tuning checkpoint not found");

            var failures = new List<object>();
            var games = new List<object>();
            int restoredGlobals = gameId == null ? RestoreCheckpointGlobals(checkpoint.Globals, failures) : 0;
            foreach (TuningCheckpointGame game in checkpoint.Games)
            {
                if (gameId != null && !string.Equals(game.Id, gameId, StringComparison.OrdinalIgnoreCase)) continue;
                TuningCheckpointGameResult result;
                try { result = gameMode.RestoreProfileCheckpoint(game); }
                catch (Exception) { result = new TuningCheckpointGameResult { ProfileError = "game_restore_failed" }; }
                if (result.ProfileError != null) failures.Add(McpMap("gameId", game.Id, "setting", "profile", "reason", result.ProfileError));
                if (result.BoostScopeError != null) failures.Add(McpMap("gameId", game.Id, "setting", BoostScope.Key, "reason", result.BoostScopeError));
                games.Add(McpMap("id", game.Id, "name", game.Name, "profileChanged", result.ProfileChanged, "boostScopeChanged", result.BoostScopeChanged));
            }
            if (gameId != null && games.Count == 0) failures.Add(McpMap("gameId", gameId, "reason", "game_not_in_checkpoint"));
            try
            {
                UpdateModePresentation(true);
                SyncAllToggles();
                RefreshGames();
                RefreshAutomationPage();
                RefreshStrategyControls();
            }
            catch (Exception) { failures.Add(McpMap("reason", "presentation_refresh_failed")); }
            return McpMap("ok", failures.Count == 0, "checkpointId", checkpoint.Id, "globalSettingsRestored", restoredGlobals,
                "games", games, "failures", failures);
        }

        private int RestoreCheckpointGlobals(Dictionary<string, string> desired, List<object> failures)
        {
            int restored = 0;
            var remaining = new HashSet<string>(desired.Keys, StringComparer.Ordinal);
            foreach (CheckpointPreference setting in CheckpointPreferences())
            {
                string want;
                if (!desired.TryGetValue(setting.Key, out want)) continue;
                remaining.Remove(setting.Key);
                try
                {
                    if (setting.Read() == want) continue;
                    if (!setting.Apply(want) || setting.Read() != want)
                        failures.Add(McpMap("setting", setting.Key, "reason", "preference_not_restored"));
                    else restored++;
                }
                catch (Exception)
                {
                    failures.Add(McpMap("setting", setting.Key, "reason", "preference_not_restored"));
                }
            }
            foreach (string key in remaining) failures.Add(McpMap("setting", key, "reason", "preference_no_longer_supported"));
            return restored;
        }

        private IEnumerable<CheckpointPreference> CheckpointPreferences()
        {
            yield return CheckpointToggle("GameModeOn", () => gameMode.Enabled, RestoreCheckpointGuard);
            yield return CheckpointToggle(PolicyCatalog.KeyPreset, () => gameMode.Preset == PerformancePreset.Competitive,
                on => gameMode.TrySetPreset(on ? PerformancePreset.Competitive : PerformancePreset.Standard));
            yield return new CheckpointPreference("PowerPlanChoice", () => PowerPlan.EffectivePlanId,
                value => ApplyPowerPlan(value) == PowerPlanChoice.Applied);
            yield return CheckpointToggle(LaptopPerfMode.PreferenceKey, () => gameMode.LaptopPerformance.Enabled, on =>
            {
                if (on && !gameMode.LaptopPerformance.SupportKnown) gameMode.LaptopPerformance.RefreshSupport();
                return (!on || gameMode.LaptopPerformance.Supported) && ApplyLaptopPerformance(on);
            });
            yield return CheckpointToggle("GameDvrOff", () => gameMode.KillGameDvr, ApplyGameDvrSuppression);
            yield return CheckpointToggle(PolicyCatalog.KeySuppress, () => PolicyResolver.RawGlobalValue(PolicyCatalog.KeySuppress) == "1", ApplyBackgroundGovernance);
            yield return CheckpointToggle(PolicyCatalog.KeyGlobalTimer, () => PerformancePolicy.EnvironmentPreference(PolicyCatalog.KeyGlobalTimer),
                on => elevated && ApplyEnvironmentPerformanceOption(PolicyCatalog.KeyGlobalTimer, on));
            yield return new CheckpointPreference("GmStandbyCleanerOptionsV1", () => gameMode.StandbyCleaningOptionsValid
                ? (gameMode.StandbyCleaningOptions ?? StandbyCleanerOptions.Default).Serialize() : null,
                value =>
                {
                    StandbyCleanerOptions options;
                    return StandbyCleanerOptions.TryParse(value, out options) && ApplyStandbyCleanerOptions(options);
                });
            yield return CheckpointToggle(PolicyCatalog.KeyStandbyCleaner, () => gameMode.StandbyCleanerEnabled,
                on => { McpApplyStandbyEnabled(on); return true; });
            foreach (string key in McpLaboratoryKeys)
            {
                if (key == LaboratoryPower.IdleKey)
                {
                    yield return new CheckpointPreference(key, () => LaboratorySelection.CanonicalIdle(Settings.LoadStr(key, "default")),
                        value => { McpSetLaboratory(key, value); return true; });
                }
                else
                {
                    yield return CheckpointToggle(key, () => Settings.Load(key, false), on =>
                    {
                        McpSetLaboratory(key, on ? "on" : "off");
                        return true;
                    });
                }
            }
            foreach (PolicyItem item in PolicyCatalog.All)
            {
                if (!IsManualPolicyCard(item.Key)) continue;
                yield return new CheckpointPreference(item.Key, () => PolicyResolver.RawGlobalValue(item.Key), value =>
                    PolicyCatalog.Canonical(item.Key, value) == value && (value == "0" || value == "off" || ManualPolicySupported(item.Key))
                    && SaveManualPolicy(item, value));
            }
        }

        private bool RestoreCheckpointGuard(bool on)
        {
            bool persisted;
            if (!Settings.SaveDurable("GameModeOn", on) || !Settings.TryLoadBool("GameModeOn", !on, out persisted) || persisted != on) return false;
            gameMode.Enabled = on;
            if (swGame != null && !swGame.IsDisposed) swGame.SetSilently(on);
            RefreshOverviewAttention();
            return gameMode.Enabled == on;
        }

        private static CheckpointPreference CheckpointToggle(string key, Func<bool> read, Func<bool, bool> apply)
        {
            return new CheckpointPreference(key, () => read() ? "1" : "0", value => (value == "1" || value == "0") && apply(value == "1"));
        }

        private sealed class CheckpointPreference
        {
            internal readonly string Key;
            internal readonly Func<string> Read;
            internal readonly Func<string, bool> Apply;

            internal CheckpointPreference(string key, Func<string> read, Func<string, bool> apply)
            {
                Key = key;
                Read = read;
                Apply = apply;
            }
        }
    }
}
