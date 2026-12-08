using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

namespace PaviseApp
{
    internal partial class GameMode
    {
        private BoostPass priorityFailureOwner, threadBoostFailureOwner;
        private BoostPass realtimePriorityOwner;
        private readonly Dictionary<int, long> realtimeReadOnlyProcesses = new Dictionary<int, long>();
        private string priorityFailureKey;
        private int focusRendererPid;
        private long focusRendererCreation;

        private bool PrepareFocusedBackground(ProcEntry process)
        {
            Snap snapshot;
            lock (sync)
            {
                if (activeDetection != null && activeDetection.RendererCandidateSelected
                    && activeDetection.RendererPid == process.Pid && activeDetection.RendererCreation == process.Creation)
                {
                    focusRendererPid = process.Pid;
                    focusRendererCreation = process.Creation;
                }
                if (!gameBoost.TryGetValue(process.Pid, out snapshot) || snapshot.Creation != process.Creation
                    || snapshot.ResourcesYielded) return true;
            }
            if (!RunBoostRecovery(process.Pid, snapshot.Creation, "focus-resources",
                () => RestoreBoostProcess(process.Pid, snapshot, true))) return false;
            lock (sync)
            {
                Snap current;
                if (!gameBoost.TryGetValue(process.Pid, out current) || current.Creation != snapshot.Creation) return false;
                current.ResourcesYielded = true;
                gameBoost[process.Pid] = current;
                boostResourceSelections.Remove(process.Pid);
                boostStateVerified.Remove(process.Pid);
                gameBoostNextAudit.Remove(process.Pid);
            }
            return true;
        }

        private void SyncFocusResourceOwnership(BoostPass pass)
        {
            int pid = pass.RendererPid;
            long creation = pass.RendererCreation;
            if (pid <= 0 || creation <= 0) return;
            string path;
            bool transferring, yielded;
            lock (sync)
            {
                Snap snapshot;
                transferring = focusRendererPid == pid && focusRendererCreation == creation;
                yielded = gameBoost.TryGetValue(pid, out snapshot) && snapshot.Creation == creation && snapshot.ResourcesYielded;
                path = activeDetection != null && activeDetection.RendererPid == pid && activeDetection.RendererCreation == creation
                    ? activeDetection.RendererPath : null;
            }
            bool focused = core.FocusedBackgroundOwnsResources(pid, creation, pass.RendererName, path);
            if (!transferring && !yielded && !focused) return;
            pass.FocusOwnsResources = focused || core.BackgroundResourcesPending(pid, creation)
                || transferring && core.FocusTargetSelected(pid, pass.RendererName, path);
            if (pass.FocusOwnsResources)
            {
                pass.CpuBoost = pass.IoBoost = pass.GpuBoost = pass.QosBoost = false;
                return;
            }
            lock (sync)
            {
                Snap snapshot;
                if (gameBoost.TryGetValue(pid, out snapshot) && snapshot.Creation == creation && snapshot.ResourcesYielded)
                {
                    snapshot.ResourcesYielded = false;
                    gameBoost[pid] = snapshot;
                    gameBoostNextAudit.Remove(pid);
                }
                if (focusRendererPid == pid && focusRendererCreation == creation)
                {
                    focusRendererPid = 0;
                    focusRendererCreation = 0;
                    gameBoostNextAudit.Remove(pid);
                    boostStateVerified.Remove(pid);
                }
            }
        }

        private void PublishPriorityFailure(BoostPass pass)
        {
            lock (sync)
            {
                priorityFailureKey = pass.PriorityFailureKey;
                priorityFailureOwner = priorityFailureKey == null ? null : pass;
            }
        }

        private bool RealtimePriorityIsReadOnly(BoostPass pass)
        {
            lock (sync)
            {
                long birth;
                return pass.SessionSerial == gameSessionStarts
                    && realtimeReadOnlyProcesses.TryGetValue(pass.RendererPid, out birth) && birth == pass.RendererCreation;
            }
        }

