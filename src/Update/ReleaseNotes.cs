using System;

namespace PaviseApp
{
    internal static class ReleaseNotes
    {
        private const string SeenKey = "LastSeenNotesVersion";

        public static readonly ReleaseNote[] All = new ReleaseNote[1]
        {
            new ReleaseNote("3.4.0.2", "2026-12-28",
                new[] { "唯一官网 https://pavise.club/", "Only official website  https://pavise.club/" },
                new string[][]
                {
                    new[] { "不推荐小白使用    软件会修改系统、电源和显卡设置。看不懂的选项不要开，拿不准就不要用。",
                        "Not recommended for beginners    Pavise changes system, power and graphics settings. Leave options you do not understand off, and do not use it if you are unsure." },
                    new[] { "不懂就问 AI    软件内置 MCP，在 设置 → AI 里打开后，Claude、Cursor 等 AI 工具就能直接查看和修改软件设置。不知道怎么改，问 AI 就行。",
                        "Not sure? Ask an AI    Pavise has a built-in MCP server. Turn it on in Settings → AI, and AI tools such as Claude and Cursor can view and change its settings. If you do not know what to change, ask the AI." },
                    new[] { "杀毒报毒、下载被拦截    软件没有数字签名，可能会被报毒或拦截。代码已开源，可以自己查看和编译，不放心就不要用。这类问题不再回复。",
                        "Antivirus alerts and blocked downloads    Pavise is not digitally signed, so it may be flagged or blocked. The code is open source and you can review and build it yourself. If you do not trust it, do not use it. These questions are no longer answered." }
                },
                new string[][]
                {
                    new[] { "新增    对局中压制 Windows 更新、扫描等系统维护任务",
                        "New    Windows Update, scans and other maintenance tasks are held back during matches" },
                    new[] { "新增    NVIDIA OpenGL 游戏驱动线程优化，下次启动游戏生效",
                        "New    NVIDIA driver threaded optimization for OpenGL games, effective from the next launch" },
                    new[] { "新增    入局切换美式键盘，退局恢复原输入法",
                        "New    US keyboard during matches; the previous input method returns afterwards" },
                    new[] { "新增    体检提示显示器接在主板接口、内存未开 XMP",
                        "New    Checkup reports a monitor plugged into the motherboard and memory running without XMP" },
                    new[] { "新增    设备中断手动选核支持更多 PCI 设备，并显示只读原因",
                        "New    Manual interrupt core selection supports more PCI devices and shows why a device is read-only" },
                    new[] { "回归    着色器缓存清理，每次清理前确认",
                        "Back    Shader cache cleanup, with a confirmation each time" },
                    new[] { "优化    6 核 12 线程及以下的无小核 CPU，默认不再把后台挤到 3 个线程，减少对游戏的拖累",
                        "Improved    CPUs without E-cores and with up to 12 threads no longer squeeze background apps onto 3 threads by default, which could slow games down" },
                    new[] { "优化    升级后统一关闭各游戏的 NVIDIA 最高性能优先并还原驱动设置，需要时在游戏库里逐个打开",
                        "Improved    NVIDIA Prefer maximum performance is turned off for all games once after upgrading and driver settings are restored; turn it on per game in the library" },
                    new[] { "优化    核显补帧更换算法，快速移动的画面更清楚",
                        "Improved    New iGPU frame generation algorithm with clearer fast motion" },
                    new[] { "优化    核显补帧提示：禁止用于竞技游戏，个别带反作弊的游戏可能因此封禁账号",
                        "Improved    iGPU frame generation notice: not for competitive games; some games with anti-cheat may ban accounts for it" },
                    new[] { "优化    一键预设两档都开启全部系统增强，失败的可以重试",
                        "Improved    Both one-click presets turn on every system enhancement, and failed ones can be retried" },
                    new[] { "优化    手动绑定渲染线程时，优先于游戏自己设置的核心",
                        "Improved    A manually pinned render thread overrides the cores set by the game" },
                    new[] { "优化    后台压制放行更多手柄映射软件和 Xbox 派对语音",
                        "Improved    Background suppression exempts more controller mapping tools and Xbox party chat" },
                    new[] { "修复    8 核 CPU 后台绑核不生效",
                        "Fixed    Background core pinning not working on 8-core CPUs" },
                    new[] { "修复    用户文件夹移到其他盘或用户名特殊时，开机自启等功能失败",
                        "Fixed    Autostart and other features failing with a relocated user folder or an unusual user name" },
                    new[] { "修复    显卡电源设置读取失败时，对局电源计划无法应用",
                        "Fixed    Game power plan not applied when graphics power settings could not be read" },
                    new[] { "修复    显卡超频恢复一直未完成，导致无法再次超频",
                        "Fixed    GPU overclock restore never finishing, which blocked overclocking again" },
                    new[] { "修复    自启副本被删除后，开机自启失效",
                        "Fixed    Autostart no longer working after its startup copy was deleted" },
                    new[] { "修复    显卡曲线压平后重启变形，更新后需重新压平并应用一次",
                        "Fixed    Flattened GPU curve changing shape after a restart; flatten and apply it once more after updating" },
                    new[] { "修复    系统增强重启后仍显示待重启",
                        "Fixed    System enhancements still showing a pending restart after restarting" },
                    new[] { "移除    按游戏的 ACE 压制、关闭 CFG 和关闭硬件影子栈 (CET)，升级后自动还原其改动",
                        "Removed    Per-game ACE suppression, CFG disabling and CET Shadow Stack disabling; their changes are restored after upgrading" },
                    new[] { "移除    后备提优，游戏不允许修改线程优先级时不再处理",
                        "Removed    Fallback thread boost; games that refuse thread priority changes are left alone" }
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
