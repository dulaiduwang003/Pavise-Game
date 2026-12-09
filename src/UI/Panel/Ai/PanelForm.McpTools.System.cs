using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Threading;

namespace PaviseApp
{
    // 系统增强 显卡改名 手动内存清理 硬件读数 常规设置 外观 日志
    internal partial class PanelForm
    {
        private static readonly string[] McpGpuTiers = { "none", "low1", "low2", "low3", "high1", "high2", "flagship" };

        private IEnumerable<McpTool> McpSystemTools()
        {
            yield return new McpTool("get_system_enhancements",
                "List every system enhancement part (key env.enhance.*) with its requested state, whether this PC supports it, whether a change is in progress and the effective state "
                + "(e.g. ready, pending-reboot, restore-pending-reboot, failed, unsupported, not-effective). Most parts take effect after a Windows restart.",
                null, true, args => McpSystemEnhancements());

            yield return new McpTool("set_system_enhancement",
                "Request or withdraw one system enhancement part. Needs Pavise running as administrator. The change runs in the background; the result reports the part's state "
                + "after it finishes (usually pending-reboot: restart Windows to apply).",
                new McpSchema().Str("part", "Part key from get_system_enhancements, e.g. env.enhance.memoryIntegrity (or the bare name MemoryIntegrity).")
                    .Bool("enabled", "true to request the enhancement, false to restore the original setting."),
                false, args => McpSetSystemEnhancement(args.Str("part"), args.Bool("enabled")));

            yield return new McpTool("get_gpu_spoof",
                "Current GPU name spoofing state: each GPU's real, registered and visible name, the selected model tier, which tiers are available on this PC with the model names they apply, "
                + "and whether a game session, a pending change or a required restart blocks changes.",
                null, true, args => McpGpuSpoofState());

            yield return new McpTool("set_gpu_spoof",
                "Choose the GPU model name games see, or restore the real name. Tiers: low1, low2, low3, high1, high2, flagship (model names per tier in get_gpu_spoof), none restores the real name, "
                + "retry restarts the display adapters again when a previous change was not picked up. Restarts the display adapters (screen flickers); refused while a game is running.",
                new McpSchema().Str("tier", "Model tier, none or retry.", true, new[] { "none", "low1", "low2", "low3", "high1", "high2", "flagship", "retry" }),
                false, args => McpSetGpuSpoof(args.Str("tier")));

            yield return new McpTool("run_memory_cleanup",
                "Run the manual memory cleanup from the Overview memory card and return its report. Needs administrator. Without a game it merges pages and trims working sets, file cache, "
                + "registry cache, modified pages and standby lists; while a game runs only Pavise's own memory is released. Dropped caches may cause later reload hitches.",
                null, false, args => McpRunMemoryCleanup());

            yield return new McpTool("get_hardware_telemetry",
                "Read the Overview hardware panel: CPU, GPU, memory and display model data plus current CPU, GPU (busiest 3D engine), memory usage, and user-mode thermal/power/throttle sensors. Takes about one second to sample.",
                null, true, args => McpHardwareTelemetry());

            yield return new McpTool("get_general_settings",
                "General settings: autostart at sign-in, auto-hide to tray when a game starts, exit grace seconds, UI language, update-check off switch and diagnostic log writing.",
                null, true, args => McpGeneralSettings());

            yield return new McpTool("set_general_setting",
                "Change one general setting. Keys and values: autostart on/off (admin logon task, starts in the tray); auto_hide_on_game on/off (hide to tray 10 s after a game is detected); "
                + "exit_grace_seconds 0, 2, 5, 8, 15 or 30 (wait before restoring after the game disappears, default 8); language zh, en or pt-BR (the window rebuilds); "
                + "update_checks_off on/off (no automatic version checks or prompts); log_writes on/off (diagnostic log writing). Changes apply immediately.",
                new McpSchema().Str("key", "Setting key.", true, new[] { "autostart", "auto_hide_on_game", "exit_grace_seconds", "language", "update_checks_off", "log_writes" })
                    .Str("value", "New value as listed for the key."),
                false, args => McpSetGeneralSetting(args.Str("key"), args.Str("value")));

            yield return new McpTool("get_appearance",
                "Appearance settings: UI scale, light/dark theme, accent colour per mode with the palette, background image and intensity, and the core animation per mode with every available animation key.",
                null, true, args => OnUi(() => McpAppearance()));

            yield return new McpTool("set_appearance",
                "Change one appearance setting. Keys and values: ui_scale windows or 100-300 in steps of 25; theme light or dark; mode_color_smart / mode_color_competitive default or #RRGGBB; "
                + "background_image an absolute path to a .jpg/.jpeg/.png/.bmp file, or none to remove it; background_intensity off (removes the image), 1, 2 or 3; "
                + "motion_smart / motion_competitive an animation key from get_appearance. Changes apply immediately.",
                new McpSchema().Str("key", "Appearance key.", true, new[] { "ui_scale", "theme", "mode_color_smart", "mode_color_competitive", "background_image", "background_intensity", "motion_smart", "motion_competitive" })
                    .Str("value", "New value as listed for the key."),
                false, args => McpSetAppearance(args.Str("key"), args.Str("value")));

            yield return new McpTool("clear_diagnostic_log",
                "Clear Pavise's diagnostic log (both the issues and the normal pages). Does not undo any system change.",
                null, false, args => { OnUi(() => ClearDiagnosticLog()); return McpOk(); });
        }

