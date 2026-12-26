using System;
using System.Collections.Generic;
using System.Threading;

namespace PaviseApp
{
    internal partial class GameMode
    {
        private sealed class AutomaticFailurePhase
        {
            internal int Attempts, Failures;
            internal long Next;
            internal bool InFlight, Stopped;
            // 只用于连续成功记录的限频 不参与任何准入判断
            internal int VerifiedLogs;
            internal long VerifiedLogTicks;
        }

        private readonly Dictionary<string, AutomaticFailurePhase> automaticRestores = new Dictionary<string, AutomaticFailurePhase>(StringComparer.Ordinal);
        private readonly Dictionary<string, AutomaticFailurePhase> powerAttempts = new Dictionary<string, AutomaticFailurePhase>(StringComparer.Ordinal);
        private readonly Dictionary<string, AutomaticFailurePhase> automaticWorkFailures = new Dictionary<string, AutomaticFailurePhase>(StringComparer.Ordinal);
        private AutomaticFailurePhase powerAttemptInProgress;
        private string powerAttemptSignature;
        private bool corruptPowerReceiptLogged;
        private long automaticSessionObserved = -1;

        private void SyncAutomaticRetrySession()
        {
            lock (sync)
            {
                long serial = Interlocked.Read(ref gameSessionStarts);
                if (serial <= automaticSessionObserved) return;
                automaticSessionObserved = serial;
                sessionRecoveryRoutes = null; sessionRecoveryCaptured = false;
                // 只在真实游戏会话边界调用 待恢复所有权继续保留 新会话另有自己的有限预算

                envNextAttempt.Clear();
                envFailures.Clear();
                residueNextTryTicks = 0;
                string current = serial.ToString(System.Globalization.CultureInfo.InvariantCulture) + "\n";
                DropOldPhases(automaticRestores, current);
                DropOldPhases(powerAttempts, current);
                DropOldPhases(automaticWorkFailures, current);
            }
        }

        private static void DropOldPhases(Dictionary<string, AutomaticFailurePhase> phases, string current)
        {
            var old = new List<string>();
            foreach (KeyValuePair<string, AutomaticFailurePhase> phase in phases)
                if (!phase.Value.InFlight && !phase.Key.StartsWith(current, StringComparison.Ordinal)) old.Add(phase.Key);
            foreach (string key in old) phases.Remove(key);
        }

        // 渲染进程交接保留游戏序号 重新访问同一配置时沿用剩余预算
        private string AutomaticPhaseKey(string signature)
        {
            return Interlocked.Read(ref gameSessionStarts).ToString(System.Globalization.CultureInfo.InvariantCulture) + "\n" + signature;
        }

        private bool AutomaticWorkAllowed(string key)
        {
            lock (sync)
            {
                AutomaticFailurePhase phase;
                return !automaticWorkFailures.TryGetValue(AutomaticPhaseKey(key), out phase)
                    || (phase.Failures < 3 && DateTime.UtcNow.Ticks >= phase.Next);
            }
        }

        private void RecordAutomaticWorkFailure(string key, string reason)
        {
            lock (sync)
            {
                string signature = AutomaticPhaseKey(key);
                AutomaticFailurePhase phase;
                if (!automaticWorkFailures.TryGetValue(signature, out phase)) automaticWorkFailures[signature] = phase = new AutomaticFailurePhase();
                if (phase.Failures >= 3) return;
                phase.Failures++;
                phase.Next = phase.Failures >= 3 ? long.MaxValue : DateTime.UtcNow.AddSeconds(30).Ticks;
                string line = Logger.Format("自动操作：动作={0} 失败详情={1}/3 原因={2}{3}", "Automatic work: action={0} failure={1}/3 reason={2}{3}", key, phase.Failures, reason, (phase.Failures >= 3 ? Logger.Text("；本会话已停止失败操作", "; failed work stopped for this session") : ""));
                if (phase.Failures >= 3) Logger.Error(line);
                else Logger.Info(line);
            }
        }

