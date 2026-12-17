using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;

namespace PaviseApp
{
    // 核对功能目录 MCP 工具和对照表 新功能漏接 工具改名或对照表过期都会失败
    internal static class McpCoverageChecks
    {
        private static int checks;
        private static void Check(bool ok, string why) { checks++; if (!ok) throw new InvalidOperationException(why); }

        private static List<McpTool> RegisteredTools()
        {
            // 工具注册只构造说明和参数结构 不需要真实窗口
            var form = (PanelForm)FormatterServices.GetUninitializedObject(typeof(PanelForm));
            MethodInfo method = typeof(PanelForm).GetMethod("McpTools", BindingFlags.Instance | BindingFlags.NonPublic);
            Check(method != null, "PanelForm.McpTools is missing");
            return ((IEnumerable<McpTool>)method.Invoke(form, null)).ToList();
        }

        private static readonly int[] PromptLanguages = { Lang.Chinese, Lang.TraditionalChinese, Lang.English, Lang.Portuguese };

        // 复制给 AI 的内容 带地址 密钥 目标和第一步要调用的工具 网页版走完整提示词
        private static void ClientPrompts()
        {
            const string endpoint = "http://127.0.0.1:47863/mcp", token = "fixture-token-0123456789abcdef0123";
            foreach (int language in PromptLanguages)
                using (Lang.Override(language))
                {
                    string text = McpClientPrompt.Build(McpClient.Agent, endpoint, token, "CS2 steady FPS");
                    Check(text.Contains(endpoint) && text.Contains("Authorization: Bearer " + token) && text.Contains("CS2 steady FPS")
                        && text.Contains("get_tuning_context") && text.Contains("get_status") && text.Contains("claude mcp add --transport http pavise "),
                        "copied text lacks connection, goal or first steps: " + language);
                    string policy = McpClientPrompt.ActionPolicy;
                    Check(text.Contains(policy) && text.Contains(McpClientPrompt.ReadFirst), "missing shared MCP guidance: " + language);
                    Check(policy.Contains(Lang.Text("我会获取 Pavise 当前状态", "I'll check Pavise's current status."))
                        || language == Lang.Portuguese && policy.Contains("Vou consultar o estado"), "missing user-facing status example: " + language);
                    if (language == Lang.Portuguese)
                        Check(policy.Contains("apenas leia") && policy.Contains("sem perguntar de novo") && policy.Contains("autorização específica")
                            && text.Contains("Releia os ajustes") && text.Contains("valor atual"), "Portuguese action guidance missing");
                    else if (language != Lang.English)
                        Check(policy.Contains(Lang.Text("只读", "")) && policy.Contains(Lang.Text("不重复请示", ""))
                            && policy.Contains(Lang.Text("专项授权", "")) && text.Contains(Lang.Text("读回", "")), "Chinese action guidance missing");
                    Check(!text.Contains("都能回滚") && !text.Contains("Every Pavise change") && !text.Contains("Toda alteração do Pavise")
                        && !text.Contains("only after I agree") && !text.Contains("我同意后再改"), "stale blanket instructions: " + language);
                    string basic = McpClientPrompt.Build(McpClient.Agent, endpoint, token, " ");
                    Check(basic.Contains("1%") && !basic.Contains(": " + Environment.NewLine) && !text.Contains("1%"),
                        "default goal missing or leaked into an explicit task: " + language);
                    if (language == Lang.Portuguese)
                        Check(basic.Contains("após minha aprovação") && basic.Contains("Comece com get_tuning_context"), "Portuguese goal fell back to English");
                    string longGoal = new string('x', 400);
                    string full = McpClientPrompt.Build(McpClient.Agent, endpoint, new string('t', 43), longGoal + "\0");
                    Check(full.Contains(longGoal) && !full.Contains("\0") && full.Contains(policy) && full.Length < 1800,
                        "maximum length goal loses instructions or is too long: " + language + " " + full.Length);
                    foreach (string shown in new[] { text, McpClientPrompt.Kinds, McpClientPrompt.PasteHint(McpClient.Agent), McpClientPrompt.PasteHint(McpClient.Web), McpClientPrompt.Label(McpClient.Web) })
                    {
                        Check(shown.Length > 0, "client text missing");
                        if (language != Lang.Chinese && language != Lang.TraditionalChinese) Check(!shown.Any(c => c >= '一' && c <= '鿿'), "client text is not translated: " + shown);
                    }
                }
            bool web = false;
            try { McpClientPrompt.Build(McpClient.Web, endpoint, token, ""); } catch (ArgumentException) { web = true; }
            Check(web && !McpClientPrompt.UsesMcp(McpClient.Web) && McpClientPrompt.UsesMcp(McpClient.Agent), "web AI must use the full prompt");
            Check(McpClientPrompt.Selected == McpClient.Agent && McpClientPrompt.Select(McpClient.Web) && McpClientPrompt.Selected == McpClient.Web, "client choice is not remembered");
        }

