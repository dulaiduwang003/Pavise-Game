using System;

namespace PaviseApp
{
    internal partial class GameMode
    {
        private volatile bool backgroundGovernanceSaveUnverified;

        internal bool TrySetBackgroundGovernanceSelection(int selection)
        {
            if (selection != 0 && selection != 1) return false;
            bool next = selection == 1;
            bool saved;
            lock (familyPolicyGate)
            {
                lock (sync) { if (stopping || ProfileStoreSaveFailed) return false; }
                bool enabled;
                if (!TryReadBackgroundGovernanceMaster(out enabled)) return false;
                if (next == enabled && !backgroundGovernanceSaveUnverified) return true;
                bool confirmed;
                saved = Settings.SaveDurable(PolicyCatalog.KeySuppress, next)
                    && Settings.TryLoadStoredBool(PolicyCatalog.KeySuppress, out confirmed) && confirmed == next;
                backgroundGovernanceSaveUnverified = !saved;
                InvalidateFamilyPolicy();
                if (!saved || !next) core.SetFocusedResourceJobs(false, null);
                SyncAutomationPolicy();
                lock (sync) firstSweep = true;
            }
            RequestPolicyApply("TrySetBackgroundGovernanceSelection");
            return saved;
        }

        private static bool TryReadBackgroundGovernanceMaster(out bool enabled)
        {
            if (Settings.TryLoadStoredBool(PolicyCatalog.KeySuppress, out enabled)) return true;
            string[] stored;
            if (!Settings.TryLoadStoredNames(PolicyCatalog.KeySuppress, out stored)) return false;
            foreach (string key in stored) if (string.Equals(key, PolicyCatalog.KeySuppress, StringComparison.OrdinalIgnoreCase)) return false;
            enabled = true; // 只有确认旧总开关不存在后 才使用原有默认值
            return true;
        }
    }
}