        internal string GetRealtimePriorityStatusKey(string profileId)
        {
            lock (sync)
            {
                if (!active || !enabled || stopping || panicReq || gameGoneSinceTicks != 0 || activeDetection == null
                    || !activeDetection.RendererCandidateSelected || activeDetection.RendererSafetyOnly || activeDetection.RequiresGpuConfirm
                    || activeDetection.Profile == null || !string.Equals(activeDetection.Profile.Id, profileId, StringComparison.OrdinalIgnoreCase)
                    || coreSessionPolicy == null || criticalPreferenceSerial != gameSessionStarts
                    || !string.Equals(coreSessionPolicy.ProfileId, profileId, StringComparison.OrdinalIgnoreCase)
                    || !coreSessionPolicy.BoostGame || coreSessionPolicy.GameCpuPriorityClass != Native.REALTIME_PRIORITY_CLASS) return null;

                if (!PriorityFailureMatchesLocked(realtimePriorityOwner, profileId)) return "lib.runtime.realtime.pending";
                if (!realtimePriorityOwner.CpuBoost) return null;
                if (realtimePriorityOwner.VerifiedCpuPriority == Native.REALTIME_PRIORITY_CLASS) return "lib.runtime.realtime.verified";
                if (realtimePriorityOwner.VerifiedCpuPriority == Native.HIGH_PRIORITY_CLASS) return "lib.runtime.realtime.high";
                if (realtimePriorityOwner.WriteDenied || realtimePriorityOwner.CpuPriorityError == 5) return "lib.runtime.realtime.denied";
                if (realtimePriorityOwner.CpuPriorityError == 1314) return "lib.runtime.realtime.privilege";
                if (realtimePriorityOwner.VerifiedCpuPriority != 0) return "lib.runtime.realtime.notApplied";
                return "lib.runtime.realtime.pending";
            }
        }

        internal void GetPriorityFailureKeys(string profileId, out string performanceKey, out string threadKey)
        {
            lock (sync)
            {
                performanceKey = null;
                threadKey = null;
                if (!enabled || !active || stopping || panicReq || gameGoneSinceTicks != 0 || activeDetection == null
                    || activeDetection.Profile == null || !activeDetection.RendererCandidateSelected
                    || !string.Equals(profileId, activeDetection.Profile.Id, StringComparison.OrdinalIgnoreCase)) return;
                if (PriorityFailureMatchesLocked(priorityFailureOwner, profileId))
                    performanceKey = priorityFailureKey;
                if (PriorityFailureMatchesLocked(threadBoostFailureOwner, profileId))
                {
                    int pid = threadBoostFailureOwner.RendererPid;
                    long birth = threadBoostFailureOwner.RendererCreation;
                    if (!LaneFallbackFor(pid, birth) || RenderLane.StateFor(pid, birth) != LaneState.Unavailable)
                        threadKey = FrameCoordination.FinalFailureKey(pid, birth);
                    threadKey = threadKey ?? "lib.runtime.thread.stopped";
                }
            }
        }

        private bool PriorityFailureMatchesLocked(BoostPass owner, string profileId)
        {
            return owner != null && owner.SessionSerial == gameSessionStarts
                && string.Equals(owner.ProfileId, profileId, StringComparison.OrdinalIgnoreCase)
                && owner.RendererPid == activeDetection.RendererPid && owner.RendererCreation > 0
                && owner.RendererCreation == activeDetection.RendererCreation;
        }