        // 常用任务里点名的工具必须真实存在 各语言都要翻译 通用提示词里提到的工具同样要存在
        private static void PromptPresets(HashSet<string> tools)
        {
            Check(PanelForm.McpInstructions.Contains(McpClientPrompt.ReportingPolicyEnglish), "server instructions lack user-facing reporting guidance");
            foreach (System.Text.RegularExpressions.Match match in System.Text.RegularExpressions.Regex.Matches(PanelForm.McpInstructions, @"\b[a-z]+(?:_[a-z0-9]+)+\b"))
                if (match.Value != "shell_launch_cleanup" && match.Value != "headless_in_match")
                    Check(tools.Contains(match.Value), "server instructions name an unknown MCP tool: " + match.Value);
            McpPromptPreset[] presets = McpPromptPreset.All;
            Check(presets.Length == 2 && presets.Select(p => p.Id).Distinct(StringComparer.Ordinal).Count() == presets.Length, "prompt presets are missing or repeat ids");
            foreach (string id in new[] { "protect_peripherals", "audit_library_whitelist" })
                Check(McpPromptPreset.Find(id) != null, "prompt preset missing: " + id);
            var protocol = new McpProtocol(App.Version, "", Enumerable.Empty<McpTool>(), McpPromptPreset.Prompts);
            foreach (int language in PromptLanguages)
                using (Lang.Override(language))
                    foreach (McpPromptPreset preset in presets)
                    {
                        Check(System.Text.RegularExpressions.Regex.IsMatch(preset.Id, "^[a-z][a-z0-9_]{2,63}$"), "prompt name is not snake_case: " + preset.Id);
                        Check(preset.PromptText.Contains(McpClientPrompt.ActionPolicy) && preset.PromptText.StartsWith(McpClientPrompt.ReadFirst),
                            "missing shared guidance for " + preset.Id + " " + language);
                        if (language == Lang.Portuguese)
                            Check(preset.Task.StartsWith("Tarefa", StringComparison.Ordinal), "Portuguese task fell back to English: " + preset.Id);
                        Check(preset.Title.Length > 1 && preset.Summary.Length > 10 && preset.Task.Length > 100, "prompt preset text missing: " + preset.Id);
                        foreach (System.Text.RegularExpressions.Match match in System.Text.RegularExpressions.Regex.Matches(preset.PromptText, @"\b[a-z]+(?:_[a-z0-9]+)+\b"))
                            Check(tools.Contains(match.Value), "prompt preset names an unknown MCP tool: " + preset.Id + " -> " + match.Value);
                        if (language != Lang.Chinese && language != Lang.TraditionalChinese)
                            foreach (string shown in new[] { preset.Title, preset.Summary, preset.PromptText })
                                Check(!shown.Any(c => c >= '一' && c <= '鿿'), "prompt preset is not translated: " + preset.Id + " " + language);
                        string got = protocol.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"prompts/get\",\"params\":{\"name\":\"" + preset.Id + "\"}}");
                        var message = (Dictionary<string, object>)((List<object>)((Dictionary<string, object>)((Dictionary<string, object>)McpJson.Parse(got))["result"])["messages"])[0];
                        Check((string)message["role"] == "user" && (string)((Dictionary<string, object>)message["content"])["text"] == preset.PromptText, "prompts/get text differs from the preset: " + preset.Id);
                    }
            foreach (int language in PromptLanguages)
                using (Lang.Override(language))
                {
                    string copied = McpClientPrompt.Build(McpClient.Agent, "http://127.0.0.1:47863/mcp", "fixture-token-0123456789abcdef0123", "");
                    foreach (System.Text.RegularExpressions.Match match in System.Text.RegularExpressions.Regex.Matches(copied, @"\b[a-z]+(?:_[a-z0-9]+)+\b"))
                        Check(tools.Contains(match.Value), "copied text names an unknown MCP tool: " + match.Value);
                }
        }

