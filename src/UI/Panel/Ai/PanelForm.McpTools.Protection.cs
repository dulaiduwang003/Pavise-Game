using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;

namespace PaviseApp
{
    // 白名单 内置保护组 访问受限历史 重点压制 英雄联盟卡片
    internal partial class PanelForm
    {
        private const string McpKeywordPrefix = "keyword:";

        private IEnumerable<McpTool> McpProtectionTools()
        {
            yield return new McpTool("list_whitelist",
                "Whitelist (process protection) state: custom rules (exe/family paths and legacy names) with their current match counts, platform protection rules, "
                + "user peripheral keywords, built-in protection groups with editable/enabled state, and the process access-restriction history. "
                + "Each removable entry has a key for remove_whitelist_rule. Built-in group ids are used by set_builtin_protection_group.",
                new McpSchema().Bool("include_details", "Also return the full process/keyword lists of each built-in group (long).", false),
                true, args => McpListWhitelist(args.Has("include_details") && args.Bool("include_details")));

            yield return new McpTool("list_whitelist_candidates",
                "Running programs that can be added to the whitelist, the same list as Pavise's 'add from running' picker (system and anti-cheat processes are excluded, "
                + "already whitelisted paths are left out). Programs currently governed as background come first.",
                null, true, args => McpPickerCandidates(false));

            yield return new McpTool("add_whitelist_program",
                "Add a program to the whitelist by full path to its .exe (or a .lnk shortcut to one). Pavise protects the whole application family when the exe is a safe "
                + "anchor, otherwise only that exact path. Takes effect immediately.",
                new McpSchema().Str("path", "Full path of the .exe or .lnk."), false,
                args => McpAddWhitelistProgram(args.Str("path")));

            yield return new McpTool("add_whitelist_keyword",
                "Add a peripheral keyword: programs whose process name, file description, product or company contains it are protected as peripheral drivers "
                + "instead of being governed as background. Use a brand or driver name (at least 2 characters), e.g. flydigi or OemDrv.",
                new McpSchema().Str("keyword", "Keyword text."), false,
                args =>
                {
                    string keyword = args.Str("keyword");
                    return McpWhitelistOp(() => PeripheralUserKeywords.Add(keyword), "Keyword added");
                });

            yield return new McpTool("remove_whitelist_rule",
                "Remove a custom whitelist rule, a platform protection rule or a peripheral keyword by the key returned from list_whitelist. "
                + "Required system rules cannot be removed. Takes effect immediately.",
                new McpSchema().Str("key", "Entry key from list_whitelist."), false,
                args => McpRemoveWhitelistRule(args.Str("key")));

            yield return new McpTool("set_builtin_protection_group",
                "Disable or restore one built-in protection group. Only groups marked editable in list_whitelist can be changed "
                + "(voice, streaming, overlay, accelerator). Takes effect immediately.",
                new McpSchema().Str("group_id", "Built-in group id from list_whitelist.").Bool("enabled", "false to disable the group, true to restore it."), false,
                args => McpSetBuiltinGroup(args.Str("group_id"), args.Bool("enabled")));

            yield return new McpTool("reset_builtin_protection_groups",
                "Restore every built-in protection group that was disabled.", null, false,
                args => OnUi(() => { ApplyBuiltinExemptionsReset(); return McpOk("All built-in groups enabled"); }));

            yield return new McpTool("restore_platform_protection",
                "Restore platform protection rules (Steam) that were removed from the whitelist.", null, false,
                args => McpWhitelistOp(ApplyPlatformProtectionRestore, "Platform protection restored"));

            yield return new McpTool("restore_whitelist_preset",
                "Restore the preset whitelist: deletes ALL custom whitelist rules and peripheral keywords. Built-in groups are not affected.", null, false,
                args => McpWhitelistOp(ApplyWhitelistPresetReset, "Whitelist restored to the preset"));

            yield return new McpTool("clear_access_restriction_history",
                "Clear the process access-restriction history (games whose processes denied Pavise access). The list is shown by list_whitelist.", null, false,
                args =>
                {
                    if (!OnUi(() => ApplyAccessHistoryClear())) throw new McpToolException("Clearing the history failed");
                    return McpOk("History cleared");
                });

            yield return new McpTool("list_focused_suppression",
                "Focused suppression list: background programs Pavise suppresses harder during games. Each entry shows whether it is active and why not.",
                null, true, args => McpListFocus());

            yield return new McpTool("list_focused_suppression_candidates",
                "Running programs that can be added to focused suppression, the same list as Pavise's picker, with current CPU use. "
                + "Use processName and path from here for add_focused_suppression.",
                null, true, args => McpPickerCandidates(true));

            yield return new McpTool("add_focused_suppression",
                "Add a program to focused suppression. Whitelisted, protected, game and system programs are refused with the reason. Applies from the next policy pass.",
                new McpSchema().Str("path", "Full path of the program's .exe.")
                    .Str("process_name", "Process name; defaults to the exe file name without extension.", false), false,
                args => McpChangeFocus(args.Str("path"), args.StrOr("process_name", null), true));

            yield return new McpTool("remove_focused_suppression",
                "Remove a program from focused suppression.",
                new McpSchema().Str("path", "Full path of the program's .exe as listed by list_focused_suppression.")
                    .Str("process_name", "Process name, only needed when the same path is listed under several names.", false), false,
                args => McpChangeFocus(args.Str("path"), args.StrOr("process_name", null), false));

            yield return new McpTool("get_lol_status",
                "League of Legends card state (requires League of Legends in the game library): installation, client and LCU readiness, game phase, "
                + "shell launch cleanup and headless in-match switches, whether the lobby UI is closed, and the last action or error.",
                null, true, args => McpLolStatus(McpLolService()));

            yield return new McpTool("set_lol_option",
                "Change a League of Legends card switch. shell_launch_cleanup: after a normal login with the lobby ready, end WeGame, Cross and Tencent add-on processes "
                + "(only available when WeGame is installed). headless_in_match: close the lobby UI during a match and bring it back afterwards. Takes effect immediately.",
                new McpSchema().Str("option", "shell_launch_cleanup or headless_in_match.", true, new[] { "shell_launch_cleanup", "headless_in_match" })
                    .Bool("enabled", "true to turn the switch on."), false,
                args => McpSetLolOption(args.Str("option"), args.Bool("enabled")));

            yield return new McpTool("run_lol_action",
                "Run a League of Legends card action now. clean_now: precise cleanup of WeGame/Cross/Tencent add-on processes (client running and LCU ready). "
                + "restore_lobby: bring the lobby UI back (client running and lobby closed). Returns the resulting state.",
                new McpSchema().Str("action", "clean_now or restore_lobby.", true, new[] { "clean_now", "restore_lobby" }), false,
                args => McpRunLolAction(args.Str("action")));
        }

