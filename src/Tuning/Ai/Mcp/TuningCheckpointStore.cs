using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace PaviseApp
{
    internal sealed class TuningCheckpointGame
    {
        internal string Id;
        internal string Name;
        internal bool ForceTrigger;
        internal readonly Dictionary<string, string> Overrides = new Dictionary<string, string>(StringComparer.Ordinal);

        internal Dictionary<string, object> ToMap()
        {
            Dictionary<string, object> overridesObj = new Dictionary<string, object>(StringComparer.Ordinal);
            foreach (KeyValuePair<string, string> pair in Overrides)
            {
                overridesObj[pair.Key] = pair.Value;
            }
            return new Dictionary<string, object>(StringComparer.Ordinal)
            {
                { "id", Id },
                { "name", Name },
                { "forceTrigger", ForceTrigger },
                { "overrides", overridesObj }
            };
        }

        internal static TuningCheckpointGame FromMap(Dictionary<string, object> map)
        {
            if (map == null) return null;
            TuningCheckpointGame game = new TuningCheckpointGame();
            object rawId;
            if (map.TryGetValue("id", out rawId)) game.Id = rawId as string;
            if (string.IsNullOrEmpty(game.Id)) return null;
            object rawName;
            if (map.TryGetValue("name", out rawName)) game.Name = rawName as string;
            object rawForce;
            if (map.TryGetValue("forceTrigger", out rawForce) && rawForce is bool) game.ForceTrigger = (bool)rawForce;
            object rawOverrides;
            if (map.TryGetValue("overrides", out rawOverrides))
            {
                Dictionary<string, object> overridesMap = rawOverrides as Dictionary<string, object>;
                if (overridesMap != null)
                {
                    foreach (KeyValuePair<string, object> pair in overridesMap)
                    {
                        if (!string.IsNullOrEmpty(pair.Key) && pair.Value != null)
                        {
                            game.Overrides[pair.Key] = Convert.ToString(pair.Value, CultureInfo.InvariantCulture);
                        }
                    }
                }
            }
            return game;
        }
    }

    internal sealed class TuningCheckpoint
    {
        internal string Id;
        internal string Label;
        internal string CreatedUtc;
        internal bool GuardEnabled;
        internal string Preset;
        internal string PowerPlanId;
        internal bool LaptopPerformance;
        internal bool GameDvrOff;
        internal bool GlobalTimerEnabled;
        internal bool StandbyCleanerEnabled;
        internal string StandbyCleanerOptionsEncoded;
        internal readonly Dictionary<string, string> Laboratory = new Dictionary<string, string>(StringComparer.Ordinal);
        internal readonly Dictionary<string, string> GlobalPolicies = new Dictionary<string, string>(StringComparer.Ordinal);
        internal readonly List<TuningCheckpointGame> Games = new List<TuningCheckpointGame>();
        internal string SettingsHash;

        internal Dictionary<string, object> ToMap()
        {
            Dictionary<string, object> labObj = new Dictionary<string, object>(StringComparer.Ordinal);
            foreach (KeyValuePair<string, string> pair in Laboratory) labObj[pair.Key] = pair.Value;
            Dictionary<string, object> globalObj = new Dictionary<string, object>(StringComparer.Ordinal);
            foreach (KeyValuePair<string, string> pair in GlobalPolicies) globalObj[pair.Key] = pair.Value;
            List<object> gamesObj = new List<object>(Games.Count);
            foreach (TuningCheckpointGame game in Games) gamesObj.Add(game.ToMap());
            return new Dictionary<string, object>(StringComparer.Ordinal)
            {
                { "id", Id },
                { "label", Label },
                { "createdUtc", CreatedUtc },
                { "guardEnabled", GuardEnabled },
                { "preset", Preset },
                { "powerPlan", PowerPlanId },
                { "laptopPerformance", LaptopPerformance },
                { "gameDvrOff", GameDvrOff },
                { "globalTimerEnabled", GlobalTimerEnabled },
                { "standbyCleanerEnabled", StandbyCleanerEnabled },
                { "standbyCleanerOptions", StandbyCleanerOptionsEncoded },
                { "laboratory", labObj },
                { "globalPolicies", globalObj },
                { "games", gamesObj },
                { "settingsHash", SettingsHash }
            };
        }

        internal Dictionary<string, object> ToSummaryMap()
        {
            return new Dictionary<string, object>(StringComparer.Ordinal)
            {
                { "id", Id },
                { "label", Label },
                { "createdUtc", CreatedUtc },
                { "guardEnabled", GuardEnabled },
                { "preset", Preset },
                { "powerPlan", PowerPlanId },
                { "globalPolicyCount", GlobalPolicies.Count },
                { "gameCount", Games.Count },
                { "settingsHash", SettingsHash }
            };
        }

        internal static TuningCheckpoint FromMap(Dictionary<string, object> map)
        {
            if (map == null) return null;
            TuningCheckpoint cp = new TuningCheckpoint();
            cp.Id = Str(map, "id");
            if (string.IsNullOrEmpty(cp.Id)) return null;
            cp.Label = Str(map, "label") ?? "";
            cp.CreatedUtc = Str(map, "createdUtc") ?? "";
            cp.GuardEnabled = Bool(map, "guardEnabled", true);
            cp.Preset = Str(map, "preset") ?? "smart";
            cp.PowerPlanId = Str(map, "powerPlan") ?? "managed";
            cp.LaptopPerformance = Bool(map, "laptopPerformance", false);
            cp.GameDvrOff = Bool(map, "gameDvrOff", true);
            cp.GlobalTimerEnabled = Bool(map, "globalTimerEnabled", false);
            cp.StandbyCleanerEnabled = Bool(map, "standbyCleanerEnabled", false);
            cp.StandbyCleanerOptionsEncoded = Str(map, "standbyCleanerOptions") ?? StandbyCleanerOptions.Default.Serialize();
            cp.SettingsHash = Str(map, "settingsHash") ?? "";
            CopyStrDict(map, "laboratory", cp.Laboratory);
            CopyStrDict(map, "globalPolicies", cp.GlobalPolicies);
            object rawGames;
            if (map.TryGetValue("games", out rawGames))
            {
                List<object> gameList = rawGames as List<object>;
                if (gameList != null)
                {
                    foreach (object item in gameList)
                    {
                        TuningCheckpointGame game = TuningCheckpointGame.FromMap(item as Dictionary<string, object>);
                        if (game != null) cp.Games.Add(game);
                    }
                }
            }
            return cp;
        }

        private static string Str(Dictionary<string, object> map, string key)
        {
            object value;
            return map.TryGetValue(key, out value) ? value as string : null;
        }

        private static bool Bool(Dictionary<string, object> map, string key, bool fallback)
        {
            object value;
            return map.TryGetValue(key, out value) && value is bool ? (bool)value : fallback;
        }

        private static void CopyStrDict(Dictionary<string, object> map, string key, Dictionary<string, string> target)
        {
            object raw;
            if (!map.TryGetValue(key, out raw)) return;
            Dictionary<string, object> dict = raw as Dictionary<string, object>;
            if (dict == null) return;
            foreach (KeyValuePair<string, object> pair in dict)
            {
                if (!string.IsNullOrEmpty(pair.Key) && pair.Value != null)
                {
                    target[pair.Key] = Convert.ToString(pair.Value, CultureInfo.InvariantCulture);
                }
            }
        }
    }

    internal sealed class TuningCheckpointHost
    {
        internal Func<bool, bool> SetGuard;
        internal Func<PerformancePreset, bool> SetPreset;
        internal Func<string, string> SetPowerPlan;
        internal Func<bool, string> SetLaptopPerformance;
        internal Func<bool, bool> SetGameDvrOff;
        internal Func<bool, string> SetGlobalTimer;
        internal Func<StandbyCleanerOptions, bool> SetStandbyCleanerOptions;
        internal Func<bool, bool> SetStandbyCleanerEnabled;
        internal Func<string, string, bool> SetLaboratory;
        internal Func<PolicyItem, string, bool> SetManualPolicy;
        internal Func<bool, bool> SetBackgroundGovernance;
    }

    internal sealed class TuningCheckpointRollbackResult
    {
        internal string CheckpointId;
        internal string Label;
        internal int RestoredGlobalCount;
        internal int RestoredGameCount;
        internal string SettingsHash;
        internal readonly List<Dictionary<string, object>> Skipped = new List<Dictionary<string, object>>();

        internal Dictionary<string, object> ToMap()
        {
            List<object> skippedList = new List<object>(Skipped.Count);
            foreach (Dictionary<string, object> item in Skipped) skippedList.Add(item);
            return new Dictionary<string, object>(StringComparer.Ordinal)
            {
                { "checkpointId", CheckpointId },
                { "label", Label },
                { "complete", Skipped.Count == 0 },
                { "restoredGlobalCount", RestoredGlobalCount },
                { "restoredGameCount", RestoredGameCount },
                { "skippedCount", Skipped.Count },
                { "skipped", skippedList },
                { "settingsHash", SettingsHash }
            };
        }
    }

    internal static class TuningCheckpointStore
    {
        internal const int MaxCheckpoints = 20;
        internal const string FileName = "Pavise.checkpoints.json";
        private static readonly string[] LaboratoryKeys = { LaboratoryPower.EppKey, LaboratoryGpu.ClockKey, LaboratoryGpu.PowerKey, LaboratoryPower.IdleKey };
        private static readonly object gate = new object();
        private static long nextIdSeq;

        internal static string PathForTest;

        private static string FilePath
        {
            get
            {
                if (PathForTest != null) return PathForTest;
                string data = Paths.Data;
                return string.IsNullOrEmpty(data) ? null : Path.Combine(data, FileName);
            }
        }

        internal static List<TuningCheckpoint> Load()
        {
            lock (gate)
            {
                return LoadLocked();
            }
        }

        internal static TuningCheckpoint Find(string id)
        {
            lock (gate)
            {
                List<TuningCheckpoint> list = LoadLocked();
                if (list.Count == 0) return null;
                if (string.IsNullOrEmpty(id) || string.Equals(id, "latest", StringComparison.OrdinalIgnoreCase)) return list[0];
                foreach (TuningCheckpoint cp in list)
                {
                    if (string.Equals(cp.Id, id, StringComparison.Ordinal)) return cp;
                }
                return null;
            }
        }

        internal static bool Save(TuningCheckpoint checkpoint)
        {
            if (checkpoint == null) return false;
            lock (gate)
            {
                string path = FilePath;
                if (string.IsNullOrEmpty(path)) return false;
                List<TuningCheckpoint> list = LoadLocked();
                list.Insert(0, checkpoint);
                if (list.Count > MaxCheckpoints) list.RemoveRange(MaxCheckpoints, list.Count - MaxCheckpoints);
                return SaveLocked(path, list);
            }
        }

        internal static void ClearForTest()
        {
            lock (gate)
            {
                string path = FilePath;
                if (!string.IsNullOrEmpty(path) && File.Exists(path))
                {
                    try { File.Delete(path); }
                    catch { }
                }
            }
        }

        internal static TuningCheckpoint Capture(GameMode mode, string label)
        {
            DateTime now = DateTime.UtcNow;
            long seq = System.Threading.Interlocked.Increment(ref nextIdSeq);
            TuningCheckpoint cp = new TuningCheckpoint();
            cp.Id = "cp-" + now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + "-" + seq.ToString(CultureInfo.InvariantCulture);
            cp.Label = string.IsNullOrWhiteSpace(label) ? "Checkpoint " + now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) + " UTC" : label.Trim();
            cp.CreatedUtc = now.ToString("o", CultureInfo.InvariantCulture);
            cp.GuardEnabled = mode != null ? mode.Enabled : Settings.Load("GameModeOn", true);
            cp.Preset = (mode != null && mode.Preset == PerformancePreset.Competitive) || (mode == null && Settings.LoadStr(PolicyCatalog.KeyPreset, "0") == "1")
                ? "competitive" : "smart";
            cp.PowerPlanId = PowerPlan.EffectivePlanId ?? "managed";
            cp.LaptopPerformance = mode != null ? mode.LaptopPerformance.Enabled : Settings.Load(LaptopPerfMode.PreferenceKey, false);
            cp.GameDvrOff = mode != null ? mode.KillGameDvr : Settings.Load("GameDvrOff", true);
            cp.GlobalTimerEnabled = PerformancePolicy.EnvironmentPreference(PolicyCatalog.KeyGlobalTimer);
            cp.StandbyCleanerEnabled = mode != null ? mode.StandbyCleanerEnabled : Settings.Load(PolicyCatalog.KeyStandbyCleaner, false);
            StandbyCleanerOptions opts = mode != null ? mode.StandbyCleaningOptions : null;
            if (opts == null && !StandbyCleanerOptions.TryParse(Settings.LoadStr("GmStandbyCleanerOptionsV1", ""), out opts))
            {
                opts = StandbyCleanerOptions.Default;
            }
            cp.StandbyCleanerOptionsEncoded = (opts ?? StandbyCleanerOptions.Default).Serialize();

            foreach (string key in LaboratoryKeys)
            {
                cp.Laboratory[key] = key == LaboratoryPower.IdleKey
                    ? LaboratorySelection.CanonicalIdle(Settings.LoadStr(key, "default"))
                    : (Settings.Load(key, false) ? "1" : "0");
            }
            using (PolicyResolver.BeginReadScope())
            {
                foreach (PolicyItem item in PolicyCatalog.All)
                {
                    if (PerformancePolicy.IsRetired(item.Key)) continue;
                    if (!PanelForm.IsManualPolicyCard(item.Key) && item.Key != PolicyCatalog.KeySuppress) continue;
                    cp.GlobalPolicies[item.Key] = PolicyResolver.RawGlobalValue(item.Key) ?? item.Fallback;
                }
            }
            if (mode != null)
            {
                List<GameProfile> profiles = mode.GetProfiles();
                if (profiles != null)
                {
                    foreach (GameProfile p in profiles)
                    {
                        if (p == null || p.Transient) continue;
                        TuningCheckpointGame game = new TuningCheckpointGame
                        {
                            Id = p.Id,
                            Name = p.Name,
                            ForceTrigger = p.ForceTrigger
                        };
                        foreach (KeyValuePair<string, string> pair in p.Overrides)
                        {
                            if (!string.IsNullOrEmpty(pair.Key) && pair.Value != null)
                            {
                                game.Overrides[pair.Key] = pair.Value;
                            }
                        }
                        cp.Games.Add(game);
                    }
                }
            }
            Dictionary<string, string> activeSettings;
            string hash;
            SessionTelemetryStore.CaptureActiveSettings(null, cp.GuardEnabled, cp.Preset, out activeSettings, out hash);
            cp.SettingsHash = hash;
            Save(cp);
            return cp;
        }

        internal static TuningCheckpointRollbackResult Rollback(string checkpointId, string gameIdFilter, GameMode mode, TuningCheckpointHost host)
        {
            TuningCheckpoint cp = Find(checkpointId);
            if (cp == null)
            {
                throw new InvalidOperationException("Checkpoint not found: " + (checkpointId ?? "latest"));
            }
            TuningCheckpointRollbackResult result = new TuningCheckpointRollbackResult
            {
                CheckpointId = cp.Id,
                Label = cp.Label
            };
            bool rollbackGlobal = string.IsNullOrEmpty(gameIdFilter);
            if (rollbackGlobal)
            {
                RollbackGlobal(cp, mode, host, result);
            }
            if (mode != null)
            {
                RollbackGames(cp, gameIdFilter, mode, result);
            }
            Dictionary<string, string> currentSettings;
            string currentHash;
            SessionTelemetryStore.CaptureActiveSettings(null,
                mode != null ? mode.Enabled : Settings.Load("GameModeOn", true),
                mode != null && mode.Preset == PerformancePreset.Competitive ? "competitive" : "smart",
                out currentSettings, out currentHash);
            result.SettingsHash = currentHash;
            return result;
        }

        private static void RollbackGlobal(TuningCheckpoint cp, GameMode mode, TuningCheckpointHost host, TuningCheckpointRollbackResult result)
        {
            bool curGuard = mode != null ? mode.Enabled : Settings.Load("GameModeOn", true);
            if (curGuard != cp.GuardEnabled)
            {
                bool ok = host != null && host.SetGuard != null
                    ? host.SetGuard(cp.GuardEnabled)
                    : ApplyHeadlessGuard(mode, cp.GuardEnabled);
                if (ok) result.RestoredGlobalCount++;
                else AddSkipped(result, "GameModeOn", "Failed to restore guard switch");
            }

            string curPreset = (mode != null && mode.Preset == PerformancePreset.Competitive) || (mode == null && Settings.LoadStr(PolicyCatalog.KeyPreset, "0") == "1")
                ? "competitive" : "smart";
            if (!string.Equals(curPreset, cp.Preset, StringComparison.Ordinal))
            {
                PerformancePreset wanted = cp.Preset == "competitive" ? PerformancePreset.Competitive : PerformancePreset.Standard;
                bool ok = host != null && host.SetPreset != null
                    ? host.SetPreset(wanted)
                    : (mode != null && mode.TrySetPreset(wanted));
                if (ok) result.RestoredGlobalCount++;
                else AddSkipped(result, "PerformancePreset", mode != null && mode.ModeSwitchLocked ? "Mode cannot be switched while a game session is running" : "Failed to restore scene mode");
            }

            string curPlan = PowerPlan.EffectivePlanId ?? "managed";
            if (!string.Equals(curPlan, cp.PowerPlanId, StringComparison.OrdinalIgnoreCase))
            {
                string planErr;
                if (host != null && host.SetPowerPlan != null)
                {
                    planErr = host.SetPowerPlan(cp.PowerPlanId);
                }
                else
                {
                    if (PowerPlan.HandheldBypass) planErr = "Handheld PC power plans are managed by Windows and vendor software";
                    else if (mode != null && mode.IsActive && mode.Enabled) planErr = "Power plan locked while a game session is running";
                    else planErr = PowerPlan.SelectPlan(cp.PowerPlanId) ? null : "Failed to restore power plan";
                }
                if (planErr == null) result.RestoredGlobalCount++;
                else AddSkipped(result, "PowerPlanOn", planErr);
            }

            bool curDvr = mode != null && host != null && host.SetGameDvrOff != null
                ? mode.KillGameDvr
                : Settings.Load("GameDvrOff", mode != null ? mode.KillGameDvr : true);
            if (curDvr != cp.GameDvrOff)
            {
                bool ok = host != null && host.SetGameDvrOff != null
                    ? host.SetGameDvrOff(cp.GameDvrOff)
                    : Settings.Save("GameDvrOff", cp.GameDvrOff);
                if (ok) result.RestoredGlobalCount++;
                else AddSkipped(result, "GameDvrOff", "Failed to restore Game DVR setting");
            }

            bool curGlobalTimer = PerformancePolicy.EnvironmentPreference(PolicyCatalog.KeyGlobalTimer);
            if (curGlobalTimer != cp.GlobalTimerEnabled)
            {
                string timerErr;
                if (host != null && host.SetGlobalTimer != null)
                {
                    timerErr = host.SetGlobalTimer(cp.GlobalTimerEnabled);
                }
                else if (mode != null)
                {
                    timerErr = mode.SetEnvironmentPreference(PolicyCatalog.KeyGlobalTimer, cp.GlobalTimerEnabled)
                        ? null : "Failed to restore global timer setting";
                }
                else
                {
                    timerErr = Settings.Save(PolicyCatalog.KeyGlobalTimer, cp.GlobalTimerEnabled)
                        ? null : "Failed to restore global timer setting";
                }
                if (timerErr == null) result.RestoredGlobalCount++;
                else AddSkipped(result, PolicyCatalog.KeyGlobalTimer, timerErr);
            }

            bool curLaptop = mode != null ? mode.LaptopPerformance.Enabled : Settings.Load(LaptopPerfMode.PreferenceKey, false);
            if (curLaptop != cp.LaptopPerformance)
            {
                string laptopErr = host != null && host.SetLaptopPerformance != null
                    ? host.SetLaptopPerformance(cp.LaptopPerformance)
                    : "Host unavailable";
                if (laptopErr == null) result.RestoredGlobalCount++;
                else AddSkipped(result, LaptopPerfMode.PreferenceKey, laptopErr);
            }

            StandbyCleanerOptions targetStandbyOpts;
            if (!StandbyCleanerOptions.TryParse(cp.StandbyCleanerOptionsEncoded, out targetStandbyOpts))
            {
                targetStandbyOpts = StandbyCleanerOptions.Default;
            }
            StandbyCleanerOptions curStandbyOpts = mode != null ? mode.StandbyCleaningOptions : null;
            if (curStandbyOpts == null && !StandbyCleanerOptions.TryParse(Settings.LoadStr("GmStandbyCleanerOptionsV1", ""), out curStandbyOpts))
            {
                curStandbyOpts = StandbyCleanerOptions.Default;
            }
            if (!string.Equals(curStandbyOpts.Serialize(), targetStandbyOpts.Serialize(), StringComparison.Ordinal))
            {
                bool ok = host != null && host.SetStandbyCleanerOptions != null
                    ? host.SetStandbyCleanerOptions(targetStandbyOpts)
                    : (mode != null && mode.TrySetStandbyCleanerOptions(targetStandbyOpts));
                if (ok) result.RestoredGlobalCount++;
                else AddSkipped(result, "GmStandbyCleanerOptionsV1", "Failed to restore standby cleaner options");
            }

            bool curStandbyOn = mode != null ? mode.StandbyCleanerEnabled : Settings.Load(PolicyCatalog.KeyStandbyCleaner, false);
            if (curStandbyOn != cp.StandbyCleanerEnabled)
            {
                bool ok = host != null && host.SetStandbyCleanerEnabled != null
                    ? host.SetStandbyCleanerEnabled(cp.StandbyCleanerEnabled)
                    : (mode != null && mode.TrySetStandbyCleanerEnabled(cp.StandbyCleanerEnabled));
                if (ok) result.RestoredGlobalCount++;
                else AddSkipped(result, PolicyCatalog.KeyStandbyCleaner, "Failed to restore standby cleaner toggle");
            }

            foreach (KeyValuePair<string, string> pair in cp.Laboratory)
            {
                string current = pair.Key == LaboratoryPower.IdleKey
                    ? LaboratorySelection.CanonicalIdle(Settings.LoadStr(pair.Key, "default"))
                    : (Settings.Load(pair.Key, false) ? "1" : "0");
                if (!string.Equals(current, pair.Value, StringComparison.Ordinal))
                {
                    bool ok = host != null && host.SetLaboratory != null
                        ? host.SetLaboratory(pair.Key, pair.Value)
                        : ApplyHeadlessLaboratory(mode, pair.Key, pair.Value);
                    if (ok) result.RestoredGlobalCount++;
                    else AddSkipped(result, pair.Key, "Failed to restore laboratory preference");
                }
            }

            foreach (KeyValuePair<string, string> pair in cp.GlobalPolicies)
            {
                string current = PolicyResolver.RawGlobalValue(pair.Key);
                if (string.Equals(current, pair.Value, StringComparison.Ordinal)) continue;
                PolicyItem item = PolicyCatalog.ItemOf(pair.Key);
                if (item == null || PerformancePolicy.IsRetired(pair.Key)) continue;
                bool ok;
                if (pair.Key == PolicyCatalog.KeySuppress)
                {
                    bool want = pair.Value == "1";
                    ok = host != null && host.SetBackgroundGovernance != null
                        ? host.SetBackgroundGovernance(want)
                        : Settings.Save(pair.Key, want);
                }
                else
                {
                    ok = host != null && host.SetManualPolicy != null
                        ? host.SetManualPolicy(item, pair.Value)
                        : ApplyHeadlessManualPolicy(mode, item, pair.Value);
                }
                if (ok) result.RestoredGlobalCount++;
                else AddSkipped(result, pair.Key, "Failed to restore global policy");
            }
        }

        private static void RollbackGames(TuningCheckpoint cp, string gameIdFilter, GameMode mode, TuningCheckpointRollbackResult result)
        {
            bool matchedFilter = false;
            foreach (TuningCheckpointGame game in cp.Games)
            {
                if (!string.IsNullOrEmpty(gameIdFilter) && !string.Equals(game.Id, gameIdFilter, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                matchedFilter = true;
                string failure;
                if (mode.RestoreProfileCheckpoint(game.Id, game.Overrides, game.ForceTrigger, out failure))
                {
                    result.RestoredGameCount++;
                }
                else
                {
                    AddSkipped(result, "game." + game.Id, failure ?? "Failed to restore game profile");
                }
            }
            if (!string.IsNullOrEmpty(gameIdFilter) && !matchedFilter)
            {
                AddSkipped(result, "game." + gameIdFilter, "Game id was not present in checkpoint");
            }
        }

        private static bool ApplyHeadlessGuard(GameMode mode, bool on)
        {
            if (mode != null) mode.Enabled = on;
            return Settings.Save("GameModeOn", on);
        }

        private static bool ApplyHeadlessLaboratory(GameMode mode, string key, string value)
        {
            bool ok = key == LaboratoryPower.IdleKey
                ? Settings.SaveStr(key, LaboratorySelection.CanonicalIdle(value))
                : Settings.Save(key, value == "1");
            if (ok && mode != null) mode.RefreshAutomaticPreferences();
            return ok;
        }

        private static bool ApplyHeadlessManualPolicy(GameMode mode, PolicyItem item, string value)
        {
            string canonical = PolicyCatalog.Canonical(item.Key, value);
            if (canonical == null) return false;
            bool ok = item.Key == ThreadBoostSelection.Key
                ? ThreadBoostSelection.Save(canonical)
                : (item.Kind == PolicyValueKind.Bool ? Settings.Save(item.Key, canonical == "1") : Settings.SaveStr(item.Key, canonical));
            if (ok && mode != null) mode.RefreshAutomaticPreferences();
            return ok;
        }

        private static void AddSkipped(TuningCheckpointRollbackResult result, string key, string reason)
        {
            result.Skipped.Add(new Dictionary<string, object>(StringComparer.Ordinal)
            {
                { "key", key },
                { "reason", reason }
            });
        }

        private static List<TuningCheckpoint> LoadLocked()
        {
            List<TuningCheckpoint> list = new List<TuningCheckpoint>();
            string path = FilePath;
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return list;
            try
            {
                Dictionary<string, object> doc = McpJson.Parse(File.ReadAllText(path, Encoding.UTF8)) as Dictionary<string, object>;
                object raw;
                if (doc == null || !doc.TryGetValue("checkpoints", out raw)) return list;
                List<object> items = raw as List<object>;
                if (items == null) return list;
                foreach (object item in items)
                {
                    TuningCheckpoint parsed = TuningCheckpoint.FromMap(item as Dictionary<string, object>);
                    if (parsed != null) list.Add(parsed);
                    if (list.Count >= MaxCheckpoints) break;
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            catch (FormatException) { }
            return list;
        }

        private static bool SaveLocked(string path, List<TuningCheckpoint> checkpoints)
        {
            try
            {
                string dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
                List<object> list = new List<object>(checkpoints.Count);
                foreach (TuningCheckpoint cp in checkpoints) list.Add(cp.ToMap());
                Dictionary<string, object> doc = new Dictionary<string, object>(StringComparer.Ordinal)
                {
                    { "schema", 1 },
                    { "maxCheckpoints", MaxCheckpoints },
                    { "checkpoints", list }
                };
                return AtomicFile.WriteLines(path, new[] { McpJson.Write(doc) }, "tuning-checkpoints");
            }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }
    }
}
