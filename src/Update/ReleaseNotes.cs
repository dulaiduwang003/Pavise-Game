using System;

namespace PaviseApp
{
    internal static class ReleaseNotes
    {
        private const string SeenKey = "LastSeenNotesVersion";

        public static readonly ReleaseNote[] All = new ReleaseNote[1]
        {
            new ReleaseNote("3.4.0.2", "2026-12-22",
                new[] { "唯一官网 https://pavise.club/", "Only official website  https://pavise.club/" },
                new string[][]
                {
                    new[] { "新增    NVIDIA OpenGL 游戏驱动线程优化，下次启动游戏生效",
                        "New    NVIDIA driver threaded optimization for OpenGL games, effective from the next launch" },
                    new[] { "新增    入局切换美式键盘，退局恢复原输入法",
                        "New    US keyboard during matches; the previous input method returns afterwards" },
                    new[] { "回归    着色器缓存清理，每次清理前确认",
                        "Back    Shader cache cleanup, with a confirmation each time" },
                    new[] { "修复    8 核 CPU 后台绑核不生效",
                        "Fixed    Background core pinning not working on 8-core CPUs" },
                    new[] { "修复    显卡电源设置读取失败时，对局电源计划无法应用",
                        "Fixed    Game power plan not applied when graphics power settings could not be read" },
                    new[] { "优化    核显补帧提示：禁止用于竞技游戏，建议只用于单机游戏",
                        "Improved    iGPU frame generation notice: not for competitive games, recommended for single-player games only" },
                    new[] { "移除    按游戏的 ACE 压制、关闭 CFG 和关闭硬件影子栈 (CET)，升级后自动还原其改动",
                        "Removed    Per-game ACE suppression, CFG disabling and CET Shadow Stack disabling; their changes are restored after upgrading" }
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
