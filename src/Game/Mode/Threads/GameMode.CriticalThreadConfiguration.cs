using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading;

namespace PaviseApp
{
    internal partial class GameMode
    {
        private void RevokeCriticalThreadIntent([CallerMemberName] string reason = null)
        {
            Interlocked.Increment(ref criticalIntentEpoch);
            CriticalThreadTargetLease criticalThreadTargetLease = criticalOriginalTarget;
            if (criticalThreadTargetLease != null)
            {
                if (!criticalThreadTargetLease.Revoked)
                {
                    LogCriticalThreadState("revoked", reason);
                }
                criticalThreadTargetLease.Revoke();
            }
            CriticalThreadUiState criticalThreadUiState = criticalThreadUi;
            if (criticalThreadUiState.Applied || criticalThreadUiState.Pending || criticalThreadUiState.RenderPlacementMask != 0)
            {
                criticalThreadUi = new CriticalThreadUiState(criticalThreadUiState.ProfileId, "recovery-pending", PerformancePolicy.Text("已停止新增绑定，正在核验原设置恢复", "Further bindings stopped; verifying restoration"), criticalThreadUiState.Enabled, false, true, criticalThreadUiState.Workers, criticalThreadUiState.SnapshotTicks, criticalThreadUiState.WorkerMask, criticalThreadUiState.CandidateMasks, criticalThreadUiState.CandidateLabels, criticalThreadUiState.SessionActive, criticalThreadUiState.RequestedWorkerAvoid, criticalThreadUiState.Coverage, criticalThreadUiState.SessionToken, criticalThreadUiState.GameSerial, criticalThreadUiState.IntentEpoch, criticalThreadUiState.TargetPid, criticalThreadUiState.TargetBirth, criticalThreadUiState.RuleSignature);
                if (criticalThreadUiState.RenderPlacementMask != 0) NotifyCorePlacementChanged();
            }
        }
        private CriticalThreadTargetLease CreateCriticalThreadTarget(BoostPass pass, IntPtr process, CriticalThreadRule expectedRule, string expectedProfile, string expectedRawRule, ulong currentProcessMask, long expectedEpoch, long expectedSerial)
        {
            if (!Monitor.IsEntered(criticalProcessGate) || pass == null || process == IntPtr.Zero || expectedRule == null || !expectedRule.PinsRenderThread
                || currentProcessMask == 0 || GetProcessId(process) != (uint)pass.RendererPid
                || CpuTopology.MultiGroup || !CpuTopology.TopologySourcesAgree || CpuTopology.AllMaskReconciled)
            {
                return null;
            }
            long criticalIntentEpochSnapshot = Interlocked.Read(ref criticalIntentEpoch);
            if (criticalIntentEpochSnapshot != expectedEpoch || Interlocked.Read(ref gameSessionStarts) != expectedSerial)
            {
                return null;
            }
            long currentCreation;
            if (!VerifyRendererIdentity(process, pass.RendererPid, pass, out currentCreation) || currentCreation != pass.RendererCreation)
            {
                return null;
            }
            string imagePath = Native.ImagePath(process);
            ulong mask;
            if (string.IsNullOrEmpty(imagePath) || !GamePerformanceTargetPolicy.AllowsGameTarget(imagePath)
                || !Native.TryQueryAffinity(process, out mask) || mask != currentProcessMask)
            {
                return null;
            }
            lock (sync)
            {
                GameDetection gameDetection = activeDetection;
                GameProfile gameProfile = CriticalPreferenceProfileLocked(expectedProfile);
                bool admits = expectedRule.Encode() == EffectiveGameSchedulingRaw(gameProfile);
                if (!enabled || stopping || panicReq || !active || smartSwitchedOut || ProfileStoreSaveFailed || gameDetection == null || gameDetection.Profile == null || gameProfile == null || gameDetection.Profile.Id != gameProfile.Id || !gameDetection.RendererCandidateSelected || gameDetection.RendererSafetyOnly || gameDetection.RequiresGpuConfirm || gameDetection.RendererPid != pass.RendererPid || gameDetection.RendererCreation != currentCreation || !string.Equals(gameDetection.RendererPath, imagePath, StringComparison.OrdinalIgnoreCase) || EffectiveGameSchedulingRaw(gameProfile) != expectedRawRule || !admits || Interlocked.Read(ref criticalIntentEpoch) != expectedEpoch || gameSessionStarts != expectedSerial)
                {
                    return null;
                }
                CriticalThreadAllowedRange criticalThreadAllowedRange = CriticalThreadAllowedRange.For(gameProfile);
                if (criticalThreadAllowedRange.Error != null)
                {
                    return null;
                }
                ulong allowedThreadMask = currentProcessMask & criticalThreadAllowedRange.Mask;
                ulong reservedCores = AutoCores.WholeCores(AutoCores.LiveAllocated() & ~CoreIsolationClient.ActiveMask, CpuTopology.PhysicalCoreMasks());
                string validationError = expectedRule.Validate(allMask, CpuTopology.PhysicalCoreMasks(), allowedThreadMask, reservedCores, true);
                if (validationError != null)
                {
                    return null;
                }
                criticalMintInFlight = new CriticalThreadMint(pass.RendererPid, currentCreation, imagePath, allowedThreadMask & ~reservedCores, criticalIntentEpochSnapshot, gameSessionStarts, expectedRawRule);
                try
                {
                    return criticalOriginalTarget = CriticalThreadTargetLease.Issue(this, criticalMintInFlight);
                }
                finally
                {
                    criticalMintInFlight = null;
                }
            }
        }
        private bool CriticalRolesWanted(int pid, long birth)
        {
            if (pid > 0 && birth > 0 && Volatile.Read(ref criticalRolesPid) == pid)
            {
                return Interlocked.Read(ref criticalRolesBirth) == birth;
            }
            return false;
        }
        private void WantCriticalRoles(CriticalRuntimeSource source)
        {
            criticalRolesTouched = true;
            int pid = source.Pid;
            long birth = source.Birth;
            Interlocked.Exchange(ref criticalRolesBirth, birth);
            Volatile.Write(ref criticalRolesPid, pid);
            Func<bool> admitted = delegate
            {
                GameDetection gameDetection = Volatile.Read(ref activeDetection);
                return enabled && active && !stopping && !panicReq && !ProfileStoreSaveFailed
                    && source.Epoch == Interlocked.Read(ref criticalIntentEpoch) && source.Serial == Interlocked.Read(ref gameSessionStarts)
                    && CriticalRolesWanted(pid, birth) && gameDetection != null && gameDetection.RendererCandidateSelected && !gameDetection.RendererSafetyOnly && !gameDetection.RequiresGpuConfirm && gameDetection.RendererPid == pid && gameDetection.RendererCreation == birth && RendererForegroundPid() == pid;
            };
            FrameCoordination.EnsureObserver(pid, birth, source.Name, admitted);
        }
        private void SettleCriticalRoles()
        {
            if (criticalRolesTouched)
            {
                criticalRolesTouched = false;
            }
            else if (Volatile.Read(ref criticalRolesPid) != 0)
            {
                Volatile.Write(ref criticalRolesPid, 0);
                Interlocked.Exchange(ref criticalRolesBirth, 0L);
                FrameCoordination.ReleaseObserver();
            }
        }
        private void ResetCriticalRoles()
        {
            criticalRolesTouched = false;
            SettleCriticalRoles();
        }
        private static bool ReadCriticalProcessMask(int pid, long birth, out ulong mask)
        {
            mask = 0uL;
            IntPtr intPtr = Native.OpenProcess(4096, false, pid);
            if (intPtr == IntPtr.Zero)
            {
                return false;
            }
            try
            {
                return Native.QueryProcessIdentityState(intPtr, birth) == 0 && Native.TryQueryAffinity(intPtr, out mask) && mask != 0;
            }
            finally
            {
                Native.CloseHandle(intPtr);
            }
        }
        private bool DrainHistoricalCriticalThreads(int timeoutMs)
        {
            if (Monitor.IsEntered(sync) || Monitor.IsEntered(criticalProcessGate))
            {
                return false;
            }
            return criticalHistoricalIdle.WaitOne(Math.Max(0, timeoutMs));
        }
        internal CriticalThreadUiState CriticalThreadView(string profileId)
        {
            CriticalThreadUiState criticalThreadUiState = criticalThreadUi;
            if (criticalThreadUiState.Pending && (criticalThreadResidue || criticalHistoricalDebt))
            {
                return criticalThreadUiState;
            }
            GameProfile profile;
            lock (sync)
            {
                if (!criticalThreadUiState.Pending && CriticalThreadSnapshotCurrent(criticalThreadUiState, profileId))
                {
                    return criticalThreadUiState;
                }
                GameProfile gameProfile = FindProfileLocked(profileId);
                profile = ((gameProfile == null) ? null : gameProfile.Clone());
            }
            CriticalThreadRule criticalThreadRule = PolicyResolver.GameSchedulingRule(profile);
            if (criticalThreadRule == null || criticalThreadRule.IsOff)
            {
                return new CriticalThreadUiState(profileId, "off", PerformancePolicy.Text("未启用线程硬绑定", "Thread hard affinity is off"), false, false, false, 0, 0L, 0uL, null, null, false, false, CriticalThreadCoverageState.None, null, 0L, 0L, 0, 0L);
            }
            string nextSessionDetail = ThreadLayoutDescriptions.StrategyName(criticalThreadRule) + " · " + ThreadLayoutDescriptions.StrategyHint(criticalThreadRule);
            return new CriticalThreadUiState(profileId, "waiting-game", nextSessionDetail, true, false, false, 0, 0L, 0uL, null, null, false, criticalThreadRule.WorkerAvoidance, CriticalThreadCoverageState.None, null, 0L, 0L, 0, 0L);
        }
        internal void GetAffinityFailures(string profileId, out string coreFailure, out string renderFailure)
        {
            coreFailure = null;
            renderFailure = null;
            GameDetection detection = Volatile.Read(ref activeDetection);
            GameProfile profile = detection == null ? null : detection.Profile;
            if (!Volatile.Read(ref active) || !enabled || stopping || panicReq || Volatile.Read(ref gameGoneSinceTicks) != 0
                || profile == null || profile.Id != profileId || !detection.RendererCandidateSelected) return;
            long serial = Interlocked.Read(ref gameSessionStarts);
            AutoCoreStatus coreStatus = AutoCores.Status;
            if (coreStatus.ProfileId == profileId && coreStatus.GameSerial == serial && !coreStatus.ObservationOnly
                && !coreStatus.AffinityVerified && !coreStatus.Unrestricted
                && coreStatus.TargetPid == detection.RendererPid && coreStatus.TargetBirth == detection.RendererCreation)
            {
                switch (coreStatus.Blocked)
                {
                case "schedule.auto.accessdenied":
                case "schedule.auto.processrights": coreFailure = "lib.runtime.priority.access"; break;
                case "schedule.auto.placement": coreFailure = "lib.runtime.core.unverified"; break;
                case "schedule.auto.affinitywrite": coreFailure = "lib.runtime.core.rejected"; break;
                default: coreFailure = coreStatus.Blocked; break;
                }
            }
            string missing;
            CriticalRuntimeSource source = CaptureCriticalThreadSource(out missing);
            if (source == null || source.Profile != profileId || !source.Rule.PinsRenderThread) return;
            if (criticalThreadResidue && ReferenceEquals(source, failedCriticalRestoreOwner))
            {
                renderFailure = "lib.runtime.affinity.recovery";
                return;
            }
            CriticalThreadUiState render = criticalThreadUi;
            if (render != null && render.SessionActive && render.ProfileId == source.Profile && render.GameSerial == source.Serial
                && render.TargetPid == source.Pid && render.TargetBirth == source.Birth && render.IntentEpoch == source.Epoch
                && render.RuleSignature == source.RuleText && render.LibraryFailureKey != null)
            {
                renderFailure = render.LibraryFailureKey;
                return;
            }
            ThreadLayoutCaptureRequest request = Volatile.Read(ref threadLayoutCapture);
            if (request != null && ReferenceEquals(source, Volatile.Read(ref criticalSource)) && request.Identity == ThreadLayoutIdentity(source))
                renderFailure = request.LibraryStatusKey;
        }
        // 未改动资源草案时不制造逐游戏覆盖 有改动时与策略共用同一份持久快照
        internal string SaveRenderSchedulingConfiguration(string profileId, string expected, string expectedResourceOverride,
            bool expectedResourceEnabled, CriticalThreadRule rule, bool? resourceEnabled)
        {
            if (rule == null || rule.IsOff || rule.IsComparison)
            {
                if (resourceEnabled.HasValue)
                    return PerformancePolicy.Text("请先选择正式调度方案", "Choose a scheduling strategy first");
                string expectedEnabled;
                lock (sync)
                {
                    GameProfile current = FindProfileLocked(profileId);
                    if (current == null) return PerformancePolicy.Text("游戏规则已变化，请重新打开", "The game rule changed; reopen the editor");
                    current.Overrides.TryGetValue(PolicyCatalog.KeyGameScheduling, out expectedEnabled);
                }
                return SaveCriticalThreadEnabled(profileId, expected, expectedEnabled, false);
            }
            // 旧格式只读兼容 保存时统一编码并保留策略与清核选择
            if (rule.Automatic && !rule.ManualTarget)
                rule = rule.IsUnified ? CriticalThreadRule.UnifiedStrategy(rule.Strategy, rule.ClearCore) : CriticalThreadRule.Auto(true, rule.Layout);
            if (rule.IsUnified && rule.ManualTarget) rule = CriticalThreadRule.ParseForRuntime(rule.Encode());
            lock (sync)
            {
                if (stopping || ProfileStoreSaveFailed)
                {
                    return PerformancePolicy.Text("游戏库暂时无法保存", "The game library cannot be saved right now");
                }
                GameProfile gameProfile = FindProfileLocked(profileId);
                if (gameProfile == null || CriticalThreadRule.Raw(gameProfile) != expected)
                {
                    return PerformancePolicy.Text("游戏规则已变化，请重新打开", "The game rule changed; reopen the editor");
                }
                string resourceError = ResourcePriorityDraftError(gameProfile, expectedResourceOverride, expectedResourceEnabled, resourceEnabled);
                if (resourceError != null) return resourceError;
                if (rule.ClearCore)
                {
                    CriticalThreadAllowedRange clearRange = CriticalThreadAllowedRange.For(gameProfile);
                    string clearError = clearRange.Error ?? rule.ClearCoreCapacityError(allMask, CpuTopology.PhysicalCoreMasks(), clearRange.Mask,
                        AutoCores.LiveAllocated() & ~CoreIsolationClient.ActiveMask,
                        IntPtr.Size == 8 && !CpuTopology.MultiGroup && CpuTopology.TopologySourcesAgree && !CpuTopology.AllMaskReconciled);
                    if (clearError != null) return clearError;
                }
                if (rule != null && !rule.IsOff && (!rule.IsUnified || rule.ManualTarget))
                {
                    CriticalThreadAllowedRange criticalThreadAllowedRange = CriticalThreadAllowedRange.For(gameProfile);
                    if (criticalThreadAllowedRange.Error != null)
                    {
                        return criticalThreadAllowedRange.Error;
                    }
                    string validationError = rule.Validate(allMask, CpuTopology.PhysicalCoreMasks(), criticalThreadAllowedRange.Mask, AutoCores.LiveAllocated() & ~CoreIsolationClient.ActiveMask, IntPtr.Size == 8 && !CpuTopology.MultiGroup && CpuTopology.TopologySourcesAgree && !CpuTopology.AllMaskReconciled);
                    if (validationError != null)
                    {
                        return validationError;
                    }
                }
                GameProfile gameProfile2 = gameProfile.Clone();
                gameProfile2.Overrides[CriticalThreadRule.Key] = rule.Encode();
                if (resourceEnabled.HasValue) gameProfile2.Overrides[PolicyCatalog.KeyBoost] = resourceEnabled.Value ? "1" : "0";
                // 只解除无可用模式的旧开启值 同次保存的模式仍保持关闭
                if (RenderModeSaveWouldEnable(gameProfile, gameProfile2))
                    gameProfile2.Overrides[PolicyCatalog.KeyGameScheduling] = "0";
                string beforeEnabled, afterEnabled;
                gameProfile.Overrides.TryGetValue(PolicyCatalog.KeyGameScheduling, out beforeEnabled);
                gameProfile2.Overrides.TryGetValue(PolicyCatalog.KeyGameScheduling, out afterEnabled);
                string beforeResource, afterResource;
                gameProfile.Overrides.TryGetValue(PolicyCatalog.KeyBoost, out beforeResource);
                gameProfile2.Overrides.TryGetValue(PolicyCatalog.KeyBoost, out afterResource);
                if (CriticalThreadRule.Raw(gameProfile2) == CriticalThreadRule.Raw(gameProfile) && beforeEnabled == afterEnabled && beforeResource == afterResource) return null;
                List<GameProfile> list = new List<GameProfile>(profiles);
                list[list.IndexOf(gameProfile)] = gameProfile2;
                if (!SaveProfileSnapshotLocked(list))
                {
                    return PerformancePolicy.Text("保存失败，原方案和资源设置保留", "Save failed; the original strategy and resource settings were retained");
                }
                profiles[profiles.IndexOf(gameProfile)] = gameProfile2;
                if (activeDetection != null && activeDetection.Profile != null && activeDetection.Profile.Id == profileId)
                {
                    activeDetection.Profile = gameProfile2.Clone();
                }
                if (stickyDetection != null && stickyDetection.Profile != null && stickyDetection.Profile.Id == profileId)
                {
                    stickyDetection.Profile = gameProfile2.Clone();
                }
            }
            RaiseLibraryChanged();
            return null;
        }

