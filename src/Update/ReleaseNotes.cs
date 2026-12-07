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
                        "Pavise uses less CPU itself: fewer repeated background process scans and idle process priority queries, and dialogs such as release notes stop repainting after you switch to the game." },
                    new[] { "白名单里语音、直播、覆盖层、加速器四组内置豁免可以单独停用和恢复，停用后按普通后台规则处理；系统、反作弊、安全等保护仍锁定。白名单列表改为新的行样式，手动添加的规则显示程序图标。",
                        "In the Whitelist, the voice, streaming, overlay and accelerator built-in exemptions can now be turned off and restored individually; turned-off groups follow normal background rules. System, anti-cheat and security protection stay locked. The whitelist list has a new row layout, and manually added rules show the program icon." },
                    new[] { "笔记本厂商性能模式支持蓝天（Clevo）模具笔记本：开启后才加载原厂 InsydeDCHU 驱动切换性能档，退局恢复原档。",
                        "Laptop vendor performance mode now supports Clevo-based laptops: the OEM InsydeDCHU driver is loaded only after you turn the feature on, switches the performance mode during matches and restores the original mode afterwards." },
                    new[] { "修复多项恢复问题：关闭 CFG 后准确还原原有设置；卸载时一并清理残留的 NVIDIA 显卡设置；掌机模式下移除电源计划不再总是失败；能耗统计读取的通道修正。",
                        "Fixed several recovery issues: the original setting is restored exactly after turning off CFG, uninstalling also clears leftover NVIDIA driver settings, removing power plans no longer always fails in handheld mode, and energy readings use the correct channel." },
                    new[] { "修复内存清理把后台同名但不在游戏目录里的程序误判为「游戏中」，只能清理 Pavise 自身内存；改为和主界面一样按完整路径识别游戏。修复自动更新在替换程序前失败后，即使已手动更新，每次启动仍弹出「自动更新失败」提示。",
                        "Fixed memory cleanup treating a background program with the same name as a game, but outside the game folder, as a running game and cleaning only Pavise's own memory; games are now matched by full path, the same as on the main screen. Fixed the \"automatic update failed\" notice appearing at every startup, even after a manual update, when an automatic update had stopped before replacing the program." }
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
