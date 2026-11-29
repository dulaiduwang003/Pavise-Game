using System;

namespace PaviseApp
{
    internal static class ReleaseNotes
    {
        private const string SeenKey = "LastSeenNotesVersion";

        public static readonly ReleaseNote[] All = new ReleaseNote[1]
        {
            new ReleaseNote("3.3.1.7", "2026-11-27",
                new[] { "Pavise 免费开源，只有 Windows 版本，可以继续使用自己喜欢的版本。唯一官网是 https://pavise.club/ 。近期 pavise.com.cn 等仿冒网站在分发捆绑病毒的盗版，请勿下载，谨防银狐木马。如果运行 Pavise 时 CPU 占用持续 100%，请立即全盘杀毒。", "Pavise is free and open source, is available only for Windows, and you can keep using whichever version you like. The only official website is https://pavise.club/. Fake sites such as pavise.com.cn are distributing pirated copies bundled with malware. Do not download from them, and beware of the Silver Fox trojan. If CPU usage stays at 100% while Pavise is running, run a full antivirus scan immediately." },
                new string[][]
                {
                    new[] { "后台治理简化为一个开关。普通后台不再设 CPU 或磁盘速率上限，开启后台治理即可使用重点压制。",
                        "Background governance now has a single switch. Ordinary background processes have no CPU or disk rate caps. Focused suppression works while background governance is enabled." },
                    new[] { "自动双核和手动渲染亲和性改用完整采样识别渲染线程，系统采样名额被占用时直接提示，名额恢复后自动补做。",
                        "Auto dual core and manual render affinity identify the render thread with full capture again. When system capture slots are taken, the feature reports it and retries once a slot frees up." },
                    new[] { "渲染线程亲和性的渲染单核改为自动双核，自动选两颗最合适的物理核固定渲染线程，已存的设置自动沿用。",
                        "Render thread affinity replaces Single render core with Auto dual core, which pins the render thread to the two most suitable physical cores. Saved settings carry over." },
                    new[] { "支持识别 Vulkan 和 OpenGL 游戏的渲染线程。",
                        "Render threads in Vulkan and OpenGL games can now be identified." },
                    new[] { "采样期间切出游戏会作废本次采样，回到游戏后重新采集。",
                        "Switching away from the game during sampling discards that sample and samples again after you return." },
                    new[] { "渲染线程亲和性识别失败后每 30 秒重试，直到识别成功；切屏不再消耗线程提优的识别次数。",
                        "Render thread affinity retries identification every 30 seconds until it succeeds, and switching away no longer uses up thread boost identification attempts." },
                    new[] { "游戏线程提优直接轻量采集画面提交事件。采样中断后，游戏返回前台并稳定 5 秒才重试。",
                        "Game thread boost uses lightweight frame-presentation sampling. After an interruption it retries once the game has been back in the foreground for 5 seconds." },
                    new[] { "ACE 反作弊压制恢复为按物理核分配两个核心。",
                        "ACE suppression again places ACE on two physical cores." },
                    new[] { "核心调度页用灰色 ACE 和绿色 REN 标签标出 ACE 与渲染线程所在的逻辑处理器。",
                        "Core Scheduling marks the logical processors used by ACE and the render thread with gray ACE and green REN labels." },
                    new[] { "游戏库深度调优的功能失败时在对应行显示原因。",
                        "Advanced tuning in the Library shows the failure reason on the affected row." },
                    new[] { "系统增强改为「调整」按钮，弹窗内 11 个开关可单独开关，不再弹风险确认。",
                        "System enhancements now opens an Adjust dialog with 11 individual switches and no risk confirmation." },
                    new[] { "旧版应用失败的系统增强项显示「点击重试」，点一下即重新应用。",
                        "System enhancements that failed to apply in an earlier version show Click to retry and apply again with one click." },
                    new[] { "英雄联盟卡片的专属优化改为「压制家族进程」，移到「对局真无头」右侧。",
                        "The League of Legends card's dedicated option is now Suppress family processes, next to Headless match." },
                    new[] { "加固 DLL 加载路径。",
                        "DLL loading paths are hardened." },
                    new[] { "修复其他程序存在 Windows 安全逐程序设置时控制流防护显示执行失败。",
                        "Fixed Control Flow Guard reporting a failure when another program has a per-program Windows Security setting." },
                    new[] { "修复核心独占的线程提示被误标为失败。",
                        "Fixed the Exclusive cores thread note being labeled as a failure." },
                    new[] { "修复游戏会话结束和程序退出时的若干恢复稳定性问题。",
                        "Fixed several recovery stability issues when a game session ends or Pavise exits." },
                    new[] { "急救脚本修复多处恢复问题。",
                        "Fixed several restore issues in the rescue script." },
                    new[] { "整理日志，减少重复和无意义的警告与错误。",
                        "Cleaned up the log and reduced repeated or meaningless warnings and errors." },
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
