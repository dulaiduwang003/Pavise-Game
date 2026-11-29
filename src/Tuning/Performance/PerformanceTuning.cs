using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;

namespace PaviseApp
{
    internal static partial class PerformanceTuning
    {
        internal const string EnvironmentBundleKey = "EnvPerformanceBundleV1";

        internal const string EnvironmentVbsKey = "EnvVbsDisabledV1";

        private static readonly object gate = new object();

        private static readonly Dictionary<string, int> recoveryFailures = new Dictionary<string, int>(StringComparer.Ordinal);
        private static long recoverySessionSerial;
        internal static long RecoveryCycleSerial { get { return Interlocked.Read(ref recoverySessionSerial); } }

        internal static void BeginRecoveryCycle(long gameSessionSerial)
        {
            lock (SystemConfigurationGate.Sync)
            {
                // 旧会话迟到的工作不能为新会话补充预算
                if (gameSessionSerial > recoverySessionSerial)
                {
                    Interlocked.Exchange(ref recoverySessionSerial, gameSessionSerial);
                    PrivacyControl.BeginRecoveryCycle(gameSessionSerial);
                }
            }
        }

        internal static bool RestoreWithBudget(PerformanceActionStore.Receipt receipt, int maximumFailures, Func<bool> restore)
        {
            if (receipt == null || restore == null) return false;
            lock (SystemConfigurationGate.Sync)
            {
                // 有意排除可变的诊断信息和提交标志
                string key = recoverySessionSerial + "|" + RecoveryPart(receipt.Id) + RecoveryPart(receipt.Target)
                    + RecoveryPart(receipt.Original) + RecoveryPart(receipt.Expected) + RecoveryPart(receipt.VisualOwner);
                UserRestoreScope user = UserRestoreScope.Current;
                if (user != null) return RestoreForUser(user, key, receipt, restore);
                int failures;
                recoveryFailures.TryGetValue(key, out failures);
                Func<bool> phaseChanged = delegate
                {
                    lock (SystemConfigurationGate.Sync)
                    {
                        int remaining;
                        return !key.StartsWith(recoverySessionSerial + "|", StringComparison.Ordinal)
                            || !recoveryFailures.TryGetValue(key, out remaining) || remaining < maximumFailures;
                    }
                };
                if (failures >= maximumFailures) { RecoveryAttemptTrace.Exhausted(phaseChanged); return false; }
                bool restored = false;
                try { restored = restore(); return restored; }
                finally
                {
                    if (restored) recoveryFailures.Remove(key);
                    else
                    {
                        recoveryFailures[key] = ++failures;
                        bool exhausted = failures >= maximumFailures;
                        if (exhausted) RecoveryAttemptTrace.Exhausted(phaseChanged);
                        else RecoveryAttemptTrace.DeferredUntil(DateTime.UtcNow.Ticks);
                        string message = Logger.Format("性能恢复：动作={0} 目标={1} 阶段={2} 尝试={3}/{4}{5}", "Performance recovery: action={0} target={1} phase={2} attempt={3}/{4}{5}", receipt.Id, receipt.Target, recoverySessionSerial, failures, maximumFailures, (exhausted ? Logger.Text("；已停止主动重试，保留回执", "; active retries stopped; receipt retained") : Logger.Text("；保留回执", "; receipt retained")));
                        if (exhausted) Logger.Error(message);
                        else Logger.Info(message);
                    }
                }
            }
        }

        // 用户亲手关开关 重置或卸载时的恢复算用户操作 不算自动重试
        // 每次操作对同一条回执只写一次 失败不占自动恢复预算 所以预算用完以后用户还能自己恢复
        private sealed class UserRestoreScope : IDisposable
        {
            [ThreadStatic] internal static UserRestoreScope Current;
            internal readonly HashSet<string> Failed = new HashSet<string>(StringComparer.Ordinal);
            internal UserRestoreScope() { Current = this; }
            public void Dispose() { Current = null; }
        }

        // 外层已经是一次用户操作就沿用它 嵌套进来的步骤不另算一次
        internal static IDisposable BeginUserRestore()
        {
            return UserRestoreScope.Current != null ? null : new UserRestoreScope();
        }

