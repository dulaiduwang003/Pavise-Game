using System.Collections.Generic;

namespace PaviseApp
{
    internal partial class PanelForm
    {
        private IEnumerable<McpTool> McpPortablePresetTools()
        {
            yield return new McpTool("export_game_preset", "Export the portable tuning overrides for a game as versioned JSON.",
                new McpSchema().Str("game_id", "Game ID from list_games."), true,
                args => OnUi(() => McpMap("schemaVersion", PortableGamePreset.SchemaVersion,
                    "presetJson", PortableGamePreset.Export(McpRequireGame(args.Str("game_id"))))));

            yield return new McpTool("import_game_preset", "Preview a portable preset for a game. Set preview_only to false to merge the compatible overrides.",
                new McpSchema().Str("game_id", "Target game ID from list_games.")
                    .Str("preset_json", "JSON returned by export_game_preset.")
                    .Bool("preview_only", "Defaults to true. Set false to save the compatible changes.", false), false,
                args => McpImportPortablePreset(args.Str("game_id"), args.Str("preset_json"), !args.Has("preview_only") || args.Bool("preview_only")));
        }

        private object McpImportPortablePreset(string id, string json, bool preview)
        {
            PortableGamePreset preset;
            string error;
            if (!PortableGamePreset.TryParse(json, out preset, out error)) throw new McpToolException(McpLibraryText(error));
            PortablePresetHardware hardware = PortablePresetHardware.Probe(preset);
            return OnUi(() =>
            {
                GameProfile profile = McpRequireGame(id);
                PortablePresetPlan plan = gameMode.PreviewPortablePreset(profile.Id, preset, hardware);
                if (plan == null) throw new McpToolException(McpLibraryText("lib.portable.changed"));
                int changed = 0;
                if (!preview && plan.ChangeCount > 0)
                {
                    if (!PreferenceEditsAllowed) throw new McpToolException(McpLibraryText("lib.portable.busy"));
                    string failure = gameMode.ApplyPortablePreset(plan, hardware, out changed);
                    if (failure != null) throw new McpToolException(McpLibraryText(failure));
                    if (changed > 0) RefreshGames();
                }
                var diff = new List<object>();
                foreach (PortablePresetChange row in plan.Rows)
                    diff.Add(McpMap("key", row.Key, "before", row.Before, "after", row.After,
                        "reason", row.Reason == null ? null : McpLibraryText(row.Reason)));
                return McpMap("schemaVersion", PortableGamePreset.SchemaVersion, "previewOnly", preview,
                    "changeCount", plan.ChangeCount, "applied", changed > 0, "diff", diff);
            });
        }
    }
}