        // 和界面一样用 whiteOpBusy 互斥 在调用线程执行后刷新列表
        private Dictionary<string, object> McpWhitelistOp(Func<string> op, string message)
        {
            if (Interlocked.CompareExchange(ref whiteOpBusy, 1, 0) != 0) throw new McpToolException("Another whitelist change is in progress");
            string error;
            try
            {
                error = op();
            }
            catch (Exception ex)
            {
                error = ex.Message;
            }
            finally
            {
                Interlocked.Exchange(ref whiteOpBusy, 0);
            }
            OnUi(() => RefreshWhitelist(true));
            if (!string.IsNullOrEmpty(error)) throw new McpToolException(error);
            return McpOk(message);
        }

        private Dictionary<string, object> McpListWhitelist(bool details)
        {
            var rules = new List<object>();
            var platforms = new List<object>();
            int required = 0;
            foreach (WhitelistRuleView view in gameMode.GetWhitelistRules())
            {
                if (view.PlatformId != null)
                {
                    platforms.Add(McpMap("key", view.Key, "platform", view.PlatformId, "name", PlatformRuntimePolicy.DisplayName(view.PlatformId),
                        "processes", PlatformRuntimePolicy.ProcessNames(view.PlatformId)));
                    continue;
                }
                if (view.Required)
                {
                    required++;
                    continue;
                }
                string kind = view.Rule.Kind == WhitelistRuleKind.ApplicationFamily ? "family" : view.Rule.Kind == WhitelistRuleKind.ExactPath ? "path" : "name";
                rules.Add(McpMap("key", view.Key, "kind", kind, "value", view.Rule.Value, "currentMatches", view.CurrentMatches < 0 ? (object)null : view.CurrentMatches));
            }
            var keywords = new List<object>();
            foreach (string keyword in PeripheralCatalog.UserKeywordsForDisplay())
                keywords.Add(McpMap("key", McpKeywordPrefix + keyword, "keyword", keyword));
            var groups = new List<object>();
            foreach (WhitelistItem item in AutomaticExemptionItems())
            {
                if (item.AccessHistory || item.GroupId == null) continue;
                var group = McpMap("id", item.GroupId, "title", item.Title, "summary", item.Subtitle,
                    "editable", BuiltinProtectionCatalog.IsGroupEditable(item.GroupId), "enabled", BuiltinProtectionCatalog.IsGroupEnabled(item.GroupId));
                if (details) group["details"] = item.Details;
                groups.Add(group);
            }
            var removedPlatforms = new List<string>();
            foreach (string id in PlatformRuntimePolicy.Ids)
                if (!PlatformRuntimePolicy.Enabled(id)) removedPlatforms.Add(id);
            return McpMap(
                "customRules", rules,
                "requiredSystemRules", required,
                "platformRules", platforms,
                "removedPlatforms", removedPlatforms,
                "keywords", keywords,
                "builtinGroups", groups,
                "accessRestrictionHistory", ProtectedGameRoster.Names());
        }

