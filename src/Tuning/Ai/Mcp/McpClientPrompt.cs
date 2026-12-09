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

        internal static string Build(McpClient client, string endpoint, string token, string goal)
        {
            if (!UsesMcp(client)) throw new ArgumentException("Web AI uses the full tuning prompt");
            goal = (goal ?? "").Trim();
            var text = new StringBuilder(1200);
            text.AppendLine(Lang.Text("帮我用 Pavise 调优这台电脑的游戏性能。", "Help me tune this PC's gaming performance with Pavise."));
            text.AppendLine(Lang.Text("1. 先把 Pavise 添加为 MCP 服务器（只连本机，不联网）：", "1. First add Pavise as an MCP server (local only, no internet):"));
            text.AppendLine(Lang.Text("   地址：", "   URL: ") + endpoint + Lang.Text("（HTTP 传输）", " (HTTP transport)"));
            text.AppendLine(Lang.Text("   请求头：", "   Header: ") + "Authorization: Bearer " + token);
            text.AppendLine(Lang.Text("   Claude Code 可以直接运行：", "   Claude Code can run: ") + "claude mcp add --transport http pavise " + endpoint + " --header \"Authorization: Bearer " + token + "\"");
            text.AppendLine(Lang.Text("   其他工具按各自的方式添加；如果要重启才能加载，请告诉我。", "   Other tools: add it their own way; tell me if a restart is needed to load it."));
            text.AppendLine(Lang.Text("2. 接入后先调用 get_tuning_context，读取本机硬件、全部功能和当前设置。", "2. Call get_tuning_context first to read this PC's hardware, every feature and the current settings."));
            text.AppendLine(Lang.Text("   Pavise 的所有改动都能回滚：对局里的功能退局自动恢复，其他改动把同一个选项关掉就恢复原值，可以放心尝试。只通过 Pavise 的工具修改，不要自己去改注册表或系统设置。",
                "   Every Pavise change can be rolled back: in-game features restore when the game exits, and anything else returns to its original value when you turn the same option off, so feel free to try. Change things only through Pavise's tools; never edit the registry or system settings yourself."));
            // 台架和两项常见检查只点一句 Agent 需要时自己调用 详细步骤在 MCP 的 prompts 里
            text.AppendLine(Lang.Text("   想知道改动有没有用，可以自己用 start_bench 跑性能台架（compare=true 对比接管和不接管），跑之前提醒我别动电脑。",
                "   To check whether a change helps, run the performance bench yourself with start_bench (compare=true compares Pavise on and off); remind me not to touch the PC first."));
            text.AppendLine(Lang.Text("   调优至少覆盖运行模式、电源计划和后台治理；有英雄联盟就处理它的专属开关、压制家族进程和插件清理；顺手查外设驱动有没有被压制、游戏有没有被误加进白名单。",
                "   Cover at least the run mode, power plan and background governance; with League of Legends also its card switches, family process suppression and add-on cleanup; and check that peripheral drivers are not governed and no game was added to the whitelist by mistake."));
            text.AppendLine(Lang.Text("3. 我的目标：", "3. My goal: ") + (goal.Length > 0 ? goal : Lang.Text("没有特别要求，按这台电脑的情况给出稳妥的调优。", "nothing specific; tune safely for this PC.")));
            text.Append(Lang.Text("4. 先告诉我你打算改什么、为什么，我同意后再改。改完调用 get_status 确认结果。跟我说话时用 Pavise 界面上的叫法（比如性能台架、白名单），不要直接写工具名。",
                "4. Tell me what you plan to change and why, and change it only after I agree. Afterwards call get_status to confirm the result. When talking to me, use the names shown in Pavise (such as performance bench or whitelist), not tool names."));
            return text.ToString();
        }
    }
}