        private object McpSystemEnhancements()
        {
            PerformanceTuning.SystemEnhancementObservation[] parts = PerformanceTuning.ReadSystemEnhancements();
            var list = new List<object>();
            using (Lang.Override(Lang.English))
            {
                foreach (SystemEnhancementPart part in PerformanceTuning.SystemEnhancementParts)
                {
                    PerformanceTuning.SystemEnhancementObservation row = parts[(int)part];
                    string key = Lang.SystemEnhancementKey(part.ToString());
                    list.Add(McpMap(
                        "key", key,
                        "part", part.ToString(),
                        "title", Lang.T(key + ".title"),
                        "description", Lang.T(key + ".description"),
                        "requested", row.Requested,
                        "supported", row.Supported,
                        "busy", row.Busy,
                        "state", row.State));
                }
            }
            return McpMap("administrator", elevated, "restartNote", Lang.T("env.enhance.reboot.note"), "parts", list);
        }

        private static SystemEnhancementPart McpEnhancementPart(string text)
        {
            string name = (text ?? "").Trim();
            if (name.StartsWith("env.enhance.", StringComparison.OrdinalIgnoreCase)) name = name.Substring("env.enhance.".Length);
            foreach (SystemEnhancementPart part in PerformanceTuning.SystemEnhancementParts)
            {
                if (string.Equals(part.ToString(), name, StringComparison.OrdinalIgnoreCase)) return part;
            }
            throw new McpToolException("Unknown system enhancement part; see get_system_enhancements");
        }

        private object McpSetSystemEnhancement(string text, bool on)
        {
            SystemEnhancementPart part = McpEnhancementPart(text);
            if (!elevated) throw new McpToolException("Requires Pavise to run as administrator");
            PerformanceTuning.SystemEnhancementObservation[] before = PerformanceTuning.ReadSystemEnhancements();
            PerformanceTuning.SystemEnhancementObservation current = before[(int)part];
            if (!current.Supported) throw new McpToolException("Not supported on this PC");
            bool cpu = part == SystemEnhancementPart.CpuBasic || part == SystemEnhancementPart.CpuExpanded;
            if (current.Busy || (cpu && (before[(int)SystemEnhancementPart.CpuBasic].Busy || before[(int)SystemEnhancementPart.CpuExpanded].Busy)))
                throw new McpToolException("A change to this part is still running; try again later");
            bool succeeded = false;
            using (var done = new ManualResetEvent(false))
            {
                bool submitted = OnUi(() => SubmitSystemEnhancement(part, on, delegate(bool ok, PerformanceTuning.SystemEnhancementObservation[] observed)
                {
                    succeeded = ok;
                    try { done.Set(); } catch (ObjectDisposedException) { }
                }));
                if (!submitted) throw new McpToolException("Pavise is busy changing system settings; try again later");
                if (!done.WaitOne(120000)) return McpMap("part", Lang.SystemEnhancementKey(part.ToString()), "requested", on, "state", "working", "message", "Still running in the background");
            }
            PerformanceTuning.SystemEnhancementObservation after = PerformanceTuning.ReadSystemEnhancement(part);
            if (!succeeded && after.Requested != on)
                throw new McpToolException("The change failed; state=" + after.State);
            return McpMap("part", Lang.SystemEnhancementKey(part.ToString()), "requested", after.Requested, "state", after.State, "succeeded", succeeded);
        }

