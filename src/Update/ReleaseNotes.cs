using System;

namespace PaviseApp
{
    internal static class ReleaseNotes
    {
        private const string SeenKey = "LastSeenNotesVersion";

        public static readonly ReleaseNote[] All = new ReleaseNote[1]
        {
            new ReleaseNote("3.4.0.1", "2026-12-20",
                new[] { "唯一官网 https://pavise.club/", "Only official website  https://pavise.club/" },
                new string[][]
                {
                    new[] { "新增    依赖链加速、键鼠响应保护",
                        "New    Dependency boosting and mouse and keyboard input protection" },
                    new[] { "新增    设备中断手动分配",
                        "New    Manual device interrupt assignment" },
                    new[] { "新增    显卡超频、风扇曲线、超频配置与保护",
                        "New    GPU overclocking, fan curves, profiles and safeguards" },
                    new[] { "新增    体检评分与结果摘要",
                        "New    Checkup score and summary" },
                    new[] { "新增    按游戏设置 ACE 压制",
                        "New    Per-game ACE suppression" },
                    new[] { "回归    计时器恒定节拍",
                        "Back    Constant timer tick" },
                    new[] { "回归    一键配置、推荐与极限预设",
                        "Back    One-click setup with Recommended and Extreme presets" },
                    new[] { "优化    游戏线程提优、渲染线程亲和性、后台调度",
                        "Improved    Game thread boost, render thread affinity and background scheduling" },
                    new[] { "优化    设备中断分配与恢复",
                        "Improved    Interrupt assignment and restore" },
                    new[] { "优化    显卡伪装、GPU 占用率监测、核显补帧",
                        "Improved    GPU name changes, GPU usage monitoring and iGPU frame generation" },
                    new[] { "优化    对局电源计划、手动清理内存、NVIDIA 最高性能优先",
                        "Improved    Game power plan, manual memory cleanup and NVIDIA Prefer maximum performance" },
                    new[] { "优化    游戏库、进程规则、游戏识别",
                        "Improved    Game Library, Process Rules and game detection" },
                    new[] { "移除    渲染线程自动双核、后台 CPU 硬限额",
                        "Removed    Auto dual core for rendering and the background CPU cap" },
                    new[] { "移除    实验室显卡锁频、功耗墙拉满、NVIDIA 着色器缓存无上限",
                        "Removed    Lab GPU clock lock, maximum power limit and unlimited NVIDIA shader cache" },
                    new[] { "移除    EPP 功耗让路、网卡低延迟模式、NVIDIA 低延迟，升级后自动还原其改动；手动着色器缓存清理一并移除",
                        "Removed    EPP power yield, low-latency network adapter mode and NVIDIA low latency; their changes are restored after upgrading; manual shader cache cleanup is also removed" }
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