        private void Boost(ProcessSnapshot all)
        {
            BoostPass boostPass = PrepareBoostPass();
            // 游戏线程提优要先确认没有未结清的硬绑定恢复 读取自带限频 开关关着时不读
            if (boostPass.ClassicThreadBoost) RefreshThreadBoostRecoveryAdmission();
            SyncFrameCoordination(boostPass);
            lock (sync)
            {
                threadBoostFailureOwner = boostPass.ThreadBoostStopped ? boostPass : null;
                if (!boostPass.CpuBoost) priorityFailureOwner = null;
                if (boostPass.PriorityTarget == Native.REALTIME_PRIORITY_CLASS && (!boostPass.CpuBoost || !all.ByPid.ContainsKey(boostPass.RendererPid)))
                    realtimePriorityOwner = boostPass;
            }
            if (boostPass.Exclusive)
            {
                boostPass.DesiredMask = coreGameMask;
            }
            DropStaleBoosts(boostPass);
            RunIndependentCorePlacement(boostPass);
            if (all.ByPid.Count == all.Entries.Length)
            {
                ProcEntry renderer;
                if (all.ByPid.TryGetValue(boostPass.RendererPid, out renderer))
                    BoostEntry(renderer, boostPass, null);
                PruneDeadBoosts(all.ByPid.Keys);
                return;
            }
            // 异常快照包含重复 PID 时 仍保留条目的原顺序
            HashSet<int> hashSet = new HashSet<int>();
            ProcEntry[] entries = all.Entries;
            foreach (ProcEntry procEntry in entries)
                BoostEntry(procEntry, boostPass, hashSet);
            PruneDeadBoosts(hashSet);
        }
        private void BoostEntry(ProcEntry procEntry, BoostPass boostPass, HashSet<int> live)
        {
            bool realtimeAudit = false;
            try
            {
                int pid = procEntry.Pid;
                if (live != null) live.Add(pid);
                bool known;
                bool needTweak;
                bool needPlacement;
                if (boostPass.RendererPid <= 0 || pid != boostPass.RendererPid)
                {
                    return;
                }
                // 两次完整核对之间每 3 秒只读一次优先级类 被游戏或反作弊改回才提前做完整核对
                if (!ComputeAuditDue(pid, boostPass, out known, out needTweak, out needPlacement) && !PriorityDrifted(pid, boostPass))
                {
                    return;
                }
                boostPass.PriorityFailureKey = null;
                realtimeAudit = boostPass.CpuBoost && boostPass.PriorityTarget == Native.REALTIME_PRIORITY_CLASS;
                boostPass.VerifiedCpuPriority = 0;
                boostPass.CpuPriorityError = 0;
                IntPtr intPtr = OpenBoostHandle(procEntry, boostPass);
                if (intPtr == IntPtr.Zero)
                {
                    return;
                }
                try
                {
                    long currentCreation;
                    if (VerifyRendererIdentity(intPtr, pid, boostPass, out currentCreation) && RefreshBoostPriority(boostPass))
                    {
                        HandlePidReuse(pid, currentCreation, ref known, ref needPlacement);
                        bool newlyTracked;
                        bool gpuOk;
                        bool stateOk;
                        bool firstVerified;
                        if (CaptureAndTrack(intPtr, pid, currentCreation, boostPass, known, out newlyTracked, out gpuOk) && ApplyBoostStateStage(intPtr, pid, boostPass, needTweak, out stateOk, out firstVerified))
                        {
                            bool isolationVerified = boostPass.Exclusive && coreEngaged && coreAffinityVerified;
                            string placementText = (isolationVerified ? (Lang.T("t.gamemodeboost.18") + CpuTopology.CountSetBits(boostPass.DesiredMask) + Lang.T("t.gamemodeboost.16")) : Lang.T("t.gamemodeboost.17"));
                            bool ecoCleared = SyncGameQos(intPtr, pid, boostPass);
                            if (boostPass.CpuBoost && boostPass.WriteDenied)
                                boostPass.PriorityFailureKey = "lib.runtime.priority.access";
                            PublishPriorityFailure(boostPass);
                            EngageLaneAndReport(intPtr, pid, currentCreation, boostPass, stateOk, firstVerified, gpuOk, ecoCleared, placementText, isolationVerified);
                            ApplyGameTweaks(intPtr, pid, boostPass, needTweak);
                        }
                    }
                }
                finally
                {
                    Native.CloseHandle(intPtr);
                }
            }
            catch (Exception error)
            {
                // 单个动作失败不打断本轮 重复异常由日志限频
                Logger.RepeatedInfo("game-boost-pass", Logger.Format("游戏提优本轮未完成： {0} {1}", "Game boost pass did not complete: {0} {1}", error.GetType().Name, error.Message));
            }
            finally
            {
                if (realtimeAudit) lock (sync) realtimePriorityOwner = boostPass;
            }
        }
        // 只读不写 句柄只要查询权限 进程身份对不上 读不到或游戏已是目标档位都不触发
        private bool PriorityDrifted(int pid, BoostPass pass)
        {
            if (!pass.CpuBoost || pass.WriteDenied || pass.RendererCreation <= 0) return false;
            long now = DateTime.UtcNow.Ticks;
            lock (sync)
            {
                if (!boostStateVerified.Contains(pid) || !priorityWatch.TryBegin(pid, pass.RendererCreation, now)) return false;
            }
            IntPtr handle = Native.OpenProcess(0x1000, false, pid);
            if (handle == IntPtr.Zero) return false;
            uint observed;
            long creation;
            try
            {
                observed = Native.GetPriorityClass(handle);
                if (!Native.TryGetProcessCreation(handle, out creation)) return false;
            }
            finally { Native.CloseHandle(handle); }
            if (!PriorityWatch.NeedsAudit(pass.PriorityTarget, observed, creation, pass.RendererCreation)) return false;
            lock (sync)
            {
                priorityWatch.RecordCorrection(now);
                gameBoostNextAudit.Remove(pid);
            }
            Logger.RepeatedInfo("game-priority-drift", Logger.Format("游戏提优 {0} 进程编号 {1} 优先级被改为 0x{2:X}，提前重新核对", "Game boost {0} pid {1}: priority changed to 0x{2:X}; re-auditing early", pass.RendererName, pid, observed));
            return true;
        }

