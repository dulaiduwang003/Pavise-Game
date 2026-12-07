using System;
using System.Drawing;
using System.Windows.Forms;

namespace PaviseApp
{
    // 设置的 AI 页 选好所用的 AI 一键复制给它 支持 MCP 的工具直接调优 网页版 AI 用完整提示词
    internal partial class PanelForm
    {
        private static readonly McpClient[] AiClients = { McpClient.Agent, McpClient.Web };

        private Toggle swMcp;
        private TierPicker aiClientPicker;
        private TextBox aiGoal;
        private bool aiCopied;

        private void BuildAiSettingsPage(Control panel)
        {
            swMcp = MakeSwitch(McpSettings.Enabled, OnMcpToggle);
            swMcp.Name = "SettingsMcpToggle";
            AddSettingsTile(panel, "SettingsMcp", Lang.Text("让 AI 直接调优（MCP）", "Let AI tune directly (MCP)"),
                Lang.Text("开启后，Claude Code、Cursor 等支持 MCP 的 AI 工具可以直接查看和修改 Pavise 的设置。只在本机监听，不联网。开着会有一点额外开销，调试完建议关闭。",
                    "When on, MCP-capable AI tools such as Claude Code and Cursor can view and change Pavise settings directly. Listens only on this PC, no internet. It adds a little overhead while on, so turn it off when you're done."),
                "monitoring", swMcp);

            var labels = new string[AiClients.Length];
            for (int i = 0; i < AiClients.Length; i++) labels[i] = McpClientPrompt.Label(AiClients[i]);
            aiClientPicker = new TierPicker { Name = "SettingsAiClientPicker", Labels = labels, Size = new Size(Theme.S(240), Theme.S(40)) };
            aiClientPicker.Index = Array.IndexOf(AiClients, McpClientPrompt.Selected);
            aiClientPicker.IndexChanged = delegate(int index)
            {
                if (index >= 0 && index < AiClients.Length) McpClientPrompt.Select(AiClients[index]);
                aiCopied = false;
                RefreshAiPresentation();
            };
            // 两种 AI 各指哪些直接写在标题下面
            AddSettingsTile(panel, "SettingsAiClient", Lang.Text("你用的 AI", "Your AI"), McpClientPrompt.Kinds, "info", aiClientPicker).Summary = McpClientPrompt.Kinds;

            AddSettingsTile(panel, "SettingsAiCopyTile", Lang.Text("复制给 AI", "Copy to AI"), "", "info", BuildAiCopyBar());

            var reset = new PillButton(Lang.Text("重置", "Reset")) { Name = "SettingsMcpKeyReset", Size = new Size(Theme.S(104), Theme.S(40)), Bg = Theme.Card };
            reset.Click += delegate { ResetMcpKey(); };
            AddSettingsTile(panel, "SettingsMcpKey", Lang.Text("连接密钥", "Connection key"),
                Lang.Text("复制给 AI 的内容里带有连接密钥，不要发给别人。怀疑泄露时重置，已连接的 AI 工具需要重新复制。",
                    "What you copy to the AI contains the connection key; don't share it. Reset it if it leaks; connected AI tools then need a fresh copy."),
                "reset", reset);
            RefreshAiPresentation();
            // 平时调用不刷新 切到 AI 页时补上最近调用
            settingsTabs.IndexChanged += index => { if (index == AiTab) RefreshAiPresentation(); };
        }

        private static readonly string[] AiTileOrder = { "SettingsMcp", "SettingsAiClient", "SettingsAiCopyTile", "SettingsMcpKey" };

        // 调优目标输入框和复制按钮放在同一行 输入框沿用白名单搜索框的圆角样式 提示文字写在框里
        private Control BuildAiCopyBar()
        {
            int boxWidth = Theme.S(360), gap = Theme.S(10), buttonWidth = Theme.S(140), height = Theme.S(40);
            var bar = new Panel { Name = "SettingsAiCopyBar", BackColor = Theme.Card, Size = new Size(boxWidth + gap + buttonWidth, height) };
            var box = new RoundPanel { Name = "SettingsAiGoalBox", Fill = Theme.Inset, Border = Theme.StrokeHi, Radius = Theme.S(10), BackColor = Theme.Card };
            box.SetBounds(0, 0, boxWidth, height);
            aiGoal = Theme.MakeTextBox(0, 0, boxWidth);
            aiGoal.Name = "SettingsAiGoalText";
            aiGoal.BorderStyle = BorderStyle.None;
            aiGoal.BackColor = Theme.Inset;
            aiGoal.MaxLength = 400;
            string cue = Lang.Text("调优目标（可选），例如：打瓦想要更稳的帧数", "Tuning goal (optional), e.g. steadier frame rates in Valorant");
            aiGoal.AccessibleName = cue;
            aiGoal.HandleCreated += delegate { SendWhitelistCue(aiGoal.Handle, 5377, new IntPtr(1), cue); };
            aiGoal.TextChanged += delegate { if (aiCopied) { aiCopied = false; RefreshAiPresentation(); } };
            aiGoal.SetBounds(Theme.S(12), (height - aiGoal.PreferredHeight) / 2, boxWidth - Theme.S(24), aiGoal.PreferredHeight);
            box.Controls.Add(aiGoal);
            var copy = new PillButton(Lang.Text("复制给 AI", "Copy to AI")) { Name = "SettingsAiCopy", Bg = Theme.Card };
            copy.SetBounds(boxWidth + gap, 0, buttonWidth, height);
            copy.Click += delegate { CopyToAi(); };
            bar.Controls.Add(box);
            bar.Controls.Add(copy);
            return bar;
        }

