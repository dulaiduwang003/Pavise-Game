using System;
using System.Collections.Generic;

namespace PaviseApp
{
    internal partial class GameMode
    {
        private sealed class MaintenanceVerdict
        {
            internal long Creation;
            internal string Path;
            internal bool Eligible;
        }

        private readonly Dictionary<int, MaintenanceVerdict> maintenanceVerdicts = new Dictionary<int, MaintenanceVerdict>();

        private bool WindowsMaintenanceEligible(ProcEntry entry, string name)
        {
            if (entry.Creation <= 0 || !WindowsMaintenanceCatalog.Candidate(entry.Session, name)) return false;
            MaintenanceVerdict verdict;
            if (!maintenanceVerdicts.TryGetValue(entry.Pid, out verdict) || verdict.Creation != entry.Creation)
            {
                Native.TryEnableDebugPrivilege();
                string path = null;
                IntPtr handle = Native.OpenProcess(4096, false, entry.Pid);
                if (handle != IntPtr.Zero)
                {
                    try { path = Native.ImagePath(handle); }
                    finally { Native.CloseHandle(handle); }
                }
                verdict = new MaintenanceVerdict
                {
                    Creation = entry.Creation,
                    Path = path,
                    Eligible = WindowsMaintenanceCatalog.Eligible(entry.Session, name, path, windowsPrefix)
                };
                if (maintenanceVerdicts.Count > 512) maintenanceVerdicts.Clear();
                maintenanceVerdicts[entry.Pid] = verdict;
            }
            return verdict.Eligible && !MaintenanceWhitelisted(name, verdict.Path);
        }

        private bool MaintenanceWhitelisted(string name, string path)
        {
            string image = WhitelistRule.NormalizeName(name), normalized = WhitelistRule.NormalizeImagePath(path);
            lock (sync)
            {
                foreach (WhitelistRule rule in whiteRules)
                    if (rule != null && !IsPresetWhitelistName(rule.Value) && rule.MatchesNormalized(image, normalized)) return true;
            }
            return false;
        }
    }
}