        private object McpGpuSpoofState()
        {
            GpuSpoofSnapshot snapshot = GpuSpoof.Read(true);
            bool gameBlocked = OnUi(() => gameMode.IsAnyGamePreparingOrRunning()) || GpuSpoof.GameRunning();
            string status;
            Color color;
            GpuSpoofCard.StateOf(snapshot, GpuSpoofCard.ChangeBusy, gameBlocked, GpuSpoofCard.SystemRestartRequired, out status, out color);
            var devices = new List<object>();
            foreach (GpuSpoofDevice device in snapshot.Devices)
            {
                devices.Add(McpMap("realName", device.RealName, "registeredName", device.CurrentName, "visibleName", device.VisibleName,
                    "vendor", device.Amd ? "amd" : "nvidia", "target", device.Target, "spoofed", device.Spoofed));
            }
            var tiers = new List<object>();
            for (int index = 1; index < McpGpuTiers.Length; index++)
            {
                var names = new List<string>();
                foreach (GpuSpoofDevice device in snapshot.Devices)
                {
                    if (!GpuSpoof.CanUseTier(device, snapshot.Mobile, (GpuSpoofTier)index)) continue;
                    string name = GpuSpoof.TargetName(device.Amd, snapshot.Mobile, (GpuSpoofTier)index);
                    if (!names.Contains(name)) names.Add(name);
                }
                tiers.Add(McpMap("tier", McpGpuTiers[index], "available", GpuSpoofCard.TierSelectable(snapshot, index), "names", names));
            }
            return McpMap(
                "error", snapshot.Error.Length == 0 ? null : snapshot.Error,
                "selectedTier", snapshot.SelectedTier.HasValue ? McpGpuTiers[(int)snapshot.SelectedTier.Value] : "mixed",
                "spoofed", snapshot.On,
                "canRestore", snapshot.CanRestore,
                "readbackMatches", snapshot.ReadbackMatches,
                "needsAdapterRestart", GpuSpoofCard.NeedsAdapterRestart(snapshot),
                "gameRunning", gameBlocked,
                "changeRunning", GpuSpoofCard.ChangeBusy,
                "systemRestartRequired", GpuSpoofCard.SystemRestartRequired,
                "status", status,
                "devices", devices,
                "tiers", tiers);
        }

