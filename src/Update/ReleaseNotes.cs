using System;

namespace PaviseApp
{
    internal static class ReleaseNotes
    {
        private const string SeenKey = "LastSeenNotesVersion";

        public static readonly ReleaseNote[] All = new ReleaseNote[1]
        {
            new ReleaseNote("3.3.2.3", "2026-12-10",
                new[] { "Pavise 免费开源，只有 Windows 版，可以继续用自己喜欢的版本。唯一官网是 https://pavise.club/ ，pavise.com.cn 等仿冒网站在分发带毒盗版，谨防银狐木马。运行时 CPU 一直 100% 请全盘杀毒。笔记本使用时如果卡顿，建议先清灰再用。", "Pavise is free, open source and Windows-only, and you can keep using whichever version you like. The only official site is https://pavise.club/; fake sites such as pavise.com.cn spread pirated copies with malware, so beware of the Silver Fox trojan. If CPU stays at 100% while Pavise runs, do a full antivirus scan. If your laptop stutters while using it, clean out the dust first." },
                new string[][]
                {
                    new[] { "新增「提优范围」：可以只提优关键线程，也可以整个游戏一起提优（默认）；游戏 CPU 实时优先级档位已去掉，最高为高优先级。",
                        "New Boost scope: boost only the key threads, or the whole game (default); the real-time game CPU priority option has been removed, and the highest is now high priority." },
                    new[] { "后台治理把普通后台锁在 3 个逻辑核上并限制磁盘读写，后台重时帧率和 1% Low 都更高，键鼠钩子不受影响；下架「重点压制」和 ACE 压制，反作弊统一只保护。",
                        "Background governance now confines ordinary background programs to 3 logical CPUs and limits their disk I/O, raising frame rate and 1% low under heavy background load without affecting keyboard and mouse hooks; focused suppression and ACE suppression have been retired, and anti-cheats are always protected only." },
                    new[] { "渲染亲和性恢复自动双核，手动选核打开时会预选推荐的核心；固定了亲和性的渲染线程也会按提优范围提优。新增「窗口化游戏优化」开关和 CPU 空闲策略的「禁止空闲」档（只适合锁定全核频率的超频平台）。",
                        "Render affinity brings back automatic dual-core alongside manual selection, which preselects the recommended core; a pinned render thread is also boosted according to Boost scope. Added the Windows optimizations for windowed games switch and a Disable idle CPU idle strategy (only for overclocked platforms with a fixed all-core clock)." },
                    new[] { "启动时按恢复记录还原已下架功能留下的系统改动（前台时间片、NTFS 最后访问时间、视觉效果、8.3 短文件名、Defender 扫描排除、NVIDIA 后台限帧）；记录已丢失的前台时间片和最后访问时间，如果仍是 Pavise 写过的值，就改回 Windows 默认。",
                        "On startup Pavise restores system changes left by retired features (foreground quantum, NTFS last-access updates, visual effects, 8.3 short names, Defender scan exclusions, NVIDIA background frame cap) from their recovery records; where the records are gone and foreground quantum or last-access updates still hold a value Pavise wrote, they are set back to the Windows default." },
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
