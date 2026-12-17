using System;
using System.Text;

namespace PaviseApp
{
    // Agent 指能自己执行操作 能接入 MCP 的 AI 工具 网页版只能给建议
    internal enum McpClient { Agent, Web }

    // 复制给 AI 的内容 连接方式加一段短提示词 硬件和功能说明由 AI 接入后用 get_tuning_context 自己读取
    internal static class McpClientPrompt
    {
        internal const string ClientKey = "AiClientV2";

        internal static McpClient Selected
        {
            get
            {
                McpClient client;
                return Enum.TryParse(Settings.LoadStr(ClientKey, ""), out client) && Enum.IsDefined(typeof(McpClient), client) ? client : McpClient.Agent;
            }
        }

        internal static bool Select(McpClient client) { return Settings.SaveStr(ClientKey, client.ToString()); }

        internal static bool UsesMcp(McpClient client) { return client == McpClient.Agent; }

        internal static string Label(McpClient client)
        {
            return client == McpClient.Agent ? "Agent" : Lang.Text("网页版 AI", "Web AI");
        }

        // 两种 AI 各指哪些
        internal static string Kinds
        {
            get { return Lang.Text("Agent 指 Claude Code、Codex、WorkBuddy 等能自己执行操作的 AI 工具；网页版指豆包、DeepSeek、ChatGPT 网页版等。", "Agent means AI tools that act on their own, such as Claude Code, Codex and WorkBuddy; web AI means chats such as ChatGPT in a browser."); }
        }

        // 复制后提示粘到哪里
        internal static string PasteHint(McpClient client)
        {
            return client == McpClient.Agent
                ? Lang.Text("粘贴到 Agent 的对话里发送，它会自己完成连接。", "Paste it into your agent's chat and send it; the agent connects by itself.")
                : Lang.Text("网页版 AI 不能直接操作软件，会打开完整提示词，复制过去问它怎么调。", "Web AI cannot operate Pavise; this opens the full prompt to copy and ask how to tune.");
        }

        // 复制文本、MCP 常用任务和服务器指引共用执行边界。协议层固定使用英文。
        internal const string ActionPolicyEnglish = "Keep advice and previews read-only. When asked to act, execute authorized, supported, reversible routine edits without asking again. Finish independent authorized work and group open questions. Honor client and tool approvals. Require specific consent for device changes, overclocking, reduced security, irreversible deletion and foreground tests.";

        internal const string ReportingPolicyEnglish = "Use plain language and Pavise UI labels in all replies. Keep tool names and calls internal. Say “I'll check Pavise's current status.”";

        internal static string ActionPolicy
        {
            get
            {
                return Lang.Text("咨询或预览时只读。明确要求执行时，直接完成授权范围内受支持、可逆的常规调整，不重复请示。遇到阻碍先做其他已授权项，待定项集中询问。遵守客户端和工具要求。改动设备、超频、降低安全防护、不可逆删除和前台测试须专项授权。", ActionPolicyEnglish)
                    + Environment.NewLine + Lang.Text("计划、进度、确认和结果必须使用自然语言与 Pavise 界面名称。工具名和调用仅用于内部执行。例如「我会获取 Pavise 当前状态」。", ReportingPolicyEnglish);
            }
        }

        internal static string ReadFirst
        {
            get { return Lang.Text("先用 get_tuning_context 查看硬件和当前设置。缺信息先用相关只读工具查，只通过 Pavise 工具改动。",
                "Start with get_tuning_context. Resolve gaps with relevant read tools. Make changes only through Pavise tools."); }
        }

        internal static string Build(McpClient client, string endpoint, string token, string goal)
        {
            if (!UsesMcp(client)) throw new ArgumentException("Web AI uses the full tuning prompt");
            goal = (goal ?? "").Replace("\0", "").Trim();
            var text = new StringBuilder(1400);
            text.AppendLine(Lang.Text("用 Pavise 处理下面的游戏调优目标。请勿在回复中显示密钥。",
                "Use Pavise for the goal below. Keep the token out of replies."));
            text.AppendLine(Lang.Text("已连接就直接使用，否则添加本机 MCP 服务。",
                "Reuse the local MCP connection if available. Otherwise add Pavise locally."));
            text.AppendLine(Lang.Text("   地址：", "   URL: ") + endpoint + Lang.Text("（HTTP 传输）", " (HTTP transport)"));
            text.AppendLine(Lang.Text("   请求头：", "   Header: ") + "Authorization: Bearer " + token);
            text.AppendLine(Lang.Text("   Claude Code 可以直接运行：", "   Claude Code can run: ") + "claude mcp add --transport http pavise " + endpoint + " --header \"Authorization: Bearer " + token + "\"");
            text.AppendLine(Lang.Text("   如需重启客户端才能加载，请告诉我。",
                "   Let me know if the client needs a restart."));
            text.AppendLine();
            text.Append(Lang.Text("我的目标：", "My goal: "));
            text.AppendLine(goal.Length > 0 ? goal : Lang.Text("优先改善本机的 1% Low、帧率和输入响应。给出高性能方案，我确认后直接应用。",
                "Prioritize 1% lows, FPS and input latency. Recommend the best settings for this PC and apply them once I approve."));
            text.AppendLine(ReadFirst);
            text.AppendLine(ActionPolicy);
            text.AppendLine(Lang.Text("根据本机情况给出首选方案，包括适用的进阶选项。即使没有跑分，也要说明当前值 → 建议值、预期作用和代价。只对缺少授权的项等我确认。",
                "Rank relevant options, including advanced ones. Even without benchmarks, give current → target values, reasons and costs. Wait only on items needing approval."));
            text.Append(Lang.Text("改后读回对应设置，用 get_status 核对运行状态。用界面名称区分已生效、待生效和未完成项。无实测不报提升数字。",
                "Read back edited settings. Check runtime with get_status. Use UI names for active, pending and blocked items. Only report measured gains."));
            if (Lang.Effective == Lang.TraditionalChinese) text.AppendLine().Append("請以繁體中文回答。");
            return text.ToString();
        }
    }
}