        private readonly PriorityWatch priorityWatch = new PriorityWatch();

        private BoostPass PrepareBoostPass()
        {
            BoostPass boostPass = new BoostPass();
            PolicySnapshot policySnapshot = sessionPolicy;
            PrepareResourcePriorities(boostPass, policySnapshot);
            boostPass.NvMaxPerf = ((policySnapshot != null) ? policySnapshot.NvMaxPerf : nvMaxPerf);
            boostPass.NvShader = ((policySnapshot != null) ? policySnapshot.NvShaderCacheMax : nvShaderCacheMax);
            boostPass.NvRebar = ((policySnapshot != null) ? policySnapshot.NvRebar : nvRebarOn);
            boostPass.NvRebarLarge = policySnapshot != null && policySnapshot.NvRebarLarge;
            boostPass.NvLowLatency = policySnapshot != null && policySnapshot.NvLowLatency;
            boostPass.NvDlss = ((policySnapshot != null) ? policySnapshot.NvDlssMode : nvDlssMode);
            NvGamePlan nvGamePlan = RefreshAutomaticNvPlan(boostPass.NvMaxPerf, boostPass.NvShader, boostPass.NvMaxPerf && Native.OnAcPower(), boostPass.NvRebar, boostPass.NvLowLatency, boostPass.NvRebarLarge);
            boostPass.NvMaxPerf = nvGamePlan.MaxPerf;
            boostPass.RendererPid = -1;
            boostPass.RendererCreation = 0L;
            boostPass.RendererName = null;
            lock (sync)
            {
                if (activeDetection != null && activeDetection.RendererCandidateSelected)
                {
                    boostPass.SessionSerial = gameSessionStarts;
                    boostPass.ProfileId = activeDetection.Profile == null ? null : activeDetection.Profile.Id;
                    boostPass.RendererPid = activeDetection.RendererPid;
                    boostPass.RendererCreation = activeDetection.RendererCreation;
                    boostPass.RendererName = activeDetection.RendererName;
                }
            }
            // 名单只保留历史观测 本次进程能力由当前句柄核验 各动作仍使用原有有限失败预算
            boostPass.WriteDenied = false;
            SyncFocusResourceOwnership(boostPass);
            RenderLane.SyncAutomaticPhase(Interlocked.Read(ref gameSessionStarts), boostPass.RendererPid, boostPass.RendererCreation, "lane:" + boostPass.ClassicThreadBoost);
            StepAutoCores(boostPass);
            AutoCorePlan autoCorePlan = corePlan;
            AutoCoreGovernor autoCoreGovernor = coreGovernor;
            boostPass.Exclusive = !coreObservationOnly && !CorePending && autoCoreGovernor != null && autoCoreGovernor.Exclusive && autoCorePlan != null && autoCorePlan.Available;
            boostPass.DesiredMask = (boostPass.Exclusive ? coreGameMask : allMask);
            ResolvePriorityTarget(boostPass);
            return boostPass;
        }
        internal static uint BoostPriorityTarget(PolicySnapshot policy = null)
        {
            return policy == null ? Native.HIGH_PRIORITY_CLASS : policy.GameCpuPriorityClass;
        }
        // 只往上调 游戏自己已是 Realtime 时保留原类别 不往下改
        internal static bool BoostPrioritySatisfied(uint target, long current)
        {
            return current == target || current == Native.REALTIME_PRIORITY_CLASS;
        }
        private void ResolvePriorityTarget(BoostPass pass)
        {
            if (pass.RendererPid != boostIdentityPid || pass.RendererCreation != boostIdentityCreation)
            {
                ResetBoostIdentity();
            }
            boostIdentityPid = pass.RendererPid;
            boostIdentityCreation = pass.RendererCreation;
            pass.IdentityGeneration = boostIdentityGeneration;
            if (boostIdentityNeedsAudit && pass.RendererPid > 0)
            {
                lock (sync)
                {
                    boostStateVerified.Remove(pass.RendererPid);
                    gameBoostNextAudit.Remove(pass.RendererPid);
                    boostIdentityNeedsAudit = false;
                }
            }
            RefreshBoostPriority(pass);
        }
        private void ResetBoostIdentity()
        {
            boostIdentityPid = 0;
            boostIdentityCreation = 0L;
            boostIdentityGeneration++;
            boostIdentityNeedsAudit = true;
            boostLaneReleased = false;
        }
        private bool RefreshBoostPriority(BoostPass pass)
        {
            if (pass.IdentityGeneration != boostIdentityGeneration || pass.RendererPid <= 0 || pass.RendererCreation <= 0 || pass.RendererPid != boostIdentityPid || pass.RendererCreation != boostIdentityCreation)
            {
                return false;
            }
            // 备用提优只随游戏线程提优 呈现线程识别额度用尽后才启用 掌机档不启用 开关关着时只保留恢复入口
            pass.LaneAllowed = pass.ClassicThreadBoost && LaneEligible && !pass.WriteDenied && LaneFallbackFor(pass.RendererPid, pass.RendererCreation)
                && ThreadBoostRecoveryAllowed(pass.RendererPid, pass.RendererCreation);
            if (!pass.LaneAllowed)
            {
                if (!boostLaneReleased)
                {
                    boostLaneReleased = RenderLane.Release();
                }
            }
            else
            {
                boostLaneReleased = false;
            }
            return true;
        }
        private void DropStaleBoosts(BoostPass pass)
        {
            bool boostsRemoved = false;
            lock (sync)
            {
                foreach (KeyValuePair<int, Snap> item in gameBoost)
                {
                    if (item.Key != pass.RendererPid || item.Value.Creation != pass.RendererCreation || !string.Equals(item.Value.Name, pass.RendererName, StringComparison.OrdinalIgnoreCase))
                    {
                        boostsRemoved = true;
                        break;
                    }
                }
            }
            if (boostsRemoved)
            {
                UnboostGames(pass.RendererPid, pass.RendererCreation, pass.RendererName);
            }
        }
        private IntPtr OpenBoostHandle(ProcEntry process, BoostPass pass)
        {
            int pid = process.Pid;
            IntPtr intPtr = Native.OpenProcess(12800, false, pid);
            if (intPtr == IntPtr.Zero)
            {
                int openError = Marshal.GetLastWin32Error();
                pass.CpuPriorityError = openError;
                bool wasAdded;
                lock (sync)
                {
                    wasAdded = boostDenied.Add(pid);
                }
                if (wasAdded)
                {
                    Logger.Info(() => Logger.Format("{0}{1} 进程编号 {2}{3}；阶段=OpenProcess requested=0x3200 win32={4}", "{0}{1} pid {2}{3}; phase=OpenProcess requested=0x3200 win32={4}", Lang.T("log.gamemodeboost.3"), pass.RendererName, pid, Lang.T("log.gamemodeboost.4"), openError));
                }
                if (openError == 5) ProtectedGameRoster.Remember(pass.RendererName);
            }
            return intPtr;
        }
        private bool ApplyBoostStateStage(IntPtr h, int pid, BoostPass pass, bool needTweak, out bool stateOk, out bool firstVerified)
        {
            firstVerified = false;
            if (pass.WriteDenied)
            {
                stateOk = false;
                lock (sync)
                {
                    boostStateVerified.Remove(pid);
                    gameBoostNextAudit[pid] = DateTime.UtcNow.AddSeconds(20 + Math.Abs(pid % 11)).Ticks;
                }
                return true;
            }
            bool applySelectedBoostActionSucceeded = ApplySelectedBoostAction(h, pid, pass, "GamePriority", pass.CpuBoost, (long value) => BoostPrioritySatisfied(pass.PriorityTarget, value), () => WriteBoostAction("GamePriority", h, pass.PriorityTarget));
            bool applySelectedBoostActionSucceeded2 = ApplySelectedBoostAction(h, pid, pass, "GameIoPriority", pass.IoBoost, (long value) => value == 3, () => WriteBoostAction("GameIoPriority", h, 3L));
            stateOk = applySelectedBoostActionSucceeded && applySelectedBoostActionSucceeded2;
            lock (sync)
            {
                if (stateOk)
                {
                    firstVerified = boostStateVerified.Add(pid);
                    boostStateWarned.Remove(pid);
                }
                else
                {
                    boostStateVerified.Remove(pid);
                }
                boostStateFail.Remove(pid);
                gameBoostNextAudit[pid] = DateTime.UtcNow.AddSeconds(20 + Math.Abs(pid % 11)).Ticks;
            }
            return true;
        }
        private bool UnboostGames()
        {
            return UnboostGames(0, 0L, null);
        }
        private static bool IsKeptBoost(KeyValuePair<int, Snap> boosted, int keepPid, long keepCreation, string keepName)
        {
            if (keepPid > 0 && boosted.Key == keepPid && boosted.Value.Creation == keepCreation)
            {
                return string.Equals(boosted.Value.Name, keepName, StringComparison.OrdinalIgnoreCase);
            }
            return false;
        }
        private bool UnboostGames(int keepPid, long keepCreation, string keepName)
        {
            bool releaseExceptSucceeded = RenderLane.ReleaseExcept(keepPid, keepCreation);
            releaseExceptSucceeded &= FrameCoordination.ReleaseExcept(keepPid, keepCreation);
            bool refinementSettled = (keepPid == coreWatchPid && keepCreation == coreWatchCreation) || StopCoreRefinement();
            bool isolationSettled = keepPid > 0 || StopCoreIsolation();
            bool placementOwned = coreEngaged && !corePinPending;
            bool restoreHardPinsExceptSucceeded = RestoreHardPinsExcept(placementOwned ? keepPid : 0, placementOwned ? keepCreation : 0);
            corePinPending = !restoreHardPinsExceptSucceeded;
            isolationSettled = isolationSettled && refinementSettled && releaseExceptSucceeded && restoreHardPinsExceptSucceeded;
            List<KeyValuePair<int, Snap>> list;
            lock (sync)
            {
                if (gameBoost.Count == 0 && gameGpu.Count == 0)
                {
                    return isolationSettled;
                }
                list = new List<KeyValuePair<int, Snap>>();
                foreach (KeyValuePair<int, Snap> item in gameBoost)
                {
                    if (!IsKeptBoost(item, keepPid, keepCreation, keepName))
                    {
                        list.Add(item);
                    }
                }
                Dictionary<int, int> dictionary = new Dictionary<int, int>();
                foreach (KeyValuePair<int, int> item2 in gameGpu)
                {
                    if (keepPid <= 0 || item2.Key != keepPid)
                    {
                        dictionary[item2.Key] = item2.Value;
                    }
                }
                if (list.Count == 0 && dictionary.Count == 0)
                {
                    return isolationSettled;
                }
                if (keepPid <= 0)
                {
                    boostFail.Clear();
                    boostDenied.Clear();
                    boostStateWarned.Clear();
                    boostStateVerified.Clear();
                    gameBoostNextAudit.Clear();
                    ForgetNvTweaksLocked();
                    boostHandleStripped.Clear();
                    boostEcoGaveUp.Clear();
                    placementFail.Clear();
                    placementGaveUp.Clear();
                    boostStateFail.Clear();
                }
                else
                {
                    foreach (KeyValuePair<int, Snap> item3 in list)
                    {
                        boostFail.Remove(item3.Key);
                        boostDenied.Remove(item3.Key);
                        boostStateWarned.Remove(item3.Key);
                        boostStateVerified.Remove(item3.Key);
                        gameBoostNextAudit.Remove(item3.Key);
                        ForgetNvTweakLocked(item3.Key);
                        boostHandleStripped.Remove(item3.Key);
                        boostEcoGaveUp.Remove(item3.Key);
                        placementFail.Remove(item3.Key);
                        placementGaveUp.Remove(item3.Key);
                        boostStateFail.Remove(item3.Key);
                    }
                }
            }
            foreach (KeyValuePair<int, Snap> item4 in list)
            {
                RestoreHardPin(item4.Key);
            }
            foreach (KeyValuePair<int, Snap> item5 in list)
            {
                int key = item5.Key;
                bool runBoostRecoverySucceeded = RunBoostRecovery(key, item5.Value.Creation, "snapshot", () => RestoreBoostProcess(key, item5.Value));
                if (runBoostRecoverySucceeded)
                {
                    lock (coreIsolationGate)
                    if ((criticalBorrowsCoreIsolation && criticalCoreIsolationPid == key && criticalCoreIsolationBirth == item5.Value.Creation)
                        || (!criticalOwnsCoreIsolation && coreIsolation != null && !coreIsolation.Drop(key, item5.Value.Creation)))
                    {
                        isolationSettled = false;
                    }
                    ForgetHardPin(key);
                    CrashGuard.ReleaseBoostProcess(key, item5.Value.Creation);
                    lock (sync)
                    {
                        gameBoost.Remove(key);
                        gameGpu.Remove(key);
                        gamePlacement.Remove(key);
                        gameBoostNextAudit.Remove(key);
                        ForgetBoostActionTarget(key);
                    }
                }
            }
            lock (sync)
            {
                return isolationSettled && gameBoost.Count == 0;
            }
        }
        private static BoostTarget ProbeBoostTarget(int pid, long creation)
        {
            IntPtr intPtr = Native.OpenProcess(4096, false, pid);
            if (intPtr == IntPtr.Zero)
            {
                if (Marshal.GetLastWin32Error() != 87)
                {
                    return BoostTarget.Unopenable;
                }
                return BoostTarget.Gone;
            }
            try
            {
                long creation2;
                if (!Native.TryGetProcessCreation(intPtr, out creation2))
                {
                    return BoostTarget.Unopenable;
                }
                if (creation > 0 && creation2 != creation)
                {
                    return BoostTarget.Gone;
                }
                return (!Native.StillActive(intPtr)) ? BoostTarget.Gone : BoostTarget.Alive;
            }
            finally
            {
                Native.CloseHandle(intPtr);
            }
        }
        internal int DropVanishedBoosts()
        {
            List<KeyValuePair<int, Snap>> list = new List<KeyValuePair<int, Snap>>();
            lock (sync)
            {
                foreach (KeyValuePair<int, Snap> item in gameBoost)
                {
                    list.Add(item);
                }
            }
            if (list.Count == 0)
            {
                return 0;
            }
            int processedCount = 0;
            int processedCount2 = 0;
            foreach (KeyValuePair<int, Snap> item2 in list)
            {
                BoostTarget boostTarget = ProbeBoostTarget(item2.Key, item2.Value.Creation);
                if (boostTarget == BoostTarget.Alive)
                {
                    lock (sync)
                    {
                        boostVanishTries.Remove(item2.Key);
                    }
                    continue;
                }
                bool unopenable = boostTarget == BoostTarget.Unopenable;
                if (unopenable)
                {
                    int value;
                    lock (sync)
                    {
                        boostVanishTries.TryGetValue(item2.Key, out value);
                        value++;
                        boostVanishTries[item2.Key] = value;
                    }
                    if (value < 20)
                    {
                        continue;
                    }
                    processedCount2++;
                }
                if (RestoreHardPin(item2.Key))
                {
                    if (!unopenable)
                    {
                        CrashGuard.ReleaseBoostProcess(item2.Key, item2.Value.Creation);
                    }
                    lock (sync)
                    {
                        boostVanishTries.Remove(item2.Key);
                        gameBoost.Remove(item2.Key);
                        gameGpu.Remove(item2.Key);
                        gamePlacement.Remove(item2.Key);
                        boostFail.Remove(item2.Key);
                        boostStateWarned.Remove(item2.Key);
                        boostStateVerified.Remove(item2.Key);
                        boostHandleStripped.Remove(item2.Key);
                        boostEcoGaveUp.Remove(item2.Key);
                        placementGaveUp.Remove(item2.Key);
                        placementFail.Remove(item2.Key);
                        boostStateFail.Remove(item2.Key);
                        gameBoostNextAudit.Remove(item2.Key);
                        boostDenied.Remove(item2.Key);
                        ForgetNvTweakLocked(item2.Key);
                        ForgetBoostActionTarget(item2.Key);
                    }
                    processedCount++;
                }
            }
            if (processedCount2 > 0)
            {
                Logger.Warn(Lang.T("log.gamemodeboost.58") + processedCount);
            }
            else if (processedCount > 0)
            {
                Logger.Info(() => Lang.T("log.gamemodeboost.57") + processedCount);
            }
            return processedCount;
        }
        private void PruneDeadBoosts(ICollection<int> live)
        {
            lock (sync)
            {
                boostDenied.RemoveWhere((int x) => !live.Contains(x));
                boostStateWarned.RemoveWhere((int x) => !live.Contains(x));
                boostStateVerified.RemoveWhere((int x) => !live.Contains(x));
                boostHandleStripped.RemoveWhere((int x) => !live.Contains(x));
                boostEcoGaveUp.RemoveWhere((int x) => !live.Contains(x));
                placementGaveUp.RemoveWhere((int x) => !live.Contains(x));
                tweakApplied.RemoveWhere((int x) => !live.Contains(x));
                List<int> list = null;
                foreach (int key in gameBoost.Keys)
                {
                    if (!live.Contains(key))
                    {
                        if (list == null)
                        {
                            list = new List<int>();
                        }
                        list.Add(key);
                    }
                }
                if (list == null)
                {
                    return;
                }
                foreach (int item in list)
                {
                    // 复用或不完整的进程快照不能证明目标已退出
                    if (ProbeBoostTarget(item, gameBoost[item].Creation) != BoostTarget.Gone) continue;
                    if (RestoreHardPin(item))
                    {
                        CrashGuard.ReleaseBoostProcess(item, gameBoost[item].Creation);
                        gameBoost.Remove(item);
                        gameGpu.Remove(item);
                        gamePlacement.Remove(item);
                        boostFail.Remove(item);
                        boostStateWarned.Remove(item);
                        boostStateVerified.Remove(item);
                        gameBoostNextAudit.Remove(item);
                        placementFail.Remove(item);
                        boostStateFail.Remove(item);
                        ForgetBoostActionTarget(item);
                    }
                }
            }
        }
        internal static string QoSDump(IntPtr process)
        {
            int controlMask;
            int stateMask;
            if (!Native.TryQueryPowerThrottling(process, out controlMask, out stateMask))
            {
                return Lang.T("t.gamemodeboost.37");
            }
            return "(control=0x" + controlMask.ToString("X") + " state=0x" + stateMask.ToString("X") + ")";
        }
        private static bool CpuTicks(int pid, out long ticks, out long creation)
        {
            ticks = 0L;
            creation = 0L;
            IntPtr intPtr = Native.OpenProcess(4096, false, pid);
            if (intPtr == IntPtr.Zero)
            {
                return false;
            }
            try
            {
                long exit;
                long kernel;
                long user;
                if (!GetProcessTimes(intPtr, out creation, out exit, out kernel, out user))
                {
                    return false;
                }
                ticks = kernel + user;
                return true;
            }
            finally
            {
                Native.CloseHandle(intPtr);
            }
        }
        private static long CurrentProcessCpuTicks()
        {
            try
            {
                using (Process process = Process.GetCurrentProcess())
                {
                    return process.TotalProcessorTime.Ticks;
                }
            }
            catch
            {
                return 0L;
            }
        }
        internal static double AverageCpuPercent(long cpuTicks, TimeSpan duration)
        {
            if (cpuTicks <= 0 || duration.Ticks <= 0)
            {
                return 0.0;
            }
            int processorCountLimit = Math.Max(1, Environment.ProcessorCount);
            double cpuPercent = (double)cpuTicks * 100.0 / ((double)duration.Ticks * (double)processorCountLimit);
            return Math.Max(0.0, Math.Min(100.0, cpuPercent));
        }

    }
    // 游戏优先级的轻量回读节奏 每 3 秒最多读一次 一分钟内被改回 3 次以上就不再提前核对
    // 说明游戏或反作弊在主动设优先级 再抢只会来回拉锯 退回原来 20 到 30 秒一次的完整核对
    internal sealed class PriorityWatch
    {
        internal const int IntervalMs = 3000;
        internal const int MaxCorrectionsPerMinute = 3;
        private int pid;
        private long creation, nextTicks, windowStart;
        private int corrections;

        internal bool TryBegin(int targetPid, long targetCreation, long now)
        {
            if (targetPid != pid || targetCreation != creation)
            {
                pid = targetPid; creation = targetCreation;
                nextTicks = 0; windowStart = now; corrections = 0;
            }
            if (now < nextTicks) return false;
            nextTicks = now + IntervalMs * TimeSpan.TicksPerMillisecond;
            if (now - windowStart >= TimeSpan.TicksPerMinute) { windowStart = now; corrections = 0; }
            return corrections < MaxCorrectionsPerMinute;
        }

        internal void RecordCorrection(long now)
        {
            if (now - windowStart >= TimeSpan.TicksPerMinute) { windowStart = now; corrections = 0; }
            corrections++;
        }

        internal static bool NeedsAudit(uint target, uint observed, long observedCreation, long expectedCreation)
        {
            return observed != 0 && observedCreation == expectedCreation && !GameMode.BoostPrioritySatisfied(target, observed);
        }
    }
}
