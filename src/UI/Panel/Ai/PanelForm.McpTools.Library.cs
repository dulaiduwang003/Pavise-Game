using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace PaviseApp
{
    // 游戏库和游戏卡片深度调优 保存都走卡片菜单和深度调优开关同一套 Apply 方法 不弹窗
    internal partial class PanelForm
    {
        // 逐游戏设置 键沿用 AI 调优目录的键 对外用简短取值 再换成档案里保存的值
        private sealed class McpGameSetting
        {
            internal readonly string Key, Description;
            internal readonly string[] Choices, Stored;
            internal readonly Func<GameProfile, string> Current;

            internal McpGameSetting(string key, string description, string[] choices, string[] stored, Func<GameProfile, string> current)
            {
                Key = key; Description = description; Choices = choices; Stored = stored; Current = current;
            }

            internal string StoredValue(string choice)
            {
                int index = Array.IndexOf(Choices, choice);
                return index < 0 ? null : Stored[index];
            }
        }

        private static readonly string[] McpOnOff = { "on", "off" };

        private static string McpOn(bool on) { return on ? "on" : "off"; }

        // 分部类散在多个目录 静态表首次使用时再建 不在字段初始化里读其他成员
        private static McpGameSetting[] mcpGameSettings;

        private static McpGameSetting[] McpGameSettings
        {
            get { return mcpGameSettings ?? (mcpGameSettings = BuildMcpGameSettings()); }
        }

        private static McpGameSetting[] BuildMcpGameSettings()
        {
            return new[]
                {
                new McpGameSetting(PolicyCatalog.KeyBoost, "performance priority (CPU/IO/GPU priority for the game), default on",
                    McpOnOff, new[] { "1", "0" }, p => McpOn(PolicyResolver.For(p).BoostGame)),
                new McpGameSetting(PolicyCatalog.KeyGameCpuPriorityClass, "CPU priority class used by performance priority, default high",
                    new[] { "high", "realtime" }, new[] { "high", "realtime" },
                    p => PolicyResolver.For(p).GameCpuPriorityClass == Native.REALTIME_PRIORITY_CLASS ? "realtime" : "high"),
                new McpGameSetting(ThreadBoostSelection.Key, "game thread boost (frame-submitting thread to TIME_CRITICAL), default on",
                    McpOnOff, new[] { ThreadBoostSelection.On, ThreadBoostSelection.Off }, p => McpOn(PolicyResolver.For(p).ThreadBoostOn)),
                new McpGameSetting(AntiCheatSuppressionPolicy.Key, "ACE anti-cheat suppression during this game's matches, default off",
                    McpOnOff, new[] { AntiCheatSuppressionPolicy.On, AntiCheatSuppressionPolicy.Off }, p => McpOn(AntiCheatSuppressionPolicy.Enabled(p))),
                new McpGameSetting(PolicyCatalog.KeySuppressFamily, "League of Legends family process suppression; only for League of Legends.exe after its renderer was observed, default off",
                    McpOnOff, new[] { "1", "0" }, p => McpOn(p.SuppressFamilyBackground)),
                new McpGameSetting(PolicyCatalog.KeyGameRebar, "NVIDIA ReBAR force-on with aperture size, NVIDIA only, default off",
                    new[] { "off", "1gb", "1.5gb" }, new[] { "0", "1", "2" },
                    p => { PolicySnapshot policy = PolicyResolver.For(p); return !policy.NvRebar ? "off" : policy.NvRebarLarge ? "1.5gb" : "1gb"; }),
                new McpGameSetting(PolicyCatalog.KeyGameLowLatency, "NVIDIA low latency (max pre-rendered frames 1), NVIDIA only, default off",
                    McpOnOff, new[] { "1", "0" }, p => McpOn(PolicyResolver.For(p).NvLowLatency)),
                new McpGameSetting(FrameGenerationService.PreferenceKey, "iGPU frame generation (experimental, windowed/borderless only), default off",
                    McpOnOff, new[] { "1", "0" }, p => McpOn(FrameGenerationService.IsEnabled(p))),
                new McpGameSetting(FrameGenerationService.MultiplierKey, "iGPU frame generation multiplier, default 2",
                    new[] { "2", "3" }, new[] { "2", "3" }, p => FrameGenerationService.MultiplierFor(p).ToString(CultureInfo.InvariantCulture)),
                new McpGameSetting(PolicyCatalog.KeyGameFullscreenOptimizations, "on = disable Windows fullscreen optimizations for the exe, default off",
                    McpOnOff, new[] { "1", "0" }, p => McpOn(p.DisableFullscreenOptimizations)),
                new McpGameSetting(PolicyCatalog.KeyGameControlFlowGuard, "on = disable Control Flow Guard for the exe, default off",
                    McpOnOff, new[] { "1", "0" }, p => McpOn(p.DisableControlFlowGuard)),
                new McpGameSetting(PolicyCatalog.KeyAutoCores, "CPU range switch; turning on needs a saved range (set_game_core_range), default off",
                    McpOnOff, new[] { "1", "0" }, p => McpOn(PolicyResolver.For(p).AutoCoresAllowed)),
                new McpGameSetting(PolicyCatalog.KeyGameScheduling, "render thread affinity switch; uses the saved mode (set_game_render_affinity) or auto dual core, default off",
                    McpOnOff, new[] { "1", "0" }, p => { CriticalThreadRule rule = PolicyResolver.GameSchedulingRule(p); return McpOn(rule != null && !rule.IsOff); }),
            };
        }

        private IEnumerable<McpTool> McpLibraryTools()
        {
            yield return new McpTool("list_games",
                "Game library: every card with id, name, registered exe, install root, force takeover, running state, renderer observed, custom cover, "
                + "all per-game settings (value, choices, whether it is the default), CPU range and render thread affinity. Optionally only one game.",
                new McpSchema().Str("game_id", "Only return this game.", false), true,
                args => McpListGames(args.StrOr("game_id", null)));

            yield return new McpTool("get_cpu_layout",
                "This PC's logical CPUs grouped by physical core, performance/efficiency CPUs, preferred CPUs and CPUs reserved by other features. "
                + "Use it to pick CPUs for set_game_core_range and set_game_render_affinity.",
                null, true, args => OnUi(() => McpCpuLayout()));

            yield return new McpTool("list_running_processes",
                "Running programs in the user session: pid, name, full path, file description, window title, foreground, minimized, hidden (tray), "
                + "GPU 3D usage percent and the game id when the exe is already in the library. Use it to find the process that really renders before adding a game "
                + "or changing a card's exe. By default only programs with an application window (including minimized and tray windows) are listed.",
                new McpSchema().Bool("include_background", "Also list programs without any application window (default false).", false)
                    .Bool("sample_gpu", "Sample GPU 3D usage for about 1.5 seconds (default true).", false), true,
                args => McpRunningProcesses(args.Has("include_background") && args.Bool("include_background"), !args.Has("sample_gpu") || args.Bool("sample_gpu")));

            yield return new McpTool("scan_platform_games",
                "Scan installed games from platform manifests (Steam, WeGame and other launchers Pavise knows). Returns name, exe, install root, whether the exe guess needs checking, and the game id when already added. "
                + "Add the ones you want with add_game.",
                null, true, args => McpScanPlatformGames());

            yield return new McpTool("add_game",
                "Add a game to the library by exe (or shortcut/folder that resolves to one) path, or by the pid of a running process. The card is waiting for detection until the game runs. "
                + "The library keeps one card per game: if the exe shares an install folder with an existing card, nothing is added and the result names that card (sameFamily=true); "
                + "use set_game_executable to point that card at this exe, or pass allow_same_family=true to add a separate card anyway.",
                new McpSchema().Str("path", "Full path of the game exe.", false)
                    .Int("pid", "Pid of a running process to add instead of a path.", false, 1)
                    .Str("name", "Display name (default: from the exe).", false)
                    .Str("root", "Install root that contains the exe (default: inferred).", false)
                    .Bool("allow_same_family", "Add a separate card even when an existing card shares the install folder (default false).", false), false,
                args => McpAddGame(args));

            yield return new McpTool("set_game_executable",
                "Change an existing card's registered exe in place, keeping its id, name, cover and every per-game setting. Use it when the card points at a launcher "
                + "instead of the rendering process. Give a path or the pid of a running process. Renderer observation restarts for the new exe; a running session of this game is restarted.",
                new McpSchema().Str("game_id", "Game id from list_games.").Str("path", "Full path of the new exe.", false)
                    .Int("pid", "Pid of a running process whose exe to use.", false, 1), false,
                args => McpSetGameExecutable(args));

            yield return new McpTool("remove_game",
                "Remove a game card. Its exe is put on the auto-add ignore list so automatic adding does not bring it back (see unignore_game).",
                new McpSchema().Str("game_id", "Game id from list_games."), false,
                args => OnUi(() =>
                {
                    string id = McpRequireGame(args.Str("game_id")).Id;
                    RemoveLibraryGame(id);
                    if (FindLibraryProfile(id) != null) throw new McpToolException(McpLibrarySaveFailure());
                    return McpOk();
                }));

            yield return new McpTool("rename_game", "Rename a game card; only the display name changes.",
                new McpSchema().Str("game_id", "Game id from list_games.").Str("name", "New display name."), false,
                args =>
                {
                    string name = args.Str("name").Trim();
                    if (name.Length == 0) throw new McpToolException("Name must not be empty");
                    return OnUi(() =>
                    {
                        string id = McpRequireGame(args.Str("game_id")).Id;
                        if (!ApplyRenameGame(id, name)) throw new McpToolException(McpLibrarySaveFailure());
                        return McpGame(FindLibraryProfile(id), null);
                    });
                });

            yield return new McpTool("set_game_cover",
                "Set a game card's cover from a local jpg/png/bmp image, or restore the default cover when image_path is omitted.",
                new McpSchema().Str("game_id", "Game id from list_games.").Str("image_path", "Full path of the image; omit to restore the default cover.", false), false,
                args =>
                {
                    string image = args.StrOr("image_path", null);
                    if (image != null && !System.IO.File.Exists(image)) throw new McpToolException("Image file not found");
                    return OnUi(() =>
                    {
                        GameProfile profile = McpRequireGame(args.Str("game_id"));
                        string id = profile.Id;
                        // 没有自定义封面时恢复默认不用做任何事
                        string error = image == null && !GameCoverStore.HasCustom(profile) ? null : ApplyLibraryCover(id, image);
                        if (error != null) throw new McpToolException(error.Length == 0 ? "Cover could not be changed" : error);
                        return McpMap("game_id", id, "customCover", GameCoverStore.HasCustom(FindLibraryProfile(id)));
                    });
                });

            yield return new McpTool("set_force_takeover",
                "Force takeover: while this card's exe process exists the game session is kept, bypassing normal detection. Only for cards with a registered exe; "
                + "using it on a normal program wrongly triggers game policies.",
                new McpSchema().Str("game_id", "Game id from list_games.").Bool("enabled", "true to enable."), false,
                args =>
                {
                    bool on = args.Bool("enabled");
                    return OnUi(() =>
                    {
                        GameProfile profile = McpRequireGame(args.Str("game_id"));
                        if (on && string.IsNullOrEmpty(profile.ExecutablePath)) throw new McpToolException("This card has no registered exe");
                        if (!ApplyForceTrigger(profile.Id, on)) throw new McpToolException(McpLibrarySaveFailure());
                        return McpMap("game_id", profile.Id, "forceTakeover", FindLibraryProfile(profile.Id).ForceTrigger);
                    });
                });

            yield return new McpTool("set_game_setting",
                "Change one per-game deep tuning setting. Keys and values: " + McpGameSettingHelp()
                + ". Changes apply from the next game session unless noted in get_tuning_context.",
                new McpSchema().Str("game_id", "Game id from list_games.")
                    .Str("key", "Setting key.", true, McpGameSettings.Select(s => s.Key).ToArray())
                    .Str("value", "New value, see the key list."), false,
                args => McpSetGameSetting(args.Str("game_id"), args.Str("key"), args.Str("value").Trim().ToLowerInvariant()));

            yield return new McpTool("set_game_core_range",
                "Save a game's CPU range (logical CPU indexes from get_cpu_layout) and whether background processes avoid those cores (isolation). "
                + "Selecting every CPU without isolation means unrestricted. The range switch keeps its state unless enabled is given. Applies from the next game session.",
                new McpSchema().Str("game_id", "Game id from list_games.").IntList("cpus", "Logical CPU indexes the game may use.")
                    .Bool("isolation", "Background processes avoid the game's physical cores (default false).", false)
                    .Bool("enabled", "Also turn the CPU range switch on or off.", false), false,
                args => McpSetCoreRange(args));

            yield return new McpTool("set_game_render_affinity",
                "Save a game's render thread affinity mode: auto (auto dual core, picks two physical cores) or manual (pin to 1-4 chosen logical CPUs inside the game's CPU range). "
                + "whole_core_avoidance keeps the game's other threads off the chosen cores. Saving a mode does not turn the switch on unless enabled is true. Applies from the next game session.",
                new McpSchema().Str("game_id", "Game id from list_games.").Str("mode", "auto or manual.", true, new[] { "auto", "manual" })
                    .IntList("cpus", "Manual mode: 1-4 logical CPU indexes.", false)
                    .Bool("whole_core_avoidance", "Keep other game threads off the chosen cores (default false).", false)
                    .Bool("enabled", "Also turn the render thread affinity switch on or off.", false), false,
                args => McpSetRenderAffinity(args));

            yield return new McpTool("set_auto_add",
                "Turn automatic adding of detected fullscreen games to the library on or off.",
                new McpSchema().Bool("enabled", "true to turn auto-add on."), false,
                args =>
                {
                    bool on = args.Bool("enabled");
                    return OnUi(() => { ApplyAutoAdd(on); return McpMap("autoAdd", gameMode.AutoAddFullscreen); });
                });

            yield return new McpTool("list_ignored_games",
                "Exe paths on the auto-add ignore list (removed games and ignored auto-add candidates).",
                null, true, args => OnUi(() => (object)McpMap("autoAdd", gameMode.AutoAddFullscreen, "ignored", gameMode.GetAutoAddIgnoredPaths())));

            yield return new McpTool("unignore_game",
                "Remove an exe path from the auto-add ignore list so automatic adding may add it again.",
                new McpSchema().Str("path", "Exe path exactly as listed by list_ignored_games."), false,
                args =>
                {
                    string path = args.Str("path").Trim();
                    return OnUi(() =>
                    {
                        if (!gameMode.GetAutoAddIgnoredPaths().Exists(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase)))
                            throw new McpToolException("Path is not on the ignore list");
                        if (!gameMode.RemoveAutoAddIgnoredPath(path)) throw new McpToolException(McpLibrarySaveFailure());
                        return McpOk();
                    });
                });

            yield return new McpTool("export_game_preset",
                "Export a game's tuning overrides as Portable Game Preset JSON v1 without machine-local paths, IDs, retired keys, or raw CPU masks.",
                new McpSchema().Str("game_id", "Game id from list_games.")
                    .Str("notes", "Optional preset notes.", false), true,
                args => McpExportGamePreset(args.Str("game_id"), args.Has("notes") ? args.Str("notes") : null));

            yield return new McpTool("import_game_preset",
                "Validate and import a Portable Game Preset JSON v1 onto a game profile, with optional preview_only diff before applying and hardware compatibility checks.",
                new McpSchema().Str("game_id", "Target game id from list_games.")
                    .Str("preset_json", "Portable Game Preset JSON v1 text.")
                    .Bool("preview_only", "Optional: true to return diff and warnings without applying changes.", false)
                    .Bool("replace_existing", "Optional: true to clear other portable overrides not in the preset (preserves local core range).", false), false,
                args => McpImportGamePreset(
                    args.Str("game_id"),
                    args.Str("preset_json"),
                    args.Has("preview_only") && args.Bool("preview_only"),
                    args.Has("replace_existing") && args.Bool("replace_existing")));

            yield return new McpTool("apply_preset_template",
                "Apply one of the built-in audited preset templates (esports-low-latency, x3d-cache-priority, laptop-handheld-balanced) to a game, with optional preview_only diff.",
                new McpSchema().Str("game_id", "Target game id from list_games.")
                    .Str("template_id", "Built-in template id.", true, new[] { "esports-low-latency", "x3d-cache-priority", "laptop-handheld-balanced" })
                    .Bool("preview_only", "Optional: true to return diff and warnings without applying changes.", false)
                    .Bool("replace_existing", "Optional: true to clear other portable overrides not in the template (preserves local core range).", false), false,
                args => McpApplyPresetTemplate(
                    args.Str("game_id"),
                    args.Str("template_id"),
                    args.Has("preview_only") && args.Bool("preview_only"),
                    args.Has("replace_existing") && args.Bool("replace_existing")));
        }

        private static string McpGameSettingHelp()
        {
            return string.Join("; ", McpGameSettings.Select(s => s.Key + " = " + string.Join("|", s.Choices) + " (" + s.Description + ")").ToArray());
        }

        // 失败文案键按英文给 AI 已经是成句的原样返回
        private static string McpLibraryText(string keyOrText)
        {
            return string.IsNullOrEmpty(keyOrText) ? "Failed" : Lang.T(keyOrText, Lang.English);
        }

        private string McpLibrarySaveFailure()
        {
            return gameMode.ProfileStoreSaveFailed ? "The game library cannot be saved right now; restart Pavise" : "Saving failed";
        }

        private GameProfile McpRequireGame(string id)
        {
            GameProfile profile = string.IsNullOrEmpty(id) ? null : FindLibraryProfile(id);
            if (profile == null) throw new McpToolException("Unknown game id");
            return profile;
        }

        private static List<int> McpCpus(ulong mask)
        {
            var cpus = new List<int>();
            for (int i = 0; i < 64; i++) if ((mask & (1UL << i)) != 0) cpus.Add(i);
            return cpus;
        }

        private static ulong McpCpuMask(List<int> cpus)
        {
            ulong mask = 0;
            foreach (int cpu in cpus)
            {
                if (cpu < 0 || cpu > 63 || (CpuTopology.AllMask & (1UL << cpu)) == 0) throw new McpToolException("CPU " + cpu + " does not exist on this PC");
                mask |= 1UL << cpu;
            }
            return mask;
        }

        private object McpListGames(string onlyId)
        {
            List<GameProfile> profiles = OnUi(() => gameMode.GetProfiles());
            if (onlyId != null)
            {
                profiles = profiles.FindAll(p => string.Equals(p.Id, onlyId, StringComparison.OrdinalIgnoreCase));
                if (profiles.Count == 0) throw new McpToolException("Unknown game id");
            }
            Dictionary<string, bool> running = null;
            try { running = QueryLibraryRunningState(profiles.ConvertAll(p => p.ExecutablePath), false); }
            catch { }
            Dictionary<string, bool> states = running;
            return OnUi(() =>
            {
                var games = new List<object>();
                foreach (GameProfile profile in profiles)
                {
                    GameProfile current = FindLibraryProfile(profile.Id);
                    if (current != null) games.Add(McpGame(current, states));
                }
                return McpMap("autoAdd", gameMode.AutoAddFullscreen, "games", games);
            });
        }

        private Dictionary<string, object> McpGame(GameProfile profile, Dictionary<string, bool> running)
        {
            var settings = new List<object>();
            foreach (McpGameSetting setting in McpGameSettings)
            {
                settings.Add(McpMap("key", setting.Key, "value", setting.Current(profile), "choices", setting.Choices,
                    "default", !profile.Overrides.ContainsKey(setting.Key)));
            }
            PolicySnapshot policy = PolicyResolver.For(profile);
            ManualCorePlan plan = policy.ManualCores;
            CriticalThreadRule stored = PolicyResolver.StoredSchedulingRule(profile);
            CriticalThreadRule effective = PolicyResolver.GameSchedulingRule(profile);
            string mode = stored == null || stored.IsOff ? "none" : stored.IsManualPin ? "manual" : stored.PinsRenderThread ? "auto" : "none";
            CriticalThreadAllowedRange allowed = CriticalThreadAllowedRange.For(profile);
            bool supportsLol = FamilyBoundary.SupportsLolOptimization(profile.ExecutablePath);
            var game = McpMap(
                "id", profile.Id,
                "name", profile.Name,
                "exe", profile.ExecutablePath,
                "root", profile.Root,
                "source", profile.SourceFor(profile.ExecutablePath),
                "forceTakeover", profile.ForceTrigger,
                "rendererObserved", gameMode.HasRendererObservation(profile),
                "customCover", GameCoverStore.HasCustom(profile),
                "leagueOfLegends", supportsLol,
                "settings", settings,
                "coreRange", McpMap("enabled", policy.AutoCoresAllowed, "saved", plan != null,
                    "cpus", plan == null ? new List<int>() : McpCpus(plan.GameMask), "isolation", plan != null && plan.Isolation),
                "renderAffinity", McpMap("enabled", effective != null && !effective.IsOff, "mode", mode,
                    "cpus", mode == "manual" ? McpCpus(stored.ManualMask) : new List<int>(),
                    "wholeCoreAvoidance", stored != null && stored.ClearCore,
                    "globalSwitchOn", PolicyResolver.RawGlobalValue(PolicyCatalog.KeyGameScheduling) == "1",
                    "allowedCpus", McpCpus(allowed.Mask), "unavailableReason", allowed.Error == null ? null : McpLibraryText(allowed.Error)));
            if (running != null) game["running"] = RunningIn(running, profile.ExecutablePath);
            return game;
        }

        private static Dictionary<string, object> McpCpuLayout()
        {
            ulong all = CpuTopology.AllMask;
            var cores = new List<object>();
            foreach (ulong core in CpuTopology.PhysicalCoreMasks())
                if ((core & all) != 0) cores.Add(McpCpus(core & all));
            ulong reserved = AutoCores.LiveAllocated() & ~CoreIsolationClient.ActiveMask;
            bool trusted = IntPtr.Size == 8 && !CpuTopology.MultiGroup && CpuTopology.TopologySourcesAgree && !CpuTopology.AllMaskReconciled;
            return McpMap(
                "logicalCpus", McpCpus(all),
                "physicalCores", cores,
                "hybrid", CpuTopology.Hybrid,
                "coreTypesConfirmed", CpuTopology.CoreTypesConfirmed,
                "performanceCpus", CpuTopology.Hybrid ? McpCpus(CpuTopology.PerfMask & all) : McpCpus(all),
                "efficiencyCpus", CpuTopology.Hybrid ? McpCpus(all & ~CpuTopology.PerfMask) : new List<int>(),
                "preferredCpus", McpCpus(CpuTopology.CriticalPlacementPreferredMask & all),
                "reservedByOtherFeatures", McpCpus(reserved),
                "topologyTrusted", trusted,
                "multipleProcessorGroups", CpuTopology.MultiGroup);
        }

        private object McpRunningProcesses(bool includeBackground, bool sampleGpu)
        {
            List<RunningProgram> programs = includeBackground ? RunningProgramDiscovery.ScanForWhitelist(null) : RunningProgramDiscovery.Scan(null);
            if (programs == null) throw new McpToolException("Running processes could not be listed");
            bool windowsRead;
            Dictionary<int, RunningProgramWindows.WindowFacts> windows = RunningProgramWindows.CaptureFacts(out windowsRead);
            Dictionary<int, double> gpu = null;
            if (sampleGpu)
            {
                try { gpu = GpuEvidence.Sample3D(2, 700, null); }
                catch { }
            }
            List<GameProfile> library = OnUi(() => gameMode.GetProfiles());
            var result = new List<Dictionary<string, object>>();
            foreach (RunningProgram program in programs)
            {
                GameProfile game = library.Find(p => GameMode.SameLibraryPath(p.ExecutablePath, program.Path));
                foreach (int pid in program.ProcessIds)
                {
                    RunningProgramWindows.WindowFacts facts;
                    windows.TryGetValue(pid, out facts);
                    double usage;
                    var entry = McpMap(
                        "pid", pid,
                        "name", program.ProcessName,
                        "path", program.Path,
                        "description", program.Title,
                        "windowTitle", facts == null ? null : facts.Title,
                        "hasWindow", facts != null,
                        "foreground", facts != null && facts.Foreground,
                        "minimized", facts != null && facts.Minimized,
                        "hiddenWindow", facts != null && !facts.Visible,
                        "programMemoryMB", program.Memory / 1048576,
                        "gameId", game == null ? null : game.Id);
                    if (gpu != null) entry["gpu3dPercent"] = Math.Round(gpu.TryGetValue(pid, out usage) ? usage : 0.0, 1);
                    result.Add(entry);
                }
            }
            result.Sort((a, b) =>
            {
                double ga = a.ContainsKey("gpu3dPercent") ? (double)a["gpu3dPercent"] : 0, gb = b.ContainsKey("gpu3dPercent") ? (double)b["gpu3dPercent"] : 0;
                if (ga != gb) return gb.CompareTo(ga);
                return ((bool)b["foreground"]).CompareTo((bool)a["foreground"]);
            });
            return McpMap("gpuSampled", gpu != null, "windowsRead", windowsRead, "processes", result);
        }

        private object McpScanPlatformGames()
        {
            List<ScanHit> hits = GameScan.RunManifests(null) ?? new List<ScanHit>();
            List<GameProfile> library = OnUi(() => gameMode.GetProfiles());
            var result = new List<object>();
            foreach (ScanHit hit in hits)
            {
                if (hit == null || string.IsNullOrEmpty(hit.Exe)) continue;
                string exe, error;
                if (!GameExecutableResolver.TryResolve(hit.Exe, out exe, out error)) continue;
                GameProfile game = library.Find(p => GameMode.SameLibraryPath(p.ExecutablePath, exe));
                result.Add(McpMap("name", hit.Name, "exe", exe, "root", hit.Root, "exeNeedsChecking", hit.NeedsChoice, "gameId", game == null ? null : game.Id));
            }
            return McpMap("games", result);
        }

        // 路径和 pid 二选一 pid 换成它的映像路径
        private static string McpExecutableArgument(McpArgs args)
        {
            bool hasPath = args.Has("path"), hasPid = args.Has("pid");
            if (hasPath == hasPid) throw new McpToolException("Give either path or pid");
            if (hasPath)
            {
                string path = args.Str("path").Trim().Trim('"');
                if (path.Length == 0) throw new McpToolException("Path must not be empty");
                return path;
            }
            int pid = args.Int("pid");
            IntPtr handle = Native.OpenProcess(4096, false, pid);
            if (handle == IntPtr.Zero) throw new McpToolException("Process " + pid + " is not running or cannot be opened");
            try
            {
                string image = Native.ImagePath(handle);
                if (string.IsNullOrEmpty(image)) throw new McpToolException("The exe path of process " + pid + " could not be read");
                return image;
            }
            finally
            {
                Native.CloseHandle(handle);
            }
        }

        // 解析失败的原因按英文给出 解析本身不写日志
        private static string McpResolveExecutable(string selected)
        {
            string suggested;
            return McpResolveExecutable(selected, out suggested);
        }

        private static string McpResolveExecutable(string selected, out string suggestedName)
        {
            string exe, error;
            bool resolved;
            using (Lang.Override(Lang.English)) resolved = GameExecutableResolver.TryResolve(selected, out exe, out error, out suggestedName);
            if (!resolved) throw new McpToolException(string.IsNullOrEmpty(error) ? "Not a usable game exe" : error);
            return exe;
        }

        private object McpAddGame(McpArgs args)
        {
            string suggested;
            string exe = McpResolveExecutable(McpExecutableArgument(args), out suggested);
            string name = args.StrOr("name", null);
            if (name == null || name.Trim().Length == 0) name = suggested;
            string root = args.StrOr("root", null);
            return OnUi(() =>
            {
                GameProfile existing = gameMode.GetProfiles().Find(p => GameMode.SameLibraryPath(p.ExecutablePath, exe));
                if (existing != null) return McpMap("added", false, "alreadyInLibrary", true, "game", McpGame(existing, null));
                var hit = new ScanHit { Name = name, Root = string.IsNullOrEmpty(root) ? GameScan.InferGameRoot(exe) : root, Exe = exe };
                string lastError;
                List<FamilyConflict> conflicts;
                var allow = args.Has("allow_same_family") && args.Bool("allow_same_family") ? new HashSet<string>(StringComparer.OrdinalIgnoreCase) { exe } : null;
                gameMode.AddScannedGames(new List<ScanHit> { hit }, allow, out lastError, out conflicts);
                if (!gameMode.ProfileStoreSaveFailed) RefreshGames();
                if (conflicts.Count > 0)
                {
                    GameProfile owner = FindLibraryProfile(conflicts[0].OwnerId);
                    return McpMap("added", false, "sameFamily", true, "reason", conflicts[0].Message, "game", owner == null ? null : McpGame(owner, null));
                }
                GameProfile added = gameMode.GetProfiles().Find(p => GameMode.SameLibraryPath(p.ExecutablePath, exe));
                if (added == null) throw new McpToolException(lastError ?? McpLibrarySaveFailure());
                return McpMap("added", true, "game", McpGame(added, null));
            });
        }

        private object McpSetGameExecutable(McpArgs args)
        {
            string id = args.Str("game_id");
            string selected = McpResolveExecutable(McpExecutableArgument(args));
            return OnUi(() =>
            {
                McpRequireGame(id);
                string error;
                switch (gameMode.SetProfileExecutable(id, selected, out error))
                {
                case ProfileExecutableChange.InvalidExecutable: throw new McpToolException(string.IsNullOrEmpty(error) ? "Not a usable game exe" : error);
                case ProfileExecutableChange.NotFound: throw new McpToolException("Unknown game id");
                case ProfileExecutableChange.Duplicate: throw new McpToolException("Another card already uses this exe; remove it first");
                case ProfileExecutableChange.SaveFailed: throw new McpToolException(McpLibrarySaveFailure());
                }
                RefreshGames();
                return McpGame(FindLibraryProfile(id), null);
            });
        }

        private object McpSetGameSetting(string id, string key, string value)
        {
            McpGameSetting setting = Array.Find(McpGameSettings, s => s.Key == key);
            if (setting == null) throw new McpToolException("Unknown key");
            if (value.EndsWith("x", StringComparison.Ordinal) && key == FrameGenerationService.MultiplierKey) value = value.Substring(0, value.Length - 1);
            string stored = setting.StoredValue(value);
            if (stored == null) throw new McpToolException("Value for " + key + " must be one of: " + string.Join(", ", setting.Choices));
            bool enabling = stored != "0" && value != "off";
            // 驱动探测较慢 不占界面线程 和卡片开关开启前的检查相同
            if (enabling && key == PolicyCatalog.KeyGameRebar)
            {
                string blocked = RebarProbe.NvidiaEnableBlockReason();
                if (blocked != null) throw new McpToolException(McpLibraryText(blocked));
            }
            if (enabling && key == FrameGenerationService.PreferenceKey && !FrameGenerationService.OsSupported)
                throw new McpToolException(McpLibraryText("lib.framegen.os"));
            if (enabling && key == PolicyCatalog.KeyGameLowLatency && !NvDrsTweaks.DriverAvailable())
                throw new McpToolException(McpLibraryText("lib.rebar.driver"));
            return OnUi(() =>
            {
                GameProfile profile = McpRequireGame(id);
                string message = null;
                string failure;
                if (key == PolicyCatalog.KeyAutoCores)
                {
                    PolicySnapshot policy = PolicyResolver.For(profile);
                    if (enabling && policy.ManualCores == null) throw new McpToolException("No CPU range saved yet; call set_game_core_range first");
                    GameProfile conflict;
                    failure = ApplyCoreConfiguration(profile, ManualCorePlan.Raw(profile), policy.ManualCores, enabling,
                        CriticalThreadRule.Raw(profile), policy.ValueOf(PolicyCatalog.KeyAutoCores), null, out conflict);
                    if (failure != null && conflict != null)
                        failure = "The CPU range conflicts with the CPUs chosen for render thread affinity: " + McpLibraryText(failure);
                    if (curPage == pageCoreScheduling) SyncCorePage();
                }
                else if (key == PolicyCatalog.KeyGameScheduling)
                {
                    bool deferred;
                    failure = ApplyCriticalThreadSwitch(profile.Id, CriticalThreadRule.Raw(profile), enabling, out deferred);
                    ReloadCriticalThreadEditor(profile.Id);
                    if (failure == null && deferred) message = "The switch is on; the selected strategy starts next session";
                }
                else
                {
                    if (key == PolicyCatalog.KeySuppressFamily && !FamilyBoundary.SupportsLolOptimization(profile.ExecutablePath))
                        throw new McpToolException("Only available for League of Legends.exe");
                    failure = ApplyGameSetting(profile.Id, key, stored, key == PolicyCatalog.KeySuppressFamily ? profile.ExecutablePath : null);
                    if (failure == "lib.family.save.failed") failure = McpLibrarySaveFailure();
                }
                RefreshGames();
                if (failure != null) throw new McpToolException(McpLibraryText(failure));
                GameProfile current = FindLibraryProfile(profile.Id);
                var result = McpMap("game_id", profile.Id, "key", key, "value", current == null ? null : setting.Current(current));
                if (message != null) result["message"] = message;
                return result;
            });
        }

        private object McpSetCoreRange(McpArgs args)
        {
            string id = args.Str("game_id");
            List<int> cpus = args.IntList("cpus");
            if (cpus.Count == 0) throw new McpToolException("Choose at least one CPU");
            bool isolation = args.Has("isolation") && args.Bool("isolation");
            bool? enabled = args.Has("enabled") ? args.Bool("enabled") : (bool?)null;
            return OnUi(() =>
            {
                GameProfile profile = McpRequireGame(id);
                ulong mask = McpCpuMask(cpus);
                string expectedPlan = ManualCorePlan.Raw(profile);
                ManualCorePlan previous = ManualCorePlan.Parse(expectedPlan);
                var plan = new ManualCorePlan(mask, isolation, ManualCorePlan.CurrentStamp(), previous != null && previous.HardAffinity);
                string enabledValue = PolicyResolver.For(profile).ValueOf(PolicyCatalog.KeyAutoCores);
                CoreRangeSwitchDraft switchDraft = null;
                if (!enabled.HasValue)
                {
                    // 和选核页一样 只改范围 开关保留原有覆盖值和继承关系
                    string expectedOverride;
                    profile.Overrides.TryGetValue(PolicyCatalog.KeyAutoCores, out expectedOverride);
                    switchDraft = new CoreRangeSwitchDraft(expectedOverride, true);
                }
                GameProfile conflict;
                string failure = ApplyCoreConfiguration(profile, expectedPlan, plan, enabled ?? enabledValue == "1",
                    CriticalThreadRule.Raw(profile), enabledValue, switchDraft, out conflict);
                if (curPage == pageCoreScheduling) SyncCorePage();
                RefreshGames();
                if (failure != null)
                    throw new McpToolException((conflict != null ? "The CPU range conflicts with the CPUs chosen for render thread affinity: " : "") + McpLibraryText(failure));
                return McpGame(FindLibraryProfile(id), null)["coreRange"];
            });
        }

        private object McpSetRenderAffinity(McpArgs args)
        {
            string id = args.Str("game_id");
            bool manual = args.Str("mode") == "manual";
            List<int> cpus = args.Has("cpus") ? args.IntList("cpus") : new List<int>();
            if (manual && cpus.Count == 0) throw new McpToolException("Manual mode needs cpus");
            if (!manual && cpus.Count > 0) throw new McpToolException("cpus is only used in manual mode");
            if (cpus.Count > CriticalThreadRule.MaximumIsolated) throw new McpToolException("Choose at most " + CriticalThreadRule.MaximumIsolated + " CPUs");
            bool avoid = args.Has("whole_core_avoidance") && args.Bool("whole_core_avoidance");
            bool? enabled = args.Has("enabled") ? args.Bool("enabled") : (bool?)null;
            return OnUi(() =>
            {
                GameProfile profile = McpRequireGame(id);
                string failure;
                CriticalThreadRule rule = RenderAffinityDialog.DraftRule(profile, manual, manual ? McpCpuMask(cpus) : 0, avoid, out failure);
                if (failure != null) throw new McpToolException(McpLibraryText(failure));
                string expectedResource;
                profile.Overrides.TryGetValue(PolicyCatalog.KeyBoost, out expectedResource);
                failure = ApplyRenderAffinityRule(profile.Id, CriticalThreadRule.Raw(profile), expectedResource, PolicyResolver.For(profile).BoostGame, rule, null);
                string message = null;
                if (failure == null && enabled.HasValue)
                {
                    bool deferred;
                    failure = ApplyCriticalThreadSwitch(profile.Id, CriticalThreadRule.Raw(FindLibraryProfile(profile.Id)), enabled.Value, out deferred);
                    if (failure == null && deferred) message = "The switch is on; the selected strategy starts next session";
                }
                ReloadCriticalThreadEditor(profile.Id);
                RefreshGames();
                if (failure != null) throw new McpToolException(McpLibraryText(failure));
                var result = (Dictionary<string, object>)McpGame(FindLibraryProfile(id), null)["renderAffinity"];
                if (message != null) result["message"] = message;
                return result;
            });
        }

        private object McpExportGamePreset(string gameId, string notes)
        {
            return OnUi(() =>
            {
                GameProfile profile = McpRequireGame(gameId);
                PortableGamePreset preset = PortableGamePreset.Export(profile, notes);
                string json = preset.ToJson();
                var stripped = new List<object>();
                foreach (PortablePresetSkippedItem item in preset.ExportStripped)
                {
                    stripped.Add(McpMap("key", item.Key, "reason", item.Reason, "message", item.Message));
                }
                return McpMap(
                    "game_id", profile.Id,
                    "schemaVersion", PortableGamePreset.CurrentSchemaVersion,
                    "preset", McpJson.Parse(json),
                    "presetJson", json,
                    "stripped", stripped);
            });
        }

        private object McpImportGamePreset(string gameId, string presetJson, bool previewOnly, bool replaceExisting)
        {
            PortableGamePreset preset;
            string error;
            if (!PortableGamePreset.ParseJson(presetJson, out preset, out error))
            {
                throw new McpToolException(error);
            }
            return OnUi(() => McpRunPresetImport(gameId, null, preset, previewOnly, replaceExisting));
        }

        private object McpApplyPresetTemplate(string gameId, string templateId, bool previewOnly, bool replaceExisting)
        {
            PortableGamePreset preset = PortableGamePreset.FromTemplate(templateId);
            if (preset == null)
            {
                throw new McpToolException("Unknown preset template: " + templateId);
            }
            return OnUi(() => McpRunPresetImport(gameId, templateId, preset, previewOnly, replaceExisting));
        }

        private Dictionary<string, object> McpRunPresetImport(string gameId, string templateId, PortableGamePreset preset, bool previewOnly, bool replaceExisting)
        {
            GameProfile profile = McpRequireGame(gameId);
            PortablePresetImportPlan plan = BuildLibraryPresetPlan(preset, profile, replaceExisting);
            bool applied = false;
            int changed = 0;
            if (!previewOnly && plan.HasChanges)
            {
                if (!gameMode.ApplyPortablePreset(profile.Id, plan, out changed))
                {
                    throw new McpToolException(McpLibrarySaveFailure());
                }
                applied = true;
                RefreshGames();
            }
            var diffList = new List<object>();
            foreach (PortablePresetDiffItem item in plan.Diff)
            {
                diffList.Add(McpMap("key", item.Key, "action", item.Action, "before", item.Before, "after", item.After, "reason", item.Reason, "message", item.Message));
            }
            var warningsList = new List<object>();
            foreach (PortablePresetSkippedItem item in plan.Warnings)
            {
                warningsList.Add(McpMap("key", item.Key, "reason", item.Reason, "message", item.Message));
            }
            var result = McpMap(
                "game_id", profile.Id,
                "schemaVersion", PortableGamePreset.CurrentSchemaVersion,
                "previewOnly", previewOnly,
                "applied", applied,
                "hasChanges", plan.HasChanges,
                "changed", changed,
                "diff", diffList,
                "warnings", warningsList);
            if (!string.IsNullOrEmpty(templateId))
            {
                result["template_id"] = templateId;
            }
            return result;
        }
    }
}
