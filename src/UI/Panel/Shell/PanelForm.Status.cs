using System;
using System.Collections.Generic;
using System.Drawing;
using System.Threading;
using System.Windows.Forms;

namespace PaviseApp
{
    internal partial class PanelForm : Form
    {
        private void RefreshAboutUpdate()
        {
            if (lblAboutUpdate != null && !lblAboutUpdate.IsDisposed)
            {
                bool disabled = UpdateChecker.Disabled;
                bool updateAvailable = !disabled && latestUpdate != null && UpdateChecker.IsNewer(latestUpdate.Latest, App.Version);
                lblAboutUpdate.Text = disabled ? PerformancePolicy.Text("更新检查已关闭", "Update checks are off")
                    : updateAvailable ? Lang.F("site.about.found", latestUpdate.Latest) : ((latestUpdate != null) ? Lang.T("site.about.latest") : Lang.T("site.about.wait"));
                lblAboutUpdate.ForeColor = (updateAvailable ? Theme.Green : Theme.Faint);
            }
        }
        internal void RefreshAboutIcon()
        {
            if (aboutIcon == null || aboutIcon.IsDisposed)
            {
                return;
            }
            Image image = aboutIcon.Image;
            aboutIcon.Image = IconArt.Render(Theme.S(108), Theme.CurrentMode, true);
            if (image == null)
            {
                return;
            }
            try
            {
                image.Dispose();
            }
            catch
            {
            }
        }
        private void RefreshAuditAfterFix()
        {
            AuditReport previous = auditReport;
            if (previous == null)
            {
                StartAudit();
            }
            else
            {
                if (runtimeShutdownBusy || base.IsDisposed || Interlocked.CompareExchange(ref auditBusy, 1, 0) != 0)
                {
                    return;
                }
                int version = Interlocked.Increment(ref auditRunVersion);
                SetAuditButtons(false);
                lblAuditStatus.Text = PerformancePolicy.Text("正在刷新检查结果…", "Refreshing the results…");
                try
                {
                    QueueUiStateWork(delegate
                    {
                        AuditReport report = null;
                        try
                        {
#if PAVISE_SELFTEST || PAVISE_PERFLAB
                            if (AuditRefreshForTest == null) throw new InvalidOperationException("Audit refresh was not mocked");
                            if (AuditRefreshForTest != null) report = AuditRefreshForTest(previous);
                            else
#endif
                            report = SystemAudit.Refresh(previous);
                        }
                        catch
                        {
                        }
                        try
                        {
                            PostUiStateResult(delegate
                            {
                                CompleteAuditRefresh(version, report);
                            });
                        }
                        catch
                        {
                            if (version == Volatile.Read(ref auditRunVersion))
                            {
                                Interlocked.Exchange(ref auditBusy, 0);
                            }
                        }
                    });
                }
                catch
                {
                    CompleteAuditRefresh(version, null);
                }
            }
        }
        private void UpdateFixAllState()
        {
            if (Volatile.Read(ref auditBusy) != 0)
            {
                btnAuditFixAll.Enabled = false;
                return;
            }
            int processedCount = 0;
            foreach (AuditFix value in BuildAuditFixes().Values)
            {
                try
                {
                    if (value.CanFix())
                    {
                        processedCount++;
                    }
                }
                catch
                {
                }
            }
            btnAuditFixAll.Enabled = processedCount > 0;
            btnAuditFixAll.Text = ((processedCount > 0) ? Lang.F("audit.fixall", processedCount) : Lang.T("audit.fixall.none"));
            btnAuditFixAll.Invalidate();
        }
        private void SyncManualPerformanceStatus(SettingCard card, string key, bool on, bool supported, Func<string> execution)
        {
            string executionResult = ((execution != null) ? execution() : gameMode.AutomaticExecutionState(key));
            if (key == LaptopPerfMode.PreferenceKey)
            {
                card.SetStatus(executionResult, gameMode.LaptopPerformance.State == "failed" || gameMode.LaptopPerformance.State == "restore-failed"
                    ? Theme.Warning : gameMode.LaptopPerformance.State == "applied" ? Theme.Accent : Theme.Dim);
                return;
            }
            int syncManualPerformanceStatusValue;
            switch (executionResult)
            {
            default:
                syncManualPerformanceStatusValue = ((executionResult == "cooldown") ? 1 : 0);
                break;
            case "failed":
            case "restore-failed":
            case "stopped":
                syncManualPerformanceStatusValue = 1;
                break;
            }
            bool executionFailed = (byte)syncManualPerformanceStatusValue != 0;
            string automationStateLabelResult;
            if (executionFailed)
            {
                automationStateLabelResult = GameMode.AutomationStateLabel(executionResult);
            }
            else if (!supported)
            {
                automationStateLabelResult = AutoText("本机不适用", "Not supported here");
            }
            else if (PerformancePolicy.IsIndependentManual(key))
            {
                object autoTextResult;
                switch (executionResult)
                {
                default:
                    autoTextResult = (on ? AutoText("已开启", "On") : AutoText("已关闭", "Off"));
                    break;
                case "applied":
                case "configured":
                case "pending-reboot":
                case "restore-pending-reboot":
                case "unverified":
                case "unsupported":
                    autoTextResult = GameMode.AutomationStateLabel(executionResult);
                    break;
                }
                string message = (string)autoTextResult;
                automationStateLabelResult = message;
            }
            else
            {
                switch (executionResult)
                {
                case "applied":
                case "configured":
                case "pending-reboot":
                case "restore-pending-reboot":
                case "unverified":
                case "unsupported":
                    automationStateLabelResult = GameMode.AutomationStateLabel(executionResult);
                    break;
                default:
                    automationStateLabelResult = (on ? AutoText("已开启 · 按适用条件执行", "Enabled · runs when eligible") : AutoText("已关闭", "Off"));
                    break;
                }
            }
            if (PerformancePolicy.IsGamePriorityOption(key) && !gameMode.AutomationPolicySnapshot.BoostGame && !executionFailed)
            {
                automationStateLabelResult = AutoText("游戏资源优先级总开关已关闭", "Game resource priorities are switched off");
            }
            bool needsAttention = executionFailed || executionResult == "pending-reboot" || executionResult == "restore-pending-reboot" || executionResult == "unverified";
            card.SetStatus(automationStateLabelResult, needsAttention ? Theme.Warning : ((executionResult == "applied" && supported) ? Theme.Accent : Theme.Dim));
        }
        private void RefreshAutomationPage()
        {
            if (automationUpdating || performanceGrid == null || performanceGrid.IsDisposed || performanceGrid.Parent != pagePolicy)
            {
                return;
            }
            automationUpdating = true;
            try
            {
                using (PolicyResolver.BeginReadScope())
                {
                    foreach (Action item in automationSync)
                    {
                        item();
                    }
                    SyncPerformanceEnvironmentStatus();
                }
                LayoutPerformanceViewport();
            }
            finally
            {
                automationUpdating = false;
            }
        }
        private void SyncCoreEditor(GameProfile profile)
        {
            coreEditor.Visible = profile != null;
            if (profile == null)
            {
                coreDraftProfile = null;
                coreDraftBaseline = null;
                coreRebuildDraft = null;
                coreSaveButton.Enabled = coreResetButton.Enabled = false;
                coreSharedRangeHint.Text = "";
                coreSharedRangeHint.Visible = false;
                return;
            }
            if (coreRebuildDraft != null)
            {
                CoreEditorDraftSnapshot coreEditorDraftSnapshot = coreRebuildDraft;
                coreRebuildDraft = null;
                if (string.Equals(coreEditorDraftSnapshot.Profile, profile.Id, StringComparison.OrdinalIgnoreCase))
                {
                    coreDraftProfile = profile.Id;
                    coreDraftExpected = coreEditorDraftSnapshot.Expected;
                    coreDraftTopology = coreEditorDraftSnapshot.Topology;
                    coreSaveError = coreEditorDraftSnapshot.Error;
                    coreDraftBaseline = coreEditorDraftSnapshot.Baseline;
                    coreDraftEnabledValue = coreEditorDraftSnapshot.EnabledValue;
                    coreEditMatrix.ShowSelectionImmediately(coreEditorDraftSnapshot.Mask);
                    coreIsolationToggle.SetSilently(coreEditorDraftSnapshot.Isolation);
                }
            }
            coreEditorTitle.Text = PerformancePolicy.Text("游戏核心范围", "Game CPU range");
            coreEditMatrix.DisabledMask = AutoCores.LiveAllocated() & ~CoreIsolationClient.ActiveMask;
            if (coreDraftProfile != profile.Id || coreDraftBaseline == null) ReloadCoreDraft(profile);
            CoreDraftChanged();
        }
        private void SyncCoreRuntimePresentation()
        {
            AutoCoreStatus status = AutoCores.Status;
            bool watchingProfile = status.ProfileId == coreDraftProfile && status.Watching;
            ManualCorePlan manualCorePlan = ManualCorePlan.Parse(coreDraftExpected);
            Color currentTone = Theme.Dim;
            string currentValue;
            string currentDetail;
            if (status.Pending)
            {
                currentValue = PerformancePolicy.Text("原范围恢复待确认", "Range restoration pending");
                currentDetail = PerformancePolicy.Text("正在核验已有设置恢复，全选尚不代表已释放旧限制。", "Restoration is being verified; selecting all CPUs does not confirm that prior restrictions are released.");
                currentTone = Theme.Warning;
            }
            else if (status.ProfileId == coreDraftProfile && status.Unrestricted)
            {
                currentValue = PerformancePolicy.Text("全选：不额外限制", "All selected: No additional restriction");
                currentDetail = PerformancePolicy.Text("保留系统原有核心范围，不新增亲和性限制。", "Keeps the system's existing CPU range without adding affinity restrictions.");
            }
            else if (!watchingProfile)
            {
                currentValue = PerformancePolicy.Text("尚未确认", "Not verified yet");
                currentDetail = PerformancePolicy.Text("游戏运行后，读取并核对实际核心范围。", "The actual CPU range is checked once the game runs.");
            }
            else if (status.Blocked != null)
            {
                currentValue = PerformancePolicy.Text("硬绑定已停用", "Hard affinity stopped");
                currentDetail = Lang.T(status.Blocked);
                currentTone = Theme.Warning;
            }
            else if (!status.Manual || status.ExpectedMask == 0)
            {
                currentValue = PerformancePolicy.Text("本局未采用手动范围", "No manual range this session");
                currentDetail = PerformancePolicy.Text("保存的方案不会追改本局。", "Saved changes do not replace this session's plan.");
            }
            else if (status.AffinityRead && status.AffinityVerified)
            {
                currentValue = CpuTopology.DescribeMask(status.ObservedMask);
                currentDetail = AutoCores.AffinityProtectionText(status);
                currentTone = Theme.Accent;
            }
            else
            {
                currentValue = PerformancePolicy.Text("尚未确认生效", "Activation not verified");
                currentDetail = PerformancePolicy.Text("目标：", "Target: ") + CpuTopology.DescribeMask(status.ExpectedMask);
                currentTone = Theme.Warning;
            }
            string savedValue = ((manualCorePlan == null) ? PerformancePolicy.Text("尚未选择", "No range selected") : CpuTopology.DescribeMask(manualCorePlan.GameMask));
            string savedDetail = ((manualCorePlan == null) ? PerformancePolicy.Text("选择核心后点击保存。", "Select cores, then click Save.") : ((coreDraftEnabledValue != "1") ? PerformancePolicy.Text("方案已保存，游戏核心范围当前关闭。", "Plan saved; game core range is switched off.") : (PerformancePolicy.Text("下次启动游戏使用此范围", "Applied on the next game launch") + (manualCorePlan.Isolation ? PerformancePolicy.Text(" · 含核心隔离", " · with isolation") : ""))));
            string validateCurrentResult = ((manualCorePlan == null) ? null : manualCorePlan.ValidateCurrent(coreEditMatrix.DisabledMask));
            if (validateCurrentResult != null)
            {
                savedDetail = PerformancePolicy.Text("需调整：", "Needs adjustment: ") + Lang.T(validateCurrentResult);
            }
            corePlanPreview.SetState(PerformancePolicy.Text("本局实际范围", "Current session"), currentValue, currentDetail, currentTone, PerformancePolicy.Text("已保存范围", "Saved range"), savedValue, savedDetail, (validateCurrentResult != null) ? Theme.Warning : Theme.Fg);
        }
        private void SyncCorePage()
        {
            if (lblCoreState != null && !lblCoreState.IsDisposed)
            {
                coreWorkspaceSyncing = true;
                try
                {
                    AutoCoreStatus status = AutoCores.Status;
                    GameProfile gameProfile = CorePageProfile();
                    SyncCoreEditor(gameProfile);
                    SyncCorePlacementMarkers(gameProfile);
                    bool isolationPending = status.Pending || CoreIsolationClient.State == "schedule.isolation.pending";
                    bool sameProfile = gameProfile != null && status.ProfileId == gameProfile.Id;
                    lblCoreState.Text = Lang.T(isolationPending ? "schedule.auto.state.pending" : ((sameProfile && status.Blocked != null) ? "schedule.auto.state.blocked" : "schedule.manual.mode"));
                    lblCoreReason.Text = Lang.T(isolationPending ? "schedule.isolation.pending" : ((sameProfile && status.Blocked != null) ? status.Blocked : ((gameProfile == null) ? "schedule.manual.pickgame" : "schedule.manual.required")));
                    lblCoreRule.Text = Lang.T("schedule.manual.rule");
                    lblCoreTelemetry.Text = "";
                    ulong disabledMaskValue = coreEditMatrix.DisabledMask;
                    lblCoreReserved.Text = (disabledMaskValue != 0) ? Lang.F("schedule.auto.reserved.other", CpuTopology.DescribeMask(disabledMaskValue)) : "";
                    ManualCorePlan manualCorePlan = ((gameProfile != null) ? PolicyResolver.For(gameProfile).ManualCores : null);
                    coreMatrix.PrimaryTag = Lang.T("schedule.manual.selected");
                    coreMatrix.DisabledMask = disabledMaskValue;
                    coreMatrix.Selected = ((manualCorePlan != null) ? manualCorePlan.GameMask : 0);
                    coreMatrix.SchedulingGameMask = ((manualCorePlan != null) ? manualCorePlan.GameMask : 0);
                    coreMatrix.SchedulingIsolationMask = ((sameProfile && status.Manual && status.ManualIsolation && status.Engaged && status.Plan != null) ? status.Plan.Exclusive : 0);
                    lblCorePlan.Text = ((manualCorePlan != null) ? Lang.F("schedule.manual.plan", CpuTopology.DescribeMask(manualCorePlan.GameMask)) : Lang.T("schedule.manual.required"));
                }
                finally
                {
                    coreWorkspaceSyncing = false;
                }
                LayoutCorePage();
            }
        }
        private void SyncCorePlacementMarkers(GameProfile profile)
        {
            if (coreEditMatrix == null || coreEditMatrix.IsDisposed) return;
            CorePlacementMarkers markers = gameMode.ReadCorePlacementMarkers(profile, allocated: coreEditMatrix.DisabledMask);
            ApplyCorePlacementMarkers(coreEditMatrix, markers);
            if (coreMatrix != null && !coreMatrix.IsDisposed) ApplyCorePlacementMarkers(coreMatrix, markers);
        }