        private static void CheckpointAndTelemetry()
        {
            string folder = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "checkpoint-fixture-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            var profile = new GameProfile { Id = "checkpoint-game", Name = "Baseline", Root = @"C:\Fixture\Checkpoint", ExecutablePath = @"C:\Fixture\Checkpoint\Game.exe", ForceTrigger = true };
            string autoDual = CriticalThreadRule.UnifiedDefault().Encode();
            profile.Overrides[CriticalThreadRule.Key] = autoDual;
            profile.Overrides[PolicyCatalog.KeyGameScheduling] = "1";
            profile.Overrides[PolicyCatalog.KeyBoost] = "0";
            var profiles = new List<GameProfile> { profile };
            var profilesStore = new GameProfileStore(folder);
            Check(profilesStore.Save(profiles), "Could not seed checkpoint fixture profiles");

            var mode = (GameMode)FormatterServices.GetUninitializedObject(typeof(GameMode));
            SetCheckpointField(mode, "sync", new object());
            SetCheckpointField(mode, "familyPolicyGate", new object());
            SetCheckpointField(mode, "profiles", profiles);
            SetCheckpointField(mode, "profileStore", profilesStore);
            SetCheckpointField(mode, "criticalThreadUi", new CriticalThreadUiState("", "off", "", false, false, false, 0,
                0L, 0UL, null, null, false, false, CriticalThreadCoverageState.None, null, 0L, 0L, 0, 0L));

            List<TuningCheckpointGame> savedGames;
            Check(mode.TryReadCheckpointGames(out savedGames) && savedGames.Count == 1 && savedGames[0].BoostScope == null
                && !savedGames[0].Overrides.ContainsKey(CriticalThreadRule.Key), "Checkpoint did not preserve inherited boost scope or captured machine affinity");
            var checkpointStore = new TuningCheckpointStore(folder);
            TuningCheckpoint checkpoint, loaded;
            var globals = new Dictionary<string, string> { { "GameModeOn", "0" } };
            Check(checkpointStore.TryCreate("Fixture", globals, savedGames, out checkpoint)
                && checkpointStore.TryFind("latest", out loaded) && loaded.Id == checkpoint.Id && loaded.Games[0].BoostScope == null,
                "Checkpoint was not saved and read back");
            string checkpointPath = Path.Combine(folder, TuningCheckpointStore.FileName);
            using (FileStream hold = File.Open(checkpointPath, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                Check(!checkpointStore.TryCreate("Blocked", globals, savedGames, out loaded) && loaded == null,
                    "Checkpoint reported success after file promotion was refused");
            }
            Check(checkpointStore.TryFind("latest", out loaded) && loaded.Id == checkpoint.Id, "Save failure lost the previous checkpoint");
            Check(AppDataReset.IsUserDataFile(TuningCheckpointStore.FileName) && AppDataReset.IsUserDataFile(TuningCheckpointStore.FileName + "." + Guid.NewGuid().ToString("N") + ".tmp"),
                "Application reset would leave checkpoint data behind");

            profile.Name = "Renamed after checkpoint";
            profile.ForceTrigger = false;
            profile.Overrides[PolicyCatalog.KeyBoost] = "1";
            var other = new GameProfile { Id = "other-game", Name = "Added later", Root = @"C:\Fixture\Other", ExecutablePath = @"C:\Fixture\Other\Game.exe" };
            profiles.Add(other);
            Check(profilesStore.Save(profiles) && BoostScope.SaveGameChoice(profile.Id, BoostScope.Process), "Could not seed changes after checkpoint");
            int commits = 0;
            profilesStore.BeforeReplaceForTest = _ => commits++;
            TuningCheckpointGameResult result = mode.RestoreProfileCheckpoint(loaded.Games[0]);
            List<GameProfile> disk = new GameProfileStore(folder).LoadProfiles(false);
            GameProfile restored = disk.Single(p => p.Id == profile.Id);
            Check(result.ProfileChanged && result.ProfileError == null && result.BoostScopeChanged && result.BoostScopeError == null
                && commits == 1 && BoostScope.GameChoice(profile.Id) == null, "Profile and inherited boost scope did not restore in one game commit");
            Check(restored.Name == profile.Name && restored.ForceTrigger && restored.Overrides[PolicyCatalog.KeyBoost] == "0"
                && restored.Overrides[CriticalThreadRule.Key] == autoDual && disk.Any(p => p.Id == other.Id), "Rollback lost new profile data or changed automatic dual-core affinity");

            TuningCheckpointGame target = loaded.Games[0];
            target.Overrides[PolicyCatalog.KeyBoost] = "1";
            target.BoostScope = BoostScope.Threads;
            Settings.BeforeStringWriteForTest = key => { if (key == BoostScope.GameChoiceKey(profile.Id)) throw new IOException("fixture boost-scope failure"); };
            try { result = mode.RestoreProfileCheckpoint(target); }
            finally { Settings.BeforeStringWriteForTest = null; }
            Check(result.ProfileChanged && result.ProfileError == null && !result.BoostScopeChanged && result.BoostScopeError == "boost_scope_save_failed"
                && BoostScope.GameChoice(profile.Id) == null && commits == 2, "Independent boost-scope failure hid the successful profile rollback");

            Check(EnergyMeter.IsCpuPackageChannel("CPU Package") && EnergyMeter.IsCpuPackageChannel("RAPL PKG0")
                && !EnergyMeter.IsCpuPackageChannel("Package") && !EnergyMeter.IsCpuPackageChannel("CPU GPU Package")
                && !EnergyMeter.IsCpuPackageChannel("Processor SOC Package"), "An ambiguous EMI rail was labeled CPU package power");
            var thermal = new OverviewThermalSnapshot();
            thermal.Gpus.Add(new OverviewGpuSensors { Id = "nvml:0", Vendor = "NVIDIA", Name = "Fixture A", TemperatureCelsius = 54 });
            thermal.Gpus.Add(new OverviewGpuSensors { Id = "nvml:1", Vendor = "NVIDIA", Name = "Fixture B", DevicePowerWatts = 175 });
            var sensorMethod = typeof(PanelForm).GetMethod("McpGpuSensorReadings", BindingFlags.Static | BindingFlags.NonPublic);
            var sensors = ((List<object>)sensorMethod.Invoke(null, new object[] { thermal })).Cast<Dictionary<string, object>>().ToList();
            Check(sensors.Count == 2 && (string)sensors[0]["name"] == "Fixture A" && (double)sensors[0]["temperatureCelsius"] == 54
                && sensors[0]["devicePowerWatts"] == null && (double)sensors[1]["devicePowerWatts"] == 175 && sensors[1]["temperatureCelsius"] == null
                && !sensors[1].ContainsKey("boardPowerWatts") && !sensors[1].ContainsKey("asicPowerWatts"), "Device readings were mixed or assigned an unverified power domain");
        }

        private static void SetCheckpointField(GameMode mode, string name, object value)
        {
            typeof(GameMode).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).SetValue(mode, value);
        }