        private void LayoutAiSettings(DBPanel panel)
        {
            Point scroll = new Point(0, -panel.AutoScrollPosition.Y);
            panel.AutoScrollPosition = Point.Empty;
            int width = SettingsContentWidth(panel);
            int top = 0, order = 0;
            SettingsWorkspaceTile last = null;
            foreach (string name in AiTileOrder)
            {
                SettingsWorkspaceTile tile = SettingsTile(panel, name);
                if (tile == null) return;
                tile.SetBounds(0, top, width, tile.MeasureHeight(width));
                top = tile.Bottom;
                tile.TabIndex = order++;
                tile.BottomSeparator = true;
                tile.ArrangeContent();
                last = tile;
            }
            if (last != null) { last.BottomSeparator = false; last.ArrangeContent(); }
            panel.AutoScrollMinSize = new Size(0, top);
            panel.AutoScrollPosition = scroll;
        }

        private McpClient SelectedAiClient
        {
            get { return aiClientPicker != null && aiClientPicker.Index >= 0 && aiClientPicker.Index < AiClients.Length ? AiClients[aiClientPicker.Index] : McpClientPrompt.Selected; }
        }

        private void OnMcpToggle(object sender, EventArgs e)
        {
            SetMcpEnabled(swMcp.Checked);
        }

        private bool SetMcpEnabled(bool on)
        {
            if (!McpSettings.SetEnabled(on))
            {
                swMcp.SetSilently(!on);
                PaviseDialog.Warn(this, "MCP", Lang.T("env.performance.savefail"));
                return false;
            }
            swMcp.SetSilently(on);
            bool running = on ? StartMcp() : true;
            if (!on) StopMcp();
            RefreshAiPresentation();
            return running;
        }

        // 选支持 MCP 的工具时顺手打开服务 再复制连接方式和短提示词 网页版打开完整提示词
        private void CopyToAi()
        {
            McpClient client = SelectedAiClient;
            string goal = aiGoal == null ? "" : aiGoal.Text;
            if (!McpClientPrompt.UsesMcp(client)) { ShowAiTuningPrompt(goal); return; }
            if (!McpRunning && !SetMcpEnabled(true)) return;
            string token = McpSettings.Token;
            if (token == null) { PaviseDialog.Warn(this, "MCP", Lang.T("env.performance.savefail")); return; }
            try { Clipboard.SetText(McpClientPrompt.Build(client, McpServer.Endpoint(McpSettings.Port), token, goal), TextDataFormat.UnicodeText); }
            catch (Exception) { PaviseDialog.Warn(this, "MCP", Lang.Text("无法写入剪贴板，请重试。", "Could not write to the clipboard. Please retry.")); return; }
            aiCopied = true;
            RefreshAiPresentation();
        }

        private void ResetMcpKey()
        {
            if (McpSettings.RegenerateToken() == null) { PaviseDialog.Warn(this, "MCP", Lang.T("env.performance.savefail")); return; }
            if (McpRunning) StartMcp();
            aiCopied = false;
            RefreshAiPresentation();
            SettingsWorkspaceTile tile = AiTile("SettingsMcpKey");
            if (tile != null) { tile.Summary = Lang.Text("已重置，请重新复制给 AI", "Reset; copy to your AI again"); tile.Invalidate(); }
        }

        private SettingsWorkspaceTile AiTile(string name)
        {
            return settingsTabPanels == null ? null : SettingsTile(settingsTabPanels[AiTab], name);
        }

        private void RefreshAiPresentationIfShown()
        {
            if (UiActive && curPage == pageSettings && settingsTabs != null && settingsTabs.Index == AiTab) RefreshAiPresentation();
        }

        // 服务状态和复制提示随所选 AI 与开关变化
        private void RefreshAiPresentation()
        {
            SettingsWorkspaceTile mcp = AiTile("SettingsMcp"), copy = AiTile("SettingsAiCopyTile"), key = AiTile("SettingsMcpKey");
            if (mcp == null || copy == null || key == null) return;
            string last = McpLastCall;
            mcp.Summary = McpRunning
                ? Lang.Text("运行中", "Running") + (last == null ? "" : Lang.Text(" · 最近调用 ", " · Last call ") + last)
                : McpLastError != null ? Lang.Text("启动失败：", "Failed to start: ") + McpLastError : Lang.Text("已关闭", "Off");
            // 切换所用 AI 时各行保持不动 只换粘贴说明 说明写在标题下面 不放进悬停提示
            McpClient client = SelectedAiClient;
            copy.Summary = (aiCopied ? Lang.Text("已复制 ✓ ", "Copied ✓ ") : "") + McpClientPrompt.PasteHint(client);
            copy.Desc = McpClientPrompt.PasteHint(client);
            mcp.Invalidate();
            copy.Invalidate();
            // 行数和说明高度会变 外层设置面板的高度也要跟着重算 只排 AI 页会把底部裁掉
            LayoutSettingsWorkspace();
        }
    }
}
