using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;

namespace PaviseApp
{
    internal partial class GameMode
    {
#if PAVISE_SELFTEST
        internal static Func<string, IntPtr, long?> BoostActionReadForTest;
        internal static Func<string, IntPtr, long, int> BoostActionWriteForTest;
        internal static Func<string, IntPtr, bool> BoostNativeRestoreForTest;
        internal static Func<IntPtr, long, int> BoostActionIdentityForTest;
        internal static Func<IntPtr, string> BoostActionPathForTest;
#endif
        private static int BoostActionIdentity(IntPtr handle, long creation)
        {
#if PAVISE_SELFTEST
            if (BoostActionIdentityForTest != null) return BoostActionIdentityForTest(handle, creation);
#endif
            return Native.QueryProcessIdentityState(handle, creation);
        }
        private static string BoostActionTarget(IntPtr handle)
        {
#if PAVISE_SELFTEST
            if (BoostActionPathForTest != null)
            {
                string pathForTest = BoostActionPathForTest(handle);
                try { return string.IsNullOrEmpty(pathForTest) || !Path.IsPathRooted(pathForTest) ? null : Path.GetFullPath(pathForTest); }
                catch { return null; }
            }
#endif
            string imagePath = Native.ImagePath(handle);
            try
            {
                return (string.IsNullOrEmpty(imagePath) || !Path.IsPathRooted(imagePath)) ? null : Path.GetFullPath(imagePath);
            }
            catch
            {
                return null;
            }
        }
        private static long QosValue(int control, int state)
        {
            return (long)(((ulong)(uint)control << 32) | (uint)state);
        }
        private static long? ReadBoostAction(string action, IntPtr handle)
        {
#if PAVISE_SELFTEST
            if (BoostActionReadForTest != null) return BoostActionReadForTest(action, handle);
#endif
            switch (action)
            {
            case "GamePriority":
            {
                uint priorityClass = Native.GetPriorityClass(handle);
                if (priorityClass != 0)
                {
                    return priorityClass;
                }
                return null;
            }
            case "GameIoPriority":
            {
                int ioPriority = Native.QueryIoPriority(handle);
                if (ioPriority >= 0)
                {
                    return ioPriority;
                }
                return null;
            }
            case "GameGpuPriority":
            {
                int cls;
                if (Native.D3DKMTGetProcessSchedulingPriorityClass(handle, out cls) != 0)
                {
                    return null;
                }
                return cls;
            }
            case "GameEcoQoS":
            {
                int controlMask;
                int stateMask;
                if (!Native.PowerThrottlingSupported || !Native.TryQueryPowerThrottling(handle, out controlMask, out stateMask))
                {
                    return null;
                }
                return QosValue(controlMask, stateMask);
            }
            default:
                return null;
            }
        }
        private static int WriteBoostAction(string action, IntPtr handle, long value)
        {
#if PAVISE_SELFTEST
            if (BoostActionWriteForTest != null) return BoostActionWriteForTest(action, handle, value);
#endif
            switch (action)
            {
            case "GamePriority":
                if (value == Native.REALTIME_PRIORITY_CLASS && !Native.EnsureBoostPrivilege())
                {
                    Logger.RepeatedInfo("game-realtime-privilege", Logger.Text("当前进程令牌无法启用提高调度优先级权限，已跳过游戏进程实时优先级设置（1314）", "The process token could not enable the scheduling priority privilege; skipped setting the game process to Realtime (1314)"));
                    return 1314;
                }
                if (!Native.SetPriorityClass(handle, (uint)value))
                {
                    return Marshal.GetLastWin32Error();
                }
                return 0;
            case "GameIoPriority":
            {
                if (value == 3 && !Native.EnsureBoostPrivilege())
                {
                    return 1314;
                }
                int status2;
                if (!Native.TrySetIoPriority(handle, (int)value, out status2))
                {
                    return status2;
                }
                return 0;
            }
            case "GameGpuPriority":
                return Native.D3DKMTSetProcessSchedulingPriorityClass(handle, (int)value);
            case "GameEcoQoS":
                if (!Native.RestorePowerThrottling(handle, (int)(value >> 32), (int)value))
                {
                    return Marshal.GetLastWin32Error();
                }
                return 0;
            default:
                return 50;
            }
        }
        private static int WriteHighQoSBoost(IntPtr handle)
        {
#if PAVISE_SELFTEST
            if (BoostActionWriteForTest != null)
                return BoostActionWriteForTest("GameEcoQoS", handle, QosValue(Native.TimerExemptWanted ? 5 : 1, 0));
#endif
            bool timerExemptDropped;
            bool applyHighQoSSucceeded = Native.ApplyHighQoS(handle, Native.TimerExemptWanted, out timerExemptDropped);
            if (timerExemptDropped)
            {
                Logger.Info(() => Lang.T("log.gamemodeboost.59"));
            }
            if (!applyHighQoSSucceeded)
            {
                return Marshal.GetLastWin32Error();
            }
            return 0;
        }
        private static bool BoostActionSkipStatus(int status)
        {
            if (status != 5 && status != 50 && status != 87 && status != 120 && status != 127 && status != 1314 && status != -1073741790 && status != -1073741637 && status != -1073741821)
            {
                return status == -1073741811;
            }
            return true;
        }
        private bool TryOriginalBoostAction(int pid, string action, out long original)
        {
            original = 0L;
            lock (sync)
            {
                Snap value;
                if (!gameBoost.TryGetValue(pid, out value))
                {
                    return false;
                }
                switch (action)
                {
                case "GamePriority":
                    original = value.Pri;
                    return value.Pri != 0 && value.Pri != uint.MaxValue;
                case "GameIoPriority":
                    original = value.Io;
                    return value.Io >= 0;
                case "GameGpuPriority":
                {
                    int value2;
                    if (!gameGpu.TryGetValue(pid, out value2) || value2 < 0)
                    {
                        return false;
                    }
                    original = value2;
                    return true;
                }
                case "GameEcoQoS":
                    original = QosValue(value.QoSControl, value.QoSState);
                    return value.QoSControl >= 0 && value.QoSState >= 0;
                default:
                    return false;
                }
            }
        }
        // 显卡调度由 D3DKMT 独立核验 不用进程 CPU 设置权限推断其结果
        internal static bool BoostActionNeedsProcessSetInformation(string action)
        { return action != "GameGpuPriority"; }

