using System;

namespace PaviseApp
{
    internal static class ReleaseNotes
    {
        private const string SeenKey = "LastSeenNotesVersion";

        public static readonly ReleaseNote[] All = new ReleaseNote[1]
        {
            new ReleaseNote("3.4.0.0", "2026-12-15",
                new[] { "Pavise 免费开源，只有 Windows 版，可以继续用自己喜欢的版本。唯一官网是 https://pavise.club/ ，pavise.com.cn 等仿冒网站在分发带毒盗版，谨防银狐木马。运行时 CPU 一直 100% 请全盘杀毒。笔记本使用时如果卡顿，建议先清灰再用。", "Pavise is free, open source and Windows-only, and you can keep using whichever version you like. The only official site is https://pavise.club/; fake sites such as pavise.com.cn spread pirated copies with malware, so beware of the Silver Fox trojan. If CPU stays at 100% while Pavise runs, do a full antivirus scan. If your laptop stutters while using it, clean out the dust first." },
                new string[][]
                {
                    new[] { "「游戏线程提优」加入依赖链加速，在前台持续高负载时更早识别主逻辑线程。一条或两条工作线程反复排队、拖慢画面提交时，可将它们从普通优先级提高一级。相关核心持续空闲后逐条撤回。",
                        "Game thread boost detects the main logic thread earlier under sustained foreground load. Dependency boosting can raise one or two worker threads from Normal to Above Normal when they repeatedly wait for CPU time and delay frame submission. Each boost ends when the affected CPUs stay mostly idle." },
                    new[] { "渲染亲和性「自动双核」新增高负载分组。混合架构 CPU 在高负载时，可为渲染和主逻辑线程各分配两颗不同的性能核。负载降低后自动解除分组。其他游戏线程保持原范围。",
                        "On busy hybrid CPUs, Auto dual core can give the render and main threads separate pairs of performance cores. Both return to their original ranges when load drops. Other game threads keep their CPU ranges." },
                    new[] { "取消开发版的后台 CPU 硬限额。开局锁核避开游戏选用和渲染预留的整颗物理核。若所选 E 核与游戏共用 L2 缓存且有合适的备用簇，后台会换簇。可用逻辑核不足 3 个时，采用优先级和磁盘限速。已识别且继续运行的键鼠工具获得输入响应保护。",
                        "The development CPU quota has been removed. Background pinning avoids entire physical cores used by the game or reserved for rendering. Background tasks can move to a suitable E-core cluster to avoid sharing L2 cache with the game. If fewer than three logical CPUs remain, Pavise applies priority and disk limits. Recognized mouse and keyboard utilities that keep running receive input protection." },
                    new[] { "「设备中断」提供逐核 ISR/DPC 观测和 ETW 采集开销自动对照。选核建议来自台架实测。MCP 可启动、查询和取消测试。设备分配与恢复需本机确认，重启后可核验落点。通过 MCP 应用或恢复网卡低延迟设置也需要确认。",
                        "The Device Interrupts page shows ISR and DPC activity by CPU and can compare ETW collection overhead automatically. CPU suggestions use benchmark measurements. MCP can start, query and cancel tests. Device assignments and restores require local confirmation. Placement can be verified after restarting. MCP also requires confirmation to apply or restore network adapter latency settings." },
                    new[] { "新增「超频」页，可实时查看温度、频率和功耗。根据 NVIDIA 或 AMD 显卡的驱动支持情况，可调节核心、显存、功耗和风扇曲线，保存 5 套配置，也可通过 MCP 调整。",
                        "The new Overclock page shows live temperature, clock speeds and power draw. Depending on your NVIDIA or AMD driver, you can tune core and memory clocks, power limits and fan curves. Save up to five profiles or adjust settings through MCP." },
                    new[] { "其他软件更改已核验的超频参数时，Pavise 会提示并重新应用这些参数。持续冲突时会降低重试频率。异常退出后，下次启动会尝试恢复原值并暂停超频。换卡或使用未绑定显卡的旧配置时需手动应用。首次进入「超频」页会提示确认风险。",
                        "If another app changes verified GPU settings, Pavise alerts you and reapplies them. Persistent conflicts slow down retries. After an unexpected exit, Pavise attempts recovery and pauses overclocking on the next launch. Apply settings manually after a GPU change or when using an unbound profile. The Overclock page asks you to acknowledge the risks on your first visit." },
                    new[] { "「一键配置」回归，提供「推荐」和「极限」两套预设。应用前可逐项对比新旧设置、查看影响和重启要求，重启后仍可撤销。移除实验室的显卡锁频和功耗墙拉满选项，极限预设也取消这两项。启动时可按旧版记录还原已下架的设置，并提示还原结果。",
                        "One-click setup returns with Recommended and Extreme presets. Review the settings changes, their effects and restart requirements before applying. You can undo a preset even after a restart. The lab no longer locks the GPU clock or raises the power limit. The Extreme preset drops both settings. On startup, Pavise can restore retired settings from earlier recovery records and show the result." },
                    new[] { "显卡伪装遇到驱动无法重启时，会尝试列出占用显卡的程序或 Hyper-V 虚拟机，关闭后可直接重试。概况页读取 GPU 占用率短暂失败后会自动重试。",
                        "If a GPU name change requires a driver restart and Windows blocks it, Pavise looks for apps or Hyper-V virtual machines using the GPU. Close them and retry. The Overview page also retries temporary GPU usage read failures." },
                    new[] { "对局电源计划沿用原计划的 USB、PCIe、硬盘和无线网卡节能设置，减少部分扩展坞上 2.4 GHz 无线鼠标受到的干扰。手动清理内存时，改按实际游戏会话判断是否正在对局。",
                        "The game power plan keeps your USB, PCIe, disk and Wi-Fi power settings to reduce interference with 2.4 GHz mice on some docks. Manual memory cleanup now checks for an active game session." },
                    new[] { "体检页新增评分和结果摘要，显示已核验项与需关注的问题，并支持刷新修复结果。",
                        "The checkup page adds a score and results summary, with verified checks and issues that need attention. Results can be refreshed after applying a fix." },
                    new[] { "核显补帧优先呈现游戏原帧。捕获帧率接近屏幕刷新率时，自动隐藏覆盖层并暂停补帧。帧率回落且显示有余量时自动恢复。",
                        "Integrated GPU frame generation prioritizes original frames. When the capture rate approaches the display refresh rate, Pavise hides the overlay and pauses frame generation. Frame generation resumes once the frame rate drops enough to leave room for extra frames." },
                    new[] { "游戏库和进程规则页调整了布局。游戏识别增加进程索引，复用已核验的进程身份，减少重复检查。",
                        "The Game Library and Process Rules pages have updated layouts. Game detection now uses an index to reuse verified process identities and reduce repeated checks." }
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
