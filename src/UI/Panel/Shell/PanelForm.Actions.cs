using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace PaviseApp
{
    internal partial class PanelForm : Form
    {
        private void ShowReleaseNotes()
        {
            if (releaseNotesShowing || base.IsDisposed || base.Disposing) return;
            ReleaseNote current = ReleaseNotes.Current;
            if (current != null)
            {
                releaseNotesShowing = true;
                try
                {
                    PaviseDialog.Show(this, current.FormatTitle(), current.FormatBody(), null, 640);
                    // 确认失败留到下次启动处理 不能每次托盘激活都重试
                    releaseNotesAutoHandled = true;
                    if (!ReleaseNotes.MarkSeen()) Logger.Info(Logger.Text("更新说明已展示，但版本确认状态未能保存", "Release notes shown; version acknowledgement could not be saved"));
                }
                finally { releaseNotesShowing = false; }
            }
        }
        private void ShowAuditIdle()
        {
            auditScanActive = false;
            auditRating = null;
            auditScan.SetIdle(Lang.T("audit.idle.title"), Lang.F("audit.idle.hint", SystemAudit.DefaultMeasureSeconds));
            auditScan.Visible = false;
            auditScroll.Visible = false;
            SetToolbarVisible(false);
            btnAuditStart.Visible = true;
            btnAuditStart.BringToFront();
            LayoutAuditViewport();
        }
#if PAVISE_SELFTEST || PAVISE_PERFLAB
        internal Func<int, Func<bool>, Action<float, string>, AuditReport> AuditCollectForTest;
        internal Func<AuditReport, AuditReport> AuditRefreshForTest;
#endif
        private void StartAudit()
        {
            if (runtimeShutdownBusy || base.IsDisposed || Interlocked.CompareExchange(ref auditBusy, 1, 0) != 0)
            {
                return;
            }
            int version = Interlocked.Increment(ref auditRunVersion);
            auditSamplingVersion = version;
            auditCancelRequested = false;
            ShowAuditRunning();
            try
            {
                QueueUiStateWork(delegate
                {
                    AuditReport report = null;
                    try
                    {
                        Func<bool> cancel = () => auditCancelRequested || base.IsDisposed || runtimeShutdownBusy || (gameMode != null && gameMode.IsActive);
                        Action<float, string> progress = delegate(float ratio, string caption)
                        {
                            ReportAuditProgressForRun(version, ratio, caption);
                        };
#if PAVISE_SELFTEST || PAVISE_PERFLAB
                        if (AuditCollectForTest == null) throw new InvalidOperationException("Audit collection was not mocked");
                        if (AuditCollectForTest != null) report = AuditCollectForTest(SystemAudit.DefaultMeasureWindowMs, cancel, progress);
                        else
#endif
                        report = SystemAudit.Collect(SystemAudit.DefaultMeasureWindowMs, cancel, progress);
                    }
                    catch
                    {
                    }
                    try
                    {
                        PostUiStateResult(delegate
                        {
                            CompleteAudit(version, report);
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
                CompleteAudit(version, null);
            }
        }
        private void ShowAuditRunning()
        {
            auditScanActive = true;
            btnAuditRun.Visible = false;
            lblAuditStatus.Visible = true;
            SetAuditButtons(false);
            btnAuditFixAll.Visible = false;
            btnAuditCancel.Visible = true;
            btnAuditCancel.Enabled = !auditCancelRequested;
            btnAuditStart.Visible = false;
            auditScroll.Visible = false;
            auditScan.Visible = true;
            auditScan.BeginScan(auditCancelRequested ? Lang.T("irqcheck.dialog.stopping") : Lang.F("audit.phase.sampling", SystemAudit.DefaultMeasureSeconds));
            lblAuditStatus.Text = "";
            LayoutAuditViewport();
        }
        private void OnAuditFixClick(string key, AuditFix fix, bool restoring)
        {
            if (HasAuditWorkingKeys && auditWorkingKeys.Contains(key)) return;
            if (HasAuditWorkingKeys && AuditRefreshRunning() && wipeBusy == 0 && !AuditFixUiClosing())
            {
                Interlocked.Increment(ref auditRunVersion);
                Interlocked.Exchange(ref auditBusy, 0);
            }
            if (!BeginAuditFix()) return;
            if (auditWorkingKeys == null) auditWorkingKeys = new HashSet<string>(StringComparer.Ordinal);
            auditWorkingKeys.Add(key);
            SyncAuditRowButtons();
            Action<AuditFixOutcome, bool> completed = AuditFixCompletion(delegate(AuditFixOutcome outcome, bool restored)
            {
                if (outcome == AuditFixOutcome.Cancelled) auditWorkingKeys.Remove(key);
            });
            bool applicable = false;
            try
            {
                bool canFix = fix.CanFix();
                applicable = restoring ? !canFix && fix.CanRevert() : canFix;
            }
            catch
            {
            }
            if (applicable) RunAuditFixDirected(fix, restoring, completed, true);
            else completed(AuditFixOutcome.Skipped, restoring);
        }
        // 单项修复结束 记日志并刷新结果 observe 供 MCP 记录结果
        private Action<AuditFixOutcome, bool> AuditFixCompletion(Action<AuditFixOutcome, bool> observe)
        {
            return delegate(AuditFixOutcome outcome, bool restoring)
            {
                if (outcome == AuditFixOutcome.Failed)
                {
                    if (restoring) Logger.Error("体检修复项还原失败", "Checkup fix item could not be restored");
                    else Logger.Error("体检修复项修复失败", "Checkup fix item could not be fixed");
                }
                else if (outcome == AuditFixOutcome.Succeeded)
                    Logger.Info(() => restoring ? Lang.T("log.panelformauditpage.1") : Lang.T("log.panelformauditpage.2"));
                if (observe != null) observe(outcome, restoring);
                EndAuditFix(outcome != AuditFixOutcome.Cancelled || HasAuditWorkingKeys);
            };
        }
        private void OnAuditFixAllClick()
        {
            if (BeginAuditFix())
            {
                RunAuditFixAll(new Queue<AuditFix>(BuildAuditFixes().Values), 0, 0);
            }
        }
        private const int AuditFixInProgress = 2;
        private readonly object auditFixWriteSync = new object();
        private volatile bool auditFixWritesClosed;
        private enum AuditFixOutcome { Skipped, Cancelled, Failed, Succeeded }
        // 完整体检的运行版本 与 auditRunVersion 相同说明忙碌来自采样而不是修复后刷新
        private int auditSamplingVersion;

        private bool AuditFixUiClosing()
        {
            return auditFixWritesClosed || runtimeShutdownBusy || RealExit || base.IsDisposed || base.Disposing;
        }
        private bool BeginAuditFix()
        {
            return TryBeginAuditFix(true);
        }
        // interactive 为 false 时供 MCP 使用 缺少管理员权限时不弹窗
        private bool TryBeginAuditFix(bool interactive)
        {
            if (auditBusy != 0 || wipeBusy != 0 || AuditFixUiClosing()) return false;
            if (!elevated)
            {
                if (interactive) PaviseDialog.Warn(this, "PAVISE AUTO", Lang.T("env.performance.needadmin"));
                return false;
            }
            auditCancelRequested = false;
            Interlocked.Exchange(ref auditBusy, AuditFixInProgress);
            ShowAuditFixPending();
            return true;
        }
        private void ShowAuditFixPending()
        {
            SetAuditButtons(false);
            lblAuditStatus.Text = PerformancePolicy.Text("正在应用修复…", "Applying the fix…");
            lblAuditStatus.Visible = true;
            SyncAuditRowButtons();
        }
        private void EndAuditFix(bool refresh)
        {
            Interlocked.Exchange(ref auditBusy, 0);
            if (AuditFixUiClosing()) return;
            if (refresh)
            {
                RefreshAuditAfterFix();
            }
            else
            {
                SetAuditButtons(true);
                UpdateFixAllState();
                lblAuditStatus.Text = "";
                SyncAuditRowButtons();
            }
        }
        internal bool StopAuditFixWrites(int timeoutMs)
        {
            auditFixWritesClosed = true;
            if (!Monitor.TryEnter(auditFixWriteSync, timeoutMs)) return false;
            Monitor.Exit(auditFixWriteSync);
            return true;
        }
        private void RunAuditFixAll(Queue<AuditFix> fixes, int processedCount, int failedCount)
        {
            var keyed = new Queue<KeyValuePair<string, AuditFix>>();
            foreach (AuditFix fix in fixes) keyed.Enqueue(new KeyValuePair<string, AuditFix>(null, fix));
            RunAuditFixQueue(keyed, processedCount, failedCount, null, null);
        }
        // observe 每项结束时回调 finished 在结束前回调 均供 MCP 使用
        private void RunAuditFixQueue(Queue<KeyValuePair<string, AuditFix>> fixes, int processedCount, int failedCount,
            Action<string, AuditFixOutcome, bool> observe, Action finished)
        {
            if (AuditFixUiClosing())
            {
                if (finished != null) finished();
                EndAuditFix(false);
                return;
            }
            if (fixes.Count != 0)
            {
                KeyValuePair<string, AuditFix> next = fixes.Dequeue();
                RunAuditFix(next.Value, delegate(AuditFixOutcome outcome, bool restoring)
                {
                    if (outcome == AuditFixOutcome.Succeeded) processedCount++;
                    else if (outcome == AuditFixOutcome.Failed) failedCount++;
                    if (observe != null) observe(next.Key, outcome, restoring);
                    RunAuditFixQueue(fixes, processedCount, failedCount, observe, finished);
                });
                return;
            }
            Logger.Log(() => (processedCount > 0) ? (Lang.T("log.panelformauditpage.3") + processedCount + Lang.T("log.panelformauditpage.4")) : Lang.T("log.panelformauditpage.5"));
            if (failedCount > 0) Logger.WarnFormat("体检一键修复 {0} 项未生效", "Checkup fix-all: {0} item(s) did not take effect", failedCount);
            if (finished != null) finished();
            EndAuditFix(true);
        }
        private void RunAuditFix(AuditFix fix, Action<AuditFixOutcome, bool> completed)
        {
            bool canFix = false;
            try
            {
                canFix = fix.CanFix();
            }
            catch
            {
            }
            if (!canFix)
            {
                completed(AuditFixOutcome.Skipped, false);
                return;
            }
            RunAuditFixDirected(fix, false, completed);
        }
        // 方向已定的修复或还原 MCP 指定方向时直接调用
        private void RunAuditFixDirected(AuditFix fix, bool restoring, Action<AuditFixOutcome, bool> completed, bool refreshFirst = false)
        {
            string confirmKey = restoring ? fix.ConfirmRevertKey : fix.ConfirmKey;
            if ((confirmKey != null && !ConfirmSettingsAction(confirmKey, DlgKind.Warn)) || AuditFixUiClosing())
            {
                completed(AuditFixOutcome.Cancelled, restoring);
                return;
            }
            Action<AuditFixOutcome> finish = delegate(AuditFixOutcome outcome)
            {
                if (AuditFixUiClosing())
                {
                    EndAuditFix(false);
                    return;
                }
                if (refreshFirst) completed(outcome, restoring);
                if (fix.ShowOutcome != null && (outcome == AuditFixOutcome.Succeeded || outcome == AuditFixOutcome.Failed))
                    fix.ShowOutcome(restoring, outcome == AuditFixOutcome.Succeeded);
                if (!refreshFirst) completed(outcome, restoring);
            };
            if (!fix.UseWorker)
            {
                finish(ApplyAuditFix(fix, restoring));
                return;
            }
            try
            {
                QueueUiStateWork(delegate
                {
                    AuditFixOutcome outcome;
                    lock (auditFixWriteSync)
                    {
                        outcome = auditFixWritesClosed ? AuditFixOutcome.Cancelled : ApplyAuditFix(fix, restoring);
                    }
                    try
                    {
                        PostUiStateResult(delegate { finish(outcome); });
                    }
                    catch
                    {
                        Interlocked.Exchange(ref auditBusy, 0);
                    }
                });
            }
            catch
            {
                finish(AuditFixOutcome.Failed);
            }
        }
        private static AuditFixOutcome ApplyAuditFix(AuditFix fix, bool restoring)
        {
            try
            {
                Func<bool> operation = restoring ? fix.RevertWithResult : fix.FixWithResult;
                if (operation != null) return operation() ? AuditFixOutcome.Succeeded : AuditFixOutcome.Failed;
                if (restoring) fix.Revert();
                else fix.Fix();
                Func<bool> stillNeeded = restoring ? fix.CanRevert : fix.CanFix;
                if (stillNeeded == null || !stillNeeded()) return AuditFixOutcome.Succeeded;
            }
            catch
            {
            }
            return AuditFixOutcome.Failed;
        }
        private void ShowAutoIgnoreDialog()
        {
            if (autoIgnoreDialogOpen || base.IsDisposed || base.Disposing)
            {
                return;
            }
            autoIgnoreDialogOpen = true;
            try
            {
                using (AutoIgnoreDialog dlg = new AutoIgnoreDialog(gameMode))
                {
                    ShowDim(dlg);
                }
            }
            finally
            {
                autoIgnoreDialogOpen = false;
            }
        }
        private void ShowManualPerformanceSaveFailure()
        {
            PaviseDialog.Warn(this, "PAVISE AUTO", Lang.T("env.performance.savefail"));
        }
        private void OpenGameCoreScheduling(string profileId)
        {
            coreProfileId = profileId;
            if (CorePageProfile() == null)
            {
                coreProfileId = null;
                return;
            }
            nav.Select(12);
            coreScrollPanel.AutoScrollPosition = Point.Empty;
            SyncCorePage();
        }
        private void ShowCoreInformation(string title, string body)
        {
            PaviseDialog.Info(this, title, body);
        }
        private void ShowDataOperationProgress(string message)
        {
            if (root == null || base.IsDisposed)
            {
                return;
            }
            if (dataOperationPanel == null)
            {
                dataOperationPanel = new DataOperationProgressCard();
                base.Controls.Add(dataOperationPanel);
                base.Resize += delegate
                {
                    PositionDataOperationProgress();
                };
            }
            dataOperationPanel.Status.Text = message;
            PositionDataOperationProgress();
            dataOperationPanel.BringToFront();
        }
        private void OnEnvironmentGameDvrToggle(object sender, EventArgs e)
        {
            if (!ApplyGameDvrSuppression(swEnvironmentGameDvr.Checked))
            {
                PaviseDialog.Warn(this, "PAVISE AUTO", Lang.T("env.performance.savefail"));
            }
        }
        private void OnEnvironmentWindowedToggle(object sender, EventArgs e)
        {
            if (!ApplyWindowedOptimization(swEnvironmentWindowed.Checked))
            {
                PaviseDialog.Warn(this, "PAVISE AUTO", Lang.T("env.windowed.failed"));
            }
        }
        // 环境页开关和 MCP 共用 写完重新读一遍系统状态
        internal bool ApplyWindowedOptimization(bool on)
        {
            bool changed = WindowedOptimization.Current.Set(on);
            ObserveConfigurationPresetPreference(ConfigurationPresetCatalog.Windowed);
            Logger.Info(() => Logger.Format("窗口化游戏优化 请求={0} 成功={1}", "Windowed game optimizations requested={0} succeeded={1}", on, changed));
            QueueEnvironmentObservation(true);
            SyncEnvironmentWindowed();
            return changed;
        }
        // 环境页开关和 MCP 共用
        internal bool ApplyGameDvrSuppression(bool on)
        {
            bool setGameDvrSuppressionSucceeded = gameMode.SetGameDvrSuppression(on);
            if (setGameDvrSuppressionSucceeded) ObserveConfigurationPresetPreference(ConfigurationPresetCatalog.GameDvr);
            SyncEnvironmentGameDvr();
            return setGameDvrSuppressionSucceeded;
        }
        // 还原本工具拥有的显卡中断放置 确认弹窗和 MCP 共用
        private static bool ApplyIrqRestore()
        {
            try
            {
                return !GpuIrqCheck.HasResidue || GpuIrqCheck.RestoreAll();
            }
            catch
            {
                return false;
            }
        }
        private void OnIrqRestore(object sender, EventArgs e)
        {
            if (!Native.IsElevated())
            {
                return;
            }
            if (gameMode.IsActive)
            {
                PaviseDialog.Warn(this, Lang.T("nav.audit"), Lang.T("irqcheck.ingame"));
            }
            else
            {
                if (!PaviseDialog.Confirm(this, Lang.T("irqcheck.restore.btn"), Lang.T("irqcheck.restore.confirm"), DlgKind.Warn))
                {
                    return;
                }
                if (ApplyIrqRestore())
                {
                    PaviseDialog.Success(this, Lang.T("irqcheck.restore.btn"), Lang.T("irqcheck.restore.done"));
                }
                else
                {
                    PaviseDialog.Warn(this, Lang.T("irqcheck.restore.btn"), Lang.T("irqcheck.restore.failed"));
                }
            }
        }
        private void ShowLibraryMore(GameLibraryItem selected, Control anchor)
        {
            GameCardMenuButton gameCardMenuButton = anchor as GameCardMenuButton;
            if (selected != null && selected.Profile != null && gameCardMenuButton != null && !gameCardMenuButton.IsDisposed)
            {
                gameCardMenuButton.ShowMenu(BuildLibraryMoreMenu(selected));
            }
        }
        private void ShowAddGameDialog()
        {
            ShowAddGameDialog(null);
        }
        private void ShowAddGameDialog(IEnumerable<string> seeds)
        {
            List<string> list = new List<string>();
            foreach (GameProfile profile in gameMode.GetProfiles())
            {
                if (!string.IsNullOrEmpty(profile.ExecutablePath))
                {
                    list.Add(profile.ExecutablePath);
                }
            }
            using (AddGameDialog addGameDialog = new AddGameDialog(list, gameMode.ActiveGame == null, seeds))
            {
                if (ShowDim(addGameDialog) != DialogResult.OK || addGameDialog.Selected.Count == 0)
                {
                    return;
                }
                string lastError;
                int addScannedGamesResult = AddGamesResolvingFamilies(addGameDialog.Selected, out lastError);
                if (!gameMode.ProfileStoreSaveFailed && addScannedGamesResult == 0 && lastError != null)
                {
                    PaviseDialog.Warn(this, "PAVISE AUTO", lastError);
                }
            }
        }
        // 添加游戏 添加窗口和 MCP 共用 返回新增数量 失败原因由 lastError 带回
        internal int ApplyAddGames(IList<ScanHit> hits, out string lastError)
        {
            int added = gameMode.AddScannedGames(hits, out lastError);
            if (!gameMode.ProfileStoreSaveFailed)
            {
                RefreshGames();
                if (added > 0)
                {
                    Logger.Success(() => string.Format(Lang.T("scan.added"), added));
                }
            }
            return added;
        }
        private void OpenLibraryConfiguration(GameLibraryItem requested, Control anchor)
        {
            if (requested == null || requested.Profile == null)
            {
                return;
            }
            if (libraryConfigurationDialog != null && !libraryConfigurationDialog.IsDisposed)
            {
                libraryConfigurationDialog.Activate();
                return;
            }
            string id = requested.Profile.Id;
            GameLibraryItem gameLibraryItem = ConfigurationItem(id);
            if (gameLibraryItem == null)
            {
                RefreshGames();
                return;
            }
            libraryConfigurationCoreTarget = null;
            using (GameConfigurationDialog dlg = new GameConfigurationDialog(gameLibraryItem, new LibraryGameConfiguration(this, gameLibraryItem), GameIcon(gameLibraryItem.Profile.ExecutablePath)))
            {
                libraryConfigurationDialog = dlg;
                dlg.SetPresetActions(() => ImportGamePreset(dlg, id), () => ExportGamePreset(dlg, id));
                try
                {
                    ShowDim(dlg);
                }
                finally
                {
                    libraryConfigurationDialog = null;
                }
            }
            string libraryConfigurationCoreTargetSnapshot = libraryConfigurationCoreTarget;
            libraryConfigurationCoreTarget = null;
            if (base.IsDisposed || base.Disposing)
            {
                return;
            }
            if (!string.IsNullOrEmpty(libraryConfigurationCoreTargetSnapshot))
            {
                OpenGameCoreScheduling(libraryConfigurationCoreTargetSnapshot);
            }
            else if (curPage == pageLibrary)
            {
                SelectProfile(id);
                if (anchor != null && !anchor.IsDisposed && anchor.CanFocus)
                {
                    anchor.Focus();
                }
                else if (lstGames != null && !lstGames.IsDisposed)
                {
                    lstGames.Focus();
                }
            }
        }
        private void OpenLibraryCoreScheduling(string id)
        {
            if (libraryConfigurationDialog != null && !libraryConfigurationDialog.IsDisposed && libraryConfigurationDialog.Visible)
            {
                libraryConfigurationCoreTarget = id;
                libraryConfigurationDialog.Close();
            }
            else
            {
                OpenGameCoreScheduling(id);
            }
        }
        private void OnLogWritesToggle(object s, EventArgs e)
        {
            if (!base.IsDisposed && swLogWrites != null && !swLogWrites.IsDisposed)
            {
                ApplyLogWrites(swLogWrites.Checked);
            }
        }
        // 日志页开关和 MCP 共用
        internal bool ApplyLogWrites(bool on)
        {
            if (!on)
            {
                Logger.Log(() => Lang.T("log.logwrites.off"));
            }
            Logger.WritesEnabled = on;
            bool saved = Settings.Save("LogWritesEnabled", on);
            if (on)
            {
                Logger.Log(() => Lang.T("log.logwrites.on"));
            }
            if (swLogWrites != null && !swLogWrites.IsDisposed) swLogWrites.SetSilently(Settings.Load("LogWritesEnabled", true));
            RefreshLog(true);
            return saved;
        }
        // 日志页清空按钮确认后和 MCP 共用
        internal void ClearDiagnosticLog()
        {
            Logger.Clear();
            Logger.Log(() => Lang.T("log.panelformlogpage.1"));
            Logger.RuntimeIdentity();
            RefreshLog(true);
        }
        private void StartManualMemoryCleanup()
        {
            BeginManualMemoryCleanup(null);
        }
        // 概览内存卡和 MCP 共用 finished 在界面线程收到报告 失败时为 null
        private bool BeginManualMemoryCleanup(Action<ManualMemoryReport> finished)
        {
            if (!elevated || manualMemoryDisposed || base.IsDisposed || base.Disposing || !base.IsHandleCreated || Interlocked.CompareExchange(ref manualMemoryPending, 1, 0) != 0)
            {
                return false;
            }
            bool inGame = gameMode.IsActive;
            int gameProtection = inGame ? 1 : 0;
            // 一旦遇到活动会话，本次清理保持轻量模式
            Func<bool> gamePresent = delegate
            {
                if (Volatile.Read(ref gameProtection) != 0) return true;
                if (!gameMode.IsActive) return false;
                Interlocked.Exchange(ref gameProtection, 1);
                return true;
            };
            IManualMemoryNative native = new WindowsManualMemoryNative(gamePresent);
            manualMemoryReport = null;
            manualMemoryProgressNumber = 1;
            manualMemoryProgressStep = inGame ? ManualMemoryStep.PaviseMemory : ManualMemoryCleaner.OrderedSteps[0];
            overviewMemoryCleanup.SetGamePolicy(inGame);
            overviewMemoryCleanup.ShowProgress(manualMemoryProgressNumber, manualMemoryProgressStep);
            Action work = delegate
            {
                try
                {
                    ManualMemoryReport report = new ManualMemoryCleaner(native, gamePresent: gamePresent).Run(() => !manualMemoryDisposed, delegate(int number, ManualMemoryStep step)
                    {
                        PostManualMemoryUi(delegate
                        {
                            manualMemoryProgressNumber = number;
                            manualMemoryProgressStep = step;
                            overviewMemoryCleanup.SetGamePolicy(gameMode.IsActive);
                            overviewMemoryCleanup.ShowProgress(number, step);
                        });
                    });
                    PostManualMemoryUi(delegate
                    {
                        manualMemoryReport = report;
                        overviewMemoryCleanup.SetGamePolicy(gameMode.IsActive);
                        overviewMemoryCleanup.ShowReport(report);
                        Interlocked.Exchange(ref manualMemoryPending, 0);
                        overviewNextTelemetry = 0L;
                        QueueOverviewTelemetry(true);
                        if (finished != null) finished(report);
                    });
                }
                catch
                {
                    PostManualMemoryUi(delegate
                    {
                        overviewMemoryCleanup.ShowError(ManualMemoryText.T("清理未完成 · 可重试", "Cleanup failed · retry available", "未完了 · 再試行できます"));
                        Interlocked.Exchange(ref manualMemoryPending, 0);
                        if (finished != null) finished(null);
                    });
                }
            };
            try
            {
                if (!ThreadPool.QueueUserWorkItem(delegate
                {
                    work();
                }))
                {
                    throw new InvalidOperationException("Cannot queue manual memory cleanup");
                }
                return true;
            }
            catch
            {
                Interlocked.Exchange(ref manualMemoryPending, 0);
                overviewMemoryCleanup.ShowError(ManualMemoryText.T("无法启动清理 · 可重试", "Cannot start cleanup · retry available", "開始できません · 再試行できます"));
                return false;
            }
        }
        private void ShowDonate()
        {
            if (donateLoading || base.IsDisposed)
            {
                return;
            }
            DonateInfo effective = DonateCache.Effective;
            bool hasImage = DonateCache.HasImage;
            if (hasImage && !DonateCache.NeedsRefresh(DonateCache.CachedId, effective.Id, true))
            {
                OpenDonate(DonateCache.LoadCached(), false);
                return;
            }
            donateLoading = true;
            RefreshDonateButton();
            try
            {
                FetchDonateImage(delegate(byte[] bytes, DonateInfo info)
                {
                    try
                    {
                        PostUiStateResult(delegate
                        {
                            CompleteDonate(bytes, info);
                        });
                    }
                    catch
                    {
                        donateLoading = false;
                    }
                });
            }
            catch
            {
                CompleteDonate(null, null);
                return;
            }
            OpenDonate(hasImage ? DonateCache.LoadCached() : null, true);
        }
        private void OpenDonate(Bitmap qr, bool loading)
        {
            using (DonateDialog donateDialog = new DonateDialog(qr, loading))
            {
                this.donateDialog = donateDialog;
                try
                {
                    donateDialog.ShowDialog(this);
                }
                finally
                {
                    this.donateDialog = null;
                }
            }
        }
        private void OpenExternal(string url)
        {
            if (string.IsNullOrEmpty(url) || !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }
            try
            {
                using (Process.Start(url))
                {
                }
            }
            catch
            {
                PaviseDialog.Warn(this, "PAVISE AUTO", Lang.T("v211.link.failed"));
            }
        }
        private void ShowShaderCleanupMessage(bool failed, string message)
        {
#if PAVISE_SELFTEST || PAVISE_PERFLAB
            if (ShaderCleanupMessageForTest == null) throw new InvalidOperationException("Shader result dialog was not mocked");
            ShaderCleanupMessageForTest(failed, message);
            return;
#endif
            if (failed)
            {
                PaviseDialog.Warn(this, "PAVISE AUTO", message);
            }
            else
            {
                PaviseDialog.Info(this, "PAVISE AUTO", message);
            }
        }
        private void OnBackdropPick()
        {
            if (Backdrop.Choose(this))
            {
                BackdropChanged();
            }
        }
        // 按路径设置背景图 MCP 使用 和选图对话框走同一份写入
        private bool ApplyBackdropImage(string path)
        {
            if (!Backdrop.Use(path)) return false;
            BackdropChanged();
            return true;
        }
        private void OnBackdropReset()
        {
            if (Backdrop.Active)
            {
                Backdrop.Clear();
                BackdropChanged();
            }
        }
        private void OnBackdropDim(int index)
        {
            if (index <= 0)
            {
                Backdrop.Clear();
            }
            else
            {
                Backdrop.Dim = index - 1;
            }
            BackdropChanged();
        }
        private void BackdropChanged()
        {
            SyncBackdropAppearance();
            RefreshBackdrop();
        }
        private void OnModeColorPick(PerformancePreset mode, Color color)
        {
            if (color.IsEmpty)
            {
                Theme.ClearModeColorOverride(mode);
                Settings.SaveStr("ModeAccent" + (int)mode, "");
            }
            else
            {
                Theme.SetModeColorOverride(mode, color);
                Settings.SaveStr("ModeAccent" + (int)mode, Col.ToHex(color));
            }
            bool hasModeColorOverride = Theme.HasModeColorOverride(mode);
            Color b = Theme.ModeColor(mode);
            foreach (ColorSwatch item in modeSwatches[(int)mode])
            {
                item.Selected = (item.IsDefault ? (!hasModeColorOverride) : (hasModeColorOverride && SameRgb(item.Swatch, b)));
                item.Invalidate();
            }
            RefreshModeAccentLabels();
            if (motionAppearance != null && !motionAppearance.IsDisposed) motionAppearance.RefreshPalette();
            if (modeVisualInitialized && mode == visualMode)
            {
                using (Icon runtimeIcon = IconArt.MakeMultiIcon(visualMode, visualEnabled))
                {
                    SetRuntimeIcon(runtimeIcon);
                }
                if (nav != null)
                {
                    nav.RefreshLogo();
                }
                if (tuningNav != null)
                {
                    tuningNav.RefreshLogo();
                }
                if (paviseCore != null)
                {
                    paviseCore.RefreshVisual();
                }
            }
            if (UiActive)
            {
                UiClock.Wake();
            }
        }
        private void OnAutoToggle(object s, EventArgs e)
        {
            Toggle auto = s as Toggle;
            if (base.IsDisposed || runtimeShutdownBusy || auto == null || auto.IsDisposed || !ReferenceEquals(auto, swAuto)) return;
            bool desired = auto.Checked;
            auto.SetSilently(!desired);
            BeginStartupTaskChange(desired, null);
        }
        // 设置页开关和 MCP 共用 completed 为空时失败弹窗提示 否则交给调用方
        private bool BeginStartupTaskChange(bool desired, Action<bool?, string> completed)
        {
            if (base.IsDisposed || runtimeShutdownBusy || Interlocked.CompareExchange(ref startupTaskChanging, 1, 0) != 0) return false;

            Toggle auto = swAuto;
            if (auto != null && !auto.IsDisposed) auto.Enabled = false;
            Interlocked.Increment(ref slowVersion);
            try
            {
                QueueUiStateWork(delegate
                {
                    string failure;
                    bool? state = TaskHelper.UpdateStartupTaskFromUi(desired, QueryStartupTaskState, ChangeStartupTask, out failure);
                    try { PostUiStateResult(delegate { CompleteStartupTaskChange(state, failure, completed); }); }
                    catch { Interlocked.Exchange(ref startupTaskChanging, 0); }
                });
            }
            catch (Exception error) { CompleteStartupTaskChange(null, error.Message, completed); }
            return true;
        }
        private void CompleteStartupTaskChange(bool? state, string failure, Action<bool?, string> completed)
        {
            Interlocked.Increment(ref slowVersion);
            Interlocked.Exchange(ref startupTaskChanging, 0);
            if (completed != null) completed(state, failure);
            if (base.IsDisposed || base.Disposing || runtimeShutdownBusy) return;
            Toggle auto = swAuto;
            if (auto != null && !auto.IsDisposed)
            {
                if (state.HasValue) auto.SetSilently(LatestStartupTaskState(state.Value));
                auto.Enabled = true;
            }
            if (failure != null && completed == null) WarnStartupTaskFailure(failure);
        }
        private bool ConfirmShaderCleanup()
        {
#if PAVISE_SELFTEST || PAVISE_PERFLAB
            if (SettingsConfirmationForTest == null) throw new InvalidOperationException("Settings confirmation was not mocked");
            return SettingsConfirmationForTest("shader.confirm");
#endif
            return PaviseDialog.Confirm(this, Lang.T("btn.shader"), Lang.T("shader.confirm"), DlgKind.Danger, Lang.T("shader.confirm.ok"), Lang.T("dlg.cancel"));
        }
        private void OnShaderClean(PillButton btn)
        {
            if (runtimeShutdownBusy || base.IsDisposed || btn == null || btn.IsDisposed)
            {
                return;
            }
            if (ShaderCleanupBusy)
            {
                if (cardShader != null)
                {
                    cardShader.Value = Lang.T("shader.busy");
                }
            }
            else if (gameMode != null && gameMode.IsActive)
            {
                PaviseDialog.Warn(this, "PAVISE AUTO", Lang.T("shader.ingame"));
            }
            else
            {
                if (!ConfirmShaderCleanup())
                {
                    return;
                }
                if (gameMode != null && gameMode.IsActive)
                {
                    PaviseDialog.Warn(this, "PAVISE AUTO", Lang.T("shader.ingame"));
                }
                else
                {
                    if (runtimeShutdownBusy || base.IsDisposed || btn.IsDisposed || Interlocked.CompareExchange(ref shaderCleaning, 1, 0) != 0)
                    {
                        return;
                    }
                    int version = Interlocked.Increment(ref shaderCleanupVersion);
                    btn.Enabled = false;
                    SyncShaderCleanupPresentation();
                    Action<string, CacheSweep.Result, long> complete = delegate(string failure, CacheSweep.Result cr, long left)
                    {
                        try
                        {
                            PostUiStateResult(delegate
                            {
                                if (!base.IsDisposed && !runtimeShutdownBusy && version == Volatile.Read(ref shaderCleanupVersion))
                                {
                                    if (!btn.IsDisposed)
                                    {
                                        btn.Enabled = true;
                                    }
                                    SyncShaderCleanupPresentation();
                                    if (cardShader != null && !cardShader.IsDisposed && left >= 0)
                                    {
                                        cardShader.Value = CacheSweep.FmtBytes(left);
                                    }
                                    else if (cardShader != null && !cardShader.IsDisposed)
                                    {
                                        cardShader.Value = ((failure == null) ? "" : PerformancePolicy.Text("清理未完成", "Cleanup incomplete"));
                                    }
                                    string message = ((failure != null) ? (PerformancePolicy.Text("着色器缓存清理未完成", "Shader cache cleanup incomplete") + "\r\n\r\n" + failure) : (Lang.F("shader.freed", CacheSweep.FmtBytes(cr.FreedBytes)) + ((cr.FailedFiles > 0) ? ("\r\n" + Lang.F("shader.skip", cr.FailedFiles)) : "") + "\r\n\r\n" + Lang.T("shader.note")));
                                    ShowShaderCleanupMessage(failure != null, message);
                                }
                            });
                        }
                        catch
                        {
                        }
                    };
                    try
                    {
                        QueueUiStateWork(delegate
                        {
                            CacheSweep.Result result = null;
                            long arg = -1L;
                            string arg2 = null;
                            try
                            {
                                result = CleanSettingsShaderCache();
                                if (result == null)
                                {
                                    throw new InvalidOperationException("Shader cleanup returned no result");
                                }
                                arg = MeasureSettingsShaderCache();
                                Func<string> cleanupSummary = () => Lang.T("log.panelformsettingspage.1") + CacheSweep.FmtBytes(result.FreedBytes) + ((result.FailedFiles > 0) ? (" " + result.FailedFiles + Lang.T("log.panelformsettingspage.2")) : "");
                                if (result.FreedBytes > 0 && result.FailedFiles == 0) Logger.Success(cleanupSummary);
                                else Logger.Info(cleanupSummary);
                            }
                            catch (Exception ex2)
                            {
                                arg2 = ex2.Message;
                            }
                            finally
                            {
                                Interlocked.Exchange(ref shaderCleaning, 0);
                            }
                            complete(arg2, result, arg);
                        });
                    }
                    catch (Exception ex)
                    {
                        Interlocked.Exchange(ref shaderCleaning, 0);
                        btn.Enabled = true;
                        SyncShaderCleanupPresentation();
                        ShowShaderCleanupMessage(true, PerformancePolicy.Text("着色器缓存清理未完成", "Shader cache cleanup incomplete") + "\r\n\r\n" + ex.Message);
                    }
                }
            }
        }
        private void ShowSettingsOperationWarning(string message)
        {
#if PAVISE_SELFTEST || PAVISE_PERFLAB
            if (SettingsOperationWarningForTest == null) throw new InvalidOperationException("Data operation warning was not mocked");
            SettingsOperationWarningForTest(message);
            return;
#endif
            PaviseDialog.Warn(this, "PAVISE AUTO", message);
        }
        private void OnWipeAll()
        {
            Action resetApp = ResetApp;
            if (resetApp != null && CanBeginReset("wipe.ingame", "wipe.confirm"))
            {
                resetApp();
            }
        }
        private void OnUninstall()
        {
            Action uninstallApp = UninstallApp;
            if (uninstallApp != null && CanBeginReset("uninstall.ingame", "uninstall.confirm"))
            {
                uninstallApp();
            }
        }
        private void OnStandbyCleanerToggle(bool on)
        {
            if (on && !ConfirmStandbyCleanerEnable())
            {
                if (swPolicyStandbyCleaner != null)
                {
                    swPolicyStandbyCleaner.SetSilently(gameMode.StandbyCleanerEnabled);
                }
                return;
            }
            if (!ApplyStandbyCleanerEnabled(on))
            {
#if PAVISE_SELFTEST
                if (StandbyCleanerSaveFailureForTest != null) StandbyCleanerSaveFailureForTest();
                else
#endif
                PaviseDialog.Warn(this, "PAVISE AUTO", Lang.T("standbycleaner.switch.savefailed"));
            }
        }
        // 确认之后的开关写入 环境页和 MCP 共用
        private bool ApplyStandbyCleanerEnabled(bool on)
        {
            bool trySetStandbyCleanerEnabled = gameMode.TrySetStandbyCleanerEnabled(on);
            RefreshStandbyCleanerPresentation();
            return trySetStandbyCleanerEnabled;
        }
        private void OnWhiteDragEnter(object sender, DragEventArgs e)
        {
            e.Effect = processRulesTabIndex == 0 && e.Data.GetDataPresent(DataFormats.FileDrop)
                ? DragDropEffects.Copy : DragDropEffects.None;
        }
        private void OnWhiteDragDrop(object sender, DragEventArgs e)
        {
            if (processRulesTabIndex != 0) return;
            string[] getDataOffset = e.Data.GetData(DataFormats.FileDrop) as string[];
            if (getDataOffset != null && getDataOffset.Length != 0)
            {
                AddWhitelistFiles(getDataOffset);
            }
        }
        private bool ShowSelectedAutomaticExemption()
        {
            WhitelistItem whitelistItem = lstWhite.SelectedItem as WhitelistItem;
            if (whitelistItem == null || (!whitelistItem.Automatic && !whitelistItem.DetailsAvailable) || string.IsNullOrEmpty(whitelistItem.Details))
            {
                return false;
            }
            if (whitelistItem.AccessHistory)
            {
                PaviseDialog.ShowWithSecondaryAction(this, whitelistItem.Title, whitelistItem.Details, Lang.T("btn.roster.clear"), AutoText("清空失败", "Clear failed"), ApplyAccessHistoryClear, 560);
                return true;
            }
            TextBox textBox = new TextBox();
            textBox.Multiline = true;
            textBox.ReadOnly = true;
            textBox.WordWrap = true;
            textBox.ScrollBars = ScrollBars.Vertical;
            textBox.BackColor = Theme.Card;
            textBox.ForeColor = Theme.Fg;
            textBox.BorderStyle = BorderStyle.FixedSingle;
            textBox.Font = Theme.UI(9.2f, false);
            textBox.Text = whitelistItem.Details;
            textBox.Size = new Size(Theme.S(668), Theme.S(390));
            textBox.SelectionStart = 0;
            textBox.SelectionLength = 0;
            Native.Dark(textBox);
            bool locked = whitelistItem.GroupId != null && !BuiltinProtectionCatalog.IsGroupEditable(whitelistItem.GroupId);
            PaviseDialog.Show(this, whitelistItem.Title, locked ? Lang.T("white.exempt.locked") : Lang.T("white.auto.details.body"), textBox, 720);
            return true;
        }
        private void OnWhiteMenuOpening(object sender, CancelEventArgs e)
        {
            whiteMenu.Items.Clear();
            if (!CanRemoveSelectedWhitelist())
            {
                e.Cancel = true;
                return;
            }
            whiteMenu.Items.Add(Lang.T("btn.remove"), null, delegate
            {
                RemoveSelectedWhitelist();
            });
            if (whiteMenu.Items.Count == 0)
            {
                e.Cancel = true;
            }
        }
        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            RegisterPowerSchemeNotifications();
            Native.EnableElevatedFileDrop(base.Handle);
            AttachFormFrame();
            Native.RoundCorners(base.Handle);
            uiActivityKnown = false;
            CenterRoot();
            ScheduleFit();
            SyncUiActivity();
            if (UiActive)
            {
                RefreshSlowStateAsync();
            }
            StartMcpIfEnabled();
        }
        internal void ShowPageForShot(PageId id)
        {
            nav.Select((int)id);
            StopPageReveal();
            nav.SnapToSelection();
            tuningNav.SnapToSelection();
            if (curPage != null)
            {
                curPage.Left = pageBaseLeft;
            }
        }
        private void ShowPage(int index)
        {
            bool aboutRequested = index == (int)PageId.About;
            if (aboutRequested)
            {
                // 保留旧页面编号的调用入口 统一转到设置中的关于分类
                index = (int)PageId.Settings;
                nav.SelectSilently(index);
                settingsTabs.Index = AboutTab;
            }
            // 超频和设备中断入口在设置里关闭时 不打开这两页 转到设置页让用户看到开关
            if (index >= 0 && index < (int)PageId.Count && !PageVisibility.Shown(index))
            {
                index = (int)PageId.Settings;
                nav.SelectSilently(index);
            }
            bool environmentRequested = index == 5;
            if (environmentRequested)
            {
                index = 2;
                nav.SelectSilently(index);
            }
            if (index < 0 || index >= pages.Length || pages[index] == null)
            {
                return;
            }
            SetModeFlyout(false);
            SetPowerFlyout(false);
            DBPanel dBPanel = pages[index];
            if (curPage == dBPanel && dBPanel.Visible)
            {
                if (environmentRequested)
                {
                    performanceGrid.Reveal(cardPerformanceEnvironmentBundle);
                }
                return;
            }
            if (dBPanel == pageGraphics && !ConfirmGpuOcRisk())
            {
                // NavRail 已先更新选中项。取消时保留当前页面及详情页的返回位置。
                nav.SelectSilently(mainReturnPage);
                return;
            }
            SavePagePosition(curPage);
            bool coreDetails = dBPanel == pageCoreScheduling;
            bool logDetails = dBPanel == pageLog;
            bool enteringDetails = coreDetails || logDetails;
            bool leavingDetails = curPage == pageCoreScheduling || curPage == pageLog;
            // 底栏按实际排列方向入场。先终止上一页的动画，连点时不排队。
            StopPageReveal();
            bool switching = curPage != null && !curPage.IsDisposed;
            int dockDirection = 0;
            if (switching && !enteringDetails)
            {
                int from = nav.SlotOfItem(leavingDetails ? mainReturnPage : Array.IndexOf(pages, curPage));
                int to = nav.SlotOfItem(index);
                if (from >= 0 && to >= 0) dockDirection = to > from ? 1 : -1;
            }
            bool pagePrepared = enteringDetails && switching && PreparePageReveal(dBPanel);
            pageBaseLeft = dBPanel.Left;
            bool pageActivated = false;
            root.SuspendLayout();
            dBPanel.SuspendLayout();
            try
            {
                if (curPage != null && curPage != dBPanel && !curPage.IsDisposed) curPage.Visible = false;
                dBPanel.Visible = true;
                curPage = dBPanel;
                bool isAdvancedPage = IsAdvancedPage(index);
                // 各页共用构建时已排好的视口。进出详情页只改变标题栏的返回入口。
                if (enteringDetails || leavingDetails)
                {
                    coreBackBar.Visible = coreDetails;
                    overviewBackBar.Visible = logDetails;
                    if (coreDetails) coreBackBar.BringToFront();
                    if (logDetails) overviewBackBar.BringToFront();
                    LayoutWorkspaceHeader(root.Controls["WorkspaceTopBar"]);
                }
                if (isAdvancedPage)
                {
                    tuningNav.SelectSilently(index);
                    nav.SelectSilently(2);
                    if (lastAdvancedPage != index)
                    {
                        lastAdvancedPage = index;
                        Settings.SaveStr("DeepTuningLastPage", index.ToString(CultureInfo.InvariantCulture));
                    }
                }
                else
                {
                    mainReturnPage = coreDetails ? (int)PageId.Library : logDetails ? (int)PageId.Settings : index;
                    if (enteringDetails)
                    {
                        nav.SelectSilently(mainReturnPage);
                    }
                }
                if (UiActive)
                {
                    UiClock.Wake();
                }
                NotifyPageActivation();
                pageActivated = true;
            }
            finally
            {
                try
                {
                    try
                    {
                        dBPanel.ResumeLayout(true);
                    }
                    finally
                    {
                        root.ResumeLayout(true);
                    }
                    if (pageActivated)
                    {
                        if (dBPanel == pagePolicy) LayoutPerformanceViewport();
                        RestorePagePosition(index);
                        if (environmentRequested) performanceGrid.Reveal(cardPerformanceEnvironmentBundle);
                        if (aboutRequested) settingsTabs.Index = AboutTab;
                        if (dockDirection != 0 && curPage == dBPanel && PreparePageReveal(dBPanel, dockDirection))
                            StartPageReveal();
                    }
                    if (pagePrepared)
                    {
                        if (pageActivated)
                        {
                            if (nav.Visible)
                            {
                                nav.Update();
                            }
                            else if (tuningNav.Visible)
                            {
                                tuningNav.Update();
                            }
                            StartPageReveal();
                        }
                        else
                        {
                            StopPageReveal();
                        }
                    }
                }
                catch
                {
                    StopPageReveal();
                    throw;
                }
            }
            if (index == 2) QueueTuningIntro();
        }
        protected override void OnHandleDestroyed(EventArgs e)
        {
            SetOverviewTelemetryActive(false);

            UnregisterPowerSchemeNotifications();
            DisposePageReveal();
            CancelAutoHide();
            outroActive = false;
            outroWatch.Reset();
            if (outroTimer != null)
            {
                outroTimer.Stop();
                outroTimer.Dispose();
                outroTimer = null;
            }
            if (uiTimer != null)
            {
                uiTimer.Stop();
            }
            if (fitTimer != null)
            {
                fitTimer.Stop();
                fitTimer.Dispose();
                fitTimer = null;
            }
            uiActive = false;
            uiActivityKnown = true;
            UiClock.Suspended = true;
            if (paviseCore != null)
            {
                paviseCore.SetAnimationEnabled(false);
            }
            DetachFormFrame();
            DisposeGameIcons();
            foreach (Bitmap value2 in whiteIconCache.Values)
            {
                if (value2 != null)
                {
                    try
                    {
                        value2.Dispose();
                    }
                    catch
                    {
                    }
                }
            }
            whiteIconCache.Clear();
            whiteNameCache.Clear();
            if (appIcon != null)
            {
                appIcon.Dispose();
                appIcon = null;
            }
            base.OnHandleDestroyed(e);
        }
        public void ShowPanel()
        {
            if (RealExit || runtimeShutdownBusy || base.IsDisposed || base.Disposing)
            {
                return;
            }
            CancelOutro();
            ApplyPendingDpiRebuild();
            bool windowVisible = base.Visible && base.WindowState != FormWindowState.Minimized;
            if (!windowVisible)
            {
                BeginIntro();
            }
            Show();
            base.WindowState = FormWindowState.Normal;
            Activate();
            StartIntro();
            SyncUiActivity();
            SyncUiForegroundFromWindow();
            if (windowVisible)
            {
                SyncAllToggles();
            }
            releaseNotesAutoRequested = true;
            QueueUnseenReleaseNotes();
        }
        private void StartPageReveal()
        {
            if (pageReveal != null && !pageReveal.IsDisposed)
            {
                pageReveal.Reveal();
            }
        }
        private void HandlePowerSchemeNotification(Message message)
        {
            if (message.Msg != 536 || message.WParam.ToInt64() != 32787 || message.LParam == IntPtr.Zero)
            {
                return;
            }
            try
            {
                if (((PowerBroadcastSetting)Marshal.PtrToStructure(message.LParam, typeof(PowerBroadcastSetting))).PowerSetting == ActivePowerSchemeGuid)
                {
                    gameMode.PowerMaintenance.NotifySchemeChanged();
                }
            }
            catch
            {
            }
        }
        private void OnThemeToggled(bool light)
        {
            if (Theme.LightMode != light)
            {
                StopPageReveal();
                UiPalette previous = new UiPalette();
                Settings.Save("UiLight", light);
                Theme.SetLight(light);
                ApplyUiPalette(previous);
                Logger.Log(() => Lang.T("log.panelform.8") + (light ? Lang.T("log.panelform.9") : Lang.T("log.panelform.10")));
            }
            if (themeSwitch != null && !themeSwitch.IsDisposed) themeSwitch.SetSilently(Theme.LightMode);
        }
        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (SelfUpdateGate.IsBusy && e.CloseReason != CloseReason.WindowsShutDown)
            {
                e.Cancel = true;
                UpdateDialog.ActivateCurrent();
                return;
            }
            if (!RealExit && e.CloseReason != CloseReason.WindowsShutDown && e.CloseReason != CloseReason.ApplicationExitCall)
            {
                e.Cancel = true;
                BeginOutro();
            }
            else
            {
                base.OnFormClosing(e);
            }
        }
        private DialogResult ShowDim(Form dlg)
        {
            StopPageReveal();
            return dlg.ShowDialog(this);
        }
        protected override void OnVisibleChanged(EventArgs e)
        {
            if (!base.Visible)
            {
                SetModeFlyout(false);
            }
            if (!base.Visible)
            {
            }
            base.OnVisibleChanged(e);
            if (base.Visible)
            {
                CenterRoot();
                ScheduleFit();
            }
            else if (introActive)
            {
                FinishIntro();
            }
            SyncUiActivity();
        }
        private void OnFitTick(object sender, EventArgs e)
        {
            if (fitTimer != null) fitTimer.Stop();
            if (Dpi.NoFit || fitting || base.IsDisposed || !base.IsHandleCreated) return;
            if (moveSizeLoop) { fitDeferredByDrag = true; return; }
            if (base.WindowState == FormWindowState.Minimized) return;
            int w = base.ClientSize.Width, h = base.ClientSize.Height;
            if (!Dpi.FitDiffers(w, h)) return;
            float target = Dpi.FitScale(w, h);
            fitting = true;
            try
            {
                Dpi.Scale = target;
                Theme.DropFontCache();
                Logger.Log(() => Lang.T("log.panelform.6") + w + "x" + h
                    + Lang.T("log.panelform.7") + target.ToString("F2"));
                RebuildUi();
            }
            finally { fitting = false; }
            CenterRoot();
        }
        protected override void OnActivated(EventArgs e)
        {
            base.OnActivated(e);
            SyncUiForeground(true);
            QueueUnseenReleaseNotes();
        }
        protected override void OnDeactivate(EventArgs e)
        {
            if (powerButton == null || !powerButton.DropDownVisible)
            {
                SetModeFlyout(false);
            }
            base.OnDeactivate(e);
            SyncUiForeground(false);
        }
        private void OnFormFrame(object s, EventArgs e)
        {
            if (Theme.StepTheme())
            {
                RefreshAccentLabels();
                InvalidateVisibleTheme();
            }
            StepIntro();
            if (!introActive && !introPending && !outroActive && base.AllowTransparency)
            {
                DropLayeredStyle();
            }
        }
        private void StartIntro()
        {
            if (!introPending)
            {
                if (!introActive)
                {
                    DropLayeredStyle();
                }
                return;
            }
            introPending = false;
            introMotion.Speed = 0.24f;
            introMotion.Set(1f);
            introMotion.To(0f);
            introActive = true;
            PaintTree(this);
            UiClock.Wake(90);
            if (!UiClock.Running)
            {
                FinishIntro();
            }
        }
        private void OnUiTick(object s, EventArgs e)
        {
            if (UiActive && !moveSizeLoop)
            {
                if (overviewMemoryCleanup != null) overviewMemoryCleanup.SetGamePolicy(gameMode.IsActive);
                UpdateAutoHide(gameMode.Enabled && gameMode.IsActive);
                RefreshLightweightUiState();
                UpdateModePresentation(true);
                PageHook pageHook = CurrentPageHook();
                if (pageHook != null && pageHook.OnTick != null)
                {
                    pageHook.OnTick();
                }
                QueueTuningIntro();
            }
        }
        private void OnAutoHideTick(object s, EventArgs e)
        {
            if (!moveSizeLoop)
            {
                CancelAutoHide();
                if (!base.IsDisposed && UiActive && !AnyDialogOpen())
                {
                    BeginOutro();
                }
            }
        }
        private void OnOutroTick(object s, EventArgs e)
        {
            if (!outroActive || base.IsDisposed)
            {
                FinishOutro(false);
                return;
            }
            double totalMillisecondsRatio = outroWatch.Elapsed.TotalMilliseconds / 220.0;
            if (totalMillisecondsRatio >= 1.0)
            {
                FinishOutro(true);
                return;
            }
            double scaledTotalMillisecondsRatio = totalMillisecondsRatio * totalMillisecondsRatio;
            base.Opacity = 1.0 - scaledTotalMillisecondsRatio;
        }
        private void OnAutoHideToggle(object s, EventArgs e)
        {
            ApplyAutoHideOnGame(swAutoHide.Checked);
        }
        // 设置页开关和 MCP 共用
        private bool ApplyAutoHideOnGame(bool on)
        {
            bool saved = Settings.Save("AutoHideOnGame", on);
            if (!on)
            {
                CancelAutoHide();
            }
            if (swAutoHide != null && !swAutoHide.IsDisposed) swAutoHide.SetSilently(Settings.Load("AutoHideOnGame", true));
            return saved;
        }
        // 开关只管自动检查和提示 关于页手动检查与更新照常可用
        private void OnUpdateOffToggle(object s, EventArgs e)
        {
            if (!ApplyUpdateChecksOff(swUpdateOff.Checked))
            {
                PaviseDialog.Warn(this, "PAVISE AUTO", Lang.T("env.performance.savefail"));
            }
        }
        // 设置页开关和 MCP 共用
        private bool ApplyUpdateChecksOff(bool off)
        {
            bool saved = Settings.Save(UpdateChecker.DisabledSetting, off);
            if (swUpdateOff != null && !swUpdateOff.IsDisposed) swUpdateOff.SetSilently(UpdateChecker.Disabled);
            RefreshUpdatePresentation();
            return saved;
        }
        private void OnEscHide(object s, KeyEventArgs e)
        {
            if (e.KeyCode != Keys.Escape)
            {
                return;
            }
            if (powerButton != null && powerButton.DropDownVisible)
            {
                SetPowerFlyout(false);
            }
            else if (modeFlyout != null && modeFlyout.Visible)
            {
                SetModeFlyout(false);
            }
            else if (CancelGpuOcInteraction())
            {
            }
            else if ((curPage != pageLibrary || lstGames == null || !lstGames.CollapseExpandedConfiguration()))
            {
                if (curPage == pageCoreScheduling)
                {
                    nav.Select(1);
                }
                else if (IsInDeepTuning)
                {
                    ReturnFromDeepTuning();
                }
                else
                {
                    BeginOutro();
                }
            }
            e.Handled = true;
            e.SuppressKeyPress = true;
        }
    }
}