        private object McpSetGpuSpoof(string text)
        {
            string value = (text ?? "").Trim().ToLowerInvariant();
            int index = Array.IndexOf(McpGpuTiers, value);
            if (index < 0 && value != "retry") throw new McpToolException("Invalid tier");
            GpuSpoofTier? tier = index < 0 ? (GpuSpoofTier?)null : (GpuSpoofTier)index;
            Func<bool> sessionBlocked = gameMode.IsAnyGamePreparingOrRunning;
            GpuSpoofSnapshot before = GpuSpoof.Read();
            if (before.Error.Length > 0) throw new McpToolException("Reading the GPU names failed: " + before.Error);
            if (sessionBlocked() || GpuSpoof.GameRunning()) throw new McpToolException("Locked while a game is running");
            if (GpuSpoofCard.SystemRestartRequired) throw new McpToolException("Restart Windows first; a previous change needs a reboot");
            if (!before.Available && !before.CanRestore) throw new McpToolException("No GPU on this PC can be renamed");
            if (!tier.HasValue)
            {
                if (!GpuSpoofCard.NeedsAdapterRestart(before)) throw new McpToolException("Nothing to retry; the current names are already applied");
            }
            else if (!GpuSpoofCard.TierChangeNeeded(before, tier.Value))
            {
                if (tier.Value != GpuSpoofTier.None && !GpuSpoofCard.TierSelectable(before, index)) throw new McpToolException("This tier is not available on this PC");
                return McpMap("changed", false, "selectedTier", before.SelectedTier.HasValue ? McpGpuTiers[(int)before.SelectedTier.Value] : "mixed", "message", "Already applied");
            }
            if (!GpuSpoofCard.TryBeginChange()) throw new McpToolException("Another GPU name change is running");
            GpuSpoofCard.ChangeOutcome outcome = null;
            try
            {
                outcome = GpuSpoofCard.RunChange(tier, sessionBlocked, () => !IsDisposed);
            }
            finally
            {
                GpuSpoofSnapshot settled = outcome == null ? null : outcome.Snapshot;
                try { OnUi(() => GpuSpoofCard.EndChange(settled)); }
                catch (McpToolException) { }
            }
            GpuSpoofSnapshot final = outcome.Snapshot ?? new GpuSpoofSnapshot();
            var devices = new List<object>();
            foreach (GpuSpoofDevice device in final.Devices)
                devices.Add(McpMap("realName", device.RealName, "visibleName", device.VisibleName, "spoofed", device.Spoofed));
            return McpMap(
                "changed", outcome.Restarted,
                "error", outcome.Error.Length == 0 ? null : outcome.Error,
                "rebootRequired", outcome.RebootRequired,
                "readbackConfirmed", final.ReadbackMatches == true && final.Error.Length == 0,
                "selectedTier", final.SelectedTier.HasValue ? McpGpuTiers[(int)final.SelectedTier.Value] : "mixed",
                "message", GpuSpoofCard.ResultText(before, outcome.Written, tier, outcome.Restarted, outcome.RebootRequired, outcome.Error, outcome.Snapshot),
                "devices", devices);
        }

        private object McpRunMemoryCleanup()
        {
            if (!elevated) throw new McpToolException("Requires Pavise to run as administrator");
            ManualMemoryReport report = null;
            bool finished = false;
            using (var done = new ManualResetEvent(false))
            {
                OnUi(() =>
                {
                    if (Volatile.Read(ref manualMemoryPending) != 0) throw new McpToolException("A memory cleanup is already running");
                    if (!BeginManualMemoryCleanup(delegate(ManualMemoryReport result)
                    {
                        report = result;
                        finished = true;
                        try { done.Set(); } catch (ObjectDisposedException) { }
                    })) throw new McpToolException("The cleanup could not start");
                });
                if (!done.WaitOne(180000)) throw new McpToolException("The cleanup is still running; check the Overview memory card later");
            }
            if (!finished || report == null) throw new McpToolException("The cleanup failed");
            var steps = new List<object>();
            foreach (ManualMemoryStepResult step in report.Steps)
                steps.Add(McpMap("step", step.Step.ToString(), "state", step.State.ToString(), "nativeStatus", step.NativeStatus, "elapsedMs", step.ElapsedMilliseconds));
            return McpMap(
                "completed", report.Completed,
                "gameProtected", report.GameProtected || report.EscalatedToGameProtection,
                "cancelled", report.Cancelled,
                "succeededSteps", report.SucceededCount,
                "expectedSteps", report.ExpectedSteps,
                "elapsedMs", report.ElapsedMilliseconds,
                "availableChangeBytes", report.AvailableChangeBytes,
                "before", McpMemorySnapshot(report.Before),
                "after", McpMemorySnapshot(report.After),
                "steps", steps);
        }

        private static object McpMemorySnapshot(ManualMemorySnapshot snapshot)
        {
            if (snapshot == null || !snapshot.IsValid) return null;
            return McpMap("totalBytes", snapshot.TotalBytes, "availableBytes", snapshot.AvailableBytes, "standbyBytes", snapshot.StandbyBytes,
                "committedBytes", snapshot.CommittedBytes, "commitLimitBytes", snapshot.CommitLimitBytes);
        }

