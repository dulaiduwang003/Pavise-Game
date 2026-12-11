using System;
using System.Collections.Generic;

namespace PaviseApp
{
    internal partial class PanelForm
    {
        private IEnumerable<McpTool> McpGameDisplayTools()
        {
            yield return new McpTool("get_game_display_policy",
                "Read a game's saved display overrides and the modes of the screen showing its confirmed game window. Capabilities are unavailable when the window or unique screen cannot be identified.",
                new McpSchema().Str("game_id", "Game id from list_games."), true,
                args => McpReadGameDisplay(args.Str("game_id")));

            yield return new McpTool("set_game_display_policy",
                "Save per-game refresh rate, resolution, or HDR. The overrides apply to the game's own screen while its renderer is in the foreground. Omitted fields keep their saved values.",
                new McpSchema().Str("game_id", "Game id from list_games.")
                    .Str("refresh_hz", "Whole-number Hz, e.g. '144', or 'unchanged'.", false)
                    .Str("resolution", "Pixel dimensions, e.g. '1920x1080', or 'unchanged'.", false)
                    .Str("hdr", "on, off, or unchanged.", false, new[] { "on", "off", "unchanged" }), false,
                McpWriteGameDisplay);
        }

        private object McpWriteGameDisplay(McpArgs args)
        {
            string id = args.Str("game_id");
            string refresh = args.StrOr("refresh_hz", null);
            string resolution = args.StrOr("resolution", null);
            string hdr = args.StrOr("hdr", null);
            if (refresh == null && resolution == null && hdr == null)
                throw new McpToolException("Pass at least one of refresh_hz, resolution, or hdr");
            if ((refresh != null && GameDisplayPolicy.Canonical(GameDisplayPolicy.RefreshKey, refresh) == null)
                || (resolution != null && GameDisplayPolicy.Canonical(GameDisplayPolicy.ResolutionKey, resolution) == null))
                throw new McpToolException("Invalid display mode. Use whole-number Hz and dimensions like 1920x1080, or 'unchanged'.");

            OnUi(() =>
            {
                GameProfile profile = McpRequireGame(id);
                if (!gameMode.SetGameDisplayPolicy(profile.Id, refresh, resolution, hdr))
                    throw new McpToolException(McpLibrarySaveFailure());
                return true;
            });
            return McpReadGameDisplay(id);
        }

        private object McpReadGameDisplay(string id)
        {
            GameProfile profile = OnUi(() => McpRequireGame(id));
            GameDisplayCapabilities display = gameMode.ReadGameDisplayCapabilities(profile.Id, IntPtr.Zero);
            var modes = new List<object>();
            foreach (KeyValuePair<string, SortedSet<int>> mode in display.RatesByResolution)
                modes.Add(McpMap("resolution", mode.Key, "refreshHz", new List<int>(mode.Value)));

            return McpMap("game_id", profile.Id, "settings", McpDisplaySettings(profile),
                "capabilities", McpMap("state", display.State, "monitor", display.Monitor,
                    "currentResolution", display.CurrentResolution,
                    "currentRefreshHz", display.CurrentRefresh > 0 ? (object)display.CurrentRefresh : null,
                    "hdrSupported", display.HdrSupported, "hdrEnabled", display.HdrEnabled, "modes", modes));
        }

        private static Dictionary<string, object> McpDisplaySettings(GameProfile game)
        {
            var policy = new GameDisplayPolicy(game);
            return McpMap("refreshHz", policy.Refresh, "resolution", policy.Resolution, "hdr", policy.Hdr);
        }
    }
}
