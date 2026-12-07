using System;

namespace PaviseApp
{
    internal static class ReleaseNotes
    {
        private const string SeenKey = "LastSeenNotesVersion";

        public static readonly ReleaseNote[] All = new ReleaseNote[1]
        {
            new ReleaseNote("3.3.2.1", "2026-12-07",
                new[] { "Pavise 免费开源，只有 Windows 版，可以继续用自己喜欢的版本。唯一官网是 https://pavise.club/ ，pavise.com.cn 等仿冒网站在分发带毒盗版，谨防银狐木马。运行时 CPU 一直 100% 请全盘杀毒。笔记本使用时如果卡顿，建议先清灰再用。", "Pavise is free, open source and Windows-only, and you can keep using whichever version you like. The only official site is https://pavise.club/; fake sites such as pavise.com.cn spread pirated copies with malware, so beware of the Silver Fox trojan. If CPU stays at 100% while Pavise runs, do a full antivirus scan. If your laptop stutters while using it, clean out the dust first." },
                new string[][]
                {
                    new[] { "重大更新：新增 MCP 服务。在设置「AI」页开启后，Claude、Cursor 等 AI 工具可以直接查看和调整 Pavise 的全部功能。默认关闭，只在本机运行。",
                        "Major update: new MCP server. Turn it on in Settings → AI and AI tools such as Claude and Cursor can view and adjust every Pavise feature directly. Off by default and local only." },
                    new[] { "支持所有版本的 Windows 10，系统不支持的功能自动跳过。",
                        "Runs on every version of Windows 10; features your system doesn't support are skipped." },
                    new[] { "线程提优改为开局 120 秒后开始，对局中不再定期重新识别。",
                        "Thread boosting starts 120 seconds into a game and no longer re-identifies threads periodically during a match." },
                    new[] { "实时优先级只拿到「高」时显示实际档位、不再重试；设为实时的游戏不再叠加线程提优。",
                        "When Realtime priority is granted only as High, the actual level is shown and retries stop; Realtime games no longer get thread boosting on top." },
                    new[] { "白名单内置豁免可以按组停用和恢复。",
                        "Built-in whitelist exemptions can be turned off and restored by group." },
                    new[] { "笔记本性能模式支持蓝天（Clevo）模具。",
                        "Laptop performance mode now supports Clevo-based laptops." },
                    new[] { "降低 Pavise 自身开销。",
                        "Pavise uses fewer resources itself." },
                    new[] { "修复未接管电源计划时，对局中反复切换电源方案。",
                        "Fixed the power scheme switching back and forth during matches when Pavise isn't managing the power plan." },
                    new[] { "修复内存清理误判「游戏中」、「自动更新失败」反复弹出，以及多项恢复问题。",
                        "Fixed memory cleanup mistaking a program for a running game, the \"automatic update failed\" notice reappearing, and several recovery issues." },
                    new[] { "移除 3.1 及更早版本留下的旧改动恢复功能。",
                        "Removed the restore feature for changes left by 3.1 and earlier." }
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