        private static bool RestoreForUser(UserRestoreScope user, string key, PerformanceActionStore.Receipt receipt, Func<bool> restore)
        {
            // 这次操作里已经失败过的回执直接跳过 一次点击里不反复写
            if (user.Failed.Contains(key)) return false;
            bool restored = false;
            try { restored = restore(); return restored; }
            finally
            {
                // 用户恢复成功说明故障已经消失 这条回执的自动失败计数清零 之后再失败从头算
                // 每次清零都要用户亲手操作一次 不会自己转起来 失败时不清
                if (restored) recoveryFailures.Remove(key);
                if (!restored)
                {
                    user.Failed.Add(key);
                    Logger.Error(Logger.Format("性能恢复：动作={0} 目标={1} 阶段={2} 用户操作恢复未完成；保留回执",
                        "Performance recovery: action={0} target={1} phase={2} user restore incomplete; receipt retained",
                        receipt.Id, receipt.Target, recoverySessionSerial));
                }
            }
        }

        private static string RecoveryPart(string value)
        {
            return (value == null ? -1 : value.Length) + ":" + value;
        }

        internal static bool RestorePerformanceReceipt(PerformanceActionStore.Receipt receipt, Func<bool> prepare = null)
        {
            bool restored = RestoreWithBudget(receipt, 5, () => (prepare == null || prepare()) && PerformanceActionBackend.Restore(receipt));
            if (restored) ActionFailureStore.CancelApply(receipt.Id, receipt.Target);
            return restored;
        }

        // 执行意图悬空（上次写入途中进程退出） 但恢复记录里没有该目标 本方总是先落恢复记录再写配置
        // 没有记录就说明没有本方写入需要恢复 按恢复完成结清意图 与按记录恢复后的结清走同一路径
        // 不补写 不改配置 也不退还失败次数 恢复记录读不到时不结清 继续保留隔离
        internal static bool SettleIntentWithoutReceipt(string id, string target)
        {
            List<PerformanceActionStore.Receipt> receipts;
            try
            {
                if (!ReadRecoveryReceipts(out receipts)) return false;
            }
            catch { return false; }
            foreach (PerformanceActionStore.Receipt receipt in receipts)
                if (receipt.Id == id && string.Equals(receipt.Target, target, StringComparison.OrdinalIgnoreCase)) return false;
            ActionFailureStore.CancelApply(id, target);
            return !ActionFailureStore.IsBlocked(id, target);
        }

        internal static bool ReadRecoveryReceipts(out List<PerformanceActionStore.Receipt> receipts)
        {
            List<PerformanceActionStore.Receipt> read = null;
            bool ok = RestoreWithBudget(new PerformanceActionStore.Receipt { Id = "recovery-journal", Target = "performance" }, 5,
                delegate { read = PerformanceActionStore.All(); return true; });
            receipts = read;
            return ok;
        }

        private static readonly HashSet<string> busy = new HashSet<string>();

        private static readonly Dictionary<string, string> states = new Dictionary<string, string>();

        internal static volatile bool EnvironmentWorkClosing;

#if PAVISE_SELFTEST
        internal static Func<bool> CpuMitigationsSupportedForTest;
        internal static Func<WaitCallback, bool> EnvironmentQueueForTest;
        internal static Func<string> BootForTest;
#endif
#if PAVISE_SELFTEST
        internal static void ResetForTest()
        { lock (gate) { if (busy.Count != 0) throw new InvalidOperationException("A performance action is still running"); states.Clear(); EnvironmentWorkClosing = false; EnvironmentQueueForTest = null; } }
#endif

        internal static string Boot()
        {
#if PAVISE_SELFTEST
            if (BootForTest != null) return BootForTest();
#endif
            return BootSessionIdentity.Read();
        }

        internal static bool Busy(string id)
        {
            lock (gate)
            {
                return busy.Contains(id);
            }
        }

        internal static string State(string id)
        {
            lock (gate)
            {
                return ReadStateLocked(id, Boot);
            }
        }

