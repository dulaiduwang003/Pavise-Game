using System;
using System.Collections.Generic;

namespace PaviseApp
{
    internal partial class GameMode
    {
        private readonly GameLaunchChainHold launchChainHold = new GameLaunchChainHold();
        private readonly Dictionary<int, long> rendererDescendantBirths = new Dictionary<int, long>();
        private KeyValuePair<int, long> rendererDescendantRoot;
        private static bool GovernedGameLauncher(string name, string path)
        {
            if (!string.Equals(WhitelistRule.NormalizeName(name), "wegame", StringComparison.OrdinalIgnoreCase)) return false;
            string image = WhitelistRule.NormalizeImagePath(path);
            return image.Length == 0 || string.Equals(WhitelistRule.NormalizeName(System.IO.Path.GetFileName(image)), "wegame", StringComparison.OrdinalIgnoreCase);
        }
        // 白名单里的 Steam 平台保护和手动白名单一样优先 Steam 主程序 网页 覆盖层及其子进程 包括 Vulkan 着色器预处理
        // 和 Steam 拉起的第三方启动器都免压 也不被限制到后台核 本局游戏开了逐游戏家族后台治理也不例外
        // 想连 Steam 一起压 要在白名单里移除平台保护 移除后按普通后台处理
        private static bool SteamPlatformShielded(PlatformProcessOwner owner)
        {
            return owner != null && owner.Platform == "steam" && PlatformRuntimePolicy.Enabled(owner.Platform);
        }
        private void SweepWithStableWhitelist(ProcessSnapshot all, HashSet<int> gamePids)
        {
            using (SuccessLogBatch.Begin("background-sweep session=" + AutomationSession))
            {
                core.BeginBackgroundJournalRound();
                try { SweepWithStableWhitelistCore(all, gamePids); }
                finally
                {
                    lock (familyPolicyGate) core.EndBackgroundJournalRound(false);
                }
            }
        }
        private void SweepWithStableWhitelistCore(ProcessSnapshot all, HashSet<int> gamePids)
        {
            int epoch = FamilyPolicyEpoch;
            PolicySnapshot policy = sessionPolicy;
            PerformancePreset preset = ((policy != null) ? policy.Preset : ActivePreset);
            PolicySnapshot effectivePolicy = policy ?? PolicyResolver.Global();
            bool preserveOnForeground = preset == PerformancePreset.Competitive;
            int foregroundPid = GameSessionDetector.ForegroundPid();
            bool wideScope = WideBackgroundScope(policy ?? PolicyResolver.Global());
            WhitelistEvaluation whitelist = EvaluateWhitelist(all);
            bool protectGameFamily = true;
            int rendererPid = 0;
            long rendererCreation = 0;
            ProcEntry rendererEntry = null;
            bool rendererAlive = false;
            string activeGameRoot = null;
            GameProfile activeProfile = null;
            List<string> protectedRoots = new List<string>();
            List<GameProfile> exactGameProfiles = new List<GameProfile>();
            List<GameProfile> protectedProfiles;
            lock (sync)
            {
                if (activeDetection != null)
                {
                    rendererPid = activeDetection.RendererPid;
                    rendererCreation = activeDetection.RendererCreation;
                    rendererEntry = rendererPid > 0 ? all.Find(rendererPid) : null;
                    if (rendererEntry != null && (rendererEntry.Session != selfSession
                        || (rendererCreation > 0 && rendererEntry.Creation > 0 && rendererEntry.Creation != rendererCreation)))
                    {
                        if (gamePids != null && gamePids.Contains(rendererPid))
                        {
                            gamePids = new HashSet<int>(gamePids);
                            gamePids.Remove(rendererPid);
                        }
                        rendererPid = 0;
                        rendererCreation = 0;
                        rendererEntry = null;
                    }
                    rendererAlive = rendererEntry != null && (rendererCreation <= 0 || rendererEntry.Creation == rendererCreation);
                    GameProfile gameProfile = ((activeDetection.Profile == null) ? null : FindProfileLocked(activeDetection.Profile.Id));
                    activeProfile = ((gameProfile == null) ? null : gameProfile.Clone());
                    protectGameFamily = FamilyBoundary.FamilyExemptFor(activeProfile) || !rendererAlive || rendererCreation <= 0
                        || !WhitelistRule.PathEquals(activeProfile.ExecutablePath, rendererEntry.Path);
                    if (protectGameFamily && activeDetection.Profile != null && FamilyBoundary.SafeFamilyDir(activeDetection.Profile.Root))
                    {
                        activeGameRoot = activeDetection.Profile.Root;
                    }
                }
                protectedProfiles = new List<GameProfile>();
                foreach (GameProfile profile2 in profiles)
                {
                    GameProfile snapshotProfile = profile2.Clone();
                    exactGameProfiles.Add(snapshotProfile);
                    if (protectGameFamily || !string.Equals(profile2.Id, activeProfile.Id, StringComparison.OrdinalIgnoreCase))
                    {
                        protectedProfiles.Add(snapshotProfile);
                        if (FamilyBoundary.SafeFamilyDir(profile2.Root))
                        {
                            protectedRoots.Add(profile2.Root);
                        }
                    }
                }
            }
            var familyIndex = new FamilyBoundary.SweepIndex(all, selfPid, selfSession);
            HashSet<int> libraryFamily = FamilyBoundary.CollectProtectedLibraryFamily(protectedProfiles, all, selfPid, selfSession, FamilyEvidence, forceFamilyProtection: true, index: familyIndex);
            // 即使没有可用游戏库根目录 也保护已登记或已学习的游戏本体 防止家族压制
            HashSet<int> exactGameProcesses = FamilyBoundary.CollectProtectedLibraryFamily(exactGameProfiles, all, selfPid, selfSession, FamilyEvidence, true, true, familyIndex);
            libraryFamily.UnionWith(exactGameProcesses);
            var gameCreationSeeds = new HashSet<int>(exactGameProcesses);
            gameCreationSeeds.UnionWith(gamePids ?? EmptyPidSet);
            if (rendererPid > 0) gameCreationSeeds.Add(rendererPid);
            HashSet<int> gameCreationHosts = FamilyBoundary.CollectGameCreationHosts(all, gameCreationSeeds, selfPid, selfSession, familyIndex);
            // 开了逐游戏家族治理时 本局启动链按普通后台治理
            // 但不收到后台核心 免得它们之后创建的进程继承收窄的范围
            // 其他游戏的创建者和与本局无关的启动后端照旧保护
            launchChainHold.Begin(AutomationSession, all);
            HashSet<int> governedLaunchChain = !protectGameFamily && rendererAlive
                ? FamilyBoundary.CollectGameCreationHosts(all, new[] { rendererPid }, selfPid, selfSession, familyIndex) : EmptyPidSet;
            bool hasRenderer = rendererPid > 0;
            bool protectRendererAncestors = protectGameFamily && hasRenderer;
            bool inspectGameFamily = hasRenderer && (protectGameFamily || !wideScope);
            Dictionary<int, long> creations = (inspectGameFamily ? whitelist.Creations : null);
            HashSet<int> rendererAncestors = (inspectGameFamily ? FamilyBoundary.WalkAncestorChain(whitelist.Parents, rendererPid, selfPid, 24, creations) : EmptyPidSet);
            HashSet<int> gameFamilyRoots = null;
            if (inspectGameFamily)
            {
                gameFamilyRoots = new HashSet<int>(gamePids ?? EmptyPidSet);
                gameFamilyRoots.Add(rendererPid);
            }
            HashSet<int> gameDescendants = (inspectGameFamily ? FamilyBoundary.WalkDescendants(whitelist.Parents, gameFamilyRoots, selfPid, 24, creations) : EmptyPidSet);
            if (rendererDescendantRoot.Key != rendererPid || rendererDescendantRoot.Value != rendererCreation)
            {
                rendererDescendantBirths.Clear();
                rendererDescendantRoot = new KeyValuePair<int, long>(rendererPid, rendererCreation);
            }
            HashSet<int> rendererDescendants = FamilyBoundary.CollectRendererDescendants(all, rendererPid, rendererCreation, selfPid, selfSession, rendererDescendantBirths);
            bool governanceEnabled = effectivePolicy.SuppressBackground;
            Dictionary<int, string> focusMembers = governanceEnabled ? FocusProgramMembers(whitelist) : null;
            Dictionary<int, string> microsoftWorkers = CollectMicrosoftWorkers(all, whitelist);
            if (focusMembers != null) AddMicrosoftFocusMembers(focusMembers, microsoftWorkers, all);
            if (!RunBackgroundPolicy(epoch, () => core.SetFocusedResourceJobs(governanceEnabled, focusMembers))) return;
            HashSet<int> userFacingFamily = (wideScope ? EmptyPidSet : CollectUserFacingFamily(foregroundPid, whitelist, (!protectGameFamily) ? rendererPid : 0));
            if (!protectGameFamily)
                FamilyBoundary.FilterUserFacingGameFamily(userFacingFamily, activeProfile, all, rendererPid, selfPid, selfSession, gamePids, gameDescendants, rendererAncestors, FamilyEvidence);
            bool firstSweepSnapshot;
            lock (sync)
            {
                firstSweepSnapshot = firstSweep;
            }
            int throttledCount = 0;
            int protectedCount = 0;
            int failedCount = 0;
            int selfProtectedCount = 0;
            HashSet<int> observedPids = new HashSet<int>();
            HashSet<int> launchChainCoreExempt = new HashSet<int>();
            List<BackgroundRequest> pending = new List<BackgroundRequest>();
            long scanTime = DateTime.UtcNow.ToFileTimeUtc();
            ProcEntry[] entries = all.Entries;
            foreach (ProcEntry procEntry in entries)
            {
                bool restoreProtectedInheritance = false;
                try
                {
                    int pid = procEntry.Pid;
                    WhitelistProcessInfo processInfo;
                    whitelist.Processes.TryGetValue(pid, out processInfo);
                    observedPids.Add(pid);
                    if (pid <= 4 || pid == selfPid)
                    {
                        continue;
                    }
                    string nm;
                    long creation;
                    long cpu;
                    SuppressionLevel suppressionLevel;

                    nm = ((processInfo != null) ? processInfo.Name : procEntry.Name);
                    if (whitelist.RuntimeProtected.Contains(pid))
                    {
                        restoreProtectedInheritance = true;
                        BackgroundReleaseState backgroundReleaseState = core.ReleaseBackgroundForRenderer(pid, procEntry.Creation, nm);
                        if (backgroundReleaseState == BackgroundReleaseState.IdentityMismatch && core.DiscardReusedRendererTracking(pid, procEntry.Creation, nm))
                        {
                            backgroundReleaseState = core.ReleaseBackgroundForRenderer(pid, procEntry.Creation, nm);
                        }
                        if (RuntimeBackgroundExempt(backgroundReleaseState))
                        {
                            ReportUntrack(pid);
                        }
                        RecordRuntimeProtection(procEntry, backgroundReleaseState);
                        continue;
                    }
                    if (string.Equals(nm, selfName, StringComparison.OrdinalIgnoreCase))
                    {
                        restoreProtectedInheritance = true;
                        if (core.Release(pid, SuppressReason.Background))
                        {
                            ReportUntrack(pid);
                        }
                        continue;
                    }
                    bool sameSession = processInfo != null && selfSession >= 0 && processInfo.Session == selfSession;
                    // WeGame 主进程是英雄联盟的祖先且常有可见窗口 但每局游戏由 LeagueClient 创建
                    // 因此不按游戏祖先（创建者 渲染祖先 游戏库家族）或可见窗口家族豁免 只有它本身在前台时不压
                    bool governedLauncher = GovernedGameLauncher(nm, (processInfo != null ? processInfo.Path : null) ?? procEntry.Path);
                    if (TryProtectHardwareControlBackground(pid, procEntry.Creation, nm))
                    {
                        restoreProtectedInheritance = true;
                        continue;
                    }
                    if (processInfo == null)
                    {
                        sameSession = selfSession >= 0 && procEntry.Session == selfSession;
                    }
                    // 名单里的微软后台工作进程不论会话和目录都按普通后台治理 其余会话的进程照旧不碰
                    string microsoftWorkerPath;
                    bool microsoftWorker = microsoftWorkers.TryGetValue(pid, out microsoftWorkerPath);
                    if (!sameSession && !microsoftWorker)
                    {
                        ReleaseBackgroundExemption(pid, nm, null);
                        continue;
                    }
                    long observedCreation = ((processInfo != null) ? processInfo.Creation : procEntry.Creation);
                    string observedPath = ((processInfo != null) ? processInfo.Path : procEntry.Path);
                    bool focused = focusMembers != null && focusMembers.ContainsKey(pid);
                    bool rendererDescendant = !focused && rendererDescendants.Contains(pid);
                    bool boosted;
                    lock (sync)
                    {
                        Snap boost;
                        boosted = !focused && gameBoost.TryGetValue(pid, out boost)
                            && (observedCreation <= 0 || boost.Creation == observedCreation);
                    }
                    if (boosted || rendererDescendant || (!focused && IsRendererHandoffProtected(pid, observedCreation, observedPath)))
                    {
                        restoreProtectedInheritance = true;
                        long protectedCreation = rendererDescendant ? procEntry.Creation : observedCreation;
                        BackgroundReleaseState backgroundReleaseState2 = core.ReleaseBackgroundForRenderer(pid, protectedCreation, nm);
                        if (backgroundReleaseState2 == BackgroundReleaseState.Ready || backgroundReleaseState2 == BackgroundReleaseState.Gone)
                        {
                            ReportUntrack(pid);
                        }
                        continue;
                    }
                    PlatformProcessOwner platformOwner;
                    // 保护已核验且存活的游戏创建者和必要启动后端 避免新游戏继承被限制状态
                    // 开了家族治理时本局启动链除外
                    bool governedChainMember = governedLaunchChain.Contains(pid) && !governedLauncher && !exactGameProcesses.Contains(pid);
                    if (governedChainMember)
                    {
                        launchChainHold.Remember(pid, observedCreation);
                        launchChainCoreExempt.Add(pid);
                    }
                    if (!focused && (exactGameProcesses.Contains(pid)
                        || !governedChainMember && (gameCreationHosts.Contains(pid) && !governedLauncher || FamilyBoundary.IsRequiredGameLaunchHost(nm, observedPath))
                        || !rendererAlive && launchChainHold.Contains(pid, observedCreation)))
                    {
                        restoreProtectedInheritance = true;
                        ReleaseBackgroundExemption(pid, nm, null);
                        continue;
                    }
                    bool platformRemoved = whitelist.PlatformProcesses.TryGetValue(pid, out platformOwner) && !PlatformRuntimePolicy.Enabled(platformOwner.Platform);
                    // 白名单在普通后台治理里优先级最高 手动规则 预设名单和平台保护覆盖到的进程
                    // 不管档位 家族治理 扩围还是启动链身份 一律不压 反作弊压制由反作弊引擎单独处理 不走这里
                    bool whitelisted = whitelist.Protected.Contains(pid) || SteamPlatformShielded(platformOwner);
                    if (focused ? whitelisted : FamilyBoundary.IsGameOrWhitelistProtected(pid, rendererPid, whitelisted,
                        libraryFamily.Contains(pid) && !governedLauncher, protectGameFamily, gamePids, gameDescendants, platformRemoved))
                    {
                        restoreProtectedInheritance = true;
                        if (core.Release(pid, SuppressReason.Background))
                        {
                            ReportUntrack(pid);
                        }
                        continue;
                    }
                    string imagePath = ((processInfo != null) ? processInfo.Path : null) ?? (microsoftWorker ? microsoftWorkerPath : null);
                    creation = ((processInfo != null) ? processInfo.Creation : 0);
                    cpu = ((processInfo != null) ? processInfo.Cpu : 0);
                    if (processInfo == null)
                    {
                        IntPtr intPtr = Native.OpenProcess(4096, false, pid);
                        if (intPtr != IntPtr.Zero)
                        {
                            try
                            {
                                imagePath = Native.ImagePath(intPtr);
                                ulong ignoredIo;
                                Native.QueryProcessSample(intPtr, out creation, out cpu, out ignoredIo);
                            }
                            finally
                            {
                                Native.CloseHandle(intPtr);
                            }
                        }
                    }
                    if (TryProtectAmdNoiseSuppression(pid, creation, nm, imagePath))
                    {
                        restoreProtectedInheritance = true;
                        continue;
                    }
                    if (SelfBuildGuard.IsOwnBuild(nm, imagePath))
                    {
                        restoreProtectedInheritance = true;
                        if (core.Release(pid, SuppressReason.Background))
                        {
                            ReportUntrack(pid);
                        }
                        continue;
                    }
                    if (!PerformanceScopeAllows(imagePath))
                    {
                        restoreProtectedInheritance = true;
                        ReleaseBackgroundExemption(pid, nm, null);
                        continue;
                    }
                    if (TryProtectOverlayHost(pid, creation, nm, imagePath))
                    {
                        restoreProtectedInheritance = true;
                        continue;
                    }
                    string libraryRoot = null;
                    if (!focused)
                    {
                        libraryRoot = FamilyBoundary.LibraryRootOf(imagePath, protectedRoots) ?? (protectGameFamily ? activeGameRoot : null);
                    }
                    bool gameAncestor = !focused && protectRendererAncestors && rendererAncestors.Contains(pid) && !governedLauncher;
                    if (!FamilyBoundary.BasicBackgroundEligible(pid, selfPid, nm, imagePath, selfSession, selfSession, foregroundPid,
                        userFacingFamily.Contains(pid) && !governedLauncher, microsoftWorker ? null : windowsPrefix, gameAncestor, libraryRoot,
                        wideScope || focused, protectGameFamily, creation, platformRemoved, preserveOnForeground || focused))
                    {
                        restoreProtectedInheritance = true;
                        ReleaseBackgroundExemption(pid, nm, null);
                        continue;
                    }
                    if (SelfProtectedRoster.Contains(nm))
                    {
                        restoreProtectedInheritance = true;
                        ReleaseBackgroundExemption(pid, nm, null);
                        selfProtectedCount++;
                        continue;
                    }
                    if (focused)
                    {
                        bool ready = false;
                        if (!RunBackgroundPolicy(epoch, () => ready = PrepareFocusedBackground(procEntry))) return;
                        if (!ready) continue;
                    }
                    if (!focused && procEntry.Creation > 0 && scanTime - procEntry.Creation < 20000000
                        && !ServiceSpawnedBackground(pid, imagePath, whitelist)) continue;
                    suppressionLevel = (EffSuppress ? BackgroundLevel() : SuppressionLevel.None);
                    string trackedName = core.NameOf(pid);
                    if (trackedName != null)
                    {
                        if (!string.Equals(trackedName, nm, StringComparison.OrdinalIgnoreCase))
                        {
                            ReportUntrack(pid);
                        }
                        else if (suppressionLevel != SuppressionLevel.None && core.HasReason(pid, SuppressReason.Background) && core.LevelOf(pid, SuppressReason.Background) == suppressionLevel)
                        {
                            bool reconciled = false;
                            if (!RunBackgroundPolicy(epoch, delegate
                            {
                                reconciled = core.Reconcile(pid, nm, SuppressReason.Background);
                            }))
                            {
                                return;
                            }
                            if (reconciled) continue;
                        }
                    }
                    if (suppressionLevel == SuppressionLevel.None)
                    {
                        if (core.Release(pid, SuppressReason.Background))
                        {
                            ReportUntrack(pid);
                        }
                    }
                    else if (EffSuppress)
                    {
                        pending.Add(new BackgroundRequest
                        {
                            Pid = pid,
                            Name = nm,
                            Creation = creation,
                            Cpu = cpu,
                            Desired = suppressionLevel,
                            Previous = core.LevelOf(pid, SuppressReason.Background),
                            HadBackgroundReason = core.HasReason(pid, SuppressReason.Background)
                        });
                    }
                }
                catch
                {
                }
                finally
                {
                    if (restoreProtectedInheritance && procEntry.Session == selfSession)
                    {
                        try { core.RestoreProtectedChildInheritance(procEntry); }
                        catch { }
                    }
                }
            }
            SuppressionCore.BatchResult batchResult = null;
            if (!RunBackgroundPolicy(epoch, delegate
            {
                core.BeginBatch();
                try
                {
                    foreach (BackgroundRequest item in pending)
                    {
                        try
                        {
                            item.Result = core.Acquire(item.Pid, item.Name, SuppressReason.Background, null, item.Desired, item.Creation);
                        }
                        catch
                        {
                            item.Result = AcquireResult.AlreadyProtected;
                        }
                    }
                }
                finally
                {
                    batchResult = core.EndBatch();
                }
            }))
            {
                return;
            }
            FamilyBoundary.PruneCatalogVerdicts(observedPids);
            foreach (int trackedPid in core.PidsWith(SuppressReason.Background))
            {
                if (!observedPids.Contains(trackedPid) && core.Release(trackedPid, SuppressReason.Background))
                {
                    ReportUntrack(trackedPid);
                }
            }
            if (!RunBackgroundPolicy(epoch, () => core.EndBackgroundJournalRound(true))) return;
            foreach (BackgroundRequest request in pending)
            {
                if ((request.Result == AcquireResult.NewlyThrottled || request.Result == AcquireResult.AlreadyThrottled) && (batchResult == null || !batchResult.WasApplied(request.Pid)))
                {
                    string failureDetailValue = ((batchResult != null) ? batchResult.FailureOf(request.Pid) : "batch-missing");
                    if (failureDetailValue == "self-protected")
                    {
                        request.Result = AcquireResult.NewlyProtected;
                        continue;
                    }
                    request.Result = AcquireResult.ApplyFailed;
                    request.FailureDetail = failureDetailValue;
                }
            }
            foreach (BackgroundRequest request in pending)
            {
                if (request.Result == AcquireResult.NewlyThrottled)
                {
                    throttledCount++;
                    ReportTrack(request.Pid, request.Name);
                    SuccessLogBatch.Record("background-applied", request.Name, request.Pid, request.Creation,
                        "level=" + request.Desired);
                }
                else if (request.Result == AcquireResult.AlreadyThrottled)
                {
                    if (!request.HadBackgroundReason)
                    {
                        ReportTrack(request.Pid, request.Name);
                        SuccessLogBatch.Record("background-applied", request.Name, request.Pid, request.Creation,
                            "level=" + request.Desired);
                    }
                    else if (request.Previous != request.Desired)
                    {
                        SuccessLogBatch.Record("background-level-changed", request.Name, request.Pid, request.Creation,
                            "from=" + request.Previous + " to=" + request.Desired);
                    }
                }
                else if (request.Result == AcquireResult.NewlyProtected)
                {
                    protectedCount++;
                }
                else if (request.Result == AcquireResult.ApplyFailed)
                {
                    failedCount++;
                    SuccessLogBatch.FlushPending();
                    using (Lang.Override(Lang.DiagnosticLanguage))
                        Logger.RepeatedInfo("background-apply:" + request.Pid + "/" + request.Creation,
                            Logger.Format("{0}{1}（进程编号 {2}) {3}{4}", "{0}{1}(pid {2}) {3}{4}", Lang.T("log.gamemodesweep.1"), request.Name, request.Pid, ApplyFailureText.Of(request.FailureDetail), Lang.T("log.gamemodeboost.24")));
                }
            }
            HashSet<int> coreProtected = new HashSet<int>(userFacingFamily);
            coreProtected.UnionWith(whitelist.Protected);
            foreach (KeyValuePair<int, PlatformProcessOwner> platformProcess in whitelist.PlatformProcesses)
            {
                if (SteamPlatformShielded(platformProcess.Value))
                {
                    coreProtected.Add(platformProcess.Key);
                }
                else if (!PlatformRuntimePolicy.Enabled(platformProcess.Value.Platform) && !whitelist.Protected.Contains(platformProcess.Key))
                {
                    coreProtected.Remove(platformProcess.Key);
                }
            }
            // 启动链不收核放在平台规则之后 用户移除了平台保护也不能让启动器带着收窄的范围去创建下一个游戏
            coreProtected.UnionWith(launchChainCoreExempt);
            coreProtected.UnionWith(rendererDescendants);
            if (!RunBackgroundPolicy(epoch, delegate
            {
                SyncCoreBackground(coreProtected, foregroundPid);
            }))
            {
                return;
            }
            if (!firstSweepSnapshot)
            {
                return;
            }
            if (EffSuppress)
            {
                string presetExtremeText = ((preset == PerformancePreset.Extreme) ? Lang.T("preset.extreme") : (PresetValue.IsCompetitive(preset) ? Lang.T("preset.competitive") : Lang.T("preset.standard")));
                bool sustainedGovernance = PresetValue.IsCompetitive(preset);
                string message = presetExtremeText + (sustainedGovernance ? Lang.T("t.gamemodesweep.2") : Lang.T("t.gamemodesweep.3")) + (wideScope ? Lang.T("t.gamemodesweep.5") : "");
                Logger.Info(() => Lang.T("log.gamemodesweep.1") + message + Lang.T("log.gamemodesweep.7") + throttledCount + Lang.T("log.gamemodesweep.8") + ((failedCount > 0) ? (" " + failedCount + Lang.T("log.gamemodesweep.9")) : "") + ((protectedCount > 0) ? (" " + protectedCount + Lang.T("log.gamemodesweep.10")) : "") + ((selfProtectedCount > 0) ? (" " + selfProtectedCount + Lang.T("t.gamemodesweep.11")) : "") + core.ResourceJobSummary());
            }
            lock (sync)
            {
                firstSweep = false;
            }
        }
        private bool TryProtectHardwareControlBackground(int pid, long creation, string name)
        {
            if (!HardwareControlCatalog.IsHardwareControlProcess(name)) return false;
            // 未知身份只阻止新的普通限制 恢复只使用本方持有且创建时间一致的记录
            if (creation <= 0 || core.CreationOf(pid) != creation) return true;
            BackgroundReleaseState state = core.ReleaseBackgroundForRenderer(pid, creation, name);
            if (RuntimeBackgroundExempt(state)) ReportUntrack(pid);
            return true;
        }
        private bool TryProtectAmdNoiseSuppression(int pid, long creation, string name, string path)
        {
            if (!PeripheralCatalog.IsAmdNoiseSuppressionProcess(name, path)) return false;
            // 撤销整条普通后台资格 优先级 QoS GPU 计时器与收核仍沿既有原值及恢复预算结清
            // Pending 只表示恢复债尚在 不能把不再接管误报成已经恢复
            BackgroundReleaseState state = core.ReleaseBackgroundForRenderer(pid, creation, name);
            if (state == BackgroundReleaseState.Ready || state == BackgroundReleaseState.Gone) ReportUntrack(pid);
            return true;
        }