        private static void ConfigurationPresets(List<McpTool> tools)
        {
            string[] presetTools = { "list_configuration_presets", "preview_configuration_preset", "apply_configuration_preset", "undo_configuration_preset" };
            Check(McpCoverage.Exposed["ConfigurationPresets"].SequenceEqual(presetTools), "configuration preset tools are missing from coverage");
            Check(tools.Single(t => t.Name == presetTools[0]).ReadOnly && tools.Single(t => t.Name == presetTools[1]).ReadOnly
                && !tools.Single(t => t.Name == presetTools[2]).ReadOnly && !tools.Single(t => t.Name == presetTools[3]).ReadOnly,
                "configuration preset tools advertise incorrect effects");
            var apply = tools.Single(t => t.Name == presetTools[2]);
            Check(((string[])apply.InputSchema["required"]).SequenceEqual(new[] { "preset", "preview_token", "confirmed" }),
                "applying presets must require an approved preview");
            foreach (int language in new[] { Lang.Chinese, Lang.English, Lang.Portuguese, Lang.TraditionalChinese })
                using (Lang.Override(language))
                {
                    string catalog = AiTuningFeatureCatalog.Describe(null);
                    Check(catalog.Contains("[ConfigurationPresets]"),
                        "AI catalog omitted configuration presets: " + language);
                }
        }

