using System;
using System.Collections.Generic;

namespace PaviseApp
{
    internal partial class GameMode
    {
        // 平台启动器名单已移入 BuiltinProtectionCatalog

        private readonly Dictionary<string, string> focusBlockedThisGame = new Dictionary<string, string>(StringComparer.Ordinal);

        internal BackgroundFocusItem[] BackgroundFocusEntries()
        {
            var rules = BackgroundFocusItem.Parse(Settings.LoadStr(BackgroundFocusItem.SettingKey, ""));
            if (rules.Count == 0) return new BackgroundFocusItem[0];
            ProcessSnapshot snapshot = latestProcessSnapshot;
            lock (whiteEvalSync)
            {
                WhitelistEvaluation whitelist = snapshot == null ? null : EvaluateWhitelist(snapshot);
                var entries = new List<BackgroundFocusItem>();
                foreach (BackgroundFocusItem item in rules.Values)
                {
                    string reason = FocusBlockReason(item);
                    lock (sync)
                    {
                        string retained;
                        if (reason == null && focusBlockedThisGame.TryGetValue(item.Key, out retained)) reason = retained;
                    }
                    if (reason == null && whitelist != null) reason = FocusLiveBlockReason(item, whitelist);
                    entries.Add(item.WithStatus(reason, reason == null && core.FocusUsesPerProcessLimits(item.Key)));
                }
                entries.Sort((a, b) => string.Compare(a.Key, b.Key, StringComparison.Ordinal));
                return entries.ToArray();
            }
        }

        internal bool TryAddBackgroundFocus(string name, string path, out string reason)
        {
            BackgroundFocusItem item = BackgroundFocusItem.Create(name, path);
            if (item == null)
            {
                reason = FocusReason("invalid");
                return false;
            }
            ProcessSnapshot snapshot = ProcessSnapshotSource.Capture(selfSession, 1500) ?? latestProcessSnapshot;
            lock (whiteEvalSync)
            lock (familyPolicyGate)
            {
                reason = FocusBlockReason(item, explainManualWhitelist: true);
                if (reason == null)
                {
                    if (snapshot == null)
                    {
                        lock (sync) { if (repGame != null) reason = FocusReason("invalid"); }
                    }
                    else
                    {
                        WhitelistEvaluation whitelist = EvaluateWhitelist(snapshot);
                        reason = FocusLiveBlockReason(item, whitelist);
                    }
                }
                if (reason != null) return false;
                if (!SaveBackgroundFocus(item, true))
                {
                    reason = FocusReason("save");
                    return false;
                }
            }
            RequestPolicyApply("AddBackgroundFocus");
            return true;
        }

        internal bool TryRemoveBackgroundFocus(string name, string path, out string reason)
        {
            BackgroundFocusItem item = BackgroundFocusItem.Create(name, path);
            reason = item == null ? FocusReason("invalid") : null;
            if (item == null) return false;
            lock (familyPolicyGate)
            {
                if (!SaveBackgroundFocus(item, false))
                {
                    reason = FocusReason("save");
                    return false;
                }
                core.RemoveFocusedProgram(item.Key);
            }
            RequestPolicyApply("RemoveBackgroundFocus");
            return true;
        }

        private bool SaveBackgroundFocus(BackgroundFocusItem item, bool add)
        {
            lock (sync)
            {
                if (stopping || ProfileStoreSaveFailed) return false;
            }
            string raw;
            if (!Settings.TryLoadStr(BackgroundFocusItem.SettingKey, out raw)) return false;
            var rules = BackgroundFocusItem.Parse(raw);
            if (add == rules.ContainsKey(item.Key)) return true;
            if (add) rules.Add(item.Key, item);
            else rules.Remove(item.Key);
            string value = BackgroundFocusItem.Serialize(rules.Values);
            if (!Settings.SaveStrDurable(BackgroundFocusItem.SettingKey, value)
                || !Settings.TryLoadStr(BackgroundFocusItem.SettingKey, out raw) || raw != value) return false;
            InvalidateFamilyPolicy();
            lock (sync)
            {
                if (!add) focusBlockedThisGame.Remove(item.Key);
                firstSweep = true;
            }
            return true;
        }

