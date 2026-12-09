using System;

namespace PaviseApp
{
    // 常用任务的提示词 作为 MCP 的 prompts 提供 支持的客户端可以直接选用 复制给 AI 的通用提示词里也会提到这几项
    // 文字在读取时按当前界面语言生成 任务里点名的工具必须是真实存在的 MCP 工具
    internal sealed class McpPromptPreset
    {
        internal readonly string Id;
        private readonly Func<string> title, summary, task;

        private McpPromptPreset(string id, Func<string> title, Func<string> summary, Func<string> task)
        {
            Id = id; this.title = title; this.summary = summary; this.task = task;
        }

        internal string Title { get { return title(); } }
        internal string Summary { get { return summary(); } }
        internal string Task { get { return task(); } }

        // MCP prompts 直接交给 AI 的全文 Agent 已经连着 Pavise 不需要连接步骤
        internal string PromptText
        {
            get { return Task + Environment.NewLine + Environment.NewLine + Rules; }
        }

        internal static string Rules
        {
            get
            {
                return Lang.Text("Pavise 的所有改动都能回滚：对局里的功能退局自动恢复，其他改动把同一个选项关掉就恢复原值。只通过 Pavise 的工具修改，不要自己去改注册表或系统设置。先调用 get_tuning_context 了解本机硬件和当前设置。",
                    "Every Pavise change can be rolled back: in-game features restore when the game exits, and anything else returns to its original value when the same option is turned off. Change things only through Pavise's tools; never edit the registry or system settings yourself. Call get_tuning_context first to learn this PC's hardware and current settings.");
            }
        }