        // 用独立的读取器 不打扰概览页自己的采样节奏
        private object McpHardwareTelemetry()
        {
            string display = OnUi(() => System.Windows.Forms.Screen.FromControl(this).DeviceName);
            OverviewHardwareInfo hardware;
            OverviewResourceSnapshot resources;
            using (var reader = new OverviewTelemetryReader())
            {
                hardware = reader.ReadHardware(display) ?? new OverviewHardwareInfo();
                reader.Sample();
                Thread.Sleep(1000);
                resources = reader.Sample() ?? new OverviewResourceSnapshot();
            }
            ThermalPowerSnapshot thermal = resources.Thermal;
            string[] throttleReasons = thermal == null || string.IsNullOrEmpty(thermal.GpuThrottleReasons)
                ? new string[0]
                : thermal.GpuThrottleReasons.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
            return McpMap(
                "cpu", McpMap(
                    "name", hardware.CpuName,
                    "physicalCores", hardware.PhysicalCores,
                    "logicalProcessors", hardware.LogicalProcessors,
                    "packagePowerWatts", McpTelemetryRound(thermal == null ? null : thermal.CpuPackagePowerWatts),
                    "temperatureCelsius", McpTelemetryRound(thermal == null ? null : thermal.CpuTemperatureCelsius)),
                "gpu", McpMap(
                    "name", hardware.GpuName,
                    "memoryBytes", hardware.GpuMemoryBytes,
                    "temperatureCelsius", McpTelemetryRound(thermal == null ? null : thermal.GpuTemperatureCelsius),
                    "boardPowerWatts", McpTelemetryRound(thermal == null ? null : thermal.GpuBoardPowerWatts),
                    "throttled", thermal != null && thermal.GpuThrottled,
                    "thermalThrottled", thermal != null && thermal.GpuThermalThrottled,
                    "throttleReasons", throttleReasons),
                "memory", McpMap("installedBytes", hardware.InstalledMemoryBytes, "type", hardware.MemoryType, "speedMts", hardware.MemorySpeedMts),
                "display", McpMap("width", hardware.DisplayWidth, "height", hardware.DisplayHeight, "refreshHz", hardware.DisplayRefreshRate),
                "usage", McpMap(
                    "cpuPercent", McpTelemetryRound(OverviewPercent(resources.CpuPercent)),
                    "gpuPercent", McpTelemetryRound(OverviewPercent(resources.GpuPercent)),
                    "gpuStatus", string.IsNullOrEmpty(resources.GpuUsageStatus) ? null : resources.GpuUsageStatus,
                    "memoryUsedBytes", resources.UsedMemoryBytes,
                    "memoryTotalBytes", resources.TotalMemoryBytes));
        }

        private static object McpTelemetryRound(double? value)
        {
            return value.HasValue ? (object)Math.Round(value.Value, 1) : null;
        }

        private object McpGeneralSettings()
        {
            bool? autostart = null;
            if (TaskHelper.StartupTaskStateKnown) autostart = TaskHelper.IsStartupTaskEnabledCached();
            else
            {
                try { autostart = TaskHelper.IsStartupTaskEnabled(); }
                catch { }
            }
            return OnUi(() => McpMap(
                "autostart", autostart,
                "autoHideOnGame", Settings.Load("AutoHideOnGame", true),
                "exitGraceSeconds", gameMode.ExitGraceSeconds,
                "exitGraceChoices", ExitGraceChoices,
                "language", Lang.CodeOf(Lang.Cur),
                "updateChecksOff", UpdateChecker.Disabled,
                "logWrites", Settings.Load("LogWritesEnabled", true)));
        }

