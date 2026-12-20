using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace PaviseApp
{
    internal partial class PanelForm
    {
        private IEnumerable<McpTool> McpConfigurationPresetTools()
        {
            yield return new McpTool("list_configuration_presets",
                "List the contents of the Recommended and Extreme one-click configuration presets, including targets and restart requirements.",
                null, true, args => McpConfigurationPresetList());

            yield return new McpTool("preview_configuration_preset",
                "Preview the current and target values for a preset. Reports unavailable settings, their reasons and restart requirements. Show the preview to the user before applying it.",
                McpConfigurationPresetSchema(), true,
                args => OnUi(() => McpPreviewConfigurationPreset(McpConfigurationPresetKind(args.Str("preset")))));

            yield return new McpTool("apply_configuration_preset",
                "Apply a preview after the user has approved it. Each setting is handled in order and reported as applied, unchanged, skipped or failed. Both presets can turn off Windows security protections.",
                McpConfigurationPresetSchema().Str("preview_token", "Token returned by preview_configuration_preset.")
                    .Bool("confirmed", "Set true only after the user approves the changes shown in the preview."), false,
                args => McpApplyConfigurationPreset(args));

            yield return new McpTool("undo_configuration_preset",
                "Undo the changes made by the latest one-click configuration action. Reports each restored item and preserves later manual edits.",
                null, false, args => McpRunConfigurationPreset("undo", done => ConfigurationPresets.Undo(done)));
        }

        private static McpSchema McpConfigurationPresetSchema()
        {
            var ids = new List<string>();
            foreach (ConfigurationPresetKind preset in ConfigurationPresetCatalog.Presets) ids.Add(McpConfigurationPresetId(preset));
            return new McpSchema().Str("preset", "Preset ID from list_configuration_presets.", true, ids.ToArray());
        }

        private static string McpConfigurationPresetId(ConfigurationPresetKind preset) { return preset.ToString().ToLowerInvariant(); }

        private static ConfigurationPresetKind McpConfigurationPresetKind(string id)
        {
            foreach (ConfigurationPresetKind preset in ConfigurationPresetCatalog.Presets)
                if (McpConfigurationPresetId(preset) == id) return preset;
            throw new McpToolException("Unknown configuration preset; see list_configuration_presets");
        }

        private static object McpConfigurationPresetList()
        {
            var presets = new List<object>();
            foreach (ConfigurationPresetKind preset in ConfigurationPresetCatalog.Presets)
            {
                var items = new List<object>();
                foreach (ConfigurationPresetEntry entry in ConfigurationPresetCatalog.Shown(preset))
                    items.Add(McpMap("key", entry.Key, "title", entry.Title, "targetValue", entry.Value(preset),
                        "restartRequired", entry.RestartRequired, "restartScope", McpConfigurationRestartScope(entry)));
                presets.Add(McpMap("id", McpConfigurationPresetId(preset), "title", ConfigurationPresetCatalog.Name(preset), "items", items));
            }
            return McpMap("presets", presets);
        }

        private object McpPreviewConfigurationPreset(ConfigurationPresetKind preset)
        {
            ConfigurationPresetPreview preview = ConfigurationPresets.Preview(preset);
            return McpMap("preset", McpConfigurationPresetId(preset), "previewToken", McpConfigurationPresetToken(preview),
                "items", McpConfigurationPresetItems(preview.Items), "canUndo", ConfigurationPresets.CanUndo);
        }

        private object McpApplyConfigurationPreset(McpArgs args)
        {
            if (!args.Bool("confirmed")) throw new McpToolException("User confirmation is required before applying a configuration preset");
            ConfigurationPresetKind preset = McpConfigurationPresetKind(args.Str("preset"));
            string token = args.Str("preview_token");
            return McpRunConfigurationPreset("apply", done =>
            {
                ConfigurationPresetPreview preview = ConfigurationPresets.Preview(preset);
                if (!string.Equals(token, McpConfigurationPresetToken(preview), StringComparison.Ordinal))
                    throw new McpToolException("The configuration preview changed; preview it again and confirm the updated changes");
                return ConfigurationPresets.Apply(preview, done);
            });
        }

        // 等实际应用结果 界面线程继续处理现有异步开关
        private object McpRunConfigurationPreset(string action, Func<Action<ConfigurationPresetResult>, bool> start)
        {
            var completion = new TaskCompletionSource<Dictionary<string, object>>();
            int generation = mcpInvokingGeneration ?? Volatile.Read(ref mcpGeneration);
            bool submitted = OnUi(() =>
            {
                if (!ConfigurationPresetActionsAllowed) throw new McpToolException("Pavise is busy restoring or resetting; try again later");
                if (ConfigurationPresets.IsBusy) throw new McpToolException("A configuration preset is already running");
                if (action == "undo" && !ConfigurationPresets.CanUndo) throw new McpToolException("No configuration preset changes to undo");
                bool started = start(result =>
                {
                    completion.SetResult(McpMap("action", action, "preset", McpConfigurationPresetId(result.Preset), "items", McpConfigurationPresetItems(result.Items),
                        "canUndo", ConfigurationPresets.CanUndo));
                    RefreshConfigurationPresetSettings(result);
                });
                if (started) SyncConfigurationPresetCard();
                return started;
            });
            if (!submitted) throw new McpToolException("The configuration preset could not start");
            while (!completion.Task.Wait(1000))
                if (IsDisposed || generation != Volatile.Read(ref mcpGeneration)) throw new McpToolException("MCP server is stopping");
            return completion.Task.Result;
        }

        // 预览签名只取改动相关字段 语言切换不会让确认失效
        private static string McpConfigurationPresetToken(ConfigurationPresetPreview preview)
        {
            var values = new List<object>();
            foreach (ConfigurationPresetItem item in preview.Items)
                values.Add(new object[] { item.Entry.Key, item.GameId, item.CurrentValue, item.TargetValue, item.Status, item.Revision });
            string content = McpJson.Write(new object[] { McpConfigurationPresetId(preview.Preset), values });
            using (SHA256 hash = SHA256.Create())
                return Convert.ToBase64String(hash.ComputeHash(Encoding.UTF8.GetBytes(content)));
        }

        private static List<object> McpConfigurationPresetItems(IEnumerable<ConfigurationPresetItem> entries)
        {
            var items = new List<object>();
            foreach (ConfigurationPresetItem item in entries)
            {
                var row = McpMap("key", item.Entry.Key, "title", item.Entry.Title, "currentValue", item.CurrentValue,
                    "targetValue", item.TargetValue, "restartRequired", item.Entry.RestartRequired, "restartScope", McpConfigurationRestartScope(item.Entry),
                    "status", item.Status.ToString().ToLowerInvariant(), "reason", item.Detail);
                if (item.GameId != null)
                {
                    row["game_id"] = item.GameId;
                    row["gameName"] = item.GameName;
                }
                items.Add(row);
            }
            return items;
        }

        private static string McpConfigurationRestartScope(ConfigurationPresetEntry entry)
        {
            if (entry.RestartScope == PerformanceRestartScope.SystemRestart) return "windows";
            return entry.RestartRequired ? "game" : "none";
        }
    }
}