        private static string ReadStateLocked(string id, Func<string> readBoot)
        {
            if (busy.Contains(id))
            {
                return "working";
            }
            string value;
            if (!states.TryGetValue(id, out value))
            {
                value = Settings.LoadStr(id + "State", "");
            }
            bool live = value == "live-applied" || value == "live-restored";
            if (value != "configured" && value != "restored" && !live)
            {
                return value;
            }
            switch (BootSessionIdentity.Compare(Settings.LoadStr(id + "Boot", ""), readBoot()))
            {
            case IrqRebootState.Rebooted:
                return (value == "configured" || value == "live-applied") ? "ready" : "restored";
            case IrqRebootState.Unknown:
                return "unverified";
            default:
                return live ? value : (value == "configured" ? "pending-reboot" : "restore-pending-reboot");
            }
        }

        internal static bool SetEnvironment(string id, bool on, Action completed)
        {
            PerformanceAction action = PerformanceActionCatalog.Find(id);
            if (action == null || !action.Environment || (on && PerformanceActionCatalog.IsRetired(id)))
            {
                return false;
            }
            lock (gate)
            {
                if (EnvironmentWorkClosing || busy.Contains(id) || !Settings.Save(id, on))
                {
                    return false;
                }
                busy.Add(id);
            }
            bool setEnvironmentSucceeded = false;
            try
            {
                setEnvironmentSucceeded = QueueEnvironmentWork(delegate
                {
                    try
                    {
                        // 用户关开关 这一次恢复按用户操作算
                        lock (SystemConfigurationGate.Sync)
                            using (on ? null : BeginUserRestore()) ApplyEnvironment(id, on);
                    }
                    catch (Exception ex2)
                    {
                        SetState(id, on ? "failed" : "restore-failed");
                        Logger.Error(action.Title + " | " + ex2.Message);
                    }
                    finally
                    {
                        lock (gate)
                        {
                            busy.Remove(id);
                            Monitor.PulseAll(gate);
                        }
                        if (completed != null)
                        {
                            try
                            {
                                completed();
                            }
                            catch (Exception ex3)
                            {
                                Logger.Info(Logger.Format("系统环境完成 | {0}", "Environment completion | {0}", ex3.Message));
                            }
                        }
                    }
                });
            }
            catch (Exception ex)
            {
                Logger.Error(action.Title + " | " + ex.Message);
            }
            if (!setEnvironmentSucceeded)
            {
                lock (gate)
                {
                    busy.Remove(id);
                    Monitor.PulseAll(gate);
                }
                SetState(id, on ? "failed" : "restore-failed");
            }
            return setEnvironmentSucceeded;
        }

        internal static bool CpuMitigationsExpanded
        {
            get { return Settings.LoadCached(CpuMitigationPolicy.ExpandedPreferenceKey, false); }
        }

        internal static bool CpuMitigationsExpansionSupported()
        {
#if PAVISE_SELFTEST
            if (CpuMitigationsSupportedForTest != null) return CpuMitigationsSupportedForTest();
#endif
            try
            {
                using (Microsoft.Win32.RegistryKey key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(
                    "HARDWARE\\DESCRIPTION\\System\\CentralProcessor\\0"))
                    return key != null && CpuMitigationPolicy.Supports(Native.OsBuild(), key.GetValue("VendorIdentifier") as string);
            }
            catch { return false; }
        }

        internal static void SetState(string id, string state)
        {
            lock (gate)
            {
                states[id] = state;
            }
            Settings.SaveStr(id + "State", state);
        }

        internal static string EnvironmentAutomaticCycle(string id)
        {
            return RecoveryCycleSerial + "\n" + id;
        }

        private static string VerifiedEnvironmentState(string id, bool on)
        {
            string value = Settings.LoadStr(id + "State", "");
            if (id == PerformanceActionCatalog.Quantum && (on ? value == "live-applied" : value == "live-restored"))
                return value;
            if (!on)
            {
                if (value != "restored")
                {
                    return "off";
                }
                return value;
            }
            if (value == "configured")
            {
                return value;
            }
            foreach (PerformanceActionStore.Receipt item in PerformanceActionStore.All())
            {
                if (item.Id == id)
                {
                    return "configured";
                }
            }
            return "external";
        }