        private AutomaticFailurePhase PowerAttemptPhase(int policyKey)
        {
            PowerPlan.BeginAutomaticSession(Interlocked.Read(ref gameSessionStarts));
            string signature = AutomaticPhaseKey(PowerPlan.AutomaticPolicySignature((policyKey & 1) != 0));
            ActionFailureStore.BeginAutomaticCycle("PowerPlanOn", "system", signature, 3);
            lock (sync)
            {
                AutomaticFailurePhase phase;
                if (!powerAttempts.TryGetValue(signature, out phase)) powerAttempts[signature] = phase = new AutomaticFailurePhase();
                return phase;
            }
        }

        private bool BeginPowerAttempt(int policyKey, out string reason)
        {
            AutomaticFailurePhase phase = PowerAttemptPhase(policyKey);
            lock (sync)
            {
                if (phase.Stopped || phase.Attempts >= 3 || phase.InFlight || DateTime.UtcNow.Ticks < phase.Next)
                { reason = "power-apply-budget-or-cooldown"; return false; }
            }
            if (!ActionFailureStore.TryBeginApply("PowerPlanOn", "system", out reason)) return false;
            lock (sync)
            {
                corruptPowerReceiptLogged = false;
                phase.Attempts++;
                phase.InFlight = true;
                powerAttemptInProgress = phase;
                powerAttemptSignature = PowerPlan.AutomaticPolicySignature((policyKey & 1) != 0);
            }
            return true;
        }

        private void CompletePowerAttempt(bool success, string reason, bool permanent = false)
        {
            lock (sync)
            {
                AutomaticFailurePhase phase = powerAttemptInProgress;
                if (phase == null || !phase.InFlight) return;
                int completedAttempt = phase.Attempts;
                phase.InFlight = false;
                if (!success)
                {
                    phase.Failures++;
                    phase.Stopped |= permanent || phase.Attempts >= 3;
                    phase.Next = phase.Stopped ? long.MaxValue : DateTime.UtcNow.AddSeconds(phase.Attempts == 1 ? 5 : 30).Ticks;
                }
                else
                {
                    // 已核验的事务结束本轮应用失败阶段 普通健康检查不进入此方法

                    phase.Attempts = 0;
                    phase.Failures = 0;
                    phase.Next = 0;
                }
                // 守护写回每次都以一次已核验的应用结束 成功只记前三条 之后每分钟最多一条并带累计 失败照常逐条记录
                long logNow = DateTime.UtcNow.Ticks;
                if (success) phase.VerifiedLogs++;
                if (!success || phase.VerifiedLogs <= 3 || logNow < phase.VerifiedLogTicks || logNow - phase.VerifiedLogTicks >= TimeSpan.TicksPerMinute)
                {
                    if (success) phase.VerifiedLogTicks = logNow;
                    string line = Logger.Format("电源计划：签名={0} 尝试={1}/3 结果={2} 原因={3} 恢复={4}{5}{6}", "Power plan: signature={0} attempt={1}/3 result={2} reason={3} recovery={4}{5}{6}", powerAttemptSignature, completedAttempt, (success ? "verified" : "failed"), reason, (envRestorePending.Contains("powerplan") ? "pending" : "verified-or-not-required"), (success && phase.VerifiedLogs > 3 ? Logger.Text(" 本阶段累计核验=", " verifiedThisPhase=") + phase.VerifiedLogs : ""), (phase.Stopped ? Logger.Text("；已停止该游戏及配置签名的自动应用", "; automatic apply stopped for this game/signature") : ""));
                    if (phase.Stopped && reason != "stage=apply-skipped" && reason != "stage=session-cancelled") Logger.Error(line);
                    else Logger.Info(line);
                }
                powerAttemptInProgress = null;
            }
        }

        private bool RunAutomaticRestore(string key, Func<bool> restore)
        {
            bool skipped; string reason;
            return RunAutomaticRestore(key, restore, out skipped, out reason);
        }

