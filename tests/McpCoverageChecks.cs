using System;
using System.Collections.Generic;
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

        // 复制给 AI 的内容 带地址 密钥 目标和第一步要调用的工具 网页版走完整提示词
        private static void ClientPrompts()
        {
            const string endpoint = "http://127.0.0.1:47863/mcp", token = "fixture-token-0123456789abcdef0123";
            foreach (int language in new[] { Lang.Chinese, Lang.English, Lang.Portuguese })
                using (Lang.Override(language))
                {
                    string text = McpClientPrompt.Build(McpClient.Agent, endpoint, token, "CS2 steady FPS");
                    Check(text.Contains(endpoint) && text.Contains("Authorization: Bearer " + token) && text.Contains("CS2 steady FPS")
                        && text.Contains("get_tuning_context") && text.Contains("get_status") && text.Contains("claude mcp add --transport http pavise "),
                        "copied text lacks connection, goal or first steps: " + language);
                    Check(text.Length < 1800, "copied text is no longer short: " + text.Length);
                    Check(text.Contains(Lang.Text("都能回滚", "can be rolled back")) || (language == Lang.Portuguese && text.Contains("pode ser desfeita")), "copied text does not say every change can be rolled back: " + language);
                    Check(!McpClientPrompt.Build(McpClient.Agent, endpoint, token, " ").Contains(": " + Environment.NewLine), "blank goal left an empty goal line");
                    foreach (string shown in new[] { text, McpClientPrompt.Kinds, McpClientPrompt.PasteHint(McpClient.Agent), McpClientPrompt.PasteHint(McpClient.Web), McpClientPrompt.Label(McpClient.Web) })
                    {
                        Check(shown.Length > 0, "client text missing");
                        if (language != Lang.Chinese) Check(!shown.Any(c => c >= '一' && c <= '鿿'), "client text is not translated: " + shown);
                    }
                }
            bool web = false;
            try { McpClientPrompt.Build(McpClient.Web, endpoint, token, ""); } catch (ArgumentException) { web = true; }
            Check(web && !McpClientPrompt.UsesMcp(McpClient.Web) && McpClientPrompt.UsesMcp(McpClient.Agent), "web AI must use the full prompt");
            Check(McpClientPrompt.Selected == McpClient.Agent && McpClientPrompt.Select(McpClient.Web) && McpClientPrompt.Selected == McpClient.Web, "client choice is not remembered");
        }

        // 常用任务里点名的工具必须真实存在 三种语言都要翻译 通用提示词里提到的工具同样要存在
        private static void PromptPresets(HashSet<string> tools)
        {
            var arguments = new HashSet<string>(StringComparer.Ordinal) { "background_load" };
            McpPromptPreset[] presets = McpPromptPreset.All;
            Check(presets.Length == 2 && presets.Select(p => p.Id).Distinct(StringComparer.Ordinal).Count() == presets.Length, "prompt presets are missing or repeat ids");
            foreach (string id in new[] { "protect_peripherals", "audit_library_whitelist" })
                Check(McpPromptPreset.Find(id) != null, "prompt preset missing: " + id);
            var protocol = new McpProtocol(App.Version, "", Enumerable.Empty<McpTool>(), McpPromptPreset.Prompts);
            foreach (int language in new[] { Lang.Chinese, Lang.English, Lang.Portuguese })
                using (Lang.Override(language))
                    foreach (McpPromptPreset preset in presets)
                    {
                        Check(System.Text.RegularExpressions.Regex.IsMatch(preset.Id, "^[a-z][a-z0-9_]{2,63}$"), "prompt name is not snake_case: " + preset.Id);
                        Check(preset.Title.Length > 1 && preset.Summary.Length > 10 && preset.Task.Length > 100, "prompt preset text missing: " + preset.Id);
                        foreach (System.Text.RegularExpressions.Match match in System.Text.RegularExpressions.Regex.Matches(preset.PromptText, @"\b[a-z]+(?:_[a-z0-9]+)+\b"))
                            Check(tools.Contains(match.Value) || arguments.Contains(match.Value), "prompt preset names an unknown MCP tool: " + preset.Id + " -> " + match.Value);
                        if (language != Lang.Chinese)
                            foreach (string shown in new[] { preset.Title, preset.Summary, preset.PromptText })
                                Check(!shown.Any(c => c >= '一' && c <= '鿿'), "prompt preset is not translated: " + preset.Id + " " + language);
                        string got = protocol.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"prompts/get\",\"params\":{\"name\":\"" + preset.Id + "\"}}");
                        var message = (Dictionary<string, object>)((List<object>)((Dictionary<string, object>)((Dictionary<string, object>)McpJson.Parse(got))["result"])["messages"])[0];
                        Check((string)message["role"] == "user" && (string)((Dictionary<string, object>)message["content"])["text"] == preset.PromptText, "prompts/get text differs from the preset: " + preset.Id);
                    }
            foreach (int language in new[] { Lang.Chinese, Lang.English, Lang.Portuguese })
                using (Lang.Override(language))
                {
                    string copied = McpClientPrompt.Build(McpClient.Agent, "http://127.0.0.1:47863/mcp", "fixture-token-0123456789abcdef0123", "");
                    Check(copied.Contains("start_bench"), "copied text does not mention the bench: " + language);
                    foreach (System.Text.RegularExpressions.Match match in System.Text.RegularExpressions.Regex.Matches(copied, @"\b[a-z]+(?:_[a-z0-9]+)+\b"))
                        Check(tools.Contains(match.Value), "copied text names an unknown MCP tool: " + match.Value);
                }
        }

        private static int Main()
        {
            try
            {
                Logger.WritesEnabled = false; Settings.UseTransientStoreForCurrentProcess(); Lang.Cur = 0;
                List<string> keys = AiTuningFeatureCatalog.Keys();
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
                    foreach (string banned in new[] { "uninstall", "shader", "reset_settings", "install_update", "addon", "factory" })
                        Check(tool.Name.IndexOf(banned, StringComparison.Ordinal) < 0, "excluded operation exposed: " + tool.Name);
                }
                string listed = protocol.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"tools/list\"}");
                Check(listed.Contains("\"set_game_setting\"") && listed.Contains("\"list_running_processes\""), "tools/list misses core tools");
                ClientPrompts();
                PromptPresets(names);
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