        // 服务和计划任务在用户会话里拉起的进程（各类更新器 维护任务）不会是游戏 不用等新生宽限 一出现就治理
        // 应用商店和 Xbox 游戏也由 svchost 激活 按安装目录排除 仍走宽限等游戏识别
        private static readonly HashSet<string> serviceHostParents = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "svchost", "taskhostw", "taskeng", "services", "wmiprvse"
        };

        private static bool ServiceSpawnedBackground(int pid, string imagePath, WhitelistEvaluation whitelist)
        {
            int parent;
            string parentName;
            if (!whitelist.Parents.TryGetValue(pid, out parent) || parent <= 4 || !whitelist.Names.TryGetValue(parent, out parentName)) return false;
            if (!serviceHostParents.Contains(WhitelistRule.NormalizeName(parentName))) return false;
            string image = WhitelistRule.NormalizeImagePath(imagePath);
            return image.Length > 0 && image.IndexOf("\\WindowsApps\\", StringComparison.OrdinalIgnoreCase) < 0
                && image.IndexOf("\\XboxGames\\", StringComparison.OrdinalIgnoreCase) < 0;
        }

        // 名单里的微软后台工作进程 键为进程编号 值为核对过的映像路径
        private Dictionary<int, string> CollectMicrosoftWorkers(ProcessSnapshot all, WhitelistEvaluation whitelist)
        {
            var workers = new Dictionary<int, string>();
            foreach (ProcEntry entry in all.Entries)
            {
                if (entry.Pid <= 4 || entry.Pid == selfPid || !MicrosoftBackgroundCatalog.Known(entry.Name)) continue;
                WhitelistProcessInfo info;
                whitelist.Processes.TryGetValue(entry.Pid, out info);
                string path;
                if (MicrosoftBackgroundCatalog.Matches(entry.Pid, entry.Name, ((info != null) ? info.Path : null) ?? entry.Path, windowsPrefix, out path))
                    workers[entry.Pid] = path;
            }
            return workers;
        }

