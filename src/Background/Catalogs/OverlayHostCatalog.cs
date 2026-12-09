using System;
using System.Collections.Generic;
using System.IO;

namespace PaviseApp
{
    internal static class OverlayHostCatalog
    {
        private static readonly HashSet<string> GamePlatformProcessNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "steam", "gameoverlayui", "gameoverlayui64", "steamwebhelper" };

        private static readonly HashSet<string> ProcessNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Discord", "DiscordPTB", "DiscordCanary", "DiscordDevelopment", "DiscordHookHelper", "DiscordHookHelper64", "NVIDIA Share", "NVIDIA Overlay", "nvsphelper", "nvsphelper64",
            "RTSS", "RTSSHooksLoader", "RTSSHooksLoader64", "MSIAfterburner", "EncoderServer", "EncoderServer64", "obs32", "obs64", "obs-browser-page", "obs-ffmpeg-mux",
            "GameBar", "GameBarElevatedFT", "GameBarFTServer", "GameBarPresenceWriter", "EdgeGameAssist", "Overwolf", "OverwolfBrowser", "OverwolfHelper", "OverwolfHelper64", "NahimicService", "NahimicSvc32",
            "NahimicSvc64", "fraps"
        };

        internal static string[] ProcessNamesForDisplay()
        {
            List<string> list = new List<string>(ProcessNames);
            list.Sort(StringComparer.OrdinalIgnoreCase);
            return list.ToArray();
        }

        // Steam 的主程序 网页和覆盖层只跟 Steam 平台行走 覆盖层组停用也不影响
        internal static bool IsSteamPlatformHost(string name, string imagePath)
        {
            return PlatformRuntimePolicy.Enabled("steam") && GamePlatformProcessNames.Contains(WhitelistRule.NormalizeName(name)) && ShouldProtectProcess(name, imagePath);
        }

        // 识别覆盖层或帧率挂钩辅助进程 即使未加入保护名单也不应被设置 IGNORE_TIMER_RESOLUTION
        internal static bool IsOverlayHelperProcess(string name, string imagePath)
        {
            if (StreamingToolCatalog.IsStreamingToolProcess(name, imagePath)) return true;
            string name2 = WhitelistRule.NormalizeName(name);
            if (name2.Length == 0) return false;
            bool matchName = ProcessNames.Contains(name2)
                || GamePlatformProcessNames.Contains(name2)
                || name2.StartsWith("eosoverlayrenderer", StringComparison.OrdinalIgnoreCase)
                || name2.StartsWith("rtss", StringComparison.OrdinalIgnoreCase)
                || name2.StartsWith("discordhook", StringComparison.OrdinalIgnoreCase)
                || name2.StartsWith("gamebar", StringComparison.OrdinalIgnoreCase)
                || name2.StartsWith("overwolf", StringComparison.OrdinalIgnoreCase)
                || name2.StartsWith("nahimic", StringComparison.OrdinalIgnoreCase)
                || name2.StartsWith("nvsphelper", StringComparison.OrdinalIgnoreCase)
                || name2.StartsWith("gameoverlay", StringComparison.OrdinalIgnoreCase);
            if (!matchName) return false;
            string imagePath2 = WhitelistRule.NormalizeImagePath(imagePath);
            if (imagePath2.Length == 0) return true;
            try
            {
                string pathRoot = Path.GetPathRoot(imagePath2);
                if (string.IsNullOrEmpty(pathRoot) || imagePath2.Length <= pathRoot.Length) return false;
                string fileName = Path.GetFileName(imagePath2);
                if (!fileName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return false;
                return string.Equals(name2, fileName.Substring(0, fileName.Length - 4), StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                return false;
            }
        }

        // Steam 的主程序 网页和覆盖层跟白名单里的 Steam 平台保护走 保护没被移除就一直算覆盖层宿主
        internal static bool ShouldProtectProcess(string name, string imagePath)
        {
            if (StreamingToolCatalog.IsStreamingToolProcess(name, imagePath)) return true;
            string name2 = WhitelistRule.NormalizeName(name);
            if (!ProcessNames.Contains(name2) && (!PlatformRuntimePolicy.Enabled("steam") || !GamePlatformProcessNames.Contains(name2)))
            {
                return false;
            }
            string imagePath2 = WhitelistRule.NormalizeImagePath(imagePath);
            if (imagePath2.Length == 0)
            {
                return false;
            }
            try
            {
                string pathRoot = Path.GetPathRoot(imagePath2);
                if (string.IsNullOrEmpty(pathRoot) || imagePath2.Length <= pathRoot.Length)
                {
                    return false;
                }
                string fileName = Path.GetFileName(imagePath2);
                if (!fileName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }
                return string.Equals(name2, fileName.Substring(0, fileName.Length - 4), StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                return false;
            }
        }
    }
}
