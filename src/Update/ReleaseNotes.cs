using System;

namespace PaviseApp
{
    internal static class ReleaseNotes
    {
        private const string SeenKey = "LastSeenNotesVersion";

        public static readonly ReleaseNote[] All = new ReleaseNote[1]
        {
            new ReleaseNote("3.3.2.0", "2026-12-01",
                new[] { "Pavise 免费开源，只有 Windows 版本，可以继续使用自己喜欢的版本。唯一官网是 https://pavise.club/ 。近期 pavise.com.cn 等仿冒网站在分发捆绑病毒的盗版，请勿下载，谨防银狐木马。如果运行 Pavise 时 CPU 占用持续 100%，请立即全盘杀毒。", "Pavise is free and open source, is available only for Windows, and you can keep using whichever version you like. The only official website is https://pavise.club/. Fake sites such as pavise.com.cn are distributing pirated copies bundled with malware. Do not download from them, and beware of the Silver Fox trojan. If CPU usage stays at 100% while Pavise is running, run a full antivirus scan immediately." },
                new string[][]
                {
                    new[] { "优化性能与稳定性。",
                        "Performance and stability improvements." },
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
