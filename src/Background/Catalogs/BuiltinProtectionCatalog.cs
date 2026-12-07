using System;
using System.Collections.Generic;

namespace PaviseApp
{
    // 一个内置保护域的登记项 判定字段只读 可在后台线程调用
    internal sealed class BuiltinProtectionGroup
    {
        internal string Id;

        // (进程名, 映像路径) -> 是否属于本组；null 表示只展示不判定
        internal Func<string, string, bool> Match;

        // 是否进入 FamilyBoundary.CatalogProtected 的运行期聚合
        internal bool RuntimeProtected;

        // true = 用户可停用该组；false = 锁定组
        internal bool Editable;

        // 焦点阻塞原因后缀；null 表示不参与焦点分类
        internal string FocusReason;

        // 本组的数据来源类型 漏接自检据此判断目录类是否已登记
        internal Type[] Sources;
    }

    // 内置保护域的单一登记表 白名单行、运行期聚合与焦点原因都从这里派生
    internal static class BuiltinProtectionCatalog
    {
        // 平台启动器名单只在焦点判定里用 原在 GameMode.BackgroundFocus 内
        private static readonly HashSet<string> PlatformFocusClients = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "EpicGamesLauncher", "EpicWebHelper", "EADesktop", "EABackgroundService", "EALauncher", "Origin",
            "UbisoftConnect", "UbisoftGameLauncher", "upc", "Battle.net", "Battle.net Helper", "BlizzardBrowser",
            "GalaxyClient", "GalaxyClient Helper", "RockstarGamesLauncher", "SocialClubHelper", "RiotClientServices",
            "RiotClientUx", "RiotClientUxRender", "XboxPcApp", "GamingApp", "HoYoPlay", "Playnite.DesktopApp", "Playnite.FullscreenApp",
            "Amazon Games", "AmazonGames", "itch", "Garena", "GarenaPlatform", "NexonLauncher", "NGM",
            "PURPLE", "DMMGamePlayer", "DMMGamePlayerFastLauncher", "NetEaseGameLauncher"
        };

        // 数组顺序 = 焦点判定优先级（先命中先返回） 运行期聚合与顺序无关
        internal static readonly BuiltinProtectionGroup[] Groups = new BuiltinProtectionGroup[]
        {
            new BuiltinProtectionGroup
            {
                Id = "anticheat",
                Match = delegate(string name, string path) { return AntiCheatCatalog.IsAntiCheatProcess(name, path); },
                RuntimeProtected = true,
                FocusReason = "anticheat",
                Sources = new Type[] { typeof(AntiCheatCatalog) }
            },
            new BuiltinProtectionGroup
            {
                Id = "platform",
                Match = delegate(string name, string path) { return IsPlatformClient(name); },
                RuntimeProtected = false,
                FocusReason = "platform",
                Sources = new Type[] { typeof(PlatformRuntimePolicy) }
            },
            new BuiltinProtectionGroup
            {
                Id = "voice",
                Match = delegate(string name, string path) { return VoiceChatCatalog.IsVoiceChatProcess(name, path); },
                RuntimeProtected = true,
                Editable = true,
                FocusReason = "voice",
                Sources = new Type[] { typeof(VoiceChatCatalog) }
            },
            new BuiltinProtectionGroup
            {
                Id = "streaming",
                Match = delegate(string name, string path) { return StreamingToolCatalog.IsStreamingToolProcess(name, path); },
                RuntimeProtected = true,
                Editable = true,
                FocusReason = "streaming",
                Sources = new Type[] { typeof(StreamingToolCatalog) }
            },
            new BuiltinProtectionGroup
            {
                Id = "overlay",
                Match = delegate(string name, string path) { return OverlayMatch(name, path); },
                RuntimeProtected = false,
                Editable = true,
                FocusReason = "overlay",
                Sources = new Type[] { typeof(OverlayHostCatalog) }
            },
            new BuiltinProtectionGroup
            {
                Id = "peripheral",
                Match = delegate(string name, string path) { return PeripheralCatalog.IsInputChainProcess(name, path); },
                RuntimeProtected = true,
                FocusReason = "peripheral",
                Sources = new Type[] { typeof(PeripheralCatalog) }
            },
            new BuiltinProtectionGroup
            {
                Id = "hardware",
                // 硬件控制与外设共用同一个焦点原因 与改前代码一致
                Match = delegate(string name, string path) { return HardwareControlCatalog.IsHardwareControlProcess(name); },
                RuntimeProtected = true,
                FocusReason = "peripheral",
                Sources = new Type[] { typeof(HardwareControlCatalog) }
            },
            new BuiltinProtectionGroup
            {
                Id = "security",
                Match = delegate(string name, string path) { return SecurityProductCatalog.IsSecurityProduct(path); },
                RuntimeProtected = true,
                FocusReason = "security",
                Sources = new Type[] { typeof(SecurityProductCatalog) }
            },
            new BuiltinProtectionGroup
            {
                Id = "accelerator",
                Match = delegate(string name, string path) { return NetAcceleratorCatalog.IsAcceleratorLikeName(name) || NetAcceleratorCatalog.IsAcceleratorLikePath(path); },
                RuntimeProtected = true,
                Editable = true,
                FocusReason = "accelerator",
                Sources = new Type[] { typeof(NetAcceleratorCatalog) }
            },
            new BuiltinProtectionGroup
            {
                Id = "roster",
                Match = delegate(string name, string path) { return SelfProtectedRoster.Contains(name); },
                RuntimeProtected = false,
                FocusReason = "whitelist",
                Sources = new Type[] { typeof(SelfProtectedRoster), typeof(ProtectedGameRoster) }
            },
            new BuiltinProtectionGroup
            {
                Id = "wegame",
                Match = delegate(string name, string path) { return WeGameRuntimeProtection.IsCriticalRuntime(name, path); },
                RuntimeProtected = true,
                FocusReason = null,
                Sources = new Type[] { typeof(WeGameRuntimeProtection) }
            }
        };