        private object McpSetGeneralSetting(string key, string value)
        {
            switch (key)
            {
                case "autostart":
                    return McpSetAutostart(McpSwitchValue(value));
                case "auto_hide_on_game":
                {
                    bool on = McpSwitchValue(value);
                    return OnUi(() =>
                    {
                        if (!ApplyAutoHideOnGame(on)) throw new McpToolException("Saving the setting failed");
                        return McpMap("autoHideOnGame", Settings.Load("AutoHideOnGame", true));
                    });
                }
                case "exit_grace_seconds":
                {
                    int seconds;
                    if (!int.TryParse((value ?? "").Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out seconds) || Array.IndexOf(ExitGraceChoices, seconds) < 0)
                        throw new McpToolException("Invalid value; use 0, 2, 5, 8, 15 or 30");
                    return OnUi(() =>
                    {
                        if (!ApplyExitGraceSeconds(seconds)) throw new McpToolException("Saving the setting failed");
                        return McpMap("exitGraceSeconds", gameMode.ExitGraceSeconds);
                    });
                }
                case "language":
                {
                    string code = (value ?? "").Trim();
                    int language = -1;
                    foreach (string known in new[] { "zh", "en", "pt-BR" })
                        if (string.Equals(known, code, StringComparison.OrdinalIgnoreCase)) language = Lang.IndexOf(known);
                    if (language < 0 || !Lang.IsRegistered(language)) throw new McpToolException("Invalid value; use zh, en or pt-BR");
                    return OnUi(() =>
                    {
                        if (!ApplyLanguage(language)) throw new McpToolException("Saving the setting failed");
                        return McpMap("language", Lang.CodeOf(Lang.Cur));
                    });
                }
                case "update_checks_off":
                {
                    bool off = McpSwitchValue(value);
                    return OnUi(() =>
                    {
                        if (!ApplyUpdateChecksOff(off)) throw new McpToolException("Saving the setting failed");
                        return McpMap("updateChecksOff", UpdateChecker.Disabled);
                    });
                }
                case "log_writes":
                {
                    bool on = McpSwitchValue(value);
                    return OnUi(() =>
                    {
                        if (!ApplyLogWrites(on)) throw new McpToolException("Saving the setting failed");
                        return McpMap("logWrites", Settings.Load("LogWritesEnabled", true));
                    });
                }
                default:
                    throw new McpToolException("Unknown setting key");
            }
        }

        private object McpSetAutostart(bool on)
        {
            bool? state = null;
            string failure = null;
            using (var done = new ManualResetEvent(false))
            {
                bool started = OnUi(() => BeginStartupTaskChange(on, delegate(bool? result, string error)
                {
                    state = result;
                    failure = error;
                    try { done.Set(); } catch (ObjectDisposedException) { }
                }));
                if (!started) throw new McpToolException("The startup task is already being changed");
                if (!done.WaitOne(60000)) throw new McpToolException("Changing the startup task did not finish within 60 seconds");
            }
            if (failure != null) throw new McpToolException("Changing the startup task failed" + (failure.Length == 0 ? "" : ": " + failure));
            return McpMap("autostart", state);
        }

        private Dictionary<string, object> McpAppearance()
        {
            var palette = new List<string>();
            foreach (Color color in AccentPalette) palette.Add("#" + Col.ToHex(color));
            var motions = new List<object>();
            for (int i = 0; i < CoreMotionCatalog.Count; i++)
            {
                int id = CoreMotionCatalog.DisplayId(i);
                using (Lang.Override(Lang.English))
                    motions.Add(McpMap("key", CoreMotionCatalog.Key(id), "name", CoreMotionCatalog.Name(id), "description", CoreMotionCatalog.Description(id)));
            }
            return McpMap(
                "uiScale", Dpi.ScalePreferencePercent == 0 ? "windows" : Dpi.ScalePreferencePercent.ToString(CultureInfo.InvariantCulture),
                "theme", Theme.LightMode ? "light" : "dark",
                "modeColorSmart", McpModeColor(PerformancePreset.Standard),
                "modeColorCompetitive", McpModeColor(PerformancePreset.Competitive),
                "palette", palette,
                "backgroundImage", Backdrop.Active,
                "backgroundIntensity", Backdrop.Active ? (Backdrop.Dim + 1).ToString(CultureInfo.InvariantCulture) : "off",
                "motionSmart", CoreMotionCatalog.Key(CoreMotionPreferences.Get(PerformancePreset.Standard)),
                "motionCompetitive", CoreMotionCatalog.Key(CoreMotionPreferences.Get(PerformancePreset.Competitive)),
                "motions", motions);
        }