        private static bool ApplyCpuMitigationsGroup(string[] targets)
        {
            if (CpuMitigationsExpanded && !CpuMitigationsExpansionSupported())
            {
                SetState(PerformanceActionCatalog.CpuMitigations, "unsupported");
                return false;
            }
            Predicate<PerformanceActionStore.Receipt> selected = (PerformanceActionStore.Receipt receipt) => receipt.Id == "EnvCpuMitigationsV1";
            ActionFailureStore.BeginAutomaticCycle("EnvCpuMitigationsV1", "system", RecoveryCycleSerial + "\nexpanded:" + CpuMitigationsExpanded);
            if (ActionFailureStore.IsIsolated("EnvCpuMitigationsV1", "system") && !RestoreWhere(selected))
            {
                ActionFailureStore.Trip("EnvCpuMitigationsV1", "system", "CPU mitigation recovery incomplete before retry");
                SetState("EnvCpuMitigationsV1", "restore-failed");
                return false;
            }
            ActionFailureStore.CancelApply("EnvCpuMitigationsV1", "system");
            ActionFailureStore.BeginAutomaticCycle("EnvCpuMitigationsV1", "system", RecoveryCycleSerial + "\nexpanded:" + CpuMitigationsExpanded);
            string reason;
            if (!ActionFailureStore.TryBeginApply("EnvCpuMitigationsV1", "system", out reason))
            {
                SetState("EnvCpuMitigationsV1", "stopped");
                return false;
            }
            bool settingsChanged = false;
            try
            {
                foreach (string entryText in targets)
                {
                    if (EnvironmentWorkClosing)
                    {
                        throw new OperationCanceledException();
                    }
                    string readResult = PerformanceActionBackend.Read("EnvCpuMitigationsV1", entryText);
                    string wantedRegistryResult = PerformanceActionBackend.WantedRegistry("EnvCpuMitigationsV1", entryText, readResult);
                    if (readResult != wantedRegistryResult)
                    {
                        string bootResult = Boot();
                        if (!BootSessionIdentity.Valid(bootResult))
                        {
                            throw new OperationCanceledException();
                        }
                        if (!Settings.SaveStrDurable("EnvCpuMitigationsV1Boot", bootResult))
                        {
                            throw new InvalidOperationException("CPU mitigation boot journal persistence failed");
                        }
                        settingsChanged = true;
                    }
                    if (!PerformanceActionBackend.Apply("EnvCpuMitigationsV1", entryText, wantedRegistryResult))
                    {
                        throw new InvalidOperationException(entryText + " | " + PerformanceActionBackend.ApplyFailureHint("EnvCpuMitigationsV1", entryText));
                    }
                }
                if (!ActionFailureStore.CompleteApply("EnvCpuMitigationsV1", "system"))
                {
                    bool restoreWhereSucceeded = RestoreWhere(selected);
                    SetState("EnvCpuMitigationsV1", restoreWhereSucceeded ? "stopped" : "restore-failed");
                    return false;
                }
                SetState("EnvCpuMitigationsV1", settingsChanged ? "configured" : VerifiedEnvironmentState("EnvCpuMitigationsV1", true));
                return true;
            }
            catch (NotSupportedException)
            {
                bool restoreWhereSucceeded2 = RestoreWhere(selected);
                if (restoreWhereSucceeded2)
                {
                    ActionFailureStore.CancelApply("EnvCpuMitigationsV1", "system");
                }
                else
                {
                    ActionFailureStore.Trip("EnvCpuMitigationsV1", "system", "CPU mitigation recovery incomplete after unsupported apply");
                }
                SetState("EnvCpuMitigationsV1", restoreWhereSucceeded2 ? "unsupported" : "restore-failed");
                return false;
            }
            catch (OperationCanceledException)
            {
                bool restoreWhereSucceeded3 = RestoreWhere(selected);
                if (restoreWhereSucceeded3)
                {
                    ActionFailureStore.CancelApply("EnvCpuMitigationsV1", "system");
                }
                else
                {
                    ActionFailureStore.Trip("EnvCpuMitigationsV1", "system", "CPU mitigation recovery incomplete after cancelled apply");
                }
                SetState("EnvCpuMitigationsV1", restoreWhereSucceeded3 ? "unverified" : "restore-failed");
                return false;
            }
            catch (Exception ex3)
            {
                ActionFailureStore.Trip("EnvCpuMitigationsV1", "system", ex3.Message);
                bool restoreWhereSucceeded4 = RestoreWhere(selected);
                SetState("EnvCpuMitigationsV1", restoreWhereSucceeded4 ? "stopped" : "restore-failed");
                Logger.Error("EnvCpuMitigationsV1 | " + ex3.Message);
                return false;
            }
        }

