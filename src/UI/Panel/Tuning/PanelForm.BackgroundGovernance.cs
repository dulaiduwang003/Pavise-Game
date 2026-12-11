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
                if (!ApplyBackgroundGovernance(toggle.Checked)) ShowManualPerformanceSaveFailure();
            };
        }

        // 策略面板开关和 MCP 共用
        internal bool ApplyBackgroundGovernance(bool on)
        {
            bool ok = gameMode.TrySetBackgroundGovernanceSelection(on ? 1 : 0);
            if (ok) ObserveConfigurationPresetPreference(PolicyCatalog.KeySuppress);
            RefreshStrategyControls();
            RefreshAutomationPage();
            return ok;
        }

        private bool PreferenceEditsAllowed
        {
            get { return !runtimeShutdownBusy && wipeBusy == 0; }
        }

        private void RefreshBackgroundGovernanceControl()
        {
            Toggle toggle = modeFlyout.BackgroundGovernance;
            toggle.SetSilently(PolicyResolver.RawGlobalValue(PolicyCatalog.KeySuppress) == "1");
            toggle.Enabled = PreferenceEditsAllowed;
            toggle.AccessibleDescription = Lang.T("background.governance.detail") + Environment.NewLine + gameMode.BackgroundGovernanceStatus;
            modeFlyout.RefreshBackgroundGovernanceInformation();
        }
    }
}
