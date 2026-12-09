using System;
using System.Collections.Generic;

namespace PaviseApp
{
    internal static partial class PerformanceTuning
    {
        private sealed class EnvironmentChangeResult
        {
            public bool Succeeded = true;
            public bool Changed;
            public bool Stopped;
            public bool RecoveryFailed;

            public string ResolveState(string id, bool on)
            {
                if (!Succeeded)
                {
                    if (!on || RecoveryFailed) return "restore-failed";
                    return Stopped ? "stopped" : "failed";
                }
                if (Changed) return on ? "configured" : "restored";
                return VerifiedEnvironmentState(id, on);
            }
        }

        internal static bool ApplyEnvironment(string id, bool on)
        {
            if (EnvironmentWorkClosing) return false;

            var result = new EnvironmentChangeResult();
            if (on)
            {
                string[] targets = null;
                var discovery = new PerformanceActionStore.Receipt { Id = "environment-discovery:" + id, Target = "system" };
                if (!RestoreWithBudget(discovery, 3, delegate
                {
                    targets = PerformanceActionBackend.EnvironmentTargets(id);
                    return true;
                }))
                {
                    SetState(id, "stopped");
                    return false;
                }
                if (targets.Length == 0)
                {
                    SetState(id, "unsupported");
                    return false;
                }
                if (id == "EnvCpuMitigationsV1") return ApplyCpuMitigationsGroup(targets);

                foreach (string target in targets)
                {
                    ActionFailureStore.BeginAutomaticCycle(id, target, EnvironmentAutomaticCycle(id));
                    if (EnvironmentWorkClosing) return false;
                    ApplyEnvironmentTarget(id, target, result);
                }
            }
            else if (!RestoreEnvironmentTargets(id, result))
            {
                return false;
            }

            string state = result.ResolveState(id, on);
            SetState(id, state);

            PerformanceAction action = PerformanceActionCatalog.Find(id);
            if (action != null)
            {
                string message = action.Title + " | " + Label(State(id));
                if (state == "stopped") Logger.Error(message);
                else Logger.Info(message);
            }
            return result.Succeeded;
        }

        private static void ApplyEnvironmentTarget(string id, string target, EnvironmentChangeResult result, string bootKey = null)
        {
            if (ActionFailureStore.IsIsolated(id, target))
            {
                if (!RestoreEnvironmentTarget(id, target))
                {
                    ActionFailureStore.Trip(id, target, "Recovery incomplete before retry");
                    result.Succeeded = false;
                    result.Stopped = true;
                    result.RecoveryFailed = true;
                    return;
                }
                SettleIntentWithoutReceipt(id, target);
            }

            string reason;
            ActionFailureStore.BeginAutomaticCycle(id, target, EnvironmentAutomaticCycle(id));
            if (!ActionFailureStore.TryBeginApply(id, target, out reason))
            {
                result.Succeeded = false;
                result.Stopped = true;
                return;
            }

            try
            {
                string current = PerformanceActionBackend.Read(id, target);
                string desired = PerformanceActionBackend.WantedRegistry(id, target, current);
                if (desired != current)
                {
                    // 第一次系统写入前 先持久保存恢复上下文
                    if (!SaveEnvironmentBoot(bootKey ?? id))
                    {
                        ActionFailureStore.CancelApply(id, target);
                        result.Succeeded = false;
                        return;
                    }
                    result.Changed = true;
                }
                if (!PerformanceActionBackend.Apply(id, target, desired))
                    throw new InvalidOperationException(PerformanceActionBackend.ApplyFailureHint(id, target));

                if (!ActionFailureStore.CompleteApply(id, target))
                {
                    result.RecoveryFailed |= !RestoreEnvironmentTarget(id, target);
                    result.Succeeded = false;
                    result.Stopped = true;
                }
            }
            catch (NotSupportedException)
            {
                CancelEnvironmentTarget(id, target, "Recovery incomplete after unsupported apply", result);
            }
            catch (OperationCanceledException)
            {
                CancelEnvironmentTarget(id, target, "Recovery incomplete after cancelled apply", result);
            }
            catch (Exception error)
            {
                ActionFailureStore.Trip(id, target, error.Message);
                result.RecoveryFailed |= !RestoreEnvironmentTarget(id, target);
                result.Succeeded = false;
                result.Stopped = true;
                Logger.Info(id + " | " + error.Message);
            }
        }

        private static bool SaveEnvironmentBoot(string id)
        {
            string boot = Boot();
            if (!BootSessionIdentity.Valid(boot)) return false;
            if (!Settings.SaveStrDurable(id + "Boot", boot))
                throw new InvalidOperationException("Boot journal persistence failed");
            SaveEnvironmentWake(id);
            return true;
        }

        private static void SaveEnvironmentWake(string id)
        {
            string wake = SystemEnhancementLiveState.ReadTransitionStamp() ?? "";
            Settings.SaveStrDurable(id + "Wake", wake);
        }

        private static bool RestoreEnvironmentTarget(string id, string target)
        {
            return RestoreWhere(receipt => receipt.Id == id
                && string.Equals(receipt.Target, target, StringComparison.OrdinalIgnoreCase));
        }

        private static void CancelEnvironmentTarget(string id, string target, string recoveryFailure, EnvironmentChangeResult result)
        {
            if (RestoreEnvironmentTarget(id, target)) ActionFailureStore.CancelApply(id, target);
            else
            {
                ActionFailureStore.Trip(id, target, recoveryFailure);
                result.RecoveryFailed = true;
            }
            result.Succeeded = false;
        }

        private static bool RestoreEnvironmentTargets(string id, EnvironmentChangeResult result)
        {
            List<PerformanceActionStore.Receipt> receipts;
            if (!ReadRecoveryReceipts(out receipts))
            {
                SetState(id, "restore-failed");
                return false;
            }
            foreach (PerformanceActionStore.Receipt receipt in receipts)
            {
                if (receipt.Id != id) continue;
                if (EnvironmentWorkClosing) return false;
                try
                {
                    result.Changed = true;
                    if (!RestorePerformanceReceipt(receipt, delegate
                    {
                        string boot = Boot();
                        if (!BootSessionIdentity.Valid(boot) || !Settings.SaveStrDurable(id + "Boot", boot)) return false;
                        SaveEnvironmentWake(id);
                        return true;
                    })) result.Succeeded = false;
                }
                catch (Exception error)
                {
                    result.Succeeded = false;
                    Logger.Info(id + " | " + error.Message);
                }
            }
            return true;
        }
    }
}