        private static bool IsPlatformClient(string name)
        {
            return PlatformRuntimePolicy.RuntimePlatform(name) != null || PlatformFocusClients.Contains(name);
        }

        private static BuiltinProtectionGroup FindGroup(string id)
        {
            foreach (BuiltinProtectionGroup group in Groups)
            {
                if (string.Equals(group.Id, id, StringComparison.Ordinal)) return group;
            }
            return null;
        }

        // 覆盖层名单和直播、语音工具有重叠 重叠的进程由所属组决定 停用直播或语音后不再借覆盖层保护
        private static bool OverlayMatch(string name, string path)
        {
            if (!OverlayHostCatalog.ShouldProtectProcess(name, path)) return false;
            if (StreamingToolCatalog.IsStreamingToolProcess(name, path)) return IsGroupEnabled("streaming");
            if (VoiceChatCatalog.IsVoiceChatProcess(name, path)) return IsGroupEnabled("voice");
            return true;
        }

        // 锁定组永远启用；可编辑组由持久化的停用位决定
        private static bool Active(BuiltinProtectionGroup group)
        {
            return !group.Editable || !WhitelistOverrides.IsDisabled(group.Id);
        }

        internal static bool IsGroupEditable(string id)
        {
            BuiltinProtectionGroup group = FindGroup(id);
            return group != null && group.Editable;
        }

        internal static bool IsGroupEnabled(string id)
        {
            BuiltinProtectionGroup group = FindGroup(id);
            return group == null || !group.Editable || !WhitelistOverrides.IsDisabled(group.Id);
        }

        internal static bool IsRuntimeProtected(string name, string path)
        {
            foreach (BuiltinProtectionGroup group in Groups)
            {
                if (!group.RuntimeProtected || group.Match == null) continue;
                if (!Active(group)) continue;
                if (group.Match(name, path)) return true;
            }
            return false;
        }

        internal static string TryFocusReason(string name, string path)
        {
            foreach (BuiltinProtectionGroup group in Groups)
            {
                if (group.FocusReason == null || group.Match == null) continue;
                if (!Active(group)) continue;
                if (group.Match(name, path)) return group.FocusReason;
            }
            return null;
        }

        // 单组判定 供释放策略与开关层使用
        internal static bool IsProtecting(string id, string name, string path)
        {
            BuiltinProtectionGroup group = FindGroup(id);
            if (group == null || group.Match == null) return false;
            if (!Active(group))
            {
                // 覆盖层组只管第三方覆盖层 Steam 的覆盖层宿主仍由 Steam 平台行决定
                return id == "overlay" && OverlayHostCatalog.IsSteamPlatformHost(name, path);
            }
            return group.Match(name, path);
        }
    }
}
