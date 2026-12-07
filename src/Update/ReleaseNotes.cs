using System;

namespace PaviseApp
{
    internal static class ReleaseNotes
    {
        private const string SeenKey = "LastSeenNotesVersion";

        public static readonly ReleaseNote[] All = new ReleaseNote[1]
        {
            new ReleaseNote("3.3.2.1", "2026-12-07",
                new[] { "Pavise 免费开源，只有 Windows 版本，可以继续使用自己喜欢的版本。唯一官网是 https://pavise.club/ 。近期 pavise.com.cn 等仿冒网站在分发捆绑病毒的盗版，请勿下载，谨防银狐木马。如果运行 Pavise 时 CPU 占用持续 100%，请立即全盘杀毒。", "Pavise is free and open source, is available only for Windows, and you can keep using whichever version you like. The only official website is https://pavise.club/. Fake sites such as pavise.com.cn are distributing pirated copies bundled with malware. Do not download from them, and beware of the Silver Fox trojan. If CPU usage stays at 100% while Pavise is running, run a full antivirus scan immediately." },
                new string[][]
                {
                    new[] { "Windows 没有给到实时优先级、只给到「高」时，界面显示实际生效的「高」，不再反复重试。设为实时的游戏不再叠加线程提优，避免压住键鼠输入、音频和系统线程。",
                        "When Windows grants only High instead of Realtime priority, Pavise now shows High as the effective level and stops retrying. Games set to Realtime no longer get thread boosting on top, so input, audio and system threads are not starved." },
                    new[] { "线程提优改为游戏运行 120 秒后才开始，避开加载阶段。对局中不再定期重新识别渲染线程；已提优的线程退出时（比如换地图），仍会立即重新识别。",
                        "Thread boosting now starts after the game has run for 120 seconds, skipping the loading phase. Pavise no longer re-identifies the render thread periodically during a match; if a boosted thread exits, for example on a map change, it is still re-identified immediately." },
                    new[] { "修复未启用 Pavise 电源计划时，实验室处理器节能策略与电源恢复在对局中反复切换电源方案，给系统带来额外开销。",
                        "Fixed the laboratory processor idle strategy and power plan recovery repeatedly switching the power scheme during a match when the Pavise power plan is off, which added system overhead." },
                    new[] { "进一步降低 Pavise 自身开销：减少重复的后台进程扫描和空闲进程的优先级查询；更新说明等弹窗切到游戏后停止重绘。",
                        "Pavise uses less CPU itself: fewer repeated background process scans and idle process priority queries, and dialogs such as release notes stop repainting after you switch to the game." }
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