        private void SyncCoreShortcuts()
        {
            if (coreQuickPanel == null)
            {
                return;
            }
            foreach (PillButton control in coreQuickPanel.Controls)
            {
                CoreQuickChoice coreQuickChoice = (CoreQuickChoice)control.Tag;
                ulong coreShortcutTargetResult = CoreShortcutTarget(coreQuickChoice);
                control.Enabled = CpuTopology.CountSetBits(coreShortcutTargetResult) >= 1 && (coreQuickChoice.Threads == 0 || coreShortcutTargetResult != coreEditMatrix.Selected);
                BtnKind btnKind = ((coreQuickChoice.Threads == 0 && coreShortcutTargetResult != 0 && coreShortcutTargetResult == coreEditMatrix.Selected) ? BtnKind.Primary : BtnKind.Normal);
                if (control.Kind != btnKind)
                {
                    control.Kind = btnKind;
                    control.Invalidate();
                }
            }
        }
        private void SyncCriticalThreadEditor(GameProfile profile)
        {
            if (criticalThreadEditor == null || criticalThreadEditor.IsDisposed)
            {
                return;
            }
            criticalThreadEditor.Visible = profile != null;
            if (profile == null)
            {
                criticalThreadProfile = null;
                return;
            }
            criticalThreadAll = CpuTopology.AllMask;
            criticalThreadPhysical = CpuTopology.PhysicalCoreMasks();
            criticalThreadReserved = AutoCores.LiveAllocated() & ~CoreIsolationClient.ActiveMask;
            CriticalThreadAllowedRange criticalThreadAllowedRange = CriticalThreadAllowedRange.For(profile);
            criticalThreadAllowed = criticalThreadAllowedRange.Mask;
            criticalThreadAllowedError = criticalThreadAllowedRange.Error;
            criticalThreadTopologyTrusted = IntPtr.Size == 8 && !CpuTopology.MultiGroup && CpuTopology.TopologySourcesAgree && !CpuTopology.AllMaskReconciled;
            string rawResult = CriticalThreadRule.Raw(profile);
            if (criticalThreadProfile != profile.Id || criticalThreadExpected != rawResult)
            {
                bool sameCriticalProfile = criticalThreadProfile == profile.Id;
                criticalThreadProfile = profile.Id;
                criticalThreadExpected = rawResult;
                criticalThreadError = (sameCriticalProfile ? ThreadUi("配置已从外部变化，已重新载入。", "Configuration changed externally and was reloaded.") : null);
                if (rawResult != null && CriticalThreadRule.Parse(rawResult) == null)
                {
                    criticalThreadError = ThreadUi("已存规则无法解析；请关闭开关后重新打开。", "The saved rule is invalid; turn the switch off and on again.");
                }
            }
            criticalThreadView = gameMode.CriticalThreadView(profile.Id);
            bool coupled;
            criticalThreadCompanion.Text = CriticalThreadCompanionText(profile, out coupled);
            criticalThreadCompanion.ForeColor = (coupled ? Theme.Warning : Theme.Dim);
            criticalThreadSyncing = true;
            try
            {
                CriticalThreadRule effective = PolicyResolver.GameSchedulingRule(profile);
                criticalThreadEnabled.Checked = effective != null && !effective.IsOff;
            }
            finally
            {
                criticalThreadSyncing = false;
            }
            criticalThreadEnabled.AccessibleName = profile.Name + " · " + criticalThreadEnabled.Text;
            criticalThreadEnabled.AccessibleDescription = criticalThreadHelp.Text;
            RefreshCriticalThreadCard();
        }
        private void RefreshCriticalThreadCard()
        {
            GameProfile profile = FindLibraryProfile(criticalThreadProfile);
            CriticalThreadRule rule = profile == null ? null : PolicyResolver.GameSchedulingRule(profile);
            bool enabled = rule != null && !rule.IsOff;
            criticalThreadMode.AccessibleDescription = enabled ? ThreadLayoutDescriptions.StrategyName(rule)
                : ThreadLayoutDescriptions.StrategyName((CriticalThreadRule)null);
            criticalThreadResult.Text = criticalThreadError ?? (enabled
                ? ThreadLayoutDescriptions.Text("渲染线程亲和性已开启；放置结果以逐项读回为准。", "Render thread affinity is on; verified placement results are shown below.", "描画スレッドのアフィニティが有効です。配置結果を以下に表示します。")
                : ThreadLayoutDescriptions.Text("此游戏的渲染线程亲和性已关闭。", "Render thread affinity is off for this game.", "このゲームの描画スレッドアフィニティは無効です。"));
            criticalThreadResult.ForeColor = criticalThreadError != null ? Theme.Warning : Theme.Dim;
            // 全局停用时 逐游戏入口须说明停用原因与恢复方式
            bool globallyOff = !enabled && PolicyResolver.RawGlobalValue(PolicyCatalog.KeyGameScheduling) != "1";
            // 进程权限历史不能推断线程权限 配置摘要保留用户选择 实际结果由运行快照说明
            criticalThreadEnabled.Summary = globallyOff ? ThreadUi("已全局停用 · 打开开关恢复", "Disabled globally · switch on to restore")
                : !enabled ? ""
                : ThreadLayoutDescriptions.StrategyName(rule);
            criticalThreadEnabled.SummaryColor = globallyOff ? Theme.Warning : Color.Empty;
            criticalThreadEnabled.Invalidate();
            criticalThreadEnabled.Enabled = true;
            bool pending = criticalThreadView != null && criticalThreadView.Pending;
            criticalThreadRuntime.Text = CriticalThreadRuntimeText();
            criticalThreadIssue = pending || criticalThreadError != null;
            criticalThreadResult.Visible = true;
            LayoutCriticalThreadEditor();
        }
        private void RefreshPerformanceEnvironmentObservation()
        {
            QueueEnvironmentObservation(true);
            SyncPerformanceTuningEnvironment();
            SyncEnvironmentPerformanceOptions();
        }
        private void SyncEnvStatus()
        {
            QueueEnvironmentObservation(false);
        }
        private void RefreshEnvironmentStateAsync()
        {
            if (UiActive)
            {
                SyncEnvironmentToggles();
            }
        }
        private void SyncEnvironmentToggles()
        {
            SyncPerformanceEnvironmentStatus();
            SyncEnvStatus();
        }
        private void SyncPerformanceEnvironmentStatus()
        {
            SyncEnvironmentPerformanceOptions();
            SyncPerformanceTuningEnvironment();
            SyncEnvironmentGameDvr();
            SyncEnvironmentWindowed();
            SyncEnvironmentNicLowLatency();
            QueueEnvironmentObservation(false);
        }
        private void SyncEnvironmentPerformanceOptions()
        {
            foreach (KeyValuePair<string, Toggle> environmentPerformanceSwitch in environmentPerformanceSwitches)
            {
                string key = environmentPerformanceSwitch.Key;
                bool cachedEnvironmentPreferenceSucceeded = CachedEnvironmentPreference(key);
                EnvironmentGraphicsObservation snapshot = environmentObservation.Snapshot;
                environmentPerformanceSwitch.Value.SetSilently(cachedEnvironmentPreferenceSucceeded);
                environmentPerformanceSwitch.Value.Enabled = snapshot != null;
                SettingCard settingCard = environmentPerformanceCards[key];
                string automaticExecutionStateResult = gameMode.AutomaticExecutionState(key);
                string message;
                switch (automaticExecutionStateResult)
                {
                default:
                    message = (key == "AutoGlobalTimer" && automaticExecutionStateResult == "unsupported" && cachedEnvironmentPreferenceSucceeded) ? Lang.T("env.performance.ready") : (automaticExecutionStateResult == "unsupported" ? Lang.T("lock.na") : (cachedEnvironmentPreferenceSucceeded ? Lang.T("env.performance.pending") : Lang.T("env.performance.off")));
                    break;
                case "restored":
                    message = PerformanceTuning.Label(automaticExecutionStateResult);
                    break;
                case "ready":
                    message = Lang.T("env.performance.ready");
                    break;
                case "timer-locked":
                case "timer-limited":
                case "timer-unverified":
                    message = GameMode.AutomationStateLabel(automaticExecutionStateResult);
                    break;
                case "timer-requested":
                    message = Lang.T("env.performance.requested");
                    break;
                case "failed":
                case "restore-failed":
                    message = Lang.T("env.performance.failed");
                    break;
                case "stopped":
                    message = PerformanceTuning.Label(automaticExecutionStateResult);
                    break;
                case "restore-pending-reboot":
                    message = Lang.T("env.performance.restore.reboot");
                    break;
                case "pending-reboot":
                    message = Lang.T("env.performance.reboot");
                    break;
                case "unverified":
                    message = Lang.T("env.performance.unverified");
                    break;
                }
                Color ink;
                switch (automaticExecutionStateResult)
                {
                default:
                    ink = (cachedEnvironmentPreferenceSucceeded ? Theme.Accent : Theme.Dim);
                    break;
                case "failed":
                case "restore-failed":
                case "stopped":
                    ink = Theme.Warning;
                    break;
                }
                settingCard.SetStatus(message, ink);
                if (key == "AutoGlobalTimer")
                {
                    string globalTimerResolutionDetail = gameMode.GlobalTimerResolutionDetail;
                    settingCard.Desc = GlobalTimerDescription(automaticExecutionStateResult, cachedEnvironmentPreferenceSucceeded, globalTimerResolutionDetail);
                    settingCard.AccessibleDescription = settingCard.Desc;
                }
            }
        }
        private void SyncEnvironmentGameDvr()
        {
            if (swEnvironmentGameDvr != null && cardEnvironmentGameDvr != null)
            {
                swEnvironmentGameDvr.SetSilently(gameMode.KillGameDvr);
                string automaticExecutionStateResult = gameMode.AutomaticExecutionState("GameDvrOff");
                bool dvrFailed = automaticExecutionStateResult == "failed" || automaticExecutionStateResult == "restore-failed" || automaticExecutionStateResult == "stopped";
                cardEnvironmentGameDvr.SetStatus(EnvironmentGameDvrStatus(), dvrFailed ? Theme.Warning : (gameMode.KillGameDvr ? Theme.Accent : Theme.Dim));
            }
        }
        // 状态来自后台观测 观测到之前开关不可用
        private void SyncEnvironmentWindowed()
        {
            if (swEnvironmentWindowed == null || cardEnvironmentWindowed == null)
            {
                return;
            }
            EnvironmentGraphicsObservation snapshot = environmentObservation.Snapshot;
            if (snapshot == null)
            {
                swEnvironmentWindowed.Enabled = false;
                cardEnvironmentWindowed.SetStatus(Lang.T("env.graphics.unknown"), Theme.Dim);
                return;
            }
            swEnvironmentWindowed.SetSilently(snapshot.WindowedReadable && snapshot.WindowedOn);
            swEnvironmentWindowed.Enabled = snapshot.WindowedReadable && snapshot.WindowedSupported;
            string status = !snapshot.WindowedReadable ? Lang.T("env.graphics.unknown") : !snapshot.WindowedSupported ? Lang.T("lock.na")
                : snapshot.WindowedOwned ? Lang.T(snapshot.WindowedOn ? "env.windowed.owned.on" : "env.windowed.owned.off")
                : Lang.T(snapshot.WindowedOn ? "lock.external" : "env.graphics.off");
            cardEnvironmentWindowed.SetStatus(status, snapshot.WindowedOwned && snapshot.WindowedReadable ? Theme.Accent : Theme.Dim);
        }
        private void SyncEnvironmentNicLowLatency()
        {
            if (swEnvironmentNicLowLatency == null || cardEnvironmentNicLowLatency == null)
            {
                return;
            }
            bool pending = NicLowLatencyTweak.RestorePending;
            bool active = !pending && (NicLowLatencyTweak.OwnsState || Settings.Load(NicLowLatencyTweak.PreferenceKey, false));
            swEnvironmentNicLowLatency.SetSilently(active || pending);
            swEnvironmentNicLowLatency.Enabled = true;
            cardEnvironmentNicLowLatency.SetStatus(Lang.T(pending ? "env.niclowlat.pending" : active ? "env.niclowlat.state.on" : "env.graphics.off"),
                active ? Theme.Accent : Theme.Dim);
        }
        private void SyncPerformanceTuningEnvironment()
        {
            if (systemEnhancementAdjust == null || systemEnhancementAdjust.IsDisposed
                || cardPerformanceEnvironmentBundle == null || cardPerformanceEnvironmentBundle.IsDisposed)
            {
                return;
            }
            string summary = SystemEnhancementSummary();
            if (cardPerformanceEnvironmentBundle.Desc == summary) return;
            systemEnhancementAdjust.AccessibleDescription = summary;
            cardPerformanceEnvironmentBundle.Desc = summary;
        }
        private void RefreshGames()
        {
            if (base.IsDisposed || lstGames == null || lstGames.IsDisposed)
            {
                return;
            }
            Interlocked.Increment(ref runningVersion);
            if (swAutoAdd != null)
            {
                swAutoAdd.Checked = gameMode.AutoAddFullscreen;
            }
            string id = null;
            GameLibraryItem selectedItem = lstGames.SelectedItem;
            if (selectedItem != null && selectedItem.Profile != null)
            {
                id = selectedItem.Profile.Id;
            }
            List<GameProfile> profiles = gameMode.GetProfiles();
            Dictionary<string, bool> dictionary = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
            foreach (GameLibraryItem item in lstGames.Items)
            {
                if (item != null && item.Profile != null && !string.IsNullOrEmpty(item.Profile.ExecutablePath))
                {
                    dictionary[item.Profile.ExecutablePath] = item.Running;
                }
            }
            List<GameLibraryItem> list = new List<GameLibraryItem>();
            foreach (GameProfile item2 in profiles)
            {
                list.Add(new GameLibraryItem(item2, RunningIn(dictionary, item2.ExecutablePath), gameMode.HasRendererObservation(item2)));
            }
            lstGames.SetItems(list);
            if (id != null)
            {
                SelectProfile(id);
            }
            bool showEmpty = lstGames.Items.Count == 0;
            lstGames.Visible = true;
            if (gameListPanel != null)
            {
                gameListPanel.ShowEmpty = showEmpty;
                gameListPanel.Invalidate();
            }
            if (lblLibraryCount != null)
            {
                int count = profiles.Count;
                lblLibraryCount.Text = Lang.Effective == Lang.Portuguese
                    ? count + (count == 1 ? " jogo" : " jogos")
                    : AutoText(count + " 款游戏", count + " games");
            }
            SyncLibraryDuplicates(profiles);
            SyncLibraryHint();
            RefreshLibraryInspector();
            if (UiActive && curPage == pageLibrary)
            {
                RefreshGameRunningStates(true);
            }
        }
        private void SyncLibraryHint()
        {
            if (lblLibraryHint != null)
            {
                lblLibraryHint.Text = Lang.T("v15.library.drop");
                lblLibraryHint.ForeColor = Theme.Dim;
            }
        }
        private void RefreshGameRunningStates(bool force = false)
        {
            if (base.IsDisposed || !UiActive || lstGames == null || lstGames.IsDisposed)
            {
                return;
            }
            long ticks = DateTime.UtcNow.Ticks;
            if (!force && ticks < Interlocked.Read(ref nextRunningProbeTicks))
            {
                return;
            }
            if (Interlocked.Exchange(ref runningBusy, 1) == 1)
            {
                if (force)
                {
                    Interlocked.Exchange(ref runningPending, 1);
                    Interlocked.Exchange(ref nextRunningProbeTicks, 0L);
                }
                return;
            }
            Interlocked.Exchange(ref runningPending, 0);
            Interlocked.Exchange(ref nextRunningProbeTicks, ticks + RunningProbeIntervalTicks);
            int version = Volatile.Read(ref runningVersion);
            GameLibraryGallery list = lstGames;
            List<string> paths = new List<string>();
            foreach (GameLibraryItem item in list.Items)
            {
                GameLibraryItem gameLibraryItem = item as GameLibraryItem;
                if (gameLibraryItem != null && gameLibraryItem.Profile != null)
                {
                    paths.Add(gameLibraryItem.Profile.ExecutablePath);
                }
            }
            paths.Sort(StringComparer.OrdinalIgnoreCase);
            string observationKey = string.Join("\n", paths.ToArray()).ToLowerInvariant();
            long observationSession = gameMode == null ? 0 : gameMode.AutomaticSessionSerial;
            if (!runningObservationFailures.Allowed(0, observationSession, observationKey, "running"))
            {
                Interlocked.Exchange(ref runningBusy, 0);
                return;
            }
            try
            {
                QueueUiStateWork(delegate
                {
                    Dictionary<string, bool> states = null;
                    try
                    {
                        states = QueryLibraryRunningState(paths, force);
                        // 成功快照不补充当前游戏列表的失败预算 真实新会话或列表变化仍独立计数
                    }
                    catch
                    {
                        int failures = runningObservationFailures.Failed(0, observationSession, observationKey, "running");
                        Logger.Info(Logger.Format("游戏库运行状态观测失败={0}/3", "Library running observation failure={0}/3", failures));
                    }
                    try
                    {
                        PostUiStateResult(delegate
                        {
                            try
                            {
                                if (!base.IsDisposed && UiActive && states != null && object.ReferenceEquals(list, lstGames) && !list.IsDisposed && version == Volatile.Read(ref runningVersion))
                                {
                                    ApplyRunningStates(states);
                                }
                            }
                            finally
                            {
                                FinishGameRunningRefresh();
                            }
                        });
                    }
                    catch
                    {
                        ReleaseGameRunningRefresh();
                    }
                });
            }
            catch
            {
                int failures = runningObservationFailures.Failed(0, observationSession, observationKey, "running");
                Logger.Info(Logger.Format("游戏库运行状态观测入队失败={0}/3", "Library running observation queue failure={0}/3", failures));
                ReleaseGameRunningRefresh();
            }
        }
        private void RefreshLibraryInspector()
        {
            if (lstGames == null)
            {
                return;
            }
            lstGames.RefreshConfiguration();
            AdjustLibraryCardDensity();
            GameConfigurationDialog gameConfigurationDialog = libraryConfigurationDialog;
            if (gameConfigurationDialog != null && !gameConfigurationDialog.IsDisposed && gameConfigurationDialog.Visible)
            {
                GameLibraryItem gameLibraryItem = ConfigurationItem(gameConfigurationDialog.ProfileId);
                if (gameLibraryItem == null)
                {
                    gameConfigurationDialog.Close();
                    return;
                }
                ((LibraryGameConfiguration)gameConfigurationDialog.ConfigurationContent).RefreshItem(gameLibraryItem);
                gameConfigurationDialog.RefreshGame(gameLibraryItem, GameIcon(gameLibraryItem.Profile.ExecutablePath));
            }
        }
        private void RefreshLog()
        {
            RefreshLog(false);
        }
        private void RefreshLog(bool force)
        {
            if (logStream == null)
            {
                return;
            }
            SyncLogHint();
            logStream.SessionToken = gameMode.AutomationSession;
            long version = Logger.Version;
            if (force || version != logSeenVersion || !object.ReferenceEquals(logSeenStream, logStream))
            {
                logSeenVersion = version;
                logSeenStream = logStream;
                bool setTextSucceeded = logStream.SetText(Logger.Tail(2000));
                if (force && !setTextSucceeded)
                {
                    logStream.Invalidate();
                }
            }
        }
        private void SyncLogHint()
        {
            if (lblLogStreamHint != null)
            {
                bool paused = !Logger.WritesEnabled;
                lblLogStreamHint.Text = paused ? Lang.Ui("v20.log.paused") : "";
                lblLogStreamHint.ForeColor = LogStreamView.SeverityColor(LogEventSeverity.Warning);
                lblLogStreamHint.Visible = paused;
            }
        }
        private void RefreshOverviewGameStatus()
        {
            if (lblStatus == null || lblStatus.IsDisposed || overviewArmedInfo == null || overviewArmedInfo.IsDisposed) return;
            string activeName, armedName;
            gameMode.GetOverviewGameNames(out activeName, out armedName);
            bool armed = !string.IsNullOrEmpty(armedName);
            string status = activeName ?? Lang.T(armed ? "workflow.game.armed" : "workflow.game.waiting");
            string details = armed ? Lang.F("workflow.game.armed.hint", armedName) : "";
            if (lblStatus.Text != status)
            {
                lblStatus.Text = status;
                FitLabelFont(lblStatus, true, 14.5f, 9.5f);
            }
            overviewArmedInfo.TabStop = armed;
            statusDot.Visible = !armed;
            overviewArmedInfo.Visible = armed;
            if (overviewArmedInfo.AccessibleDescription != details)
            {
                lblStatus.AccessibleDescription = details;
                overviewArmedInfo.AccessibleDescription = details;
                PerformanceInformationTip.Cancel(overviewArmedInfo);
                if (armed && overviewArmedInfo.Visible && overviewArmedInfo.IsHandleCreated
                    && overviewArmedInfo.ClientRectangle.Contains(overviewArmedInfo.PointToClient(Cursor.Position)))
                    PerformanceInformationTip.Schedule(overviewArmedInfo, details);
            }
        }

