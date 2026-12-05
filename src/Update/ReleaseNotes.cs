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
                    new[] { "游戏库的深度调优支持为每款游戏单独设置 CPU 优先级，默认使用高优先级，也可选择实时。下次进局后，Pavise 会核验实际优先级，并显示生效状态。权限不足时会提示原因。选择实时时不再叠加游戏线程提优，避免压住输入和音频。",
                        "In Library, open Advanced tuning to choose High or Realtime CPU priority for each game. High is the default. Pavise checks the actual priority next session and shows whether it took effect, is awaiting verification, or was denied. With Realtime, game thread boosting is skipped so input and audio are not starved." },
                    new[] { "核显补帧支持 2 倍和 3 倍，可在每款游戏的深度调优中选择。补帧时游戏窗口外不再出现系统的黄色截取边框。",
                        "Integrated GPU frame generation now offers 2x and 3x. Choose the multiplier for each game in Advanced tuning. The yellow capture border no longer appears around the game window." },
                    new[] { "渲染线程识别默认采集画面提交事件，开局首次采样的画面太少时，最快 5 秒后重试。识别成功后，手动模式会使用所选核心。自动双核关闭整核避让时，会先观察 10 秒：渲染线程占游戏 CPU 达到 35% 才绑核，负载分散在很多线程上的游戏只识别、不绑核，之后定期复测。线程提优在游戏启动 2 分钟后开始，避开加载阶段；对局中不再定期采样复查渲染线程，提优线程退出时会重新识别。",
                        "Render thread identification uses frame presentation events by default. If the first sample contains too few frames at startup, Pavise can retry after 5 seconds. Manual mode then uses the selected cores. Automatic dual-core mode with whole-core avoidance off measures for 10 seconds and pins only when the render thread uses at least 35% of the game's CPU; games that spread load across many threads are identified but not pinned, and are measured again periodically. Thread priority boosting starts 2 minutes after the game launches to stay clear of loading, and Pavise no longer samples periodically during a match to recheck the render thread; it identifies again when a boosted thread exits." },
                    new[] { "设置新增「鸣谢」页，展示作者、代码贡献者和支持者，名单随官网更新。",
                        "Settings adds a Credits tab listing the author, code contributors and supporters. The list updates from the website." },
                    new[] { "设置新增「关闭更新检查」，开启后不再检查新版本，也不显示任何更新提示，仍可在关于页手动检查与更新。",
                        "Settings adds Turn off update checks. When on, Pavise stops checking for new versions and shows no update prompts. You can still check and update manually on the About page." },
                    new[] { "「维护」页并入「常规」页。",
                        "The Maintenance tab is merged into General." },
                    new[] { "渲染线程绑核和普通线程清核分开处理，修复长时间对局后绑核失效。",
                        "Render thread pinning and ordinary thread core clearing are now handled separately, fixing pinning that stopped working in long matches." },
                    new[] { "清核改为整批记录和恢复，减少磁盘写入；新线程每 3 秒补扫一次。",
                        "Core clearing now records and restores threads in batches with fewer disk writes, and new threads are picked up every 3 seconds." },
                    new[] { "重点压制的 CPU 硬上限统一为整机 CPU 时间的 0.01%。",
                        "Focused suppression now uses a hard CPU cap of 0.01% of total system CPU time on every PC." },
                    new[] { "ReBAR 大小上限按驱动的 64 位类型写入，兼容旧的 32 位值，可选 1 GB 或 1.5 GB。",
                        "The ReBAR size limit is written as the driver's 64-bit value, older 32-bit values are still read, and 1 GB or 1.5 GB can be selected." },
                    new[] { "系统增强的虚拟化项按系统实际状态显示，被策略或 UEFI 拦下时写明原因；应用失败时可直接关闭开关，或点状态文字重试。",
                        "Virtualization items in System enhancements show the actual system state and say when a policy or UEFI blocks them. When applying fails, you can switch the item off or click the status text to retry." },
                    new[] { "游戏库保存失败时只还原并退出，不再清空数据；文件读不了时先询问，同意后备份旧库再新建。",
                        "If the Library fails to save, Pavise restores it and exits instead of clearing data. If the file cannot be read, Pavise asks first and, once you agree, backs up the old library before creating a new one." },
                    new[] { "英雄联盟相关后台线程改为按需启动。",
                        "League of Legends background threads now start only when needed." },
                    new[] { "概览 GPU 占用读取失败和线程识别未通过改为普通日志，不再标为警告。",
                        "Overview GPU usage read failures and unsuccessful thread identification are now logged as normal entries instead of warnings." },
                    new[] { "修复部分 Windows 版本无法查询电源节流豁免时没有提升计时器精度。",
                        "Fixed timer resolution not being raised on Windows versions that cannot query the power throttling exemption." },
                    new[] { "降低 Pavise 自身开销：对局中后台扫描不再重复处理同一份进程快照，设置读取改为缓存，空闲时减少注册表和磁盘检查，概览动画降到 30 帧，更新说明等弹窗切到游戏后停止重绘。",
                        "Pavise uses less CPU itself: background sweeps in a match no longer reprocess the same process snapshot, settings reads are cached, idle registry and disk checks are reduced, the overview animation runs at 30 fps, and dialogs such as the release notes stop repainting once you switch to the game." },
                    new[] { "修复未启用 Pavise 电源计划时，实验室处理器节能策略与电源恢复在对局中反复切换电源方案，造成系统额外开销。",
                        "Fixed the laboratory processor idle strategy and power plan recovery repeatedly switching the power scheme during a match when the Pavise power plan is off, which added system overhead." },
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