        private static bool RenderModeSaveWouldEnable(GameProfile current, GameProfile draft)
        {
            if (PolicyResolver.For(draft).ValueOf(PolicyCatalog.KeyGameScheduling) != "1") return false;
            CriticalThreadRule previous = PolicyResolver.StoredSchedulingRule(current);
            CriticalThreadRule replacement = PolicyResolver.StoredSchedulingRule(draft);
            return (previous == null || !previous.PinsRenderThread) && replacement != null && replacement.PinsRenderThread;
        }

        private static string ResourcePriorityDraftError(GameProfile current, string expectedOverride, bool expectedEnabled, bool? desired)
        {
            if (!desired.HasValue) return null;
            string currentOverride;
            current.Overrides.TryGetValue(PolicyCatalog.KeyBoost, out currentOverride);
            return currentOverride != expectedOverride || PolicyResolver.For(current).BoostGame != expectedEnabled
                ? PerformancePolicy.Text("资源优先级已变化，请重新打开", "Resource priority changed; reopen the editor") : null;
        }

        // 外层开关只改逐游戏启用值 已选策略和清核原样保留 显式开启没有策略的旧关闭规则时才建立默认策略
        internal string SaveCriticalThreadEnabled(string profileId, string expectedRule, string expectedEnabledOverride, bool enabledValue)
        {
            bool deferred;
            return SaveCriticalThreadEnabled(profileId, expectedRule, expectedEnabledOverride, enabledValue, out deferred);
        }