        private static string FocusReason(string reason)
        {
            return BackgroundFocusItem.ReasonPrefix + reason;
        }

        private string FocusBlockReason(BackgroundFocusItem item, bool explainManualWhitelist = false)
        {
            if (string.Equals(item.Name, selfName, StringComparison.OrdinalIgnoreCase)
                || SelfBuildGuard.IsOwnBuild(item.Name, item.Path)) return FocusReason("self");
            if (FamilyBoundary.UnderRoot(item.Path, windowsPrefix)) return FocusReason("windows");
            string catalogReason = BuiltinProtectionCatalog.TryFocusReason(item.Name, item.Path);
            if (catalogReason != null) return FocusReason(catalogReason);
            lock (sync)
            {
                foreach (WhitelistRule rule in whiteRules)
                {
                    if (!rule.MatchesNormalized(item.Name, item.Path)) continue;
                    if (explainManualWhitelist && (rule.Kind != WhitelistRuleKind.LegacyName || !IsPresetWhitelistName(rule.Value)))
                        return FocusReason("whitelist.manual");
                    return FocusReason("whitelist");
                }
            }
            return null;
        }

        private static string FocusLiveBlockReason(BackgroundFocusItem item, WhitelistEvaluation whitelist)
        {
            foreach (WhitelistProcessInfo process in whitelist.Processes.Values)
            {
                if (!string.Equals(process.Name, item.Name, StringComparison.OrdinalIgnoreCase)
                    || !string.Equals(process.Path, item.Path, StringComparison.OrdinalIgnoreCase)) continue;
                string reason = FocusLiveBlockReason(process.Pid, whitelist);
                if (reason != null) return reason;
            }
            return null;
        }

        private static string FocusLiveBlockReason(int pid, WhitelistEvaluation whitelist)
        {
            if (whitelist.PlatformProcesses.ContainsKey(pid)) return FocusReason("platform");
            if (whitelist.Protected.Contains(pid)) return FocusReason("whitelist");
            return null;
        }

        private Dictionary<int, string> FocusProgramMembers(WhitelistEvaluation whitelist)
        {
            var members = new Dictionary<int, string>();
            var rules = BackgroundFocusItem.Parse(Settings.LoadStr(BackgroundFocusItem.SettingKey, ""));
            if (rules.Count == 0) return members;
            var blocked = new Dictionary<string, string>(StringComparer.Ordinal);
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (BackgroundFocusItem item in rules.Values)
            {
                names.Add(item.Name);
                string reason = FocusBlockReason(item);
                if (reason != null) blocked[item.Key] = reason;
            }
            foreach (WhitelistProcessInfo process in whitelist.Processes.Values)
            {
                if (process.Session != selfSession || process.Creation <= 0 || !names.Contains(process.Name)) continue;
                string key = BackgroundFocusItem.Identity(process.Name, process.Path);
                if (key == null || !rules.ContainsKey(key)) continue;
                string reason = FocusLiveBlockReason(process.Pid, whitelist);
                if (reason != null) blocked[key] = reason;
                members[process.Pid] = key;
            }
            lock (sync)
            {
                foreach (KeyValuePair<string, string> item in blocked) focusBlockedThisGame[item.Key] = item.Value;
                foreach (int pid in new List<int>(members.Keys))
                    if (focusBlockedThisGame.ContainsKey(members[pid])) members.Remove(pid);
            }
            return members;
        }

        private void ReleaseFocusWhitelistMatches(WhitelistEvaluation whitelist)
        {
            var rules = BackgroundFocusItem.Parse(Settings.LoadStr(BackgroundFocusItem.SettingKey, ""));
            if (rules.Count == 0) return;
            lock (familyPolicyGate)
            {
                foreach (BackgroundFocusItem item in rules.Values)
                {
                    string reason = FocusBlockReason(item);
                    if (reason == null) reason = FocusLiveBlockReason(item, whitelist);
                    if (reason == null) continue;
                    lock (sync)
                    {
                        if (repGame != null) focusBlockedThisGame[item.Key] = reason;
                    }
                    core.RemoveFocusedProgram(item.Key);
                }
            }
        }

        private void ResetBackgroundFocusGame()
        {
            focusBlockedThisGame.Clear();
        }
    }
}
