using System;
using System.Collections.Generic;

namespace PaviseApp
{
    internal static class WindowsMaintenanceCatalog
    {
        internal const int ServiceSession = 0;

        private static readonly HashSet<string> images = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "tiworker", "trustedinstaller", "dismhost", "dism", "compattelrunner", "devicecensus", "mscorsvw", "ngen", "ngentask",
            "mousocoreworker", "usoclient", "sihclient", "defrag",
            "cleanmgr", "wermgr", "aggregatorhost", "wsqmcons", "dstokenclean", "wuauclt", "musnotification", "musnotifyicon"
        };

        internal static bool Candidate(int session, string name)
        {
            return session == ServiceSession && images.Contains(WhitelistRule.NormalizeName(name));
        }

        internal static bool StartNeedsSweep(int session, string name)
        {
            return session == ServiceSession && images.Contains(WhitelistRule.NormalizeName(name));
        }

        internal static bool AllowsResourceJob(string name)
        {
            return images.Contains(WhitelistRule.NormalizeName(name));
        }

        internal static bool Eligible(int session, string name, string path, string windowsPrefix)
        {
            return Candidate(session, name) && !string.IsNullOrEmpty(path) && !string.IsNullOrEmpty(windowsPrefix)
                && path.StartsWith(windowsPrefix, StringComparison.OrdinalIgnoreCase)
                && !path.StartsWith(windowsPrefix + "Temp\\", StringComparison.OrdinalIgnoreCase);
        }
    }
}
