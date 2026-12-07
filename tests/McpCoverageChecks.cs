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
