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
                    new[] { "重大更新：新增性能台架。在「系统体检」页切到「性能台架」，对比 Pavise 接管与不接管时的帧率、1% Low、卡顿和输入延迟，结果自动保存。",
                        "Major update: new performance bench. Switch to \"Performance bench\" on the System Checkup page to compare frame rate, 1% low, stutter and input latency with and without Pavise; results are saved automatically." },
                    new[] { "AI 可以通过 MCP 自己跑台架验证调优效果，还能帮你检查外设驱动有没有被压制、游戏库和白名单有没有设错。",
                        "AI tools can run the bench over MCP to verify their tuning, and can check whether peripheral drivers are being governed or the library and whitelist are set up wrong." },
                    new[] { "线程提优开局 3 秒就开始识别，不用再等 2 分钟；稳定后还会找出主逻辑线程一并提优。",
                        "Thread boosting starts identifying threads 3 seconds into a game instead of after 2 minutes, and once stable it also finds and boosts the main logic thread." },
                    new[] { "后台压制更快更省：对局中新启动的后台程序约 2 秒就被压住，以前要 5 到 6 秒，Pavise 自身的开销也更低。",
                        "Background suppression is faster and lighter: a background program started during a game is suppressed in about 2 seconds instead of 5 to 6, and Pavise's own overhead is lower." },
                    new[] { "游戏库每个游戏只留一张卡片，已有的重复卡片点一下就能选保留哪张；改过的游戏名不会再被改回去。",
                        "The library keeps one card per game, and existing duplicates can be resolved with one click; renamed games are no longer renamed back." },
                    new[] { "修复 Intel 12 到 14 代、Ultra 等大小核处理器上电源计划把后台程序挤到性能核的问题，i9-13900K 开着后台负载时帧率从 214 回到 250。",
                        "Fixed the power plan on Intel hybrid processors (12th to 14th gen, Core Ultra) pushing background programs onto the performance cores; with background load an i9-13900K went from 214 back to 250 FPS." },
                    new[] { "修复 Pavise 中途被关闭后，电源计划一直显示「已停止」、不再接管的问题。",
                        "Fixed the power plan staying \"stopped\" and no longer taking over after Pavise was closed partway through applying it." }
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
