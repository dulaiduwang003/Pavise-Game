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

        // 为真时用户可以停用该组 为假时锁定
        internal bool Editable;

        // 停用后仍保护的部分 null 表示停用后整组都不保护
        internal Func<string, string, bool> DisabledMatch;

        // 焦点阻塞原因后缀；null 表示不参与焦点分类

        // 本组的数据来源类型 漏接自检据此判断目录类是否已登记
        internal Type[] Sources;
    }

    // 内置保护域的单一登记表 白名单行和运行期聚合都从这里派生
    internal static class BuiltinProtectionCatalog
    {
        private static readonly HashSet<string> PlatformClients = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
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
                // 锁定组 普通后台治理（Job 锁核 磁盘限速等）一律不碰反作弊 包括 ACE
                // 逐游戏「ACE 压制」不经过这里 由 AceSuppression 单独按进程写入和归还 ACE 的状态只有它一个所有者
                Match = delegate(string name, string path) { return AntiCheatCatalog.IsAntiCheatProcess(name, path); },
                RuntimeProtected = true,
                Sources = new Type[] { typeof(AntiCheatCatalog) }
            },
            new BuiltinProtectionGroup
            {
                Id = "platform",
                Match = delegate(string name, string path) { return IsPlatformClient(name); },
                RuntimeProtected = false,
                Sources = new Type[] { typeof(PlatformRuntimePolicy) }
            },
            new BuiltinProtectionGroup
            {
                Id = "voice",
                Match = delegate(string name, string path) { return VoiceChatCatalog.IsVoiceChatProcess(name, path); },
                RuntimeProtected = true,
                Editable = true,
                Sources = new Type[] { typeof(VoiceChatCatalog) }
            },
            new BuiltinProtectionGroup
            {
                Id = "streaming",
                Match = delegate(string name, string path) { return StreamingToolCatalog.IsStreamingToolProcess(name, path); },
                RuntimeProtected = true,
                Editable = true,
                Sources = new Type[] { typeof(StreamingToolCatalog) }
            },
            new BuiltinProtectionGroup
            {
                Id = "overlay",
                Match = delegate(string name, string path) { return OverlayMatch(name, path); },
                RuntimeProtected = false,
                Editable = true,
                // 覆盖层组只管第三方覆盖层 Steam 的覆盖层宿主仍由 Steam 平台行决定
                DisabledMatch = delegate(string name, string path) { return OverlayHostCatalog.IsSteamPlatformHost(name, path); },
                Sources = new Type[] { typeof(OverlayHostCatalog) }
            },
            new BuiltinProtectionGroup
            {
                Id = "peripheral",
                Match = delegate(string name, string path) { return PeripheralCatalog.IsInputChainProcess(name, path); },
                RuntimeProtected = true,
                Sources = new Type[] { typeof(PeripheralCatalog) }
            },
            new BuiltinProtectionGroup
            {
                Id = "hardware",
                // 硬件控制与外设共用同一个焦点原因 与改前代码一致
                Match = delegate(string name, string path) { return HardwareControlCatalog.IsHardwareControlProcess(name); },
                RuntimeProtected = true,
                Sources = new Type[] { typeof(HardwareControlCatalog) }
            },
            new BuiltinProtectionGroup
            {
                Id = "security",
                Match = delegate(string name, string path) { return SecurityProductCatalog.IsSecurityProduct(path); },
                RuntimeProtected = true,
                Sources = new Type[] { typeof(SecurityProductCatalog) }
            },
            new BuiltinProtectionGroup
            {
                Id = "accelerator",
                Match = delegate(string name, string path) { return NetAcceleratorCatalog.IsAcceleratorLikeName(name) || NetAcceleratorCatalog.IsAcceleratorLikePath(path); },
                RuntimeProtected = true,
                Editable = true,
                Sources = new Type[] { typeof(NetAcceleratorCatalog) }
            },
            new BuiltinProtectionGroup
            {
                Id = "roster",
                Match = delegate(string name, string path) { return SelfProtectedRoster.Contains(name); },
                RuntimeProtected = false,
                Sources = new Type[] { typeof(SelfProtectedRoster), typeof(ProtectedGameRoster) }
            }
        };

        private static bool IsPlatformClient(string name)
        {
            return PlatformRuntimePolicy.RuntimePlatform(name) != null || PlatformClients.Contains(name);
        }

        private static BuiltinProtectionGroup FindGroup(string id)
        {
            foreach (BuiltinProtectionGroup group in Groups)
            {
                if (string.Equals(group.Id, id, StringComparison.Ordinal)) return group;
            }
            return null;
        }

        // 覆盖层名单和直播 语音工具有重叠 重叠的进程由所属组决定 停用直播或语音后不再借覆盖层保护
        private static bool OverlayMatch(string name, string path)
        {
            if (!OverlayHostCatalog.ShouldProtectProcess(name, path)) return false;
            if (StreamingToolCatalog.IsStreamingToolProcess(name, path)) return IsGroupEnabled("streaming");
            if (VoiceChatCatalog.IsVoiceChatProcess(name, path)) return IsGroupEnabled("voice");
            return true;
        }

        // 锁定组永远启用 可编辑组由持久化的停用位决定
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
                if (Matches(group, name, path)) return true;
            }
            return false;
        }

        // 单组判定 供释放策略与开关层使用
        internal static bool IsProtecting(string id, string name, string path)
        {
            BuiltinProtectionGroup group = FindGroup(id);
            if (group == null || group.Match == null) return false;
            return Matches(group, name, path);
        }

        // 启用时按整组判定 停用时只剩 DisabledMatch 声明的部分
        private static bool Matches(BuiltinProtectionGroup group, string name, string path)
        {
            if (Active(group)) return group.Match(name, path);
            return group.DisabledMatch != null && group.DisabledMatch(name, path);
        }

        // 后台治理问反作弊是否受保护一律查白名单的反作弊组 不在各处直接查名单
        internal static bool IsAntiCheatProtected(string name, string path)
        {
            return IsProtecting("anticheat", name, path);
        }
    }
}