        // 高性能 QoS 是尽力而为 系统或安全软件不支持时恢复原值并在本局跳过 只记日志 不在界面报失败
        private static void NotePriorityFailure(BoostPass pass, string action)
        {
            if (pass.PriorityFailureKey != null || !ActionFailureStore.ReadExecutionSnapshot(action, pass.ActionTarget).Stopped) return;
            switch (action)
            {
            case "GamePriority": pass.PriorityFailureKey = "lib.runtime.priority.cpu"; break;
            case "GameIoPriority": pass.PriorityFailureKey = "lib.runtime.priority.io"; break;
            case "GameGpuPriority": pass.PriorityFailureKey = "lib.runtime.priority.gpu"; break;
            }
        }

        // 测试替换了原生恢复时 GPU 写入也用调用方给的替身
#if PAVISE_SELFTEST
        private static bool BoostNativeReplacedForTest { get { return BoostNativeRestoreForTest != null; } }
#else
        private const bool BoostNativeReplacedForTest = false;
#endif

        private bool ApplyIsolatedBoostAction(IntPtr handle, int pid, BoostPass pass, string action, Func<long, bool> desired, Func<int> write)
        {
            GamePriorityWrite acceptedPriorityWrite = new GamePriorityWrite();
            if (action == "GamePriority")
            {
                Func<int> requestedWrite = write;
                write = () => WriteOwnedGamePriority(handle, pid, pass, requestedWrite, out acceptedPriorityWrite);
            }
            else if (action == "GameGpuPriority" && !BoostNativeReplacedForTest)
            {
                write = () => CrashGuard.ApplyBoostGpu(handle, pid, pass.RendererCreation) ? 0 : -1;
            }
            string actionTarget = pass.ActionTarget;
            bool processWriteDenied = pass.WriteDenied && BoostActionNeedsProcessSetInformation(action);
            if (string.IsNullOrEmpty(actionTarget) || processWriteDenied || stopping || panicReq || pass.IdentityGeneration != boostIdentityGeneration || BoostActionIdentity(handle, pass.RendererCreation) != 0 || !string.Equals(BoostActionTarget(handle), actionTarget, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
            ActionFailureStore.BeginAutomaticCycle(action, actionTarget, AutomaticPhaseKey(action));
            lock (sync)
            {
                boostActionTargets[pid] = actionTarget;
            }
            long original;
            if (!TryOriginalBoostAction(pid, action, out original))
            {
                return false;
            }
            long? boostAction = ReadBoostAction(action, handle);
            if (!boostAction.HasValue)
            {
                return false;
            }
            bool restorePending;
            lock (sync)
            {
                HashSet<string> value;
                restorePending = boostActionRestorePending.TryGetValue(pid, out value) && value.Contains(action);
            }
            if (restorePending)
            {
                if (!RestoreBoostActionTarget(handle, pid, actionTarget, action))
                {
                    return false;
                }
                if (restorePending)
                {
                    ActionFailureStore.CancelApply(action, actionTarget);
                }
                boostAction = ReadBoostAction(action, handle);
                if (!boostAction.HasValue)
                {
                    return false;
                }
            }
            bool stateSatisfied = desired(boostAction.Value)
                && (action != "GameGpuPriority" || !CrashGuard.BoostGpuCheckpointPending(pid, pass.RendererCreation));
            bool wantsRealtime = action == GamePriorityAction && pass.PriorityTarget == Native.REALTIME_PRIORITY_CLASS;
            if (wantsRealtime && RealtimePriorityIsReadOnly(pass))
            {
                pass.VerifiedCpuPriority = (uint)boostAction.Value;
                return stateSatisfied;
            }
            if (ActionFailureStore.IsBlocked(action, actionTarget))
            {
                if (wantsRealtime)
                {
                    if (stateSatisfied) pass.VerifiedCpuPriority = (uint)boostAction.Value;
                    else lock (sync)
                    {
                        if (activeDetection != null && PriorityFailureMatchesLocked(realtimePriorityOwner, pass.ProfileId))
                            pass.CpuPriorityError = realtimePriorityOwner.CpuPriorityError;
                    }
                }
                if (!stateSatisfied) NotePriorityFailure(pass, action);
                return false;
            }
            if (stateSatisfied)
            {
                if (action == GamePriorityAction) pass.VerifiedCpuPriority = (uint)boostAction.Value;
                return true;
            }
            string reason;
            if (!ActionFailureStore.TryBeginApply(action, actionTarget, out reason))
            {
                return false;
            }
            bool writeAttempted = false;
            try
            {
                boostAction = ReadBoostAction(action, handle);
                if (!boostAction.HasValue || pass.WriteDenied && BoostActionNeedsProcessSetInformation(action) || stopping || panicReq || pass.IdentityGeneration != boostIdentityGeneration || BoostActionIdentity(handle, pass.RendererCreation) != 0)
                {
                    ActionFailureStore.CancelApply(action, actionTarget);
                    return false;
                }
                int applyIsolatedBoostActionValue = 0;
                if (!desired(boostAction.Value) || action == "GameGpuPriority" && CrashGuard.BoostGpuCheckpointPending(pid, pass.RendererCreation))
                {
                    if ((action == "GameIoPriority" || action == GameEcoAction)
                        && !CrashGuard.BeginBoostResource(pid, pass.RendererCreation, action, boostAction.Value))
                    {
                        ActionFailureStore.CancelApply(action, actionTarget);
                        return false;
                    }
                    writeAttempted = true;
                    SetBoostActionRecovery(pid, action, true);
                    applyIsolatedBoostActionValue = write();
                    if (action == GamePriorityAction) pass.CpuPriorityError = applyIsolatedBoostActionValue;
                }
                switch (BoostActionIdentity(handle, pass.RendererCreation))
                {
                case 1:
                    SetBoostActionRecovery(pid, action, false);
                    ActionFailureStore.CancelApply(action, actionTarget);
                    return false;
                default:
                    if (!writeAttempted)
                    {
                        ActionFailureStore.CancelApply(action, actionTarget);
                    }
                    else
                    {
                        ActionFailureStore.Trip(action, actionTarget, "Game action completion identity unreadable; recovery pending");
                        NotePriorityFailure(pass, action);
                    }
                    return false;
                case 0:
                {
                    if (stopping || panicReq || pass.IdentityGeneration != boostIdentityGeneration)
                    {
                        if (!writeAttempted || RestoreBoostAction(handle, pid, pass.RendererCreation, action))
                        {
                            ActionFailureStore.CancelApply(action, actionTarget);
                        }
                        else
                        {
                            ActionFailureStore.Trip(action, actionTarget, "Cancelled game action recovery remains incomplete");
                            NotePriorityFailure(pass, action);
                        }
                        return false;
                    }
                    long? boostAction2 = ReadBoostAction(action, handle);
                    if (applyIsolatedBoostActionValue == 0 && boostAction2.HasValue && desired(boostAction2.Value))
                    {
                        if (ActionFailureStore.CompleteApply(action, actionTarget))
                        {
                            if (action == GamePriorityAction) pass.VerifiedCpuPriority = (uint)boostAction2.Value;
                            SetBoostActionRecovery(pid, action, false);
                            return true;
                        }
                        if (RestoreBoostAction(handle, pid, pass.RendererCreation, action))
                        {
                            ActionFailureStore.CancelApply(action, actionTarget);
                        }
                        return false;
                    }
                    bool priorityReadbackUnconfirmed = action == "GamePriority"
                        && (applyIsolatedBoostActionValue == 0 || applyIsolatedBoostActionValue == 1237);
                    bool realtimeReadBackAsHigh = priorityReadbackUnconfirmed && wantsRealtime && (acceptedPriorityWrite.RealtimeReadBackAsHigh
                        || (acceptedPriorityWrite.PreviousClass != 0 && boostAction2 == Native.HIGH_PRIORITY_CLASS));
                    bool restoreBoostActionSucceeded;
                    if (realtimeReadBackAsHigh)
                    {
                        // 已观察到目标值被替换，之后又出现的实时可能属于游戏。仅结清这次写入的记录。
                        restoreBoostActionSucceeded = acceptedPriorityWrite.PreviousClass == 0 || CrashGuard.ReleaseBoostPriorityWithoutRestore(pid, pass.RendererCreation,
                            acceptedPriorityWrite.PreviousClass, pass.PriorityTarget, includeOwned: true);
                        SetBoostActionRecovery(pid, action, !restoreBoostActionSucceeded);
                    }
                    else restoreBoostActionSucceeded = RestoreBoostAction(handle, pid, pass.RendererCreation, action);
                    if (priorityReadbackUnconfirmed && restoreBoostActionSucceeded)
                    {
                        if (realtimeReadBackAsHigh)
                        {
                            lock (sync)
                            {
                                if (pass.SessionSerial == gameSessionStarts)
                                    realtimeReadOnlyProcesses[pid] = pass.RendererCreation;
                            }
                            pass.VerifiedCpuPriority = (uint)ReadBoostAction(action, handle).GetValueOrDefault();
                            Logger.Info(() => Logger.Format("游戏进程 CPU 优先级：请求实时，读回高，本局停止重复申请 PID={0}",
                                "Game CPU priority: requested Realtime, read back High; no further requests this session PID={0}", pid));
                        }
                        else
                            Logger.RepeatedInfo("game-priority-readback-" + pid, Logger.Format(
                                "游戏进程 CPU 优先级暂未核验 PID={0} 目标类别={1} 读回类别={2}",
                                "Game process CPU priority unverified PID={0} targetClass={1} observedClass={2}",
                                pid, pass.PriorityTarget, boostAction2.HasValue ? boostAction2.Value.ToString() : Logger.Text("未读到", "unavailable")));
                        ActionFailureStore.CancelApply(action, actionTarget, retryOnNextAudit: true);
                        NotePriorityFailure(pass, action);
                        return false;
                    }
                    if (BoostActionSkipStatus(applyIsolatedBoostActionValue) || (action == "GamePriority" && applyIsolatedBoostActionValue == 1237))
                    {
                        if (restoreBoostActionSucceeded)
                        {
                            ActionFailureStore.CancelApply(action, actionTarget);
                        }
                        else
                        {
                            ActionFailureStore.Trip(action, actionTarget, "Skipped game action still requires verified recovery");
                            NotePriorityFailure(pass, action);
                        }
                        return false;
                    }
                    reason = "Game action apply/readback failed; native status " + applyIsolatedBoostActionValue + (restoreBoostActionSucceeded ? "; original restored" : Logger.Text("；等待恢复", "; recovery pending"));
                    ActionFailureStore.Trip(action, actionTarget, reason);
                    NotePriorityFailure(pass, action);
                    Logger.Error(action + " | " + actionTarget + " | " + reason);
                    return false;
                }
                }
            }
            catch (NotSupportedException)
            {
                if (!writeAttempted || RestoreBoostAction(handle, pid, pass.RendererCreation, action))
                {
                    ActionFailureStore.CancelApply(action, actionTarget);
                }
                else
                {
                    ActionFailureStore.Trip(action, actionTarget, "Unsupported game action recovery remains incomplete");
                    NotePriorityFailure(pass, action);
                }
                return false;
            }
            catch (OperationCanceledException)
            {
                if (!writeAttempted || RestoreBoostAction(handle, pid, pass.RendererCreation, action))
                {
                    ActionFailureStore.CancelApply(action, actionTarget);
                }
                else
                {
                    ActionFailureStore.Trip(action, actionTarget, "Cancelled game action recovery remains incomplete");
                    NotePriorityFailure(pass, action);
                }
                return false;
            }
            catch (Exception ex3)
            {
                if (!writeAttempted)
                {
                    ActionFailureStore.CancelApply(action, actionTarget);
                    return false;
                }
                RestoreBoostAction(handle, pid, pass.RendererCreation, action);
                ActionFailureStore.Trip(action, actionTarget, ex3.GetType().Name + ": " + ex3.Message);
                NotePriorityFailure(pass, action);
                return false;
            }
        }
        private void ForgetBoostActionTarget(int pid)
        {
            lock (sync)
            {
                boostActionTargets.Remove(pid);
                boostActionRestorePending.Remove(pid);
                boostResourceSelections.Remove(pid);
            }
        }
        private static string ResourcePriorityKey(string action)
        {
            switch (action)
            {
            case "GamePriority":
                return "GmBoostCpuV1";
            case "GameIoPriority":
                return "GmBoostIoV1";
            case "GameGpuPriority":
                return "GmBoostGpuV1";
            default:
                throw new ArgumentException("Unknown resource priority", "action");
            }
        }
        private bool ApplySelectedBoostAction(IntPtr handle, int pid, BoostPass pass, string action, bool enabled, Func<long, bool> desired, Func<int> write)
        {
            string key = ResourcePriorityKey(action);
            HashSet<string> value;
            if (!enabled)
            {
                bool hasOwnedAction;
                lock (sync)
                {
                    HashSet<string> value2;
                    hasOwnedAction = (boostResourceSelections.TryGetValue(pid, out value) && value.Contains(action)) || (boostActionRestorePending.TryGetValue(pid, out value2) && value2.Contains(action));
                }
                bool actionRestored = !hasOwnedAction || RestoreBoostAction(handle, pid, pass.RendererCreation, action);
                if (actionRestored)
                {
                    lock (sync)
                    {
                        if (boostResourceSelections.TryGetValue(pid, out value))
                        {
                            value.Remove(action);
                        }
                    }
                    if (!string.IsNullOrEmpty(pass.ActionTarget))
                    {
                        ActionFailureStore.CancelApply(action, pass.ActionTarget);
                    }
                }
                RecordAutomation(key, (!actionRestored) ? "restore-failed" : (hasOwnedAction ? "restored" : "unchanged"));
                return actionRestored;
            }
            bool applyIsolatedBoostActionSucceeded = ApplyIsolatedBoostAction(handle, pid, pass, action, desired, write);
            if (applyIsolatedBoostActionSucceeded)
            {
                lock (sync)
                {
                    if (!boostResourceSelections.TryGetValue(pid, out value))
                    {
                        value = (boostResourceSelections[pid] = new HashSet<string>(StringComparer.Ordinal));
                    }
                    value.Add(action);
                }
            }
            RecordAutomation(key, applyIsolatedBoostActionSucceeded ? "applied" : (pass.WriteDenied && BoostActionNeedsProcessSetInformation(action) ? "unsupported" : "unverified"));
            return applyIsolatedBoostActionSucceeded;
        }

    }
}