        private object McpPickerCandidates(bool focus)
        {
            HashSet<string> exclude;
            if (focus)
            {
                exclude = new HashSet<string>(StringComparer.Ordinal);
                foreach (BackgroundFocusItem entry in gameMode.BackgroundFocusEntries()) exclude.Add(entry.Key);
            }
            else exclude = WhitelistExecutablePaths(gameMode.GetWhitelistRulesFast());
            List<RunningPickerDialog.Entry> entries = RunningPickerDialog.Scan(exclude, new HashSet<int>(gameMode.GovernedBackgroundPids()), focus, () => IsDisposed);
            var list = new List<object>();
            if (entries == null) return list;
            foreach (RunningPickerDialog.Entry entry in entries)
            {
                list.Add(McpMap("path", entry.Path, "processName", entry.ProcessName, "title", entry.Title,
                    "memoryMB", entry.Memory / 1048576, "cpuPercent", entry.Cpu.HasValue ? (object)Math.Round(entry.Cpu.Value, 1) : null,
                    "processCount", entry.Count, "governedNow", entry.Governed, "backgroundOnly", entry.Background));
            }
            return list;
        }

        private Dictionary<string, object> McpAddWhitelistProgram(string path)
        {
            string target = ResolveWhitelistTarget(path);
            if (target == null) throw new McpToolException("Path must be an .exe or a shortcut to one");
            if (!File.Exists(target)) throw new McpToolException("File not found: " + target);
            return McpWhitelistOp(() => ApplyWhitelistTargets(new[] { target }), "Added " + target);
        }

        private Dictionary<string, object> McpRemoveWhitelistRule(string key)
        {
            if (key.StartsWith(McpKeywordPrefix, StringComparison.Ordinal))
            {
                string keyword = key.Substring(McpKeywordPrefix.Length);
                if (Array.IndexOf(PeripheralCatalog.UserKeywordsForDisplay(), keyword) < 0) throw new McpToolException("Unknown keyword");
                return McpWhitelistOp(() => PeripheralUserKeywords.Remove(keyword), "Keyword removed");
            }
            WhitelistRuleView match = null;
            foreach (WhitelistRuleView view in gameMode.GetWhitelistRulesFast())
            {
                if (string.Equals(view.Key, key, StringComparison.OrdinalIgnoreCase)) { match = view; break; }
            }
            if (match == null) throw new McpToolException("Unknown whitelist key");
            if (match.Required) throw new McpToolException("Required system rules cannot be removed");
            string ruleKey = match.Key;
            return McpWhitelistOp(() => ApplyWhitelistRuleRemoval(ruleKey), "Removed " + match.Rule.Value);
        }

