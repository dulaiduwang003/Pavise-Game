using System;

namespace PaviseApp
{
    internal static class ReleaseNotes
    {
        private const string SeenKey = "LastSeenNotesVersion";

        public static readonly ReleaseNote[] All = new ReleaseNote[1]
        {
            new ReleaseNote("3.3.2.2", "2026-12-11",
                new[] { "Pavise 免费开源，只有 Windows 版，可以继续用自己喜欢的版本。唯一官网是 https://pavise.club/ ，pavise.com.cn 等仿冒网站在分发带毒盗版，谨防银狐木马。运行时 CPU 一直 100% 请全盘杀毒。笔记本使用时如果卡顿，建议先清灰再用。", "Pavise is free, open source and Windows-only, and you can keep using whichever version you like. The only official site is https://pavise.club/; fake sites such as pavise.com.cn spread pirated copies with malware, so beware of the Silver Fox trojan. If CPU stays at 100% while Pavise runs, do a full antivirus scan. If your laptop stutters while using it, clean out the dust first." },
                new string[][]
                {
                    new[] { "后台治理把普通后台锁在 3 个逻辑核上并限制磁盘读写，对局中新启动的后台程序约 2 秒就被压住，后台重时帧率和 1% Low 都更高，键鼠钩子不受影响；下架「重点压制」和 ACE 压制，反作弊统一只保护。",
                        "Background governance now confines ordinary background programs to 3 logical CPUs and limits their disk I/O, suppresses background programs started during a game in about 2 seconds, and raises frame rate and 1% low under heavy background load without affecting keyboard and mouse hooks; focused suppression and ACE suppression have been retired, and anti-cheats are always protected only." },
                    new[] { "新增「提优范围」，在深度调优里逐游戏选择只提优关键线程或整个游戏（默认）；线程提优开局 3 秒就开始识别，稳定后还会找出主逻辑线程一并提优；游戏 CPU 实时优先级档位已去掉，最高为高优先级。",
                        "New Boost scope, chosen per game in Advanced tuning: boost only the key threads or the whole game (default); thread boosting starts identifying threads 3 seconds into a game and, once stable, also boosts the main logic thread; the real-time game CPU priority option has been removed, and the highest is now high priority." },
                    new[] { "渲染亲和性提供自动双核和手动两种模式，手动选核打开时会预选推荐的核心；修复 Intel 12 到 14 代、Ultra 等大小核处理器上电源计划把后台程序挤到性能核的问题。",
                        "Render affinity offers automatic dual-core and manual modes, and manual selection preselects the recommended core; fixed the power plan on Intel hybrid processors (12th to 14th gen, Core Ultra) pushing background programs onto the performance cores." },
                    new[] { "新增逐游戏显示设置，对局时自动切换刷新率、分辨率和 HDR，退局或异常退出后还原；游戏配置可以导出导入；AI 可以通过 MCP 创建设置检查点并回滚；概况显示温度和功耗。",
                        "New per-game display settings switch refresh rate, resolution and HDR during a game and restore them after the game or an unexpected exit; game configurations can be exported and imported; AI tools can create setting checkpoints and roll back over MCP; the overview shows temperature and power." },
                    new[] { "新增繁体中文界面；新增「窗口化游戏优化」开关；CPU 空闲策略新增「禁止空闲」档，只适合锁定全核频率的超频平台。",
                        "Added Traditional Chinese; added the Windows optimizations for windowed games switch; the CPU idle strategy adds Disable idle, intended only for overclocked platforms with a fixed all-core clock." },
                    new[] { "修复待机内存清理按错误的数值判断阈值、系统增强开了快速启动后一直显示「待重启」、Pavise 中途被关闭后电源计划不再接管；游戏库每个游戏只留一张卡片，并能识别 Xbox 自定义库目录和 EA app 安装的游戏；MCP 服务加固；启动时还原已下架功能留下的系统改动。",
                        "Fixed standby memory cleanup judging its threshold from the wrong value, system enhancements staying \"restart pending\" with Fast Startup on, and the power plan no longer taking over after Pavise was closed partway; the library keeps one card per game and finds games in custom Xbox library folders and from the EA app; the MCP service is hardened; on startup Pavise restores system changes left by retired features." },
                    new[] { "内置保护补充国内外常用输入法和同方模具笔记本控制中心，避免被后台压制。",
                        "Built-in protection now covers common input methods and the Tongfang laptop control center so they are not suppressed." }
                }),

        };

        public static ReleaseNote Current
        {
            get
            {
                ReleaseNote[] all = All;
                foreach (ReleaseNote releaseNote in all)
                {
                    if (string.Equals(releaseNote.Version, App.Version, StringComparison.OrdinalIgnoreCase))
                    {
                        return releaseNote;
                    }
                }
                return null;
            }
        }

        public static bool HasUnseen
        {
            get
            {
                return !string.Equals(Settings.LoadStr(SeenKey, ""), App.Version, StringComparison.OrdinalIgnoreCase);
            }
        }

        public static bool MarkSeen()
        {
            string saved;
            return Settings.SaveStrDurable(SeenKey, App.Version)
                && Settings.TryLoadStr(SeenKey, out saved)
                && string.Equals(saved, App.Version, StringComparison.OrdinalIgnoreCase);
        }
    }
}