        private void RefreshOverviewAttention()
        {
            if (lblStatus != null && !lblStatus.IsDisposed && gameMode != null)
            {
                RefreshOverviewGameStatus();
                bool pulseValue = gameMode.Enabled && gameMode.IsActive;
                statusDot.Color = ((!gameMode.Enabled) ? Theme.Dim : (pulseValue ? Theme.Green : Theme.Accent));
                statusDot.Pulse = pulseValue;
                swGame.SetSilently(gameMode.Enabled);
                swGame.AccessibleDescription = gameMode.StatusText;
                RefreshOverviewGuardActivity();
                paviseCore.AccessibleName = ModeButton.ModeName(gameMode.ActivePreset);
                paviseCore.AccessibleDescription = gameMode.StatusText;
            }
        }
        private void RefreshUpdatePresentation()
        {
            bool visibleValue = !UpdateChecker.Disabled && latestUpdate != null && UpdateChecker.IsNewer(latestUpdate.Latest, App.Version);
            if (btnUpdateHint != null && !btnUpdateHint.IsDisposed)
            {
                btnUpdateHint.Text = (visibleValue ? Lang.F("site.update.available", latestUpdate.Latest) : "");
                btnUpdateHint.AccessibleName = btnUpdateHint.Text;
                btnUpdateHint.Visible = visibleValue;
            }
            if (updateBadge != null && !updateBadge.IsDisposed)
            {
                updateBadge.Visible = visibleValue;
            }
            RefreshAboutUpdate();
        }
        private void RefreshDonateButton()
        {
            if (btnDonate != null && !btnDonate.IsDisposed)
            {
                btnDonate.Text = Lang.T(donateLoading ? "donate.loading" : "donate.entry");
                btnDonate.AccessibleName = btnDonate.Text;
                btnDonate.Enabled = !donateLoading;
                btnDonate.Cursor = (donateLoading ? Cursors.WaitCursor : Cursors.Hand);
                btnDonate.Invalidate();
            }
        }
        private void RefreshBoostPresentation()
        {
            if (lblOverviewBoost != null)
            {
                string boostStatusText = gameMode.BoostStatusText;
                if (lblOverviewBoost.Text != boostStatusText)
                {
                    lblOverviewBoost.Text = boostStatusText;
                }
                lblOverviewBoost.ForeColor = (gameMode.BoostStateVerified ? Theme.Green : (gameMode.BoostHandleProtected ? Theme.Dim : Theme.Fg));
            }
        }
        private void RefreshPolicyPresentation()
        {
            RefreshStandbyCleanerPresentation();
        }
        private void SyncBackdropAppearance()
        {
            bool active = Backdrop.Active;
            if (btnBackdrop != null)
            {
                btnBackdrop.Text = Lang.T(active ? "btn.backdrop.change" : "btn.backdrop.set");
            }
            if (btnBackdropReset != null)
            {
                btnBackdropReset.Enabled = active;
            }
            if (pickBackdropDim != null)
            {
                pickBackdropDim.Enabled = active;
                pickBackdropDim.Index = (active ? (Backdrop.Dim + 1) : 0);
            }
            if (lblBackdropState != null)
            {
                string message = ((active && pickBackdropDim != null && pickBackdropDim.Labels != null) ? pickBackdropDim.Labels[Backdrop.Dim + 1] : "");
                lblBackdropState.Text = (active ? Lang.F("backdrop.status.on", message) : Lang.T("backdrop.status.off"));
                lblBackdropState.ForeColor = (active ? Theme.Accent : Theme.Dim);
            }
            if (backdropPreview != null)
            {
                backdropPreview.Invalidate();
            }
        }
        private void RefreshModeAccentLabels()
        {
            for (int i = 0; i < modeAccentLabels.Length; i++)
            {
                Label label = modeAccentLabels[i];
                if (label != null && !label.IsDisposed)
                {
                    PerformancePreset performancePreset = (PerformancePreset)i;
                    bool sameVisualPreset = performancePreset == visualMode;
                    label.ForeColor = (sameVisualPreset ? Theme.ModeColor(performancePreset) : Theme.Fg);
                    label.Font = Theme.UI(8.6f, sameVisualPreset);
                }
            }
        }
        private void SyncShaderCleanupPresentation()
        {
            bool shaderCleanupBusy = ShaderCleanupBusy;
            if (btnShaderGo != null && !btnShaderGo.IsDisposed)
            {
                btnShaderGo.Enabled = !shaderCleanupBusy;
            }
            if (shaderCleanupBusy && cardShader != null && !cardShader.IsDisposed)
            {
                cardShader.Value = Lang.T("shader.busy");
            }
        }
        private void RefreshSlowStateAsync()
        {
            if (base.IsDisposed || !UiActive)
            {
                return;
            }

            if (Interlocked.CompareExchange(ref slowBusy, 1, 0) != 0)
            {
                Interlocked.Exchange(ref slowPending, 1);
                return;
            }
            Interlocked.Exchange(ref slowPending, 0);
            int version = Volatile.Read(ref slowVersion);
            Toggle auto = swAuto;
            SettingCard shader = cardShader;
            try
            {
                QueueUiStateWork(delegate
                {
                    bool task = false;
                    bool taskKnown = false;
                    long shaderBytes = -1L;
                    try
                    {
                        task = QueryStartupTaskState();
                        taskKnown = true;
                    }
                    catch
                    {
                    }
                    try
                    {
                        if (!ShaderCleanupBusy)
                        {
                            shaderBytes = MeasureSettingsShaderCache();
                        }
                    }
                    catch
                    {
                    }
                    try
                    {
                        PostUiStateResult(delegate
                        {
                            try
                            {
                                if (!base.IsDisposed && UiActive && object.ReferenceEquals(auto, swAuto) && object.ReferenceEquals(shader, cardShader))
                                {
                                    if (version == Volatile.Read(ref slowVersion) && Volatile.Read(ref startupTaskChanging) == 0 && auto != null && !auto.IsDisposed)
                                    {
                                        if (taskKnown) auto.SetSilently(LatestStartupTaskState(task));
                                        auto.Enabled = true;
                                    }
                                    if (shader != null && !shader.IsDisposed && !ShaderCleanupBusy && shaderBytes >= 0)
                                    {
                                        shader.Value = CacheSweep.FmtBytes(shaderBytes);
                                    }
                                }
                            }
                            finally
                            {
                                FinishSlowStateRefresh();
                            }
                        });
                    }
                    catch
                    {
                        Interlocked.Exchange(ref slowBusy, 0);
                    }
                });
            }
            catch
            {
                Interlocked.Exchange(ref slowBusy, 0);
            }
        }
        private void RefreshStandbyCleanerPresentation()
        {
            if (swPolicyStandbyCleaner != null)
            {
                swPolicyStandbyCleaner.SetSilently(gameMode.StandbyCleanerEnabled);
                swPolicyStandbyCleaner.Enabled = elevated || gameMode.StandbyCleanerEnabled;
            }
            if (cardPolicyStandbyCleaner != null)
            {
                string notice = !gameMode.StandbyCleaningOptionsValid ? Lang.T("standbycleaner.config.invalid")
                    : !elevated ? Lang.T("gm.standbycleaner.needadmin") : null;
                string summary = notice ?? AutoText("对局中 · 双阈值触发", "During matches · both thresholds");
                cardPolicyStandbyCleaner.Desc = notice ?? StandbyCleanerDetail();
                if (cardPolicyStandbyCleaner.Summary != summary)
                {
                    cardPolicyStandbyCleaner.Summary = summary;
                    cardPolicyStandbyCleaner.Invalidate();
                }
            }
        }
        internal void SyncWhitelistPlatformHint()
        {
            if (lblWhiteHint != null && !lblWhiteHint.IsDisposed)
            {
                if (whiteFilters != null)
                {
                    whiteFilters.AccessibleDescription = Lang.T("white.platform.hint");
                }
                AppendDetectedPlatformHint();
                SyncWhitelistRemoveAction();
            }
        }
        private void SyncWhitelistRemoveAction()
        {
            if (btnRemoveWhitelist != null && !btnRemoveWhitelist.IsDisposed)
            {
                bool canRemove = CanRemoveSelectedWhitelist();
                btnRemoveWhitelist.Visible = canRemove;
                btnRemoveWhitelist.Enabled = canRemove;
            }
            if (lblWhiteHint != null && !lblWhiteHint.IsDisposed)
            {
                WhitelistItem whitelistItem = ((lstWhite == null) ? null : lstWhite.SelectedItem);
                lblWhiteHint.Text = ((whitelistItem == null) ? (whiteFilters != null && whiteFilters.VerticalChoices
                    ? PanelText("选择规则查看匹配范围和可用操作", "Select a rule to see its scope and actions", "Selecione uma regra para ver o escopo e as ações")
                    : AutoText("拖入 EXE 或快捷方式即可添加", "Drop an EXE or shortcut to add it")) : (whitelistItem.Keyword != null) ? AutoText("名称或文件信息包含此词的程序按外设保护", "Apps whose name or file details contain this word are protected as peripherals") : (whitelistItem.Automatic ? AutoText("双击或点详情查看匹配范围", "Double-click or open details to view matching rules") : ((whitelistItem.View != null && whitelistItem.View.Required) ? AutoText("系统依赖，保持保护", "System dependency · protected") : ((whitelistItem.View != null && whitelistItem.View.PlatformId != null) ? AutoText("移除后按普通后台规则处理", "Removal applies normal background rules") : AutoText("保护此应用与已验证的子进程", "Protects this app and verified descendants")))));
            }
        }
        internal void RefreshWhitelist(bool deep)
        {
            if (base.IsDisposed || lstWhite == null || lstWhite.IsDisposed || whitePanel == null || whitePanel.IsDisposed)
            {
                return;
            }
            int version = Interlocked.Increment(ref whiteVersion);
            List<WhitelistRuleView> views = QueryWhitelistState(false);
            FillWhitelist(views);
            if (!deep || !UiActive)
            {
                return;
            }
            if (Interlocked.CompareExchange(ref whiteBusy, 1, 0) != 0)
            {
                Interlocked.Exchange(ref whitePending, 1);
                return;
            }
            Interlocked.Exchange(ref whitePending, 0);
            WhitelistList list = lstWhite;
            EmptyStatePanel panel = whitePanel;
            try
            {
                QueueUiStateWork(delegate
                {
                    List<WhitelistRuleView> full = null;
                    try
                    {
                        full = QueryWhitelistState(true);
                    }
                    catch
                    {
                    }
                    try
                    {
                        PostUiStateResult(delegate
                        {
                            try
                            {
                                if (!base.IsDisposed && UiActive && full != null && version == Volatile.Read(ref whiteVersion) && object.ReferenceEquals(list, lstWhite) && object.ReferenceEquals(panel, whitePanel) && !list.IsDisposed && !panel.IsDisposed)
                                {
                                    FillWhitelist(full);
                                }
                            }
                            finally
                            {
                                FinishWhitelistRefresh();
                            }
                        });
                    }
                    catch
                    {
                        Interlocked.Exchange(ref whiteBusy, 0);
                    }
                });
            }
            catch
            {
                Interlocked.Exchange(ref whiteBusy, 0);
            }
        }
        private void RefreshBackdrop()
        {
            StopPageReveal();
            ApplyBackdropLabels(this);
            Invalidate(true);
            Update();
        }
        private void RefreshStrategyControls()
        {
            if (modeFlyout != null && !modeFlyout.IsDisposed)
            {
                modeFlyout.Scene.Index = ((gameMode.Preset == PerformancePreset.Competitive) ? 1 : 0);
                modeFlyout.Scene.Enabled = !gameMode.ModeSwitchLocked;
                RefreshBackgroundGovernanceControl();
                modeFlyout.SetLaptopPerformance(gameMode.LaptopPerformance.SupportKnown && gameMode.LaptopPerformance.Supported);
                modeFlyout.LaptopPerformance.SetSilently(gameMode.LaptopPerformance.Enabled);
                if (PowerPlan.HandheldBypass && (powerPlanChoices.Count != 1 || powerPlanChoices[0] != "off"))
                    LoadStrategyPowerChoices();
                powerButton.Enabled = !PowerPlan.HandheldBypass && (!gameMode.Enabled || !gameMode.IsActive);
                if (!powerButton.Enabled)
                {
                    powerButton.CloseDropDown();
                }
                if (modeFlyout.Visible)
                {
                    string selectedPlan = PowerPlan.EffectivePlanId;
                    int matchIndex = powerPlanChoices.FindIndex(id => string.Equals(id, selectedPlan, StringComparison.OrdinalIgnoreCase));
                    if (matchIndex >= 0)
                    {
                        powerButton.SetSilently(matchIndex);
                    }
                    LayoutModeFlyout();
                }
            }
        }
        public void SyncAllToggles()
        {
            if (base.InvokeRequired)
            {
                BeginInvoke(new MethodInvoker(SyncAllToggles));
            }
            else if (!base.IsDisposed && UiActive)
            {
                if (builtLang != Lang.Cur)
                {
                    RebuildUi();
                    return;
                }
                SyncToggleValues();
                RefreshSlowStateAsync();
                RefreshEnvironmentStateAsync();
            }
        }
        private void SyncToggleValues()
        {
            if (gameMode != null)
            {
                if (swGame != null)
                {
                    swGame.SetSilently(gameMode.Enabled);
                }
                if (swAutoHide != null)
                {
                    swAutoHide.SetSilently(Settings.Load("AutoHideOnGame", true));
                }
                if (swUpdateOff != null)
                {
                    swUpdateOff.SetSilently(UpdateChecker.Disabled);
                }
                if (swLogWrites != null)
                {
                    swLogWrites.SetSilently(Settings.Load("LogWritesEnabled", true));
                }
                for (int i = 0; i < policySync.Count; i++)
                {
                    policySync[i]();
                }
                RefreshStrategyControls();
                SyncEnvironmentToggles();
                UpdateModePresentation(false);
            }
        }
        private void UpdateModePresentation(bool animate)
        {
            RefreshStrategyControls();
            PerformancePreset activePreset = gameMode.ActivePreset;
            bool enabled = gameMode.Enabled;
            bool isActive = gameMode.IsActive;
            string sessionPolicySourceName = gameMode.SessionPolicySourceName;
            bool firstVisualUpdate = !modeVisualInitialized;
            bool presetChanged = firstVisualUpdate || activePreset != visualMode || enabled != visualEnabled;
            bool activityChanged = firstVisualUpdate || isActive != visualActive || !string.Equals(sessionPolicySourceName, visualPolicySource, StringComparison.Ordinal);
            if (presetChanged)
            {
                if (modeButton != null)
                {
                    modeButton.SetMode(activePreset);
                }
                if (lblHeroMode != null)
                {
                    lblHeroMode.Text = ModeButton.ModeName(activePreset);
                }
            }
            if (activityChanged)
            {
                if (modeButton != null)
                {
                    modeButton.SetSource(ModeSourceText(sessionPolicySourceName, true));
                }
                if (lblHeroSource != null)
                {
                    lblHeroSource.Text = ModeSourceText(sessionPolicySourceName, false);
                }
            }
            if (paviseCore != null)
            {
                paviseCore.SetState(activePreset, enabled, isActive);
            }
            if (activePreset != visualMode)
            {
                visualMode = activePreset;
                Theme.SetMode(activePreset, animate);
            }
            visualEnabled = enabled;
            visualActive = isActive;
            visualPolicySource = sessionPolicySourceName;
            modeVisualInitialized = true;
            if (root != null)
            {
                Control control = root.Controls["WorkspaceTopBar"];
                WorkspaceBrand workspaceBrand = ((control == null) ? null : (control.Controls["WorkspaceBrand"] as WorkspaceBrand));
                if (workspaceBrand != null)
                {
                    workspaceBrand.SetState(activePreset, enabled);
                }
            }
            if (presetChanged)
            {
                RefreshModeAccentLabels();
                if (nav != null)
                {
                    nav.SetMode(activePreset, enabled);
                }
                if (tuningNav != null)
                {
                    tuningNav.SetMode(activePreset, enabled);
                }
                using (Icon runtimeIcon = IconArt.MakeMultiIcon(activePreset, enabled))
                {
                    SetRuntimeIcon(runtimeIcon);
                }
                if (curPage == pagePolicy)
                {
                    RefreshAutomationPage();
                }
            }
        }
        private static void RefreshMenuPalette(ToolStrip menu, UiPalette previous, UiPalette next)
        {
            menu.BackColor = previous.Remap(menu.BackColor, next);
            menu.ForeColor = previous.Remap(menu.ForeColor, next);
            foreach (ToolStripItem item in menu.Items)
            {
                item.BackColor = previous.Remap(item.BackColor, next);
                item.ForeColor = previous.Remap(item.ForeColor, next);
                ToolStripDropDownItem toolStripDropDownItem = item as ToolStripDropDownItem;
                if (toolStripDropDownItem != null && toolStripDropDownItem.HasDropDownItems)
                {
                    RefreshMenuPalette(toolStripDropDownItem.DropDown, previous, next);
                }
            }
        }
        private void RefreshAccentLabels()
        {
            for (int accentLabelsIndex = accentLabels.Count - 1; accentLabelsIndex >= 0; accentLabelsIndex--)
            {
                Label label = accentLabels[accentLabelsIndex];
                if (label == null || label.IsDisposed)
                {
                    accentLabels.RemoveAt(accentLabelsIndex);
                }
                else
                {
                    label.ForeColor = Theme.Accent;
                    LinkLabel linkLabel = label as LinkLabel;
                    if (linkLabel != null)
                    {
                        linkLabel.LinkColor = Theme.Accent;
                        linkLabel.VisitedLinkColor = Theme.Accent;
                        linkLabel.ActiveLinkColor = Theme.Fg;
                    }
                }
            }
        }
        // 后台拉起或系统拒绝抢焦点时 窗口会显示却收不到激活和失活事件 按实际前台窗口同步 避免核心动画误以为仍在前台而持续逐帧重绘
        private void SyncUiForegroundFromWindow()
        {
            if (shotMode)
            {
                return;
            }
            SyncUiForeground(base.IsHandleCreated && GetForegroundWindow() == base.Handle);
        }
        private void SyncUiForeground(bool foreground)
        {
            uiForeground = foreground;
            if (paviseCore != null)
            {
                paviseCore.SetForeground(foreground);
            }
            if (foreground && UiActive)
            {
                UiClock.Wake();
                UiClock.WakeSlow();
            }
        }
#if PAVISE_SELFTEST
        internal static bool SuppressUiWorkersForTest;
#endif
        private void SyncUiActivity()
        {
            bool shouldRunUi = !runtimeShutdownBusy && !RealExit
                && ShouldRunUi(base.IsHandleCreated && !base.IsDisposed && !base.Disposing && base.Visible, base.WindowState);
#if PAVISE_SELFTEST
            if (SuppressUiWorkersForTest) shouldRunUi = false;
#endif
            if (uiActivityKnown && uiActive == shouldRunUi)
            {
                return;
            }
            uiActivityKnown = true;
            uiActive = shouldRunUi;
            bool gameActive = gameMode != null && gameMode.Enabled && gameMode.IsActive;
            SyncAutoHideBaseline(gameActive, ref lastGameActive, ref autoHideArmed);
            if (!shouldRunUi)
            {
                StopPageReveal();
                SetOverviewTelemetryActive(false);
                if (gpuSpoofCard != null) gpuSpoofCard.SetPageActive(false);
                SetGpuOcPageActive(false);

                if (uiTimer != null)
                {
                    uiTimer.Stop();
                }
                CancelAutoHide();
                UiClock.Suspended = true;
                if (paviseCore != null)
                {
                    paviseCore.SetAnimationEnabled(false);
                }
            }
            else if (builtLang != Lang.Cur)
            {
                RebuildUi();
            }
            else
            {
                RefreshLightweightUiState();
                SyncToggleValues();
                UiClock.Suspended = false;
                if (uiTimer != null)
                {
                    uiTimer.Start();
                }
                UiClock.Wake();
                UiClock.WakeSlow();
                NotifyPageActivation();
            }
            if (shouldRunUi)
            {
                SyncUiForegroundFromWindow();
            }
        }
        private void RefreshLightweightUiState()
        {
            if (gameMode == null)
            {
                return;
            }
            bool frozenValue = gameMode.Enabled && gameMode.IsActive;
            if (curPage == pageOverview)
            {
                RefreshOverviewAttention();
            }
            else
            {
                RefreshOverviewGameStatus();
            }
            UiClock.Frozen = frozenValue;
            if (statusDot != null)
            {
                statusDot.Color = ((!gameMode.Enabled) ? Theme.Dim : (frozenValue ? Theme.Green : Theme.Accent));
                statusDot.Pulse = frozenValue;
            }
            if (paviseCore != null)
            {
                paviseCore.SetState(gameMode.ActivePreset, gameMode.Enabled, frozenValue);
            }
            if (lblSub != null && elevated)
            {
                string activeGame = gameMode.ActiveGame;
                string textValue2 = Lang.T("title.admin") + " " + ((activeGame != null) ? Lang.F("title.guard", activeGame) : Lang.T("v20.admin.ready"));
                if (lblSub.Text != textValue2)
                {
                    lblSub.Text = textValue2;
                }
                lblSub.ForeColor = ((activeGame != null) ? Theme.Green : Theme.Faint);
            }
            RefreshBoostPresentation();
        }
        internal static void SyncAutoHideBaseline(bool gameActive, ref bool lastActive, ref bool armed)
        {
            lastActive = gameActive;
            armed = gameActive;
        }
        private void UpdateAutoHide(bool gameActive)
        {
            switch (NextAutoHide(gameActive, ref lastGameActive, ref autoHideArmed, Settings.LoadCached("AutoHideOnGame", true), UiActive))
            {
            case AutoHideAction.Cancel:
                CancelAutoHide();
                break;
            case AutoHideAction.Schedule:
                CancelAutoHide();
                autoHideTimer = new System.Windows.Forms.Timer();
                autoHideTimer.Interval = 10000;
                autoHideTimer.Tick += OnAutoHideTick;
                autoHideTimer.Start();
                break;
            }
        }
    }
}