        internal static bool RestoreWhere(Predicate<PerformanceActionStore.Receipt> selected)
        {
            return RestoreFailures(selected).Count == 0;
        }

        private static List<string> RestoreFailures(Predicate<PerformanceActionStore.Receipt> selected, Action<string> progress = null)
        {
            List<string> list = new List<string>();
            List<PerformanceActionStore.Receipt> list2;
            try
            {
                if (!ReadRecoveryReceipts(out list2)) { list.Add("Recovery journal read budget exhausted; records retained"); return list; }
            }
            catch (Exception ex)
            {
                string normalizeErrorOffset = PerformancePolicy.Text("性能配置恢复记录读取失败", "Performance recovery journal could not be read") + " | " + PsRunner.NormalizeError(ex.Message);
                list.Add(normalizeErrorOffset);
                Logger.Info(normalizeErrorOffset);
                return list;
            }
            foreach (PerformanceActionStore.Receipt item in list2)
            {
                if (!selected(item))
                {
                    continue;
                }
                // 已删除功能的记录直接丢弃 系统里的值保持现状
                if (PerformanceActionStore.IsRemoved(item.Id))
                {
                    if (!PerformanceActionStore.Discard(item))
                    {
                        Logger.Info(Logger.Format("性能还原 | {0} | {1} | 已删除功能的记录未能清除", "Performance restore | {0} | {1} | records of removed features could not be cleared", item.Id, item.Target));
                    }
                    continue;
                }
                PerformanceAction performanceAction = PerformanceActionCatalog.Find(item.Id);
                string id = ((performanceAction == null) ? item.Id : performanceAction.Title);
                try
                {
                    if (progress != null)
                    {
                        progress(id);
                    }
                }
                catch
                {
                }
                string textResult = null;
                try
                {
                    if (PrivacyControl.IsAction(item.Id))
                    {
                        if (!PrivacyControl.RestoreReceipt(item))
                        {
                            textResult = PerformancePolicy.Text("隐私配置恢复未完成，记录已保留", "Privacy restoration is incomplete; records are retained");
                        }
                    }
                    else if (performanceAction == null)
                    {
                        textResult = PerformancePolicy.Text("无法识别恢复项目，已保留恢复记录", "Unknown recovery action; recovery record retained");
                    }
                    else if (!RestorePerformanceReceipt(item))
                    {
                        textResult = PerformanceActionBackend.RestoreFailureHint(item);
                    }
                }
                catch (Exception ex2)
                {
                    textResult = PsRunner.NormalizeError(ex2.Message);
                }
                if (textResult != null)
                {
                    string textResultOffset = id + " | " + item.Target + " | " + textResult;
                    list.Add(textResultOffset);
                    if (performanceAction == null && !PrivacyControl.IsAction(item.Id))
                        Logger.Error(Logger.Format("性能还原 | {0}", "Performance restore | {0}", textResultOffset));
                    else
                        Logger.Info(Logger.Format("性能还原 | {0}", "Performance restore | {0}", textResultOffset));
                }
            }
            return list;
        }