        // 名单成员直接按重点压制处理 用户自己加的重点压制规则优先
        private static void AddMicrosoftFocusMembers(Dictionary<int, string> focusMembers, Dictionary<int, string> workers, ProcessSnapshot all)
        {
            if (workers.Count == 0) return;
            foreach (ProcEntry entry in all.Entries)
            {
                string path;
                if (!workers.TryGetValue(entry.Pid, out path) || focusMembers.ContainsKey(entry.Pid) || !MicrosoftBackgroundCatalog.Focused(entry.Name)) continue;
                string key = BackgroundFocusItem.Identity(entry.Name, path);
                if (key != null) focusMembers[entry.Pid] = key;
            }
        }

        private HashSet<int> CollectUserFacingFamily(int foregroundPid, WhitelistEvaluation whitelist, int excludeRootPid)
        {
            return CollectUserFacingFamily(foregroundPid, GameSessionDetector.VisibleWindowPids(true), whitelist, excludeRootPid);
        }
        private HashSet<int> CollectUserFacingFamily(int foregroundPid, HashSet<int> visible, WhitelistEvaluation whitelist, int excludeRootPid)
        {
            HashSet<int> hashSet = new HashSet<int>();
            foreach (KeyValuePair<int, WhitelistProcessInfo> process in whitelist.Processes)
            {
                try
                {
                    int key = process.Key;
                    if (excludeRootPid <= 0 || key != excludeRootPid)
                    {
                        WhitelistProcessInfo value = process.Value;
                        if (selfSession >= 0 && value.Session == selfSession && (key == foregroundPid || visible.Contains(key)))
                        {
                            hashSet.Add(key);
                        }
                    }
                }
                catch
                {
                }
            }
            return hashSet.Count == 0 ? hashSet
                : FamilyBoundary.ExpandUserFacingFamily(whitelist.Parents, whitelist.Names, hashSet, whitelist.FamilyDescendants);
        }

    }
}