        private static string McpModeColor(PerformancePreset mode)
        {
            return Theme.HasModeColorOverride(mode) ? "#" + Col.ToHex(Theme.ModeColor(mode)) : "default";
        }

        private object McpSetAppearance(string key, string value)
        {
            string text = (value ?? "").Trim();
            switch (key)
            {
                case "ui_scale":
                {
                    int percent;
                    if (string.Equals(text, "windows", StringComparison.OrdinalIgnoreCase)) percent = 0;
                    else if (!int.TryParse(text.TrimEnd('%'), NumberStyles.None, CultureInfo.InvariantCulture, out percent) || percent == 0 || !Dpi.IsScalePreferencePercent(percent))
                        throw new McpToolException("Invalid value; use windows or 100-300 in steps of 25");
                    OnUi(() => { if (!ApplyUiScale(percent)) throw new McpToolException("Saving the setting failed"); });
                    break;
                }
                case "theme":
                {
                    string theme = text.ToLowerInvariant();
                    if (theme != "light" && theme != "dark") throw new McpToolException("Invalid value; use light or dark");
                    OnUi(() => OnThemeToggled(theme == "light"));
                    break;
                }
                case "mode_color_smart":
                case "mode_color_competitive":
                {
                    PerformancePreset mode = key == "mode_color_smart" ? PerformancePreset.Standard : PerformancePreset.Competitive;
                    Color color = Color.Empty;
                    if (!string.Equals(text, "default", StringComparison.OrdinalIgnoreCase) && !Col.TryHex(text.TrimStart('#'), out color))
                        throw new McpToolException("Invalid value; use default or #RRGGBB");
                    OnUi(() => OnModeColorPick(mode, color));
                    break;
                }
                case "background_image":
                {
                    if (string.Equals(text, "none", StringComparison.OrdinalIgnoreCase))
                    {
                        OnUi(() => OnBackdropReset());
                        break;
                    }
                    string extension = Path.GetExtension(text).ToLowerInvariant();
                    if (!Path.IsPathRooted(text) || Array.IndexOf(new[] { ".jpg", ".jpeg", ".png", ".bmp" }, extension) < 0)
                        throw new McpToolException("Invalid value; use an absolute .jpg, .jpeg, .png or .bmp path, or none");
                    if (!File.Exists(text)) throw new McpToolException("File not found");
                    OnUi(() => { if (!ApplyBackdropImage(text)) throw new McpToolException("The image could not be loaded"); });
                    break;
                }
                case "background_intensity":
                {
                    int index = Array.IndexOf(new[] { "off", "1", "2", "3" }, text.ToLowerInvariant());
                    if (index < 0) throw new McpToolException("Invalid value; use off, 1, 2 or 3");
                    OnUi(() =>
                    {
                        if (index > 0 && !Backdrop.Active) throw new McpToolException("Set a background image first");
                        OnBackdropDim(index);
                    });
                    break;
                }
                case "motion_smart":
                case "motion_competitive":
                {
                    PerformancePreset mode = key == "motion_smart" ? PerformancePreset.Standard : PerformancePreset.Competitive;
                    int id = -1;
                    for (int i = 0; i < CoreMotionCatalog.Count; i++)
                        if (string.Equals(CoreMotionCatalog.Key(CoreMotionCatalog.DisplayId(i)), text, StringComparison.OrdinalIgnoreCase)) id = CoreMotionCatalog.DisplayId(i);
                    if (id < 0) throw new McpToolException("Unknown animation key; see get_appearance");
                    OnUi(() => { if (!ApplyCoreMotion(mode, id)) throw new McpToolException("Saving the setting failed"); });
                    break;
                }
                default:
                    throw new McpToolException("Unknown appearance key");
            }
            return OnUi(() => McpAppearance());
        }
    }
}
