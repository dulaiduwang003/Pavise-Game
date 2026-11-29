using System;

namespace PaviseApp
{
    internal partial class PanelForm
    {
        private void ConfigureBackgroundGovernanceControl()
        {
            Toggle toggle = modeFlyout.BackgroundGovernance;
            toggle.CheckedChanged += delegate {
                if (automationUpdating || !toggle.Enabled) return;
                bool ok = gameMode.TrySetBackgroundGovernanceSelection(toggle.Checked ? 1 : 0);
                RefreshStrategyControls();
                RefreshAutomationPage();
                if (!ok) ShowManualPerformanceSaveFailure();
            };
        }

        private void RefreshBackgroundGovernanceControl()
        {
            Toggle toggle = modeFlyout.BackgroundGovernance;
            toggle.SetSilently(PolicyResolver.RawGlobalValue(PolicyCatalog.KeySuppress) == "1");
            toggle.Enabled = !runtimeShutdownBusy && wipeBusy == 0;
            toggle.AccessibleDescription = Lang.T("background.governance.detail") + Environment.NewLine + gameMode.BackgroundGovernanceStatus;
            modeFlyout.RefreshBackgroundGovernanceInformation();
        }
    }
}