        private static int Main()
        {
            try
            {
                Logger.WritesEnabled = false; Settings.UseTransientStoreForCurrentProcess(); Lang.Cur = 0;
                List<string> keys = AiTuningFeatureCatalog.Keys();
                const string removedCap = "GmBackgroundCpuCapV1";
                Check(!keys.Contains(removedCap) && !McpCoverage.Exposed.ContainsKey(removedCap) && !McpCoverage.Excluded.ContainsKey(removedCap),
                    "removed background CPU cap remains in the AI or MCP catalog");
                Check(keys.Count > 80 && keys.Distinct(StringComparer.Ordinal).Count() == keys.Count, "feature catalog keys are missing or repeated");
                foreach (string key in keys)
                {
                    bool exposed = McpCoverage.Exposed.ContainsKey(key), excluded = McpCoverage.Excluded.ContainsKey(key);
                    Check(exposed != excluded, "feature must be either exposed through MCP or explicitly excluded: " + key);
                }
                foreach (string key in McpCoverage.Exposed.Keys.Concat(McpCoverage.Excluded.Keys))
                    Check(keys.Contains(key), "MCP coverage lists a feature that is no longer in the catalog: " + key);
                foreach (var reason in McpCoverage.Excluded) Check(reason.Value.Length > 4, "exclusion has no reason: " + reason.Key);

                List<McpTool> tools = RegisteredTools();
                var protocol = new McpProtocol(App.Version, "", tools);
                var names = new HashSet<string>(tools.Select(tool => tool.Name), StringComparer.Ordinal);
                Check(names.Count == tools.Count && tools.Count >= 60, "MCP tool list is too small or repeats names: " + tools.Count);
                foreach (var entry in McpCoverage.Exposed)
                {
                    Check(entry.Value.Length > 0, "exposed feature names no tool: " + entry.Key);
                    foreach (string tool in entry.Value) Check(names.Contains(tool), "coverage names an unknown MCP tool: " + entry.Key + " -> " + tool);
                }
                foreach (McpTool tool in tools)
                {
                    Check(System.Text.RegularExpressions.Regex.IsMatch(tool.Name, "^[a-z][a-z0-9_]{2,63}$"), "tool name is not snake_case: " + tool.Name);
                    Check(tool.Description.Length >= 20, "tool description is too short: " + tool.Name);
                    Check(McpJson.Parse(McpJson.Write(tool.Describe())) is Dictionary<string, object>, "tool description is not valid JSON: " + tool.Name);
                    foreach (string banned in new[] { "uninstall", "shader", "reset_settings", "install_update", "addon", "factory", "bench" })
                        Check(tool.Name.IndexOf(banned, StringComparison.Ordinal) < 0 || (banned == "bench" &&
                            tool.Name == "start_interrupt_benchmark"), "excluded operation exposed: " + tool.Name);
                    if (tool.Name == "start_interrupt_benchmark")
                    {
                        var args = new Dictionary<string,object>();
                        Check(tool.Validate(args) != null, "benchmark must require consent");
                        args["confirmed"] = true;
                        Check(tool.Validate(args) == null, "default benchmark mode");
                        args["mode"] = "hidden";
                        Check(tool.Validate(args) != null, "hidden benchmark");
                        args["mode"] = "interactive";
                        Check(tool.Validate(args) != null, "manual play is no longer a benchmark mode");
                        args["mode"] = "comparison";
                        Check(tool.Validate(args) == null, "comparison mode");
                        args["path"] = "external";
                        Check(tool.Validate(args) != null, "external benchmark");
                    }
                }
                string listed = protocol.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"tools/list\"}");
                Check(listed.Contains("\"set_game_setting\"") && listed.Contains("\"list_running_processes\""), "tools/list misses core tools");
                ClientPrompts();
                PromptPresets(names);
                CheckpointAndTelemetry();
                ConfigurationPresets(tools);
                Console.WriteLine("PASS MCP coverage features=" + keys.Count + " tools=" + tools.Count + " excluded=" + McpCoverage.Excluded.Count + " checks=" + checks);
                return 0;
            }
            catch (Exception error) { Console.Error.WriteLine(error); return 1; }
        }
    }

    internal static partial class SelfTests
    {
        public static bool TryHandleRuntimeMode(string[] args) { throw new InvalidOperationException("Coverage checks cannot start Pavise"); }
    }
}
