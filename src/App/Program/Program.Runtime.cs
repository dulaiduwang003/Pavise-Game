using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace PaviseApp
{
    internal static partial class Program
    {
        private static void RunPrimaryInstance(string[] args, Mutex mutex, bool isAutostart)
        {
            bool createdNew;
            bool elevated = IsElevated();
            bool resetRestart = args.Length > 0 && args[0] == "--reset-restart";
            bool updateRestart = args.Length > 0 && (args[0] == "--update-restart" || args[0] == "--update-rollback");
            try
            {
                Paths.Init((isAutostart || resetRestart || updateRestart) ? Paths.ResolveStartupDataArgument(args) : null);
            }
            catch (Exception ex)
            {
                Logger.Error(Logger.Format("启动 {0}", "STARTUP {0}", ex.Message));
                return;
            }
            // 读任何回执之前先把设置和数据目录锁成仅管理员可写
            if (elevated) ProtectedStorage.ReleaseAtStartup(Paths.Data);
            bool updateStartupGate = SelfUpdateInstaller.IsStartupUpdatePending(args) && SelfUpdateGate.TryBegin();
            bool startupTaskMatches = false;
            if (elevated)
            {
                try { SelfUpdateInstaller.RecordLaunch(); }
                catch (Exception error) { Logger.InfoFormat("更新启动身份不可用： {0}", "Update launch identity unavailable: {0}", error.GetType().Name); }
            }
            bool repairStartupTask = false;
            if (!elevated && TaskHelper.TaskExists())
            {
                string command;
                string arguments;
                startupTaskMatches = TaskHelper.TryReadTaskTarget(out command, out arguments) && TaskHelper.IsCurrentTaskTarget(Application.ExecutablePath, Paths.Data, command, arguments);
                repairStartupTask = !startupTaskMatches;
            }
            if (!elevated && startupTaskMatches)
            {
                InvalidateMainInstanceBootstrap();
                mutex.ReleaseMutex();
                mutex.Close();
                SetPendingPanelRequest(!isAutostart);
                if (TaskHelper.Run("/Run /TN PaviseAuto") == 0)
                {
                    return;
                }
                SetPendingPanelRequest(false);
                try
                {
                    mutex = new Mutex(true, "Global\\Pavise_SingleInstance", out createdNew);
                }
                catch
                {
                    createdNew = false;
                }
                if (!createdNew)
                {
                    if (ShouldSignalExistingPanel(isAutostart))
                    {
                        SignalShowPanel();
                    }
                    return;
                }
            }
            using (MainInstanceBootstrapLease originalMain = AcquireMainInstanceBootstrap(mutex))
            {
                SharedSpiBootstrap.Prepare(originalMain);
                EventWaitHandle showEvt = CreateSignalEvent("Global\\Pavise_ShowPanel");
                EventWaitHandle exitEvt = CreateSignalEvent("Global\\Pavise_Exit");
                Lang.Init();
                try
                {
                    Theme.SetLight(Settings.Load("UiLight", false));
                }
                catch
                {
                }
                try
                {
                    Backdrop.Init();
                }
                catch
                {
                }
                try
                {
                    for (int i = 0; i <= 4; i++)
                    {
                        Color c;
                        if (PresetValue.IsValid(i) && Col.TryHex(Settings.LoadStr("ModeAccent" + i, ""), out c))
                        {
                            Theme.SetModeColorOverride((PerformancePreset)i, c);
                        }
                    }
                }
                catch
                {
                }
                string dir = Paths.Data;
                Logger.LogPath = Path.Combine(dir, "Pavise.log");
                Logger.WritesEnabled = Settings.Load("LogWritesEnabled", true);
                Logger.RuntimeIdentity();
                ProtectedStorage.FlushReport();
                AutostartJobHandoff.LogOutcome();
                try { SecurityProductCatalog.StartupScanOnce(); }
                catch (SecurityProbeTerminationException error)
                { Logger.Error(error.Message); Environment.ExitCode = 15; return; }
                if (repairStartupTask)
                {
                    Logger.Log(() => Lang.T("log.program.1"));
                }
                Settings.Remove("EvidenceMode");
                LaboratorySession.Recover();
                if (!LaboratoryManualActions.RecoverStartup()) Logger.Warn(Logger.Text("手动实验室恢复仍未完成", "Manual laboratory recovery remains pending"));
                PowerPlan.HealFromCrash();
                try
                {
                    PowerPlan.SweepUntrackedManagedPlansOnce();
                }
                catch (Exception sweepError)
                {
                    Logger.InfoFormat("电源 事件=遗留清理 失败详情={0}", "POWER event=orphan-sweep failure={0}", sweepError.GetType().Name);
                }
                try
                {
                    if (PowerPlan.HasParkResidue())
                    {
                        PowerPlan.RestoreParkState();
                    }
                }
                catch
                {
                }
                try
                {
                    UpdatePause.HealFromCrash();
                }
                catch
                {
                }
                try
                {
                    MaintenancePause.HealFromCrash();
                }
                catch
                {
                }
                GameDvr.HealFromCrash();
                ThreadPool.QueueUserWorkItem(delegate
                {
                    try
                    {
                        ProcessorPowerPlatform.Interface current = ProcessorPowerPlatform.Current;
                    }
                    catch
                    {
                    }
                });
                try
                {
                    PresenceQos.HealFromCrash();
                }
                catch
                {
                }
                try
                {
                    PowerOverlay.HealFromCrash();
                }
                catch
                {
                }
                try
                {
                    LaptopPerfMode.HealFromCrash();
                }
                catch
                {
                }
                try
                {
                    AdlxTweaks.HealFromCrash();
                }
                catch
                {
                }
                try
                {
                    InterruptAttribution.CleanupStaleSession();
                }
                catch
                {
                }
                RenderLane.HealFromCrash();
                try
                {
                    FrameCoordination.HealFromCrash(false);
                }
                catch
                {
                }
                try
                {
                    AppGpuPreferences.HealFromCrash();
                }
                catch
                {
                }
                try
                {
                    PerformanceTuning.RestoreSession();
                }
                catch
                {
                }
                if (!CoreIsolationRecovery.Recover(new CoreIsolationSettingsStore()))
                {
                    Logger.Warn(Lang.T("schedule.isolation.pending"));
                }
                // 线程回执要在 Job 亲和性恢复之前结清 进程亲和性写入会重置线程亲和性
                HardThreadStorageDomain.SettleHistorical(dir);
                string jobAffinityRecoveryReason;
                bool jobAffinityRecovered = GameAffinityJobLease.Recover(out jobAffinityRecoveryReason);
                if (!jobAffinityRecovered) Logger.Warn(Logger.Format("游戏亲和性 Job 等待恢复： {0}", "Game affinity Job recovery pending: {0}", jobAffinityRecoveryReason));
                // 后台资源 Job 的系统调用在这里注入 崩溃恢复要按名字解除上次留下的限制
                SuppressionCore.ResourceJobPlatform = new BackgroundResourceJobPlatform();
                SuppressionCore.AntiCheatJobs = new AntiCheatJobPlatform();
                AntiCheatAffinityLease.BeforeConstraintRestore = SuppressionCore.ClearRecordedAntiCheatJob;
                // 释放时按进程快照找出继承了压制值的子孙
                SuppressionCore.InheritanceCandidates = InheritedDescendants.Find;
                NativeEtw.RetireExtractedFiles();
                if (jobAffinityRecovered)
                {
                    int suppressionRestored = SuppressionCore.HealFromCrash(Path.Combine(dir, "Pavise.suppression.state"));
                    if (suppressionRestored > 0) Logger.Log(() => Lang.T("log.program.2") + suppressionRestored + Lang.T("log.program.3"));
                }
                if (jobAffinityRecovered && !new AntiCheatAffinityLease().Recover()) Logger.Warn(Logger.Text("反作弊亲和性等待恢复", "AC AFFINITY recovery pending"));
                if (jobAffinityRecovered && !HardThreadFileStore.CanonicalRootHasRecoveryDebt(Path.Combine(dir, HardThreadStorageDomain.StoreDirectory)))
                {
                    CrashGuard.HealFromCrash();
                }
                else
                {
                    Logger.Warn(Logger.Text("线程或 Job 亲和性恢复尚未结清，保留进程亲和性恢复记录", "Thread or Job affinity restore is unresolved; process-affinity restore records were retained"));
                }
                if (BlockIfOsTooOld(dir))
                {
                    return;
                }
                bool requested = Settings.Load("ShowPanelOnNextStart", false);
                long result2;
                long.TryParse(Settings.LoadStr("ShowPanelRequestUtcTicks", ""), out result2);
                SetPendingPanelRequest(false);
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
                Application.ThreadException += delegate(object s, ThreadExceptionEventArgs e)
                {
                    try
                    {
                        Logger.AppendCrash(Path.Combine(dir, "crash.log"), string.Concat(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"), Logger.Text("  [界面] ", "  [UI] "), e.Exception, Environment.NewLine));
                    }
                    catch
                    {
                    }
                };
                bool shouldShowStartupPanel = ShouldShowStartupPanel(isAutostart, requested, result2, DateTime.UtcNow.Ticks);
                RetiredBackgroundCpuCap.Retire();
                // 游戏漏洞缓解 OpenGL 多线程和存储电源已删掉 它们留下的恢复记录直接丢弃 免得卸载和重置一直报未还原
                try { PerformanceActionStore.DiscardRemoved(); } catch { }
                SuppressionCore core3 = new SuppressionCore(Path.Combine(dir, "Pavise.suppression.state"));
                PeripheralUserKeywords.Load();
                GameMode gameMode = new GameMode(dir, core3);
                Tamer tamer = new Tamer(core3);
                tamer.AffinityGameContext = gameMode.GetAntiCheatAffinityContext;
                tamer.SessionChoice = gameMode.GetAntiCheatSessionChoice;
                gameMode.AntiCheatSessionChanged = tamer.Poke;
                gameMode.ReadVerifiedAceAffinity = tamer.ReadVerifiedAceCoreMask;
                tamer.AceCoreMarkersChanged = gameMode.NotifyCorePlacementChanged;
                gameMode.InitializeAutomation();
                gameMode.Enabled = Settings.Load("GameModeOn", true);
                if (gameMode.ProfileStoreReadUnavailable)
                {
                    // 只是暂时读不到 不清用户数据 停下已启动的部分后退出
                    tamer.Stop();
                    gameMode.Stop();
                    PaviseDialog.Error(null, Lang.T("store.savefatal.title"), Lang.F("store.readbusy.body", dir));
                    return;
                }
                if (gameMode.ProfileStoreSaveFailed)
                {
                    // 写失败时磁盘上的旧库还在 任何情况都不删用户数据
                    bool tamerStopped = tamer.Stop();
                    bool gameStopped = gameMode.Stop();
                    if (!gameMode.ProfileStoreUnreadable)
                    {
                        PaviseDialog.Error(null, Lang.T("store.savefatal.title"), Lang.F(tamerStopped && gameStopped ? "store.savefatal.body" : "store.savefatal.stopfail", dir));
                    }
                    else if (PaviseDialog.Confirm(null, Lang.T("store.savefatal.title"), Lang.F("store.unreadable.body", dir), DlgKind.Warn,
                        Lang.T("store.unreadable.aside"), Lang.T("store.unreadable.exit")))
                    {
                        try
                        {
                            GameProfileStore.SetAside(dir);
                        }
                        catch (Exception error)
                        {
                            PaviseDialog.Error(null, Lang.T("store.savefatal.title"), Lang.F("store.unreadable.asidefail", dir, error.Message));
                        }
                    }
                    return;
                }
                object startGate = new object();
                bool exiting = false;
                int updateRuntimeReady = 0;
                Thread bootThread = new Thread((ThreadStart)delegate
                {
                    try
                    {
                        DoTweak.HealFromCrash();
                    }
                    catch
                    {
                    }
                    try
                    {
                        OptionalServicePause.HealFromCrash();
                    }
                    catch
                    {
                    }
                    lock (startGate)
                    {
                        if (exiting)
                        {
                            return;
                        }
                        LegacyMonitoringCleanup.Start();
                        tamer.Start();
                        gameMode.StartFrameCaptureReservation();
                        gameMode.Start();
                        GameExtension.Start();
                    }
                    if (elevated && !Volatile.Read(ref exiting))
                    {
                        try
                        {
                            TaskHelper.RefreshStartupTask();
                        }
                        catch
                        {
                        }
                    }
                    Volatile.Write(ref updateRuntimeReady, 1);
                });
                bootThread.IsBackground = true;
                bootThread.Start();
                ProcNotify procNotify = new ProcNotify();
                procNotify.CaptureStartIdentity = (string name, int session) => gameMode.NeedsWhitelistParentIdentity(session) || gameMode.NeedsGameFamilyIdentity(session) || gameMode.NeedsGameProcessIdentity(name, session) || GameExtension.NeedsProcessIdentity(name);
                procNotify.CaptureParentIdentity = (int parentPid, string name, int session) => gameMode.NeedsWhitelistParentIdentity(session) || gameMode.NeedsGameFamilyIdentity(session) || gameMode.NeedsLauncherChildParentIdentity(parentPid, name, session);
                procNotify.BatchChanged += delegate(ProcessChangeBatch batch)
                {
                    gameMode.NotifyProcessChanges(batch);
                    tamer.NotifyProcessChanges(batch);
                    GameExtension.NotifyProcessChanges(batch);
                };
                SystemAudit.LibraryPaths = gameMode.LibraryExecutablePaths;
                procNotify.FastTrackEnabled = gameMode.AllowsEtwProcessStart;
                procNotify.FastTrack = gameMode.MatchesFastGameStart;
                procNotify.FastStart += gameMode.KickGameDetectionNow;
                procNotify.AvailabilityChanged += delegate(bool available)
                {
                    gameMode.ProcessEventsAvailable = available;
                    tamer.ProcessEventsAvailable = available;
                };
                procNotify.Start();
                PerformancePreset runtimeIconMode = gameMode.ActivePreset;
                bool runtimeIconEnabled = gameMode.Enabled;
                Icon icon3 = IconArt.MakeMultiIcon(runtimeIconMode, runtimeIconEnabled);
                PanelForm panel = new PanelForm(gameMode, icon3, elevated);
                GC.KeepAlive(panel.Handle);
                if (shouldShowStartupPanel)
                {
                    panel.ShowPanel();
                }
                if (elevated)
                {
                    Native.AllowTaskbarCreatedMessage();
                }
                NotifyIcon icon = new NotifyIcon();
                icon.Icon = (Icon)icon3.Clone();
                icon3.Dispose();
                icon.Text = (elevated ? Lang.T("tray.idle") : Lang.T("tray.noelev"));
                System.Windows.Forms.Timer trayTip = null;
                System.Windows.Forms.Timer updTimer = null;
                RuntimeUiDispatcher uiDispatcher = new RuntimeUiDispatcher();
                int runtimeStopStarted = 0;
                int runtimeStopped = 0;
                int resetStarted = 0;
                int normalExitStarted = 0;
                int normalExitCompleted = 0;
                int storeFailurePending = 0;
                int selfUpdateStopping = 0;
                Func<bool> panelRequestsStopping = () => Volatile.Read(ref normalExitStarted) != 0
                    || Volatile.Read(ref resetStarted) != 0 || Volatile.Read(ref exiting);
                bool restartAfterReset = false;
                Action<string> reportResetProgress = delegate(string message)
                {
                    uiDispatcher.Post(delegate
                    {
                        if (!panel.IsDisposed)
                        {
                            panel.SetResetProgress(message);
                        }
                    });
                };
                Action finishShutdown = delegate
                {
                    try
                    {
                        panel.FinishRuntimeShutdown();
                        panel.Dispose();
                    }
                    finally
                    {
                        Application.Exit();
                    }
                };
                Action<Exception> shutdownFailed = delegate(Exception error)
                {
                    if (!uiDispatcher.Post(delegate
                    {
                        try
                        {
                            PaviseDialog.Warn(panel.IsDisposed ? null : panel, "PAVISE AUTO", PerformancePolicy.Text("安全退出未完成，恢复记录已保留", "Safe shutdown incomplete; recovery records retained") + "\r\n\r\n" + error.GetType().Name);
                        }
                        finally
                        {
                            finishShutdown();
                        }
                    }))
                    {
                        try
                        {
                            Application.Exit();
                        }
                        catch
                        {
                        }
                    }
                };
                Func<bool> stopRuntime = delegate
                {
                    if (Interlocked.CompareExchange(ref runtimeStopStarted, 1, 0) != 0)
                    {
                        return Volatile.Read(ref runtimeStopped) != 0;
                    }
                    lock (startGate)
                    {
                        exiting = true;
                    }

                    bool succeeded = true;
                    try
                    {
                        if (!uiDispatcher.TrySend(delegate
                        {
                            panel.BeginRuntimeShutdown(Lang.T("wipe.progress.stop"));
                            if (Volatile.Read(ref resetStarted) == 0)
                            {
                                panel.Hide();
                            }
                            if (trayTip != null)
                            {
                                trayTip.Stop();
                                trayTip.Dispose();
                            }
                            if (updTimer != null)
                            {
                                updTimer.Stop();
                                updTimer.Dispose();
                            }
                            icon.Visible = false;
                            icon.Dispose();
                        }))
                        {
                            succeeded = false;
                        }
                    }
                    catch
                    {
                        succeeded = false;
                    }
                    if (!panel.StopAuditFixWrites(120000))
                    {
                        succeeded = false;
                    }
                    try
                    {
                        procNotify.Stop();
                    }
                    catch
                    {
                        succeeded = false;
                    }
                    try
                    {
                        if (!tamer.Stop())
                        {
                            succeeded = false;
                        }
                    }
                    catch
                    {
                        succeeded = false;
                    }
                    try
                    {
                        GameExtension.Shutdown(4000);
                    }
                    catch
                    {
                        succeeded = false;
                    }
                    try
                    {
                        if (!gameMode.Stop() && (Volatile.Read(ref resetStarted) == 0 || !gameMode.ShutdownWritersStopped))
                        {
                            succeeded = false;
                        }
                    }
                    catch
                    {
                        if (Volatile.Read(ref resetStarted) == 0 || !gameMode.ShutdownWritersStopped)
                        {
                            succeeded = false;
                        }
                    }
                    try
                    {
                        if (bootThread == Thread.CurrentThread || !bootThread.Join(8000))
                        {
                            succeeded = false;
                        }
                    }
                    catch
                    {
                        succeeded = false;
                    }

                    try
                    {
                        if (!PerformanceTuning.CloseEnvironmentWork(8000))
                        {
                            succeeded = false;
                        }
                    }
                    catch
                    {
                        succeeded = false;
                    }
                    try
                    {
                        if (!PrivacyControl.CloseWork(8000))
                        {
                            succeeded = false;
                        }
                    }
                    catch
                    {
                        succeeded = false;
                    }
                    if (!TaskHelper.StopStartupTaskUiChanges(8000))
                    {
                        succeeded = false;
                    }
                    Volatile.Write(ref runtimeStopped, succeeded ? 1 : 0);
                    return succeeded;
                };
                Action<bool> exitAfterStoreFailure = null;
                Action doExit = delegate
                {
                    if (SelfUpdateGate.IsBusy) { UpdateDialog.ActivateCurrent(); return; }
                    if (Volatile.Read(ref resetStarted) == 0)
                    {
                        if (gameMode.ProfileStoreSaveFailed && exitAfterStoreFailure != null)
                        {
                            exitAfterStoreFailure(true);
                        }
                        else if (Interlocked.CompareExchange(ref normalExitStarted, 1, 0) == 0)
                        {
                            StartShutdownWorker(delegate
                            {
                                stopRuntime();
                                Volatile.Write(ref normalExitCompleted, 1);
                                if (!uiDispatcher.Post(delegate
                                {
                                    if (gameMode.ProfileStoreSaveFailed || Volatile.Read(ref storeFailurePending) != 0)
                                    {
                                        exitAfterStoreFailure(true);
                                    }
                                    else if (Volatile.Read(ref resetStarted) == 0)
                                    {
                                        finishShutdown();
                                    }
                                }))
                                {
                                    throw new InvalidOperationException("UI shutdown result could not be dispatched");
                                }
                            }, shutdownFailed);
                        }
                    }
                };
                panel.ExitApp = doExit;
                panel.InstallSelfUpdate = delegate(UpdateDialog dialog, string stagedExecutable, SelfUpdatePackage package)
                {
                    string admission = panel.SelfUpdateAdmissionReason();
                    if (admission != null || !elevated || Volatile.Read(ref resetStarted) != 0
                        || Interlocked.CompareExchange(ref normalExitStarted, 1, 0) != 0)
                    {
                        dialog.ShowManual(admission ?? PerformancePolicy.Text("当前无法安全安装更新，请使用手动更新。", "The update cannot be installed safely right now. Use a manual update."));
                        return;
                    }
                    SelfUpdateTransaction transaction = null;
                    dialog.SetInstalling(PerformancePolicy.Text("正在准备安全退出，尚未替换程序。", "Preparing a safe shutdown; the program has not been replaced."));
                    StartShutdownWorker(delegate
                    {
                        transaction = SelfUpdateInstaller.Prepare(stagedExecutable, package);
                        SelfUpdateInstaller.LaunchHelper(transaction);
                        Volatile.Write(ref selfUpdateStopping, 1);
                        if (!stopRuntime()) throw new InvalidOperationException(PerformancePolicy.Text("安全退出未完成，恢复记录已保留，未安装更新。", "Safe shutdown did not complete; recovery records are retained and the update was not installed."));
                        SelfUpdateInstaller.CommitSafeExit(transaction);
                        if (!uiDispatcher.Post(delegate
                        {
                            dialog.CloseForHandoff();
                            SelfUpdateGate.End();
                            finishShutdown();
                        })) throw new InvalidOperationException("Update shutdown result could not be dispatched");
                    }, delegate(Exception error)
                    {
                        try { if (transaction != null) SelfUpdateInstaller.Abort(transaction); }
                        catch (Exception cleanupError) { Logger.Warn(Logger.Format("更新中止后保留恢复状态： {0}", "Update abort retained recovery state: {0}", cleanupError.GetType().Name)); }
                        Logger.ErrorFormat("自更新已停止： {0}", "Self-update stopped: {0}", error.GetType().Name);
                        uiDispatcher.Post(delegate
                        {
                            if (Volatile.Read(ref runtimeStopStarted) != 0)
                            {
                                dialog.Owner = null;
                                panel.Hide();
                                panel.FinishRuntimeShutdown();
                                dialog.FormClosed += delegate { SelfUpdateGate.End(); finishShutdown(); };
                                dialog.ShowStoppedManual(error.Message + "\r\n" + PerformancePolicy.Text("守护已停止，请退出后重新打开 Pavise。", "The guard has stopped. Exit and reopen Pavise."));
                            }
                            else
                            {
                                Interlocked.Exchange(ref normalExitStarted, 0);
                                dialog.ShowManual(error.Message);
                            }
                        });
                    });
                };
                panel.UninstallApp = delegate
                {
                    if (SelfUpdateGate.IsBusy) { UpdateDialog.ActivateCurrent(); return; }
                    if (Volatile.Read(ref normalExitStarted) == 0 && Interlocked.CompareExchange(ref resetStarted, 1, 0) == 0)
                    {
                        string exePath = Application.ExecutablePath;
                        panel.BeginRuntimeShutdown(PerformancePolicy.Text("正在卸载并还原系统改动", "Uninstalling and restoring system changes"));
                        StartShutdownWorker(delegate
                        {
                            UninstallReport report2;
                            try
                            {
                                report2 = UninstallMode.ExecuteInteractive(dir, exePath, stopRuntime, reportResetProgress);
                            }
                            catch (Exception ex3)
                            {
                                report2 = new UninstallReport
                                {
                                    Failure = Lang.T("wipe.cleanupfail") + " (" + ex3.GetType().Name + ")"
                                };
                            }
                            string finalizerFailure = null;
                            bool finalizerStarted = report2.RuntimeStopped && report2.Failure == null && !report2.KeepExecutable && UninstallFinalizer.Launch(exePath, out finalizerFailure);
                            if (!uiDispatcher.Post(delegate
                            {
                                DataOperationCompletion.CompleteUninstall(report2, finalizerStarted, finalizerFailure, delegate(bool warning, string message)
                                {
                                    if (warning)
                                    {
                                        PaviseDialog.Warn(panel, "PAVISE AUTO", message);
                                    }
                                    else
                                    {
                                        PaviseDialog.Success(panel, "PAVISE AUTO", message);
                                    }
                                }, finishShutdown);
                            }))
                            {
                                throw new InvalidOperationException("UI uninstall result could not be dispatched");
                            }
                        }, shutdownFailed);
                    }
                };
                exitAfterStoreFailure = delegate(bool closeApplication)
                {
                    // 只停机还原并退出 不删用户数据
                    if (Volatile.Read(ref selfUpdateStopping) != 0 || SelfUpdateGate.IsBusy)
                    {
                        Volatile.Write(ref storeFailurePending, 1);
                        Logger.Info("自更新期间延后因游戏库写入失败的退出", "Exit after a game library write failure deferred during self-update");
                        UpdateDialog.ActivateCurrent();
                        return;
                    }
                    if (closeApplication || uiDispatcher.IsOwnerThread)
                    {
                        if (closeApplication && Volatile.Read(ref normalExitStarted) != 0 && Volatile.Read(ref normalExitCompleted) == 0)
                        {
                            Volatile.Write(ref storeFailurePending, 1);
                        }
                        else if (Interlocked.CompareExchange(ref resetStarted, 1, 0) == 0)
                        {
                            if (closeApplication)
                            {
                                panel.BeginRuntimeShutdown(PerformancePolicy.Text("正在停止运行并还原系统改动", "Stopping and restoring system changes"));
                            }
                            Action action2 = delegate
                            {
                                bool stopped = false;
                                try
                                {
                                    stopped = stopRuntime();
                                }
                                catch (Exception error)
                                {
                                    Logger.LogFailure(Logger.Text("游戏库写入失败后的停机", "Shutdown after a game library write failure"), error);
                                }
                                Action action3 = delegate
                                {
                                    try
                                    {
                                        IWin32Window owner = (panel.IsDisposed ? null : panel);
                                        PaviseDialog.Error(owner, Lang.T("store.savefatal.title"), Lang.F(stopped ? "store.savefatal.body" : "store.savefatal.stopfail", dir));
                                    }
                                    finally
                                    {
                                        if (closeApplication)
                                        {
                                            finishShutdown();
                                        }
                                    }
                                };
                                if (closeApplication)
                                {
                                    if (!uiDispatcher.Post(action3))
                                    {
                                        throw new InvalidOperationException("UI reset result could not be dispatched");
                                    }
                                }
                                else
                                {
                                    action3();
                                }
                            };
                            if (closeApplication)
                            {
                                StartShutdownWorker(action2, shutdownFailed);
                            }
                            else
                            {
                                action2();
                            }
                        }
                    }
                };
                panel.ResetApp = delegate
                {
                    if (Volatile.Read(ref normalExitStarted) == 0 && Interlocked.CompareExchange(ref resetStarted, 1, 0) == 0)
                    {
                        panel.BeginRuntimeShutdown(Lang.T("wipe.progress.stop"));
                        StartShutdownWorker(delegate
                        {
                            bool stopped = false;
                            ResetDataReport report;
                            try
                            {
                                report = AppDataReset.Execute(dir, () => stopped = stopRuntime(), reportResetProgress);
                            }
                            catch (Exception ex2)
                            {
                                report = new ResetDataReport
                                {
                                    Failure = Lang.T("wipe.cleanupfail") + " (" + ex2.GetType().Name + ")"
                                };
                            }
                            if (!uiDispatcher.Post(delegate
                            {
                                DataOperationCompletion.CompleteReset(report, stopped, delegate(string message)
                                {
                                    PaviseDialog.Warn(panel, "PAVISE AUTO", message);
                                }, delegate
                                {
                                    restartAfterReset = true;
                                }, finishShutdown);
                            }))
                            {
                                throw new InvalidOperationException("UI reset result could not be dispatched");
                            }
                        }, shutdownFailed);
                    }
                };
                Action action = delegate
                {
                    if (!uiDispatcher.Post(delegate
                    {
                        exitAfterStoreFailure(true);
                    }))
                    {
                        try
                        {
                            Application.Exit();
                        }
                        catch
                        {
                        }
                    }
                };
                Application.ApplicationExit += delegate
                {
                    try
                    {
                        lock (startGate)
                        {
                            exiting = true;
                        }
                    }
                    catch
                    {
                    }
                    if (gameMode.ProfileStoreSaveFailed)
                    {
                        exitAfterStoreFailure(false);
                    }
                };
                gameMode.ProfileStoreSaveFailure += action;
                if (gameMode.ProfileStoreSaveFailed)
                {
                    action();
                }
                TrayMenu trayMenu = new TrayMenu(gameMode, doExit, delegate
                {
                    panel.SyncAllToggles();
                });
                trayMenu.Strip.Opening += delegate(object sender, System.ComponentModel.CancelEventArgs opening)
                {
                    if (SelfUpdateGate.IsBusy) { opening.Cancel = true; UpdateDialog.ActivateCurrent(); }
                };
                if (exitEvt != null)
                {
                    Thread thread2 = new Thread((ThreadStart)delegate
                    {
                        exitEvt.WaitOne();
                        try
                        {
                            panel.BeginInvoke(doExit);
                        }
                        catch
                        {
                        }
                    });
                    thread2.IsBackground = true;
                    thread2.Start();
                }
                icon.ContextMenuStrip = trayMenu.Strip;
                bool notificationAreaPresentSucceeded;
                try
                {
                    icon.Visible = true;
                    notificationAreaPresentSucceeded = Native.NotificationAreaPresent();
                }
                catch
                {
                    notificationAreaPresentSucceeded = false;
                }
                if (!notificationAreaPresentSucceeded)
                {
                    if (ShouldShowPanelForMissingTray(isAutostart, shouldShowStartupPanel))
                    {
                        Logger.Warn(() => Lang.T("log.program.10"));
                        try
                        {
                            panel.ShowPanel();
                        }
                        catch
                        {
                        }
                    }
                    else
                    {
                        Logger.Info(Lang.T("log.program.autostart.traywaiting"));
                    }
                }
                try
                {
                    SystemEvents.PowerModeChanged += delegate { LaboratoryPower.NoteQualificationChange(); };
                    LaboratoryPower.PowerStatusNotifications = true;
                }
                catch (InvalidOperationException) { }
                catch (System.Runtime.InteropServices.ExternalException) { }
                SystemEvents.SessionEnded += delegate
                {
                    lock (startGate) exiting = true;
                    FrameCaptureReservation.RequestStopRuntime();
                    try { gameMode.Enabled = false; } catch { }
                    try { tamer.PanicRestore(); } catch { }
                    bool labClosed = false;
                    try { labClosed = gameMode.Laboratory.Close(8000); } catch { }
                    try
                    {
                        OptionalServicePause.Restore();
                    }
                    catch
                    {
                    }
                    try
                    {
                        LaptopPerfMode.Restore();
                    }
                    catch
                    {
                    }
                    try
                    {
                        if (labClosed) PowerPlan.Restore();
                    }
                    catch
                    {
                    }
                    try
                    {
                        GameDvr.Restore();
                    }
                    catch
                    {
                    }
                    try
                    {
                        PresenceQos.Restore();
                    }
                    catch
                    {
                    }
                    try
                    {
                        PowerOverlay.Restore();
                    }
                    catch
                    {
                    }
                };
                gameMode.SessionEnded += delegate(string msg)
                {
                    try
                    {
                        panel.BeginInvoke((MethodInvoker)delegate
                        {
                            try
                            {
                                icon.ShowBalloonTip(10000, "PAVISE AUTO", msg, ToolTipIcon.Info);
                            }
                            catch
                            {
                            }
                        });
                    }
                    catch
                    {
                    }
                };
                gameMode.LibraryChanged += delegate
                {
                    try
                    {
                        panel.NotifyLibraryChanged();
                    }
                    catch
                    {
                    }
                };
                gameMode.SessionBriefed += delegate(string brief)
                {
                    try
                    {
                        panel.NotifyLastSession(brief);
                    }
                    catch
                    {
                    }
                };
                trayTip = new System.Windows.Forms.Timer();
                trayTip.Interval = 1500;
                trayTip.Tick += delegate
                {
                    int intervalValue = (gameMode.IsActive ? 6000 : 1500);
                    if (trayTip.Interval != intervalValue)
                    {
                        trayTip.Interval = intervalValue;
                    }
                    PerformancePreset activePreset = gameMode.ActivePreset;
                    bool enabled = gameMode.Enabled;
                    if (activePreset != runtimeIconMode || enabled != runtimeIconEnabled)
                    {
                        runtimeIconMode = activePreset;
                        runtimeIconEnabled = enabled;
                        using (Icon icon5 = IconArt.MakeMultiIcon(activePreset, enabled))
                        {
                            Icon icon4 = icon.Icon;
                            icon.Icon = (Icon)icon5.Clone();
                            panel.SetRuntimeIcon(icon5);
                            if (icon4 != null)
                            {
                                icon4.Dispose();
                            }
                        }
                    }
                    string textValue;
                    if (!elevated)
                    {
                        textValue = Lang.T("tray.noelev");
                    }
                    else
                    {
                        string activeGame = gameMode.ActiveGame;
                        string armedGame = ((activeGame == null) ? gameMode.ArmedGame : null);
                        textValue = ((activeGame != null) ? Lang.F("tray.active", activeGame) : ((armedGame != null) ? Lang.F("tray.armed", armedGame) : Lang.T("tray.idle")));
                    }
                    if (textValue.Length > 63)
                    {
                        textValue = textValue.Substring(0, 62) + " ";
                    }
                    if (icon.Text != textValue)
                    {
                        icon.Text = textValue;
                    }
                };
                trayTip.Start();
                updTimer = new System.Windows.Forms.Timer();
                updTimer.Interval = 6000;
                updTimer.Tick += delegate
                {
                    updTimer.Stop();
                    updTimer.Dispose();
                    if (UpdateChecker.Disabled)
                    {
                        Logger.Info(() => PerformancePolicy.Text("更新检查已关闭 本次启动不检查新版本", "Update checks are off; skipped the startup check"));
                    }
                    else if (!Volatile.Read(ref exiting))
                    {
                        UpdateChecker.CheckAsync(delegate(UpdateResult r)
                        {
                            if (!Volatile.Read(ref exiting))
                            {
                                panel.NotifyUpdate(r);
                                if (r.Ok && r.Donate != null)
                                {
                                    panel.NotifyDonate(r.Donate);
                                }
                                if (r.Ok && r.Newer)
                                {
                                    Logger.Info(() => Lang.T("log.program.6") + r.Latest + Lang.T("log.program.7") + App.VersionTag + " ");
                                    try
                                    {
                                        panel.BeginInvoke((MethodInvoker)delegate
                                        {
                                            try
                                            {
                                                icon.ShowBalloonTip(8000, "PAVISE AUTO", Lang.F("bal.update", r.Latest), ToolTipIcon.Info);
                                            }
                                            catch
                                            {
                                            }
                                        });
                                        return;
                                    }
                                    catch
                                    {
                                        return;
                                    }
                                }
                                if (r.Ok)
                                {
                                    Logger.Info(() => Lang.T("log.program.8") + App.VersionTag + " ");
                                }
                                else
                                {
                                    Logger.Info(() => Lang.T("log.program.9") + r.Error);
                                }
                            }
                        });
                    }
                };
                updTimer.Start();
                if (!elevated)
                {
                    icon.ShowBalloonTip(8000, "PAVISE AUTO", Lang.T("bal.noelev"), ToolTipIcon.Warning);
                }
                icon.DoubleClick += delegate
                {
                    if (!panelRequestsStopping()) panel.ShowPanel();
                };
                EventHandler acknowledgeUpdate = null;
                acknowledgeUpdate = delegate
                {
                    if (Volatile.Read(ref updateRuntimeReady) == 0 || Volatile.Read(ref exiting)) return;
                    Application.Idle -= acknowledgeUpdate;
                    ThreadPool.QueueUserWorkItem(delegate
                    {
                        try
                        {
                            if (!SelfUpdateInstaller.AcknowledgeStartup(args)) Logger.Warn(Logger.Text("新版启动无法提交，保留恢复文件", "Updated startup could not be committed; recovery files retained"));
                            if (updateStartupGate)
                            {
                                while (!Volatile.Read(ref exiting) && SelfUpdateInstaller.IsStartupUpdatePending(args)) Thread.Sleep(200);
                                SelfUpdateGate.End();
                                updateStartupGate = false;
                            }
                            string updateFailure = SelfUpdateInstaller.GetStartupManualFailure();
                            SelfUpdateInstaller.DiscardUnappliedStartupFailure();
                            if (updateFailure != null) uiDispatcher.Post(delegate
                            {
                                if (!Volatile.Read(ref exiting) && !panel.IsDisposed && !SelfUpdateGate.IsBusy)
                                {
                                    panel.ShowPanel();
                                    UpdateDialog.ShowStartupFailure(panel, updateFailure);
                                }
                            });
                        }
                        catch (Exception error) { Logger.Warn(Logger.Format("更新启动确认失败： {0}", "Update startup acknowledgement failed: {0}", error.GetType().Name)); }
                        finally { if (updateStartupGate) { SelfUpdateGate.End(); updateStartupGate = false; } }
                    });
                };
                Application.Idle += acknowledgeUpdate;
                RegisteredWaitHandle panelShowWait = showEvt == null ? null : ThreadPool.RegisterWaitForSingleObject(showEvt,
                    delegate { uiDispatcher.PostPanelShow(panelRequestsStopping, panel.ShowPanel); }, null, Timeout.Infinite, false);
                try
                {
                    Application.Run();
                }
                finally
                {
                    lock (startGate) exiting = true;
                    if (panelShowWait != null) panelShowWait.Unregister(null);
                    if (Volatile.Read(ref runtimeStopped) == 0) FrameCaptureReservation.FinishAfterUiExit();
                    uiDispatcher.Dispose();
                }
                InvalidateMainInstanceBootstrap();
                try
                {
                    if (mutex != null)
                    {
                        mutex.ReleaseMutex();
                    }
                }
                catch
                {
                }
                if (mutex != null)
                {
                    mutex.Dispose();
                }
                try
                {
                    if (showEvt != null)
                    {
                        showEvt.Dispose();
                    }
                }
                catch
                {
                }
                try
                {
                    if (exitEvt != null)
                    {
                        exitEvt.Dispose();
                    }
                }
                catch
                {
                }
                if (!restartAfterReset)
                {
                    return;
                }
                try
                {
                    ProcessStartInfo processStartInfo = new ProcessStartInfo(Application.ExecutablePath, "--reset-restart --autostart-data " + TaskHelper.QuoteCommandArgument(dir));
                    processStartInfo.UseShellExecute = false;
                    processStartInfo.WorkingDirectory = Path.GetDirectoryName(Application.ExecutablePath);
                    Process.Start(processStartInfo);
                    return;
                }
                catch
                {
                    PaviseDialog.Warn(null, "PAVISE AUTO", Lang.T("wipe.restartfail"));
                    return;
                }
            }
        }
    }
}
