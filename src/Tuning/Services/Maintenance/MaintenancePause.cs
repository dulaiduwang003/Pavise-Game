using System.Collections.Generic;

namespace PaviseApp
{
    internal static class MaintenancePause
    {
        private sealed class SettingsLedger : IOptionalServiceLedger
        {
            public bool TryRead(out string value)
            {
                return Settings.TryLoadStr("PrevMaintDisabled", out value);
            }

            public bool TryWrite(string value)
            {
                return Settings.SaveStr("PrevMaintDisabled", value);
            }
        }

        internal const string JournalKey = "PrevMaintDisabled";

        private static readonly MaintenancePauseEngine engine = new MaintenancePauseEngine(new MaintenanceControl(), new SettingsLedger());

        internal static bool ConfigurationOnly
        {
            get
            {
                return true;
            }
        }

        public static bool HasResidue
        {
            get
            {
                return engine.HasResidue;
            }
        }

        public static bool Active
        {
            get
            {
                return engine.Active;
            }
        }

        internal static MaintenanceRuntimeSnapshot QueryRuntime()
        {
            return engine.QueryRuntime();
        }

        public static bool Activate()
        {
            lock (SystemConfigurationGate.Sync)
            {
                if (!Native.IsElevated())
                {
                    return false;
                }
                bool activateSucceeded = engine.Activate();
                if (activateSucceeded)
                {
                    Logger.Success(() => Lang.T("log.maint.2"));
                    List<string> stopped = MaintenanceTaskStop.StopRunning();
                    if (stopped.Count != 0) Logger.Success(() => string.Format(Lang.T("log.maint.5"), string.Join(", ", stopped.ToArray())));
                }
                else Logger.Info(() => Lang.T("log.maint.1"));
                return activateSucceeded;
            }
        }

        public static bool Restore()
        {
            lock (SystemConfigurationGate.Sync)
            {
                bool hasResidue = engine.HasResidue;
                bool restoreSucceeded = engine.Restore();
                if (hasResidue)
                {
                    if (restoreSucceeded) Logger.Success(() => Lang.T("log.maint.3"));
                    else Logger.Info(() => Lang.T("log.maint.4"));
                }
                return restoreSucceeded;
            }
        }

        public static void HealFromCrash()
        {
            if (HasResidue)
            {
                Restore();
            }
        }
    }
}
