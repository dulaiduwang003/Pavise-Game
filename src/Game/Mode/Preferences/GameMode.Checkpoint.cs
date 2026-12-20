using System;
using System.Collections.Generic;

namespace PaviseApp
{
    internal partial class GameMode
    {
        private static readonly string[] checkpointOverrideKeys =
        {
            PolicyCatalog.KeyBoost, ThreadBoostSelection.Key, PolicyCatalog.KeySuppressFamily,
            PolicyCatalog.KeyGameRebar, PolicyCatalog.KeyGameNvMaxPerf, PolicyCatalog.KeyGameFrameGeneration,
            PolicyCatalog.KeyGameFrameMultiplier, PolicyCatalog.KeyGameFullscreenOptimizations, PolicyCatalog.KeyGameAceSuppression
        };

        internal bool TryReadCheckpointGames(out List<TuningCheckpointGame> games)
        {
            games = new List<TuningCheckpointGame>();
            lock (sync)
            {
                if (stopping || ProfileStoreSaveFailed || ProfileStoreReadUnavailable) return false;
                foreach (GameProfile profile in profiles)
                {
                    string boostScope;
                    if (!BoostScope.TryReadGameChoice(profile.Id, out boostScope)) return false;
                    var game = new TuningCheckpointGame
                    {
                        Id = profile.Id, Name = profile.Name ?? "", ExecutablePath = profile.ExecutablePath ?? "",
                        ForceTrigger = profile.ForceTrigger, BoostScope = boostScope
                    };
                    foreach (string key in checkpointOverrideKeys)
                    {
                        string value;
                        if (profile.Overrides.TryGetValue(key, out value))
                        {
                            string canonical = PolicyCatalog.Canonical(key, value);
                            if (canonical == null) return false;
                            game.Overrides.Add(key, canonical);
                        }
                    }
                    games.Add(game);
                }
                return true;
            }
        }

        internal TuningCheckpointGameResult RestoreProfileCheckpoint(TuningCheckpointGame target)
        {
            var result = new TuningCheckpointGameResult();
            var changed = new List<string>();
            bool forceChanged = false;
            bool deactivate = false;
            lock (familyPolicyGate)
            {
                lock (sync)
                {
                    GameProfile current = FindProfileLocked(target.Id);
                    if (current == null || stopping || ProfileStoreSaveFailed || ProfileStoreReadUnavailable)
                    {
                        result.ProfileError = current == null ? "game_not_found" : "profile_store_unavailable";
                        return result;
                    }
                    if (!string.Equals(current.ExecutablePath ?? "", target.ExecutablePath, StringComparison.OrdinalIgnoreCase))
                    {
                        result.ProfileError = "game_executable_changed";
                        return result;
                    }
                    GameProfile next = current.Clone();
                    result.ProfileError = ApplyCheckpointOverrides(target, next, changed);
                    if (result.ProfileError == null)
                    {
                        forceChanged = next.ForceTrigger != target.ForceTrigger;
                        next.ForceTrigger = target.ForceTrigger;
                        if (forceChanged || changed.Count > 0)
                        {
                            // 使用实时列表和新副本一次写盘 保留其它游戏与未纳入检查点的选项
                            var updated = new List<GameProfile>(profiles);
                            int index = profiles.IndexOf(current);
                            updated[index] = next;
                            if (!SaveProfileSnapshotLocked(updated)) result.ProfileError = "profile_save_failed";
                            else
                            {
                                profiles[index] = next;
                                result.ProfileChanged = true;
                                if (activeDetection != null && activeDetection.Profile != null && activeDetection.Profile.Id == current.Id)
                                {
                                    activeDetection.Profile = next.Clone();
                                    deactivate = forceChanged && !next.ForceTrigger;
                                }
                                if (stickyDetection != null && stickyDetection.Profile != null && stickyDetection.Profile.Id == current.Id)
                                    stickyDetection.Profile = next.Clone();
                                if (changed.Contains(PolicyCatalog.KeySuppressFamily))
                                {
                                    InvalidateFamilyPolicy();
                                    firstSweep = true;
                                }
                            }
                        }
                    }
                    RestoreCheckpointBoostScope(current.Id, target.BoostScope, result);
                }
            }
            if (result.ProfileChanged)
            {
                try
                {
                    if (deactivate) panicReq = true;
                    foreach (string key in changed) NotifyOverridePolicyChanged(key, target.Overrides.ContainsKey(key) && target.Overrides[key] == "1");
                    if (forceChanged) KickLibraryChanged();
                    else
                    {
                        if (changed.Contains(PolicyCatalog.KeySuppressFamily)) RequestPolicyApply("RestoreProfileCheckpoint");
                        RaiseLibraryChanged();
                    }
                }
                catch (Exception) { result.ProfileError = "profile_saved_runtime_refresh_failed"; }
            }
            else if (result.BoostScopeChanged) NotifyCorePlacementChanged();
            return result;
        }

        private static void RestoreCheckpointBoostScope(string id, string target, TuningCheckpointGameResult result)
        {
            string current;
            if (!BoostScope.TryReadGameChoice(id, out current))
            {
                result.BoostScopeError = "boost_scope_read_failed";
                return;
            }
            if (current == target) return;
            try { result.BoostScopeChanged = BoostScope.TryRestoreGameChoice(id, target); }
            catch (Exception) { }
            if (!result.BoostScopeChanged) result.BoostScopeError = "boost_scope_save_failed";
        }

        private static string ApplyCheckpointOverrides(TuningCheckpointGame target, GameProfile next, List<string> changed)
        {
            if (target.ForceTrigger && string.IsNullOrEmpty(next.ExecutablePath)) return "force_trigger_requires_executable";
            foreach (string key in target.Overrides.Keys)
                if (Array.IndexOf(checkpointOverrideKeys, key) < 0 && !GameProfile.IsRetiredOverrideKey(key)) return "unsupported_profile_setting";
            foreach (string key in checkpointOverrideKeys)
            {
                string before, after;
                next.Overrides.TryGetValue(key, out before);
                target.Overrides.TryGetValue(key, out after);
                if (after != null)
                {
                    if (PolicyCatalog.Canonical(key, after) != after) return "invalid_game_setting";
                    if (key == PolicyCatalog.KeySuppressFamily && after == "1" && !FamilyBoundary.SupportsLolOptimization(next.ExecutablePath))
                        return "family_suppression_not_supported";
                }
                if (before == after) continue;
                if (after == null) next.Overrides.Remove(key);
                else next.Overrides[key] = after;
                changed.Add(key);
            }
            return null;
        }
    }
}