        internal static List<string> RestoreAllFailures(Action<string> progress = null)
        {
            lock (gate)
            {
                if (busy.Count > 0)
                {
                    List<string> list = new List<string>();
                    list.Add(PerformancePolicy.Text("环境配置仍在运行，恢复记录已保留，请稍后重试", "Environment configuration is still running; recovery records retained. Retry shortly."));
                    return list;
                }
            }
            // 全部恢复只在重置 卸载和系统版本过低的启动拦截里调用 前两个是用户自己点的
            // 启动拦截在运行期开始前只跑一次 按用户操作算也一样是每条回执写一次
            using (BeginUserRestore()) return RestoreFailures((PerformanceActionStore.Receipt param0) => true, progress);
        }

        internal static bool RestoreAll()
        {
            return RestoreAllFailures().Count == 0;
        }

        internal static bool RestoreSession()
        {
            return RestoreWhere((PerformanceActionStore.Receipt r) => r.Id == "AutoDefenderSessionV1" || r.Id == "AutoBackgroundFpsV1" || r.Id == "MatchVisualEffectsV1");
        }

        internal static string Label(string state)
        {
            switch (state)
            {
            case "live-applied":
                return PerformancePolicy.Text("已在线应用 · 无需重启电脑", "Applied online; no PC restart");
            case "live-restored":
                return PerformancePolicy.Text("已在线恢复 · 无需重启电脑", "Restored online; no PC restart");
            case "working":
                return PerformancePolicy.Text("正在配置", "Configuring");
            case "restoring":
                return PerformancePolicy.Text("正在恢复", "Restoring");
            case "configured":
                return PerformancePolicy.Text("已配置 · 下次启动生效", "Configured; next launch");
            case "applied":
                return PerformancePolicy.Text("已执行", "Active");
            case "pending-reboot":
                return PerformancePolicy.Text("已配置 · 需重启电脑", "Configured; PC restart required");
            case "restore-pending-reboot":
                return PerformancePolicy.Text("已恢复 · 需重启电脑", "Restored; PC restart required");
            case "ready":
                return PerformancePolicy.Text("已重启 · 配置已写入", "Restarted; configuration written");
            case "unverified":
                return PerformancePolicy.Text("重启状态待确认", "Restart state unverified");
            case "external":
                return PerformancePolicy.Text("系统已配置", "Already configured by system");
            case "off":
                return PerformancePolicy.Text("已关闭", "Off");
            case "unsupported":
                return PerformancePolicy.Text("无适用设备或接口", "No applicable target");
            case "inactive":
                return PerformancePolicy.Text("Defender 未运行 · 已跳过", "Defender off; skipped");
            case "failed":
                return PerformancePolicy.Text("配置未完成 · 查看记录", "Configuration incomplete; see records");
            case "stopped":
                return PerformancePolicy.Text("执行失败 · 已停止应用，保留恢复记录", "Apply failed; further application stopped and recovery records retained");
            case "restore-failed":
                return PerformancePolicy.Text("恢复未完成 · 查看记录", "Restore pending");
            case "restored":
                return PerformancePolicy.Text("已恢复", "Restored");
            default:
                return PerformancePolicy.Text("自动待命", "Automatic standby");
            }
        }

        internal static bool QueueEnvironmentWork(WaitCallback work)
        {
#if PAVISE_SELFTEST
            if (EnvironmentQueueForTest != null) return EnvironmentQueueForTest(work);
#endif
            return ThreadPool.QueueUserWorkItem(work);
        }

        internal static bool CloseEnvironmentWork(int timeoutMs)
        {
            if (timeoutMs < 0)
            {
                return false;
            }
            EnvironmentWorkClosing = true;
            Stopwatch stopwatch = Stopwatch.StartNew();
            bool gateAcquired = false;
            try
            {
                gateAcquired = Monitor.TryEnter(gate, timeoutMs);
                if (!gateAcquired)
                {
                    return false;
                }
                while (busy.Count > 0)
                {
                    int lowerBound = (int)Math.Max(0L, timeoutMs - stopwatch.ElapsedMilliseconds);
                    if (lowerBound <= 0)
                    {
                        return false;
                    }
                    Monitor.Wait(gate, lowerBound);
                }
                return true;
            }
            finally
            {
                if (gateAcquired)
                {
                    Monitor.Exit(gate);
                }
            }
        }
    }
}