        private Dictionary<string, object> McpSetBuiltinGroup(string groupId, bool enabled)
        {
            bool known = false;
            foreach (WhitelistItem item in AutomaticExemptionItems())
                if (string.Equals(item.GroupId, groupId, StringComparison.Ordinal) && !item.AccessHistory) known = true;
            if (!known) throw new McpToolException("Unknown built-in group id");
            if (!BuiltinProtectionCatalog.IsGroupEditable(groupId)) throw new McpToolException("This built-in group is locked and cannot be disabled");
            return OnUi(() =>
            {
                if (!ApplyBuiltinExemption(groupId, enabled)) throw new McpToolException("Saving the setting failed");
                RefreshWhitelist(true);
                return McpMap("ok", true, "group", groupId, "enabled", BuiltinProtectionCatalog.IsGroupEnabled(groupId));
            });
        }

        private object McpListFocus()
        {
            var list = new List<object>();
            foreach (BackgroundFocusItem entry in gameMode.BackgroundFocusEntries())
            {
                list.Add(McpMap("processName", entry.Name, "path", entry.Path, "active", string.IsNullOrEmpty(entry.BlockReason),
                    "inactiveReason", string.IsNullOrEmpty(entry.BlockReason) ? null : Lang.T(entry.BlockReason),
                    "perProcessLimits", entry.UsesPerProcessLimits));
            }
            return list;
        }

        private Dictionary<string, object> McpChangeFocus(string path, string processName, bool add)
        {
            string name = processName;
            if (add)
            {
                if (!path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) throw new McpToolException("Path must point to an .exe");
                if (string.IsNullOrWhiteSpace(name))
                {
                    try { name = Path.GetFileNameWithoutExtension(path); }
                    catch (ArgumentException) { throw new McpToolException("Invalid path"); }
                }
            }
            else
            {
                BackgroundFocusItem match = null;
                foreach (BackgroundFocusItem entry in gameMode.BackgroundFocusEntries())
                {
                    if (!string.Equals(entry.Path, WhitelistRule.NormalizeImagePath(path), StringComparison.OrdinalIgnoreCase)) continue;
                    if (!string.IsNullOrWhiteSpace(processName) && !string.Equals(entry.Name, WhitelistRule.NormalizeName(processName), StringComparison.OrdinalIgnoreCase)) continue;
                    match = entry;
                    break;
                }
                if (match == null) throw new McpToolException("Not in the focused suppression list");
                path = match.Path;
                name = match.Name;
            }
            OnUi(() =>
            {
                if (!FocusActionsAvailable || Interlocked.CompareExchange(ref focusOpPending, 1, 0) != 0)
                    throw new McpToolException("Another focused suppression change is in progress");
                focusEntriesVersion++;
                SyncFocusActions();
            });
            bool succeeded;
            string reason;
            try
            {
                succeeded = ApplyFocusSuppression(name, path, add, out reason);
            }
            finally
            {
                OnUi(() =>
                {
                    Interlocked.Exchange(ref focusOpPending, 0);
                    ReloadFocusEntries();
                });
            }
            if (!succeeded) throw new McpToolException(Lang.T(reason ?? "background.focus.reason.save"));
            return McpOk(add ? "Added " + name : "Removed " + name);
        }

        private LolOptimizationService McpLolService()
        {
            var composite = GameExtension.Current as CompositeGameExtension;
            LolGameExtension lol = null;
            if (composite != null)
            {
                foreach (GameExtensionModule module in composite.Modules)
                {
                    lol = module as LolGameExtension;
                    if (lol != null) break;
                }
            }
            if (lol == null) throw new McpToolException("League of Legends module is not available");
            // 和创建卡片一样在界面线程启用服务
            return OnUi(() =>
            {
                foreach (GameProfile profile in gameMode.GetProfiles())
                {
                    if (lol.AppliesTo(profile)) return lol.ServiceFor(profile);
                }
                throw new McpToolException("League of Legends is not in the game library");
            });
        }