        internal static readonly McpPromptPreset[] All =
        {
            new McpPromptPreset("protect_peripherals",
                () => Lang.Text("外设防压制", "Protect peripherals"),
                () => Lang.Text("找出鼠标、键盘、手柄、耳机的驱动和配套软件，加进白名单，避免被当成后台压制。",
                    "Find the drivers and companion apps of mice, keyboards, controllers and headsets and whitelist them so they are not governed as background."),
                () => Lang.Text(
                    "任务：检查外设驱动和配套软件有没有被当成后台压制，把它们加进白名单。\n"
                    + "1. 调用 list_whitelist 看已有的外设关键词和内置保护组，再调用 list_whitelist_candidates 和 list_running_processes 看正在运行的程序。\n"
                    + "2. 找出鼠标、键盘、手柄、耳机、声卡和 2.4G 接收器的驱动与配套软件，例如罗技 G HUB、雷蛇 Synapse、赛睿 GG、海盗船 iCUE、飞智、北通，以及文件描述或公司名能看出是外设厂商的程序。\n"
                    + "3. 同一品牌优先用 add_whitelist_keyword 加品牌或驱动关键词（至少 2 个字符），零散的单个程序才用 add_whitelist_program。游戏、启动器、浏览器、聊天和下载软件不要加，它们就该在游戏时被压制。\n"
                    + "4. 加完再调用 list_whitelist，确认新规则匹配到了对应程序。\n"
                    + "5. 外设规则风险很低，可以直接加。最后告诉我加了什么；如果我提过鼠标卡顿、宏失效这类问题，提醒我进一局游戏试试。",
                    "Task: check whether peripheral drivers and companion apps are being governed as background, and whitelist them.\n"
                    + "1. Call list_whitelist to see the existing peripheral keywords and built-in groups, then list_whitelist_candidates and list_running_processes to see what is running.\n"
                    + "2. Find drivers and companion apps for mice, keyboards, controllers, headsets, sound cards and 2.4 GHz receivers, such as Logitech G HUB, Razer Synapse, SteelSeries GG, Corsair iCUE and Flydigi, plus programs whose file description or company shows a peripheral vendor.\n"
                    + "3. For a brand, prefer add_whitelist_keyword with the brand or driver name (at least 2 characters); use add_whitelist_program only for one-off programs. Do not add games, launchers, browsers, chat or download apps; they should be governed during games.\n"
                    + "4. Afterwards call list_whitelist again and confirm the new rules match the intended programs.\n"
                    + "5. Peripheral rules are low risk, so add them directly. Tell me what you added at the end; if I mentioned mouse stutter or broken macros, remind me to try a game.")),

            new McpPromptPreset("audit_library_whitelist",
                () => Lang.Text("检查游戏库和白名单", "Check library and whitelist"),
                () => Lang.Text("检查游戏库和白名单有没有设错，比如把游戏加进了白名单、卡片登记成了启动器，找到后修正。",
                    "Check the library and whitelist for mistakes, such as games added to the whitelist or cards registered to a launcher, and fix them."),
                () => Lang.Text(
                    "任务：检查游戏库和白名单的设置有没有问题，并修正。\n"
                    + "先弄清两者的区别：只有游戏库里的游戏才会被 Pavise 识别和接管优化；白名单是保护名单，里面的程序不会被当成后台压制。把游戏加进白名单不会让游戏变快，往往说明以为白名单就是加速名单，游戏本身反而没进游戏库。\n"
                    + "1. 调用 list_games、list_ignored_games、list_whitelist 和 get_status。\n"
                    + "2. 逐项检查：\n"
                    + "   - 白名单里有游戏（规则路径是游戏本体，或在游戏安装目录里）：确认游戏在游戏库里，不在就用 add_game 加进去，再用 remove_whitelist_rule 从白名单删掉。Steam、WeGame 等游戏平台和启动器留在白名单没问题。\n"
                    + "   - 白名单里有浏览器、视频、下载、聊天等大型软件：它们本来应该在游戏时被压制，列出来问我是不是故意的，我同意再删。\n"
                    + "   - 游戏库卡片登记的是启动器或更新程序，不是真正渲染画面的程序：游戏运行时用 list_running_processes 找 GPU 占用高的进程，再用 set_game_executable 改过来；游戏没在运行就告诉我，等我打开游戏再查。\n"
                    + "   - 同一个游戏有多张卡片、卡片指向的程序已经不存在、真正的游戏进了忽略列表（用 unignore_game 恢复）。\n"
                    + "3. 明确设错的（比如游戏在白名单里）直接修正；拿不准的，或者要删我自己加的普通软件，先问我。\n"
                    + "4. 修完再查一遍，最后列出改了什么，以及还有哪些需要我决定。",
                    "Task: check the game library and whitelist for mistakes and fix them.\n"
                    + "First, the difference: only games in the library are detected and optimized by Pavise; the whitelist is a protection list whose programs are never governed as background. Whitelisting a game does not make it faster and usually means the whitelist was mistaken for a boost list while the game itself is missing from the library.\n"
                    + "1. Call list_games, list_ignored_games, list_whitelist and get_status.\n"
                    + "2. Check each of these:\n"
                    + "   - Games in the whitelist (a rule path that is the game itself or inside its install folder): make sure the game is in the library (add it with add_game if not), then remove the rule with remove_whitelist_rule. Game platforms and launchers such as Steam and WeGame can stay whitelisted.\n"
                    + "   - Large apps in the whitelist such as browsers, video, download or chat apps: they should be governed during games; list them and ask me whether that was intended before removing any.\n"
                    + "   - Library cards registered to a launcher or updater instead of the program that renders: while the game runs, use list_running_processes to find the process with high GPU usage and fix the card with set_game_executable; if the game is not running, tell me and check again once I start it.\n"
                    + "   - Duplicate cards for one game, cards whose program no longer exists, and real games on the ignore list (restore them with unignore_game).\n"
                    + "3. Fix clear mistakes (such as a game in the whitelist) directly; ask me first when unsure or before removing ordinary apps I added myself.\n"
                    + "4. Check again afterwards, then list what you changed and what still needs my decision.")),

        };

        // 交给 MCP 协议层的形式 协议层不依赖界面语言
        internal static McpPrompt[] Prompts
        {
            get
            {
                var prompts = new McpPrompt[All.Length];
                for (int i = 0; i < All.Length; i++)
                {
                    McpPromptPreset preset = All[i];
                    prompts[i] = new McpPrompt(preset.Id, () => preset.Title, () => preset.Summary, () => preset.PromptText);
                }
                return prompts;
            }
        }

        internal static McpPromptPreset Find(string id)
        {
            foreach (McpPromptPreset preset in All)
                if (string.Equals(preset.Id, id, StringComparison.Ordinal)) return preset;
            return null;
        }
    }
}