        private bool RunAutomaticRestore(string key, Func<bool> restore, out bool skipped, out string reason)
        {
            if (!CapturingSessionRecovery) return RunAutomaticRestoreCore(key, restore, out skipped, out reason);
            bool localSkipped = true; string localReason = "recovery-owner-deferred";
            RecoveryRouteSet owner = recoveryCaptureRoutes;
            long serial = owner.Session;
            bool result = RunSessionRecoveryRoute("env:" + key, delegate
            {
                bool neutral = RunAutomaticRestoreCore(key, restore, out localSkipped, out localReason, serial, owner);
                if (neutral && serial == Interlocked.Read(ref gameSessionStarts) && object.ReferenceEquals(owner, sessionRecoveryRoutes)) SessionEnvironmentNeutral(key);
                return neutral;
            }, EnvironmentRecoveryDependencies(key));
            skipped = localSkipped; reason = localReason; return result;
        }

        private bool RunAutomaticRestoreCore(string key, Func<bool> restore, out bool skipped, out string reason, long expectedSession = -1, RecoveryRouteSet routeOwner = null)
        {
            long serial = expectedSession < 0 ? Interlocked.Read(ref gameSessionStarts) : expectedSession;
            string signature = serial.ToString(System.Globalization.CultureInfo.InvariantCulture) + "\n" + key;
            AutomaticFailurePhase phase;
            lock (sync)
            {
                if (serial != Interlocked.Read(ref gameSessionStarts) || (routeOwner != null && !object.ReferenceEquals(routeOwner, sessionRecoveryRoutes)))
                { RecoveryAttemptTrace.Exhausted(); skipped = true; reason = "superseded recovery owner"; return false; }
                if (!automaticRestores.TryGetValue(signature, out phase)) automaticRestores[signature] = phase = new AutomaticFailurePhase();
                if (phase.InFlight || phase.Failures >= 3 || DateTime.UtcNow.Ticks < phase.Next)
                {
                    if (phase.Failures >= 3) RecoveryAttemptTrace.Exhausted();
                    else if (phase.InFlight) RecoveryAttemptTrace.DeferredFor(TimeSpan.FromSeconds(1));
                    else RecoveryAttemptTrace.DeferredUntil(phase.Next);
                    skipped = true; reason = phase.Failures >= 3 ? "restore-budget-exhausted; ownership retained" : "restore-pending-or-backoff"; return false;
                }
                phase.InFlight = true;
                phase.Attempts++;
            }
            bool restored = false;
            reason = "restore-interrupted";
            skipped = false;
            using (var child = new RecoveryAttemptTrace())
            {
            try { restored = RunEnvironmentAction(restore, out skipped, out reason); return restored; }
            finally
            {
                lock (sync)
                {
                    phase.InFlight = false;
                    bool current = serial == Interlocked.Read(ref gameSessionStarts)
                        && (routeOwner == null || object.ReferenceEquals(routeOwner, sessionRecoveryRoutes));
                    if (!restored && child.Reported)
                    {
                        // 该回调已经交给拥有独立有限调度的子所有者 子操作延后不算新的外层失败

                        if (current) { envRestorePending.Add(key); envNextAttempt[key] = child.Next; }
                    }
                    else if (!restored)
                    {
                        phase.Failures++;
                        phase.Next = phase.Failures >= 3 ? long.MaxValue : DateTime.UtcNow.AddSeconds(phase.Failures == 1 ? 4 : 8).Ticks;
                        if (current) { envFailures[key] = phase.Failures; envRestorePending.Add(key); envNextAttempt[key] = phase.Next; }
                        RecoveryAttemptTrace.FailureSchedule(phase.Failures, 3, phase.Next);
                        string line = Logger.Format("自动恢复：动作={0} 失败详情={1}/3 原因={2}{3}", "Automatic recovery: action={0} failure={1}/3 reason={2}{3}", key, phase.Failures, reason, (phase.Failures >= 3 ? Logger.Text("；已停止主动尝试，保留所有权", "; active attempts stopped; ownership retained") : Logger.Text("；等待恢复", "; recovery pending")));
                        if (phase.Failures >= 3) Logger.Error(line);
                        else Logger.Info(line);
                    }
                    else
                    {
                        // 此回调必须确认本方恢复债务已中性化 不能用普通健康观测替代

                        phase.Failures = 0;
                        phase.Next = 0;
                        if (current) { envRestorePending.Remove(key); envNextAttempt.Remove(key); envFailures.Remove(key); }
                    }
                }
                if (!restored) child.Propagate();
            }
            }
        }
    }
}