        private static Dictionary<string, object> McpLolStatus(LolOptimizationService service)
        {
            LolOptimizationSnapshot s = service.GetSnapshot();
            return McpMap(
                "discovering", s.Discovering,
                "installationFound", s.InstallationFound,
                "lolRoot", s.LolRoot,
                "weGameFound", s.WeGameFound,
                "clientRunning", s.ClientRunning,
                "gameRunning", s.GameRunning,
                "lcuReady", s.LcuReady,
                "phase", s.Phase,
                "shellLaunchCleanup", s.CleanupEnabled,
                "headlessInMatch", s.HeadlessEnabled,
                "lobbyClosed", s.HeadlessActive,
                "lobbyUiProcesses", s.UxProcessCount,
                "weGameProcesses", s.WeGameProcessCount,
                "cleanedProcesses", s.CleanedProcessCount,
                "releasedMemoryMB", s.ReleasedWorkingSetBytes / 1048576,
                "canCleanNow", s.Enabled && !s.Discovering && LolCardPanel.CanCleanNow(s),
                "canRestoreLobby", s.Enabled && !s.Discovering && LolCardPanel.CanRestoreNow(s),
                "lastAction", s.LastAction,
                "lastError", string.IsNullOrEmpty(s.LastError) ? null : s.LastError,
                "addonCleanup", McpLolAddons(s.LolRoot));
        }

        // 只读检查能清理的附加层 删除不开放给 MCP 由用户在英雄联盟卡片里确认后执行
        private static Dictionary<string, object> McpLolAddons(string root)
        {
            if (string.IsNullOrEmpty(root)) return McpMap("checked", false);
            LolAddonCleaner.Inspection inspection;
            try { inspection = LolAddonCleaner.InspectAvailability(root); }
            catch (Exception error) { return McpMap("checked", false, "error", error.GetType().Name); }
            return McpMap(
                "checked", string.IsNullOrEmpty(inspection.Error),
                "addonsFound", inspection.Candidates.Count,
                "canDelete", inspection.CanDelete,
                "error", string.IsNullOrEmpty(inspection.Error) ? null : inspection.Error,
                "howTo", "Deleting files is not available over MCP. Ask the user to open the League of Legends card in Pavise and run the add-on cleanup after fully exiting League of Legends and WeGame.");
        }

        private Dictionary<string, object> McpSetLolOption(string option, bool enabled)
        {
            LolOptimizationService service = McpLolService();
            return OnUi(() =>
            {
                if (option == "shell_launch_cleanup")
                {
                    if (!service.GetSnapshot().WeGameFound) throw new McpToolException("WeGame was not found; shell launch cleanup is unavailable");
                    service.CleanupEnabled = enabled;
                }
                else service.HeadlessEnabled = enabled;
                return McpLolStatus(service);
            });
        }

        private Dictionary<string, object> McpRunLolAction(string action)
        {
            LolOptimizationService service = McpLolService();
            LolOptimizationSnapshot s = service.GetSnapshot();
            if (!s.Enabled || s.Discovering) throw new McpToolException("League of Legends detection is still running; try again shortly");
            bool clean = action == "clean_now";
            if (clean && !LolCardPanel.CanCleanNow(s)) throw new McpToolException("Clean now needs the League client running with the LCU ready");
            if (!clean && !LolCardPanel.CanRestoreNow(s)) throw new McpToolException("Restore lobby needs the League client running with the lobby UI closed");
            bool ok = clean ? service.CleanNow() : service.RestoreNow();
            if (!ok)
            {
                string error = service.GetSnapshot().LastError;
                throw new McpToolException(string.IsNullOrEmpty(error) ? "The action failed" : error);
            }
            return McpLolStatus(service);
        }
    }
}
