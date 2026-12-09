using System;

namespace PaviseApp
{
    internal static class ReleaseNotes
    {
        private const string SeenKey = "LastSeenNotesVersion";

        public static readonly ReleaseNote[] All = new ReleaseNote[1]
        {
            new ReleaseNote("3.3.2.2", "2026-12-08",
                new[] { "Pavise 免费开源，只有 Windows 版，可以继续用自己喜欢的版本。唯一官网是 https://pavise.club/ ，pavise.com.cn 等仿冒网站在分发带毒盗版，谨防银狐木马。运行时 CPU 一直 100% 请全盘杀毒。笔记本使用时如果卡顿，建议先清灰再用。", "Pavise is free, open source and Windows-only, and you can keep using whichever version you like. The only official site is https://pavise.club/; fake sites such as pavise.com.cn spread pirated copies with malware, so beware of the Silver Fox trojan. If CPU stays at 100% while Pavise runs, do a full antivirus scan. If your laptop stutters while using it, clean out the dust first." },
                new string[][]
                {
                    new[] { "重大更新：新增性能台架。在「系统体检」页切到「性能台架」，用一段第一人称竞技场枪战，对比 Pavise 接管与不接管时的帧率、1% Low、卡顿和输入延迟，每次结果自动保存为测试记录。",
                        "Major update: new performance bench. Switch to \"Performance bench\" on the System Checkup page to run a first-person arena shootout and compare frame rate, 1% low, stutter and input latency with and without Pavise; every result is saved as a record." },
                    new[] { "AI 可以通过 MCP 启动台架、读取测试记录，用调优前后的数据说明效果。",
                        "AI tools can start the bench and read its records over MCP, so they can show the effect of tuning with before-and-after data." },
                    new[] { "线程提优改为开局 3 秒后开始识别，不用再等 2 分钟。加载期间认不出不算失败，加载结束后会再确认一次认对了没有。",
                        "Thread boosting now starts identifying threads 3 seconds into a game instead of waiting 2 minutes. Failing to identify during loading no longer counts against it, and the result is confirmed once after loading." },
                    new[] { "线程提优在提交画面的线程稳定约 30 秒后，会再找出主逻辑线程一并提优，整局只找一次。",
                        "About 30 seconds after the presenting thread is boosted and stable, thread boosting also finds the main logic thread and boosts it; this happens once per game." },
                    new[] { "后台压制反应更快：对局中新启动的后台程序约 2 秒就被压住，以前要 5 到 6 秒。同时降低了 Pavise 自身在对局中的开销：程序退出和系统服务启动不再触发全系统重扫，反复改回设置的程序不再每 4 秒重压一次。",
                        "Background suppression reacts faster: a background program started during a game is suppressed in about 2 seconds instead of 5 to 6. Pavise's own overhead during a game is also lower: program exits and system service starts no longer trigger a full rescan, and programs that keep undoing their settings are no longer re-suppressed every 4 seconds."},
                    new[] { "游戏库每个游戏只保留一张卡片：添加和已有卡片在同一个安装目录的程序时，会问你是换掉那张卡片的登记程序、仍然单独添加，还是不添加；已有的重复卡片会在游戏数量旁提示，点一下选一张保留。改过的游戏名不会再被自动改回去。",
                        "The library keeps one card per game: adding a program from the same install folder as an existing card asks whether to switch that card's registered program, add it separately anyway, or skip it. Existing duplicate cards are flagged next to the game count; click to pick the one to keep. Renamed games are no longer renamed back automatically."},
                    new[] { "修复 Intel 12 到 14 代、Ultra 等大小核处理器上，由软件调度的电源计划把后台程序也挤到性能核、和游戏抢核的问题，改为交给系统自动调度。i9-13900K 实测开着后台负载时帧率从 214 回到 250，1% Low 和 0.1% Low 比高性能计划还高。",
                        "Fixed the Pavise-managed power plan on Intel hybrid processors (12th to 14th gen, Core Ultra) pushing background programs onto the performance cores, where they competed with the game; hybrid scheduling is now left to Windows. On an i9-13900K with background load, frame rate went from 214 back to 250, with 1% and 0.1% lows above the High Performance plan." },
                    new[] { "性能台架更接近真实游戏：加入固定的逻辑、AI 和骨骼动画计算，CPU 被后台抢走就会掉帧，调度和后台压制的差别才测得出来；「不接管」改为纯净基线，Pavise 运行中的功能全部暂停，被测程序从普通优先级启动，需要重启才能撤销的系统增强会在记录里注明。",
                        "The performance bench is closer to a real game: it now does a fixed amount of game logic, AI and skeletal animation work, so losing CPU time to background programs costs frames and scheduling and background suppression become measurable. \"Off\" runs are now a clean baseline with all running Pavise features paused, the test program starts at normal priority, and system enhancements that need a restart to undo are noted in the record." }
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
