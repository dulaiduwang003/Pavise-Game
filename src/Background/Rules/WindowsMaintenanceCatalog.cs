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
            "searchindexer", "searchprotocolhost", "searchfilterhost", "mousocoreworker", "usoclient", "sihclient", "defrag",
            "cleanmgr", "wermgr", "aggregatorhost", "wsqmcons", "dstokenclean", "wuauclt", "musnotification", "musnotifyicon"
        };

        private static readonly HashSet<string> services = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "SysMain", "DiagTrack", "DPS", "PcaSvc", "wuauserv", "UsoSvc", "BITS", "DoSvc", "InstallService", "TrkWks",
            "defragsvc", "MapsBroker", "wisvc", "WerSvc", "diagsvc", "dmwappushservice", "InventorySvc"
        };

        internal static bool Candidate(int session, string name)
        {
            string image = WhitelistRule.NormalizeName(name);
            return session == ServiceSession && (images.Contains(image) || IsServiceHost(image));
        }

        internal static bool StartNeedsSweep(int session, string name)
        {
            return session == ServiceSession && images.Contains(WhitelistRule.NormalizeName(name));
        }

        internal static bool AllowsResourceJob(string name)
        {
            string image = WhitelistRule.NormalizeName(name);
            return images.Contains(image) && !string.Equals(image, "searchindexer", StringComparison.OrdinalIgnoreCase);
        }

        internal static bool IsServiceHost(string name)
        {
            return string.Equals(WhitelistRule.NormalizeName(name), "svchost", StringComparison.OrdinalIgnoreCase);
        }

        internal static bool Eligible(int session, string name, string path, string windowsPrefix, ICollection<string> hosted)
        {
            if (!Candidate(session, name) || string.IsNullOrEmpty(path) || string.IsNullOrEmpty(windowsPrefix)
                || !path.StartsWith(windowsPrefix, StringComparison.OrdinalIgnoreCase)
                || path.StartsWith(windowsPrefix + "Temp\\", StringComparison.OrdinalIgnoreCase)) return false;
            if (!IsServiceHost(name)) return true;
            if (hosted == null || hosted.Count == 0) return false;
            foreach (string service in hosted)
                if (!services.Contains(service)) return false;
            return true;
        }

        internal static Dictionary<int, List<string>> HostedServices()
        {
            var result = new Dictionary<int, List<string>>();
            List<KeyValuePair<string, int>> running = SvcQuery.RunningServices();
            if (running == null) return result;
            foreach (KeyValuePair<string, int> item in running)
            {
                List<string> names;
                if (!result.TryGetValue(item.Value, out names)) result[item.Value] = names = new List<string>();
                names.Add(item.Key);
            }
            return result;
        }
    }
}
