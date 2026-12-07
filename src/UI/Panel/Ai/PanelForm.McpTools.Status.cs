using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace PaviseApp
{
    // 状态 调优上下文 日志 守护开关和智能竞技模式
    internal partial class PanelForm
    {
        private IEnumerable<McpTool> McpStatusTools()
        {
            yield return new McpTool("get_status",
                "Current Pavise state: version, guard switch, Smart/Competitive mode, background governance, active or armed game and status texts.",
                null, true, args => OnUi(() => McpStatus()));

            yield return new McpTool("get_tuning_context",
                "The same context Pavise's AI tuning prompt uses: this PC's hardware, every feature with its key, purpose, how to operate it and the current value, plus per-game settings. Read this before changing settings.",
                null, true, args => McpTuningContext());

            yield return new McpTool("read_log",
                "Read the most recent lines of Pavise's diagnostic log. Optionally keep only lines containing a text.",
                new McpSchema().Int("lines", "How many recent lines to return (default 200, max 2000).", false, 1, 2000)
                    .Str("contains", "Only return lines containing this text (case-insensitive).", false),
                true, args => McpReadLog(args.IntOr("lines", 200), args.StrOr("contains", null)));

            yield return new McpTool("set_guard",
                "Turn the Pavise guard (automatic game optimization) on or off. Same as the guard switch on the Overview page.",
                new McpSchema().Bool("enabled", "true to turn the guard on."), false,
                args => { bool on = args.Bool("enabled"); OnUi(() => ApplyGuardSwitch(on)); return McpOk(); });

            yield return new McpTool("set_scene_mode",
                "Switch between Smart and Competitive mode. Pavise refuses the switch while a game session is running.",
                new McpSchema().Str("mode", "smart or competitive.", true, new[] { "smart", "competitive" }), false,
                args =>
                {
                    PerformancePreset preset = args.Str("mode") == "competitive" ? PerformancePreset.Competitive : PerformancePreset.Standard;
                    return OnUi(() =>
                    {
                        if (!gameMode.TrySetPreset(preset))
                            throw new McpToolException(gameMode.ModeSwitchLocked ? "Mode cannot be switched while a game session is running" : "Saving the mode failed");
                        UpdateModePresentation(true);
                        SyncAllToggles();
                        return McpOk();
                    });
                });
        }

        private Dictionary<string, object> McpStatus()
        {
            string activeName, armedName;
            gameMode.GetOverviewGameNames(out activeName, out armedName);
            return McpMap(
                "version", App.Version,
                "guardEnabled", gameMode.Enabled,
                "mode", gameMode.Preset == PerformancePreset.Competitive ? "competitive" : "smart",
                "modeSwitchLocked", gameMode.ModeSwitchLocked,
                "backgroundGovernance", gameMode.SuppressBackground,
                "activeGame", activeName,
                "armedGame", armedName,
                "status", gameMode.StatusText,
                "automation", gameMode.AutomationStatus,
                "boost", gameMode.BoostStatusText,
                "mcpEndpoint", McpServer.Endpoint(McpSettings.Port));
        }

        private string McpTuningContext()
        {
            string display = OnUi(() => System.Windows.Forms.Screen.FromControl(this).DeviceName);
            GameMode mode = gameMode;
            string hardware = AiTuningHardwareReport.Read(display);
            string features;
            using (Lang.Override(Lang.Effective)) features = AiTuningFeatureCatalog.Describe(mode);
            return "# How Pavise works\r\n" + McpInstructions.Replace("\n", "\r\n") + "\r\n\r\n# Hardware\r\n" + hardware + "\r\n\r\n# Features and current settings\r\n" + features;
        }

        private static string McpReadLog(int lines, string contains)
        {
            string path = Logger.LogPath;
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return "";
            var kept = new LinkedList<string>();
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var reader = new StreamReader(stream, Encoding.UTF8))
            {
                string line;
                while ((line = reader.ReadLine()) != null)
                {
                    if (contains != null && line.IndexOf(contains, StringComparison.OrdinalIgnoreCase) < 0) continue;
                    kept.AddLast(line);
                    if (kept.Count > lines) kept.RemoveFirst();
                }
            }
            return string.Join("\r\n", kept);
        }

        // 概览页守护开关和 MCP 共用
        internal void ApplyGuardSwitch(bool on)
        {
            gameMode.Enabled = on;
            Settings.Save("GameModeOn", on);
            if (swGame != null && !swGame.IsDisposed) swGame.SetSilently(on);
            UpdateModePresentation(true);
            RefreshOverviewAttention();
        }
    }
}