        internal string SaveCriticalThreadEnabled(string profileId, string expectedRule, string expectedEnabledOverride, bool enabledValue, out bool deferredUntilNextSession)
        {
            deferredUntilNextSession = false;
            bool affectsSession = false;
            bool changed = false;
            // 开启需按运行期的门禁顺序读取旧采集阶段 关闭只撤销资格 不等进程门禁 以免被在途核验挡住
            if (enabledValue && !Monitor.TryEnter(criticalProcessGate, 1000))
                return PerformancePolicy.Text("线程计划仍在核验，请稍后重试", "The thread plan is still being checked; retry shortly");
            try
            {
                lock (sync)
                {
                    if (stopping || ProfileStoreSaveFailed)
                        return PerformancePolicy.Text("游戏库暂时无法保存", "The game library cannot be saved right now");
                    GameProfile current = FindProfileLocked(profileId);
                    string currentEnabled;
                    if (current == null || CriticalThreadRule.Raw(current) != expectedRule)
                        return PerformancePolicy.Text("游戏规则已变化，请重新打开", "The game rule changed; reopen the editor");
                    current.Overrides.TryGetValue(PolicyCatalog.KeyGameScheduling, out currentEnabled);
                    if (currentEnabled != expectedEnabledOverride)
                        return PerformancePolicy.Text("游戏开关已变化，请重新打开", "The game's scheduling switch changed; reopen the editor");
                    CriticalThreadRule stored = CriticalThreadRule.Parse(expectedRule);
                    if (enabledValue && stored != null && stored.IsComparison)
                        return PerformancePolicy.Text("优先级对照已移除，请先选择一种正式策略", "Priority comparison was removed; choose a scheduling strategy first");
                    GameProfile next = current.Clone();
                    if (enabledValue)
                    {
                        CriticalThreadRule runtime = CriticalThreadRule.ParseForRuntime(expectedRule);
                        if (runtime == null || runtime.IsOff)
                            next.Overrides[CriticalThreadRule.Key] = CriticalThreadRule.UnifiedDefault().Encode();
                    }
                    string desired = enabledValue ? "1" : "0";
                    next.Overrides[PolicyCatalog.KeyGameScheduling] = desired;
                    changed = currentEnabled != desired || CriticalThreadRule.Raw(next) != expectedRule;
                    if (changed)
                    {
                        List<GameProfile> snapshot = new List<GameProfile>(profiles);
                        snapshot[snapshot.IndexOf(current)] = next;
                        if (!SaveProfileSnapshotLocked(snapshot))
                            return PerformancePolicy.Text("保存失败，原开关和策略保留", "Save failed; the original switch and strategy were retained");
                        profiles[profiles.IndexOf(current)] = next;
                        if (activeDetection != null && activeDetection.Profile != null && activeDetection.Profile.Id == profileId)
                            activeDetection.Profile = next.Clone();
                        if (stickyDetection != null && stickyDetection.Profile != null && stickyDetection.Profile.Id == profileId)
                            stickyDetection.Profile = next.Clone();
                    }
                    if (!enabledValue)
                    {
                        CriticalRuntimeSource source = Volatile.Read(ref criticalSource);
                        affectsSession = source != null && source.Profile == profileId
                            || activeDetection != null && activeDetection.Profile != null && activeDetection.Profile.Id == profileId;
                        DisableSessionCriticalPreferenceLocked(profileId);
                        if (affectsSession) RevokeCriticalThreadIntent("SaveCriticalThreadEnabled");
                    }
                    else if (active && criticalSessionPreference != null && criticalPreferenceSerial == gameSessionStarts
                        && string.Equals(criticalSessionPreference.Id, profileId, StringComparison.OrdinalIgnoreCase))
                    {
                        if (CriticalThreadRule.Raw(criticalSessionPreference) != CriticalThreadRule.Raw(next)
                            || PolicyResolver.For(criticalSessionPreference).ValueOf(PolicyCatalog.KeyGameScheduling) != "1")
                        {
                            CriticalThreadRule desiredRuntime = CriticalThreadRule.ParseForRuntime(CriticalThreadRule.Raw(next));
                            string identity = activeDetection == null ? null : gameSessionStarts + "|" + profileId + "|"
                                + activeDetection.RendererPid + "|" + activeDetection.RendererCreation + "|" + desiredRuntime.Encode();
                            // 关闭后的采集请求不可重新授权 同一身份已经有采集阶段时 保留次数和取消状态 明确等待下局
                            deferredUntilNextSession = identity != null && threadLayoutCapturePhases.ContainsKey(identity);
                            if (deferredUntilNextSession)
                            {
                                DisableSessionCriticalPreferenceLocked(profileId);
                                Logger.Info(Logger.Format("游戏调度 开关已开启；游戏={0}；本局原识别阶段已关闭，保留采集预算，下局应用已保存策略", "Game scheduling switch turned on; game={0}; this match's original identification phase closed, capture budget kept, the saved policy applies next match", profileId));
                            }
                            else
                            {
                                GameProfile sessionNext = criticalSessionPreference.Clone();
                                sessionNext.Overrides[CriticalThreadRule.Key] = CriticalThreadRule.Raw(next);
                                sessionNext.Overrides[PolicyCatalog.KeyGameScheduling] = "1";
                                criticalSessionPreference = sessionNext;
                                // 只替换调度字段 沿用本局其余冻结偏好 不重建阶段或补充首次接管次数
                                if (sessionPolicy != null && sessionPolicy.ProfileId == profileId)
                                    sessionPolicy = PolicyResolver.For(sessionNext);
                            }
                            affectsSession = true;
                            RevokeCriticalThreadIntent("SaveCriticalThreadEnabled");
                        }
                    }
                }
            }
            finally { if (enabledValue) Monitor.Exit(criticalProcessGate); }
            if (affectsSession) RequestPolicyApply("SaveCriticalThreadEnabled");
            if (changed) RaiseLibraryChanged();
            return null;
        }
        private bool CriticalThreadSnapshotCurrent(CriticalThreadUiState view, string profileId)
        {
            if (!Monitor.IsEntered(sync) || view.ProfileId != profileId || !view.SessionActive || view.SessionToken == Guid.Empty || view.TargetPid <= 0 || view.TargetBirth <= 0 || view.GameSerial != gameSessionStarts || view.IntentEpoch != Interlocked.Read(ref criticalIntentEpoch) || !active || stopping || !enabled || activeDetection == null || activeDetection.Profile == null || activeDetection.Profile.Id != profileId || activeDetection.RendererPid != view.TargetPid || activeDetection.RendererCreation != view.TargetBirth)
            {
                return false;
            }
            GameProfile gameProfile = CriticalPreferenceProfileLocked(profileId);
            if (gameProfile != null)
            {
                return EffectiveGameSchedulingRaw(gameProfile) == view.RuleSignature;
            }
            return false;
        }
        private CriticalRuntimeSource CaptureCriticalThreadSource(out string missing)
        {
            lock (sync)
            {
                GameDetection gameDetection = activeDetection;
                missing = ((!enabled || stopping || panicReq) ? "game mode stopped" : ((!active) ? "session inactive" : (ProfileStoreSaveFailed ? "profile store unavailable" : ((gameDetection == null || gameDetection.Profile == null) ? "no game detection" : ((!gameDetection.RendererCandidateSelected) ? "renderer candidate not selected" : (gameDetection.RendererSafetyOnly ? "renderer is safety-only" : (gameDetection.RequiresGpuConfirm ? "renderer awaits GPU confirmation" : ((gameDetection.RendererPid <= 0 || gameDetection.RendererCreation <= 0 || string.IsNullOrEmpty(gameDetection.RendererPath)) ? "renderer identity incomplete" : null))))))));
                if (missing != null)
                {
                    return null;
                }
                GameProfile gameProfile = CriticalPreferenceProfileLocked(gameDetection.Profile.Id);
                if (gameProfile == null) { missing = "game removed"; return null; }
                string rawRule = EffectiveGameSchedulingRaw(gameProfile);
                CriticalRuntimeSource criticalRuntimeSource = criticalSource;
                if (criticalRuntimeSource != null && criticalRuntimeSource.RuleText == rawRule && criticalRuntimeSource.Profile == gameProfile.Id && criticalRuntimeSource.Pid == gameDetection.RendererPid && criticalRuntimeSource.Birth == gameDetection.RendererCreation && criticalRuntimeSource.Serial == gameSessionStarts && criticalRuntimeSource.Epoch == Interlocked.Read(ref criticalIntentEpoch) && string.Equals(criticalRuntimeSource.Path, gameDetection.RendererPath, StringComparison.OrdinalIgnoreCase))
                {
                    return criticalRuntimeSource;
                }
                if (CriticalThreadRule.Parse(rawRule) == null)
                {
                    missing = "rule unreadable";
                    return null;
                }
                return new CriticalRuntimeSource(gameDetection, rawRule, gameSessionStarts, Interlocked.Read(ref criticalIntentEpoch));
            }
        }

    }
}
