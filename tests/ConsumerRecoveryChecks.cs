using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Serialization;
using System.Threading;

namespace PaviseApp
{
    internal static class SelfTests { internal static bool TryHandleRuntimeMode(string[] args) { throw new InvalidOperationException("Product startup forbidden in isolated recovery checks"); } }
    // 生产方法仅使用内存委托及临时 Settings 执行
    internal static class ConsumerRecoveryChecks
    {
        private static int checks;
        private static void Check(bool value, string message) { checks++; if (!value) throw new Exception(message); }
        private static PerformanceActionStore.Receipt Receipt(string target, string expected)
        { return new PerformanceActionStore.Receipt { Id = "fixture", Target = target, Original = "0", Expected = expected, Committed = true }; }
        private static void AutomaticPhaseCycle()
        {
            // 阶段账本按 A B A 切回 A 时不补回 A 的失败次数
            string a = PerformanceTuning.EnvironmentAutomaticCycle(PerformanceActionCatalog.CpuMitigations), b = a + "\nfixture-material-change";
            Check(a != b, "Fixture phases are not distinct");
            string reason;
            ActionFailureStore.BeginAutomaticCycle("fixture-phase", "target", a);
            Check(ActionFailureStore.TryBeginApply("fixture-phase", "target", out reason), "Initial phase admission failed");
            ActionFailureStore.Trip("fixture-phase", "target", "fixture");
            ActionFailureStore.CancelApply("fixture-phase", "target");
            ActionFailureStore.BeginAutomaticCycle("fixture-phase", "target", b);
            Check(ActionFailureStore.TryBeginApply("fixture-phase", "target", out reason), "Material phase change was blocked");
            ActionFailureStore.CancelApply("fixture-phase", "target");
            ActionFailureStore.BeginAutomaticCycle("fixture-phase", "target", a);
            Check(!ActionFailureStore.TryBeginApply("fixture-phase", "target", out reason), "Phase A-B-A replenished failed A");
        }
        private static void SharedBudget()
        {
            PerformanceTuning.BeginRecoveryCycle(100);
            var receipt = Receipt("target", "A"); int calls = 0;
            Func<bool> fail = () => { calls++; return false; };
            for (int i = 0; i < 1003; i++) Check(!PerformanceTuning.RestoreWithBudget(receipt, 3, fail), "Failure reported restored");
            Check(calls == 3, "Repeated recovery poll bypassed total budget");
            receipt.Committed = false;
            Check(!PerformanceTuning.RestoreWithBudget(receipt, 3, fail) && calls == 3, "Mutable receipt flag replenished budget");
            receipt.Expected = "B"; for (int i = 0; i < 3; i++) PerformanceTuning.RestoreWithBudget(receipt, 3, fail);
            receipt.Expected = "A"; Check(!PerformanceTuning.RestoreWithBudget(receipt, 3, fail) && calls == 6, "A B A refilled A");
            PerformanceTuning.BeginRecoveryCycle(101); PerformanceTuning.BeginRecoveryCycle(100);
            Check(PerformanceTuning.RecoveryCycleSerial == 101, "Old worker rolled back session identity");
            for (int i = 0; i < 4; i++) PerformanceTuning.RestoreWithBudget(receipt, 3, fail);
            Check(calls == 9, "New session did not select exactly one bounded budget");
            PerformanceTuning.BeginRecoveryCycle(102); calls = 0;
            PerformanceTuning.RestoreWithBudget(receipt, 3, fail); PerformanceTuning.RestoreWithBudget(receipt, 3, fail);
            Check(PerformanceTuning.RestoreWithBudget(receipt, 3, () => true), "Complete restoration failed");
            for (int i = 0; i < 4; i++) PerformanceTuning.RestoreWithBudget(receipt, 3, fail);
            Check(calls == 5, "Complete neutral settlement did not end its failure episode");
            PerformanceTuning.BeginRecoveryCycle(103); calls = 0;
            var workers = new Thread[12];
            for (int i = 0; i < workers.Length; i++) { workers[i] = new Thread(() => PerformanceTuning.RestoreWithBudget(receipt, 3, fail)); workers[i].Start(); }
            foreach (Thread worker in workers) Check(worker.Join(1000), "Bounded recovery worker did not drain");
            Check(calls == 3, "Concurrent callers exceeded shared receipt budget");
        }
        private sealed class PrivacyBackend : IPrivacyBackend
        {
            internal string Value = "wanted"; internal bool Fail = true; internal int Writes, Reads;
            public string Read(string action, string target) { Reads++; return Value; }
            public bool Write(string action, string target, string value) { Writes++; if (Fail) return false; Value = value; return true; }
        }
        private static void PrivacyReceipt()
        {
            PerformanceTuning.BeginRecoveryCycle(104);
            var backend = new PrivacyBackend(); PrivacyControl.Bind(backend);
            var receipt = new PerformanceActionStore.Receipt { Id = PrivacyActionCatalog.Diagnostics, Target = "fixture", Original = "original", Expected = "wanted", Committed = true };
            string slot = PerformanceActionStore.Slot(receipt.Id, receipt.Target);
            Check(Settings.SaveStrDurable(slot, PerformanceActionStore.Pack(receipt)), "Memory receipt seed failed");
            for (int i = 0; i < 1000; i++) Check(!PrivacyControl.RestoreReceipt(receipt), "Failed restore reported success");
            Check(backend.Writes == 3 && backend.Reads == 3, "Privacy duplicate entry points bypassed recovery cap");
            Check(Settings.LoadStr(slot, "").Length != 0, "Exhausted recovery deleted its receipt");
            backend.Fail = false; PerformanceTuning.BeginRecoveryCycle(105);
            Check(PrivacyControl.RestoreReceipt(receipt), "New session did not restore saved original");
            Check(backend.Value == "original" && Settings.LoadStr(slot, "").Length == 0, "Restore did not verify and durably clear receipt");
        }
        private static object Invoke(Type type, string name, params object[] args)
        { return type.GetMethod(name, BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, args); }
        private static void SuppressionPhases()
        {
            Type type = typeof(SuppressionCore), entryType = type.GetNestedType("Entry", BindingFlags.NonPublic);
            object entry = Activator.CreateInstance(entryType, true);
            entryType.GetField("Name").SetValue(entry, "fixture"); entryType.GetField("Creation").SetValue(entry, 17L);
            for (int i = 0; i < 8; i++) Invoke(type, "RecordFailureBudget", entry, "restore", false, 42L);
            object phase = Invoke(type, "FailureBudgetFor", entry, "restore");
            FieldInfo failures = phase.GetType().GetField("Failures", BindingFlags.NonPublic | BindingFlags.Instance);
            Check((int)failures.GetValue(phase) == 8, "Suppression failure count missing");
            FieldInfo level = entryType.GetField("Level"); object first = level.GetValue(entry); level.SetValue(entry, (SuppressionLevel)1);
            object other = Invoke(type, "FailureBudgetFor", entry, "restore"); Check((int)failures.GetValue(other) == 0, "New policy failed to select its budget");
            level.SetValue(entry, first); Check(object.ReferenceEquals(phase, Invoke(type, "FailureBudgetFor", entry, "restore")), "Policy A B A replaced its exhausted budget");
            PerformanceTuning.BeginRecoveryCycle(106); Check((int)failures.GetValue(Invoke(type, "FailureBudgetFor", entry, "restore")) == 0, "Real session did not select suppression recovery phase");
        }
        private static void ReconcileLogsOnlyExhaustion()
        {
            Type type = typeof(SuppressionCore), entryType = type.GetNestedType("Entry", BindingFlags.NonPublic);
            object entry = Activator.CreateInstance(entryType, true);
            entryType.GetField("Name").SetValue(entry, "reconcile-fixture");
            entryType.GetField("Creation").SetValue(entry, 13L);
            string priorPath = Logger.LogPath;
            bool priorWrites = Logger.WritesEnabled;
            string path = Path.Combine(Path.GetTempPath(), "Pavise-Reconcile-" + Guid.NewGuid().ToString("N") + ".log");
            try
            {
                Logger.LogPath = path; Logger.WritesEnabled = true;
                for (int i = 0; i < 7; i++) Invoke(type, "RecordFailureBudget", entry, "reconcile", false, 42L);
                Check(!File.Exists(path), "Intermediate reconcile retries wrote a log line");
                Invoke(type, "RecordFailureBudget", entry, "reconcile", false, 42L);
                Invoke(type, "RecordFailureBudget", entry, "reconcile", false, 42L);
                string[] lines = File.ReadAllLines(path);
                Check(lines.Length == 1 && lines[0].Contains("reconcile-fixture")
                    && (lines[0].Contains("后台压制复核失败") || lines[0].Contains("Suppression reconcile failed")),
                    "Reconcile exhaustion did not log once with its target and reason");
            }
            finally
            {
                Logger.WritesEnabled = priorWrites; Logger.LogPath = priorPath;
                if (File.Exists(path)) File.Delete(path);
            }
        }
        private static void HistoricalBudgets()
        {
            // 历史回执每个阶段最多三次 跨批次不补次数 换阶段或换回执各有自己的三次
            Type type = typeof(HardThreadStorageDomain); const string key = "fixture-history-A/live";
            for (int i = 0; i < 3; i++) { Check((bool)Invoke(type, "AttemptAllowed", key), "Historical budget stopped prematurely"); Invoke(type, "AttemptEnded", key, false); }
            for (int i = 0; i < 1000; i++) Check(!(bool)Invoke(type, "AttemptAllowed", key), "Cross-batch history budget refilled");
            Check((bool)Invoke(type, "AttemptAllowed", "fixture-history-A/gone"), "Exhausted live phase blocked the exited phase of the same journal");
            Check((bool)Invoke(type, "AttemptAllowed", "fixture-history-B/live"), "Exhausted journal blocked a different historical journal");
            const string settled = "fixture-history-C/live";
            Invoke(type, "AttemptEnded", settled, false); Invoke(type, "AttemptEnded", settled, false); Invoke(type, "AttemptEnded", settled, true);
            for (int i = 0; i < 3; i++) { Check((bool)Invoke(type, "AttemptAllowed", settled), "A settled journal kept its old failures"); Invoke(type, "AttemptEnded", settled, false); }
            Check(!(bool)Invoke(type, "AttemptAllowed", settled), "A reused key was not bounded again after it settled");
        }
        private sealed class FailedLayoutPlatform : SuppressionCore.IAutomaticLayoutPlatform
        {
            internal int Opens;
            public IntPtr Open(int pid, long creation, string name) { Opens++; return IntPtr.Zero; }
            public uint[] ReadSets(IntPtr handle) { throw new Exception("Unexpected layout read"); }
            public bool ReadAffinity(IntPtr handle, out ulong mask) { throw new Exception("Unexpected layout affinity read"); }
            public bool WriteSets(IntPtr handle, uint[] sets) { throw new Exception("Unexpected layout write"); }
            public void Close(IntPtr handle) { throw new Exception("Unexpected layout close"); }
        }
        private static void SuppressionActualRecovery()
        {
            Type type = typeof(SuppressionCore), entryType = type.GetNestedType("Entry", BindingFlags.NonPublic);
            object core = FormatterServices.GetUninitializedObject(type), entry = Activator.CreateInstance(entryType, true);
            type.GetField("sync", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(core, new object());
            entryType.GetField("AutomaticLayoutSets").SetValue(entry, new uint[] { 1 });
            entryType.GetField("Name").SetValue(entry, "fixture"); entryType.GetField("Creation").SetValue(entry, 17L);
            FieldInfo platformField = type.GetField("automaticLayoutPlatform", BindingFlags.NonPublic | BindingFlags.Static);
            object original = platformField.GetValue(null); var platform = new FailedLayoutPlatform();
            platformField.SetValue(null, platform);
            try
            {
                MethodInfo restore = type.GetMethod("RestoreAutomaticLayoutLocked", BindingFlags.NonPublic | BindingFlags.Instance);
                for (int i = 0; i < 1000; i++) Check(!(bool)restore.Invoke(core, new object[] { 101, entry }), "Failed layout reported restored");
                Check(platform.Opens == 8 && entryType.GetField("AutomaticLayoutSets").GetValue(entry) != null, "Actual retired layout path exceeded eight attempts or dropped debt");
                for (int i = 0; i < 8; i++) Invoke(type, "RecordFailureBudget", entry, "restore", false, 0L);
                MethodInfo force = null;
                foreach (MethodInfo method in type.GetMethods(BindingFlags.NonPublic | BindingFlags.Instance))
                    if (method.Name == "TryRestore" && method.GetParameters().Length == 4) force = method;
                Check(force != null && !(bool)force.Invoke(core, new object[] { 101, entry, false, null }), "Forced restoration bypassed its exhausted budget");
                PerformanceTuning.BeginRecoveryCycle(107);
                Check(!(bool)restore.Invoke(core, new object[] { 101, entry }) && platform.Opens == 9, "Real session did not resume bounded layout recovery");
            }
            finally { platformField.SetValue(null, original); }
        }
        private static void BackgroundJournalDebt()
        {
            Type type = typeof(SuppressionCore), entryType = type.GetNestedType("Entry", BindingFlags.NonPublic);
            const BindingFlags fields = BindingFlags.NonPublic | BindingFlags.Instance;
            foreach (bool stop in new[] { false, true })
            {
                long serial = stop ? 112L : 110L;
                PerformanceTuning.BeginRecoveryCycle(serial);
                var core = (SuppressionCore)FormatterServices.GetUninitializedObject(type);
                var owner = new GameAffinityJobLease();
                type.GetField("sync", fields).SetValue(core, new object());
                type.GetField("backgroundAffinityJobs", fields).SetValue(core, owner);
                FieldInfo mapField = type.GetField("map", fields), budgetsField = type.GetField("backgroundJobJournalFailures", fields);
                var map = (IDictionary)Activator.CreateInstance(mapField.FieldType);
                var budgets = (IDictionary)Activator.CreateInstance(budgetsField.FieldType);
                mapField.SetValue(core, map); budgetsField.SetValue(core, budgets);
                object entry = Activator.CreateInstance(entryType, true);
                entryType.GetField("Name").SetValue(entry, "fixture");
                entryType.GetField("Creation").SetValue(entry, 19L);
                entryType.GetField("OrigPri").SetValue(entry, 32U);
                entryType.GetField("BackgroundJobPlacement").SetValue(entry, true);
                entryType.GetField("BackgroundJobActive").SetValue(entry, true);
                entryType.GetField("BackgroundJobs").SetValue(entry, owner);
                entryType.GetField("BackgroundPid").SetValue(entry, 701);
                entryType.GetField("SqueezeAff").SetValue(entry, 1UL);
                map.Add(701, entry);
                string directory = Path.Combine(Environment.CurrentDirectory, "journal-debt-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(directory);
                string path = Path.Combine(directory, "state");
                type.GetField("journalPath", fields).SetValue(core, path);
                Func<bool> release = stop ? (Func<bool>)core.StopBackgroundAffinityJobs : core.ReleaseAllBackgroundAffinityJobs;
                try
                {
                    using (var blocker = new FileStream(path + ".tmp", FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None))
                    {
                        Check(!release() && core.BackgroundAffinityPending && core.BackgroundReleasePending,
                            "Journal failure reported clean after native ownership was neutral");
                        Check(!(bool)entryType.GetField("BackgroundJobActive").GetValue(entry)
                            && !(bool)entryType.GetField("BackgroundRestorePending").GetValue(entry), "Journal-only debt fabricated native restore work");
                        object phase = budgets[serial + "/False"];
                        FieldInfo failures = phase.GetType().GetField("Failures", fields), next = phase.GetType().GetField("NotBefore", fields);
                        for (int i = 0; i < 1000; i++) Check(!release(), "Next poll forgot failed journal completion");
                        Check((int)failures.GetValue(phase) == 1, "Journal cooldown retried file writes");
                        for (int i = 1; i < 8; i++) { next.SetValue(phase, 0L); Check(!release(), "Blocked journal write reported success"); }
                        Check((int)failures.GetValue(phase) == 8, "Journal write budget was not finite");
                        core.EnforceBackgroundAffinity = true; Check(!release(), "Blocked policy B journal reported success");
                        core.EnforceBackgroundAffinity = false;
                        Check(!release() && (int)failures.GetValue(phase) == 8, "Journal A-B-A replenished exhausted A");
                    }
                    for (int i = 0; i < 1000; i++) Check(!release(), "Exhausted journal debt resumed on ordinary poll");
                    Check(!File.Exists(path) && core.BackgroundAffinityPending, "Exhausted journal debt was forgotten");
                    PerformanceTuning.BeginRecoveryCycle(serial + 1);
                    Check(release() && File.Exists(path) && !core.BackgroundAffinityPending && !core.BackgroundReleasePending,
                        "New genuine session did not durably settle journal-only debt");
                }
                finally { if (File.Exists(path + ".tmp")) File.Delete(path + ".tmp"); if (File.Exists(path)) File.Delete(path); Directory.Delete(directory); }
            }
        }
        private sealed class StandbyControl : IStandbyMemoryControl
        {
            internal bool Fail = true; internal int Queries;
            public bool TryQuery(out StandbyMemorySnapshot snapshot)
            {
                Interlocked.Increment(ref Queries);
                snapshot = new StandbyMemorySnapshot { TotalBytes = 16UL << 30, AvailableBytes = 8UL << 30, FreeBytes = 8UL << 30 };
                return !Fail;
            }
            public bool TryPurge(Func<bool> mayContinue, out int nativeStatus) { throw new Exception("No purge permitted in fixture"); }
        }
        private static void StandbyStableCycle()
        {
            PerformanceTuning.BeginRecoveryCycle(108);
            var control = new StandbyControl(); var faulted = new AutoResetEvent(false);
            var first = new StandbyCleanerOptions(100, 100, 250); var other = new StandbyCleanerOptions(200, 100, 250);
            var runner = new StandbyCleanerRunner(new StandbyCleanerEngine(control), (generation, result, status) => faulted.Set());
            try
            {
                Check(runner.Update(1, first, () => true) && faulted.WaitOne(2000), "Standby failure did not latch");
                for (int i = 2; i < 1002; i++) Check(!runner.Update(i, first, () => true), "Worker generation refilled standby budget");
                Check(control.Queries == 1, "Exhausted standby phase queried again");
                Check(runner.Update(1002, other, () => true) && faulted.WaitOne(2000), "Material standby options did not select another phase");
                Check(!runner.Update(1003, first, () => true) && control.Queries == 2, "Standby A B A refilled old phase");
            }
            finally { Check(runner.Close(1000), "Standby worker did not stop"); }
            runner = new StandbyCleanerRunner(new StandbyCleanerEngine(control), (generation, result, status) => faulted.Set());
            try
            {
                Check(!runner.Update(1004, first, () => true), "New standby worker forgot failed cycle");
                PerformanceTuning.BeginRecoveryCycle(109);
                Check(runner.Update(1004, first, () => true) && faulted.WaitOne(2000) && control.Queries == 3, "True new session failed to admit one standby attempt");
                control.Fail = false;
                Check(runner.Update(1005, new StandbyCleanerOptions(300, 1, 250), () => true), "Healthy standby observations did not start");
                int initial = control.Queries;
                for (int i = 0; i < 300 && control.Queries < initial + 4; i++) Thread.Sleep(10);
                Check(control.Queries >= initial + 4, "Successful below-threshold samples consumed a failure budget");
            }
            finally { Check(runner.Close(1000), "Second standby worker did not stop"); faulted.Dispose(); }
        }
        private static void RecoveryOwnerReporters()
        {
            PerformanceTuning.BeginRecoveryCycle(116); Settings.UseTransientStoreForCurrentProcess();
            Type type = typeof(SuppressionCore), entryType = type.GetNestedType("Entry", BindingFlags.NonPublic);
            const BindingFlags fields = BindingFlags.NonPublic | BindingFlags.Instance;
            var core = (SuppressionCore)FormatterServices.GetUninitializedObject(type);
            type.GetField("sync", fields).SetValue(core, new object());
            FieldInfo mapField = type.GetField("map", fields);
            var map = (IDictionary)Activator.CreateInstance(mapField.FieldType); mapField.SetValue(core, map);
            object entry = Activator.CreateInstance(entryType, true);
            entryType.GetField("AutomaticLayoutSets").SetValue(entry, new uint[] { 1 });
            entryType.GetField("Name").SetValue(entry, "fixture"); entryType.GetField("Creation").SetValue(entry, 19L); map.Add(701, entry);
            FieldInfo platformField = type.GetField("automaticLayoutPlatform", BindingFlags.NonPublic | BindingFlags.Static);
            object original = platformField.GetValue(null); var platform = new FailedLayoutPlatform(); platformField.SetValue(null, platform);
            try
            {
                long now = DateTime.UtcNow.Ticks; var routes = new RecoveryRouteSet(116, () => now);
                Check(!routes.Capture("layout", core.RestoreAutomaticLayouts) && platform.Opens == 1, "Actual layout restore did not run once");
                for (int i = 0; i < 1000; i++) routes.RetryDue();
                Check(platform.Opens == 1, "Outer cooldown polling consumed native layout retries");
                for (int i = 1; i < 8; i++) { now = routes.Next; routes.RetryDue(); }
                Check(platform.Opens == 8, "Outer generic three-failure cap truncated the existing eight-attempt owner");
                for (int i = 0; i < 1000; i++) { now = routes.Next; routes.RetryDue(); }
                Check(platform.Opens == 8, "Exhausted owner reporter restarted native layout work");
                core.ObserveTargetExit(701, 19); now = routes.Next; routes.RetryDue();
                Check(platform.Opens == 9, "Read-only phase observer did not admit one verified exit phase");
                for (int i = 0; i < 7; i++) { now = routes.Next; routes.RetryDue(); }
                core.ObserveTargetExit(701, 19);
                for (int i = 0; i < 1000; i++) { now = routes.Next; routes.RetryDue(); }
                Check(platform.Opens == 16, "Repeated target exit replenished an already-exhausted exit phase");
                map.Clear(); int neutralCalls = 0; var neutral = new RecoveryRouteSet(116, () => now);
                Check(neutral.Capture("neutral-layout", () => { neutralCalls++; return core.RestoreAutomaticLayouts(); }), "Empty actual layout owner was not neutral");
                for (int i = 0; i < 1000; i++) neutral.RetryDue();
                Check(neutralCalls == 1 && platform.Opens == 16, "Neutral route repeated owner I/O");
            }
            finally { platformField.SetValue(null, original); }
        }
        // 写入途中进程退出留下的执行意图 没有恢复记录时按恢复完成结清 之后照常重新应用 有记录时不越过记录
        private static void DanglingIntentWithoutReceipt()
        {
            Settings.UseTransientStoreForCurrentProcess(); PerformanceTuning.BeginRecoveryCycle(118);
            const string action = PerformanceActionCatalog.CpuMitigations;
            string target = @"C:\SyntheticOnly\dangling.exe", other = @"C:\SyntheticOnly\owned.exe";
            var admissions = (IDictionary)typeof(ActionFailureStore).GetField("admissions", BindingFlags.NonPublic | BindingFlags.Static).GetValue(null);
            string reason;
            foreach (string item in new[] { target, other })
            {
                ActionFailureStore.BeginAutomaticCycle(action, item, "118\noff64");
                Check(ActionFailureStore.TryBeginApply(action, item, out reason), "Fixture intent was not admitted: " + reason);
                // 模拟重启 内存准入已不在 持久意图仍在 新进程开始新一轮自动阶段
                admissions.Remove(ActionFailureStore.RecordKey(action, item));
                ActionFailureStore.BeginAutomaticCycle(action, item, "119\noff64");
            }
            Check(ActionFailureStore.IsIsolated(action, target) && ActionFailureStore.IsBlocked(action, target), "Dangling intent did not isolate the target");
            var receipt = new PerformanceActionStore.Receipt { Id = action, Target = other, Original = "a", Expected = "b", Committed = true };
            string slot = PerformanceActionStore.Slot(receipt.Id, receipt.Target);
            Settings.SaveStrDurable(slot, PerformanceActionStore.Pack(receipt));
            Settings.SaveStrDurable(PerformanceActionStore.ListKey, slot);
            try
            {
                Check(!PerformanceTuning.SettleIntentWithoutReceipt(action, other) && ActionFailureStore.IsBlocked(action, other),
                    "A target with its own recovery record was settled without restoring it");
                Check(PerformanceTuning.SettleIntentWithoutReceipt(action, target) && !ActionFailureStore.IsBlocked(action, target),
                    "A dangling intent without any recovery record stayed blocked");
                Check(ActionFailureStore.IsIsolated(action, target), "Settling the intent erased the failure record before a verified apply");
                Check(ActionFailureStore.TryBeginApply(action, target, out reason) && ActionFailureStore.CompleteApply(action, target)
                    && !ActionFailureStore.IsIsolated(action, target), "Verified apply after settlement did not clear isolation: " + reason);
            }
            finally
            {
                Settings.SaveStrDurable(slot, ""); Settings.SaveStrDurable(PerformanceActionStore.ListKey, "");
                ActionFailureStore.CancelApply(action, other);
            }
        }

        private static int AutomaticFailures(string cyclePrefix)
        {
            var failures = (Dictionary<string, int>)typeof(PerformanceTuning).GetField("recoveryFailures", BindingFlags.NonPublic | BindingFlags.Static).GetValue(null);
            int total = 0;
            lock (SystemConfigurationGate.Sync)
                foreach (KeyValuePair<string, int> entry in failures) if (entry.Key.StartsWith(cyclePrefix, StringComparison.Ordinal)) total += entry.Value;
            return total;
        }

        // 用户亲手关开关算用户操作 每次操作每条回执只写一次 失败不占自动预算 成功时清零这条回执的自动失败计数
        private static void UserRestoreBudget()
        {
            PerformanceTuning.BeginRecoveryCycle(119);
            var receipt = Receipt("user", "A"); int calls = 0;
            Func<bool> fail = () => { calls++; return false; };
            using (PerformanceTuning.BeginUserRestore())
            {
                Check(!PerformanceTuning.RestoreWithBudget(receipt, 3, fail) && calls == 1, "User restore did not write once");
                // 嵌套进来的步骤沿用同一次操作 这次已经失败的回执不重复写
                using (PerformanceTuning.BeginUserRestore())
                    for (int i = 0; i < 5; i++) Check(!PerformanceTuning.RestoreWithBudget(receipt, 3, fail), "Failure reported restored");
                Check(calls == 1, "One user operation retried a failed receipt");
            }
            for (int i = 0; i < 5; i++) PerformanceTuning.RestoreWithBudget(receipt, 3, fail);
            Check(calls == 4 && AutomaticFailures("119|") == 3, "User operation consumed the automatic budget");
            using (PerformanceTuning.BeginUserRestore()) PerformanceTuning.RestoreWithBudget(receipt, 3, fail);
            Check(calls == 5, "A later user operation did not get its own write");
            for (int i = 0; i < 3; i++) PerformanceTuning.RestoreWithBudget(receipt, 3, fail);
            Check(calls == 5 && AutomaticFailures("119|") == 3, "Failed user restore cleared the exhausted automatic budget");
            // 用户恢复成功说明故障已经消失 自动计数清零 之后的自动失败从 1 开始算 照样封顶三次
            using (PerformanceTuning.BeginUserRestore())
                Check(PerformanceTuning.RestoreWithBudget(receipt, 3, () => { calls++; return true; }), "Exhausted automatic budget blocked the user restore");
            Check(calls == 6 && AutomaticFailures("119|") == 0, "Successful user restore kept the old automatic failures");
            Check(!PerformanceTuning.RestoreWithBudget(receipt, 3, fail) && calls == 7 && AutomaticFailures("119|") == 1,
                "Automatic failure after a successful user restore did not run or did not count from one");
            for (int i = 0; i < 5; i++) PerformanceTuning.RestoreWithBudget(receipt, 3, fail);
            Check(calls == 9 && AutomaticFailures("119|") == 3, "Automatic budget after a successful user restore was not bounded at three");
            PerformanceTuning.BeginRecoveryCycle(120);
            for (int i = 0; i < 5; i++) PerformanceTuning.RestoreWithBudget(receipt, 3, fail);
            Check(calls == 12, "New session did not keep the plain automatic budget");
            // 重置和卸载里的全部恢复也是用户自己点的 同样不被用完的自动预算挡住
            Settings.UseTransientStoreForCurrentProcess(); PerformanceTuning.BeginRecoveryCycle(121);
            var backend = new PrivacyBackend(); PrivacyControl.Bind(backend);
            var owned = new PerformanceActionStore.Receipt { Id = PrivacyActionCatalog.Diagnostics, Target = "reset", Original = "original", Expected = "wanted", Committed = true };
            string slot = PerformanceActionStore.Slot(owned.Id, owned.Target);
            Check(Settings.SaveStrDurable(slot, PerformanceActionStore.Pack(owned)), "Memory receipt seed failed");
            for (int i = 0; i < 5; i++) Check(!PrivacyControl.RestoreReceipt(owned), "Failed restore reported success");
            Check(backend.Writes == 3, "Automatic privacy restore ignored its budget");
            Check(PerformanceTuning.RestoreAllFailures().Count == 1 && backend.Writes == 4, "Exhausted automatic budget blocked the reset restore");
            Check(!PrivacyControl.RestoreReceipt(owned) && backend.Writes == 4, "Reset restore refilled the automatic budget");
            backend.Fail = false;
            Check(PerformanceTuning.RestoreAllFailures().Count == 0 && backend.Value == "original" && Settings.LoadStr(slot, "").Length == 0,
                "Reset restore did not finish after the fault cleared");
        }

        private sealed class FakeStandbyMemoryNative : IStandbyMemoryNative
        {
            private sealed class FakeLease : IDisposable
            {
                public void Dispose() { }
            }

            internal const ulong PageSize = 4096UL;
            internal ulong TotalPages = (16UL << 30) / PageSize;
            internal ulong ZeroPages;
            internal ulong FreePages;
            internal ulong SystemCachePages;
            internal ulong[] PriorityPages = new ulong[8];
            internal bool UnsupportedLowPriority;
            internal readonly List<int> Commands = new List<int>();

            internal void SetMb(ulong freeMb, ulong lowStandbyMb, ulong highStandbyMb, ulong systemCacheMb)
            {
                ZeroPages = 0;
                FreePages = (freeMb << 20) / PageSize;
                SystemCachePages = (systemCacheMb << 20) / PageSize;
                PriorityPages = new ulong[8];
                PriorityPages[1] = (lowStandbyMb << 20) / PageSize;
                PriorityPages[5] = (highStandbyMb << 20) / PageSize;
            }

            public bool TryGetPerformanceInfo(out StandbyPerformanceInformation information)
            {
                ulong standbyPages = 0;
                for (int i = 0; i < PriorityPages.Length; i++) standbyPages += PriorityPages[i];
                information = new StandbyPerformanceInformation
                {
                    Size = (uint)Marshal.SizeOf(typeof(StandbyPerformanceInformation)),
                    PhysicalTotal = new UIntPtr(TotalPages),
                    PhysicalAvailable = new UIntPtr(ZeroPages + FreePages + standbyPages),
                    SystemCache = new UIntPtr(SystemCachePages),
                    PageSize = new UIntPtr(PageSize)
                };
                return true;
            }

            public int QueryMemoryList(out StandbyMemoryListInformation information, out int returnedBytes)
            {
                information = new StandbyMemoryListInformation
                {
                    ZeroPageCount = new UIntPtr(ZeroPages),
                    FreePageCount = new UIntPtr(FreePages),
                    PageCountByPriority = new UIntPtr[8],
                    RepurposedPagesByPriority = new UIntPtr[8]
                };
                for (int i = 0; i < 8; i++)
                {
                    information.PageCountByPriority[i] = new UIntPtr(PriorityPages[i]);
                }
                returnedBytes = Marshal.SizeOf(typeof(StandbyMemoryListInformation));
                return 0;
            }

            public bool TryAcquirePurgePrivilege(out IDisposable lease)
            {
                lease = new FakeLease();
                return true;
            }

            public int SetSystemInformation(int informationClass, ref int command, int length)
            {
                Commands.Add(command);
                if (informationClass != StandbyMemoryControl.MemoryListInformationClass || length != 4)
                    return -1073741811;
                if (command == StandbyMemoryControl.PurgeLowPriorityStandbyCommand)
                {
                    if (UnsupportedLowPriority) return -1073741822;
                    for (int i = 0; i <= 4; i++)
                    {
                        FreePages += PriorityPages[i];
                        PriorityPages[i] = 0;
                    }
                    return 0;
                }
                if (command == StandbyMemoryControl.PurgeStandbyCommand)
                {
                    for (int i = 0; i < 8; i++)
                    {
                        FreePages += PriorityPages[i];
                        PriorityPages[i] = 0;
                    }
                    return 0;
                }
                return -1073741811;
            }
        }

        private static void StandbyMemoryControlContracts()
        {
            var native = new FakeStandbyMemoryNative();
            var control = new StandbyMemoryControl(native);
            var engine = new StandbyCleanerEngine(control);
            var options = new StandbyCleanerOptions(1024, 1024, 250);

            // SystemCache 很大但真实 Standby 低于阈值时，ListBytes 必须等于 StandbyBytes，不能误清理抖动
            native.SetMb(100, 150, 50, 6144);
            StandbyMemorySnapshot snapshot;
            Check(control.TryQuery(out snapshot) && snapshot != null, "Standby query failed");
            Check(snapshot.StandbyBytes == (200UL << 20), "StandbyBytes mismatch");
            Check(snapshot.LowPriorityStandbyBytes == (150UL << 20), "LowPriorityStandbyBytes mismatch");
            Check(snapshot.ListBytes == snapshot.StandbyBytes, "ListBytes must equal StandbyBytes rather than SystemCache");
            int status;
            Check(engine.Poll(options, () => true, out snapshot, out status) == StandbyCleanerResult.BelowThreshold
                && native.Commands.Count == 0, "Large SystemCache falsely triggered standby purge");

            // 低优先级待机页足以解除内存压力时只发 command=5，保留 5..7 级游戏页
            native.Commands.Clear();
            native.SetMb(200, 1200, 600, 2000);
            Check(engine.Poll(options, () => true, out snapshot, out status) == StandbyCleanerResult.Purged && status == 0,
                "Low-priority standby purge failed");
            Check(native.Commands.Count == 1 && native.Commands[0] == StandbyMemoryControl.PurgeLowPriorityStandbyCommand,
                "Background purge did not prefer command=5 or unnecessarily fell back to command=4");
            Check(native.PriorityPages[5] == ((600UL << 20) / FakeStandbyMemoryNative.PageSize),
                "Priority 5-7 standby pages were not preserved");

            // 低优先级待机页不足以解除压力时，先试 command=5 再回退 command=4
            native.Commands.Clear();
            native.SetMb(100, 100, 1500, 2000);
            Check(engine.Poll(options, () => true, out snapshot, out status) == StandbyCleanerResult.Purged && status == 0,
                "Fallback standby purge failed");
            Check(native.Commands.Count == 2
                && native.Commands[0] == StandbyMemoryControl.PurgeLowPriorityStandbyCommand
                && native.Commands[1] == StandbyMemoryControl.PurgeStandbyCommand,
                "Insufficient low-priority purge did not fall back from command=5 to command=4");

            // command=5 不被系统支持时自动回退 command=4
            native.Commands.Clear();
            native.UnsupportedLowPriority = true;
            native.SetMb(100, 1200, 300, 2000);
            Check(control.TryPurge(() => true, out status) && status == 0
                && native.Commands.Count == 2
                && native.Commands[0] == StandbyMemoryControl.PurgeLowPriorityStandbyCommand
                && native.Commands[1] == StandbyMemoryControl.PurgeStandbyCommand,
                "Unsupported command=5 did not fall back cleanly to command=4");

            // 直接调用 TryPurge（无 options）时：低优先级可释放则保留高优先级；低优先级为 0 时回退全量清理
            native.UnsupportedLowPriority = false;
            native.Commands.Clear();
            native.SetMb(100, 400, 600, 1000);
            Check(control.TryPurge(() => true, out status) && status == 0
                && native.Commands.Count == 1 && native.Commands[0] == StandbyMemoryControl.PurgeLowPriorityStandbyCommand,
                "Direct TryPurge did not preserve priority 5-7 pages when low-priority pages were reclaimed");
            native.Commands.Clear();
            native.SetMb(100, 0, 600, 1000);
            Check(control.TryPurge(() => true, out status) && status == 0
                && native.Commands.Count == 2
                && native.Commands[0] == StandbyMemoryControl.PurgeLowPriorityStandbyCommand
                && native.Commands[1] == StandbyMemoryControl.PurgeStandbyCommand,
                "Direct TryPurge with zero low-priority standby did not fall back to command=4");
        }

        private static void SystemEnhancementLiveResolution()
        {
            Func<string> prevBoot = PerformanceTuning.BootForTest;
            Func<bool> prevCpuSup = PerformanceTuning.CpuMitigationsSupportedForTest;
            Func<SystemEnhancementPart, EnhancementLiveEffect> prevLive = SystemEnhancementLiveState.ReadForTest;
            Func<string> prevWake = SystemEnhancementLiveState.TransitionStampForTest;
            try
            {
                Settings.UseTransientStoreForCurrentProcess();
                PerformanceTuning.ResetForTest();
                string boot1 = BootSessionIdentity.Create(new Guid("12345678-1234-1234-1234-1234567890ab"), 10);
                string wakeBefore = SystemEnhancementLiveState.FormatTransitionStamp(0UL, 0UL);
                string wakeAfter = SystemEnhancementLiveState.FormatTransitionStamp(5000000UL, 123456UL);

                PerformanceTuning.BootForTest = () => boot1;
                PerformanceTuning.CpuMitigationsSupportedForTest = () => true;
                SystemEnhancementLiveState.TransitionStampForTest = () => wakeBefore;
                SystemEnhancementLiveState.ReadForTest = part => EnhancementLiveEffect.Inactive;

                Settings.SaveStr("EnvVbsPartsV1", "7");
                Settings.SaveStr("EnvMultimediaPartsV1", "1");
                Settings.Save("EnvCpuMitigationsV1", false);
                Settings.Save("EnvAudioIdleV1", true);

                foreach (string prefix in new[] { "EnvEnhancementV1.MemoryIntegrity", "EnvEnhancementV1.Hypervisor", "EnvEnhancementV1.NetworkThrottling", "EnvAudioIdleV1" })
                {
                    Settings.SaveStr(prefix + "State", "configured");
                    Settings.SaveStr(prefix + "Boot", boot1);
                    Settings.SaveStr(prefix + "Wake", wakeBefore);
                }

                // 1) 同一次开机且尚未唤醒：保持 pending-reboot；即使注册表先写入，AudioIdle/Multimedia 在唤醒前也不能抢跳 ready
                var obs = PerformanceTuning.ReadSystemEnhancements();
                Check(obs[(int)SystemEnhancementPart.MemoryIntegrity].State == "pending-reboot", "MemoryIntegrity did not stay pending-reboot before wake");
                Check(obs[(int)SystemEnhancementPart.Hypervisor].State == "pending-reboot", "Hypervisor did not stay pending-reboot before wake");
                Check(obs[(int)SystemEnhancementPart.AudioIdle].State == "pending-reboot", "AudioIdle did not stay pending-reboot before wake");
                Check(obs[(int)SystemEnhancementPart.NetworkThrottling].State == "pending-reboot", "NetworkThrottling did not stay pending-reboot before wake");

                SystemEnhancementLiveState.ReadForTest = part => EnhancementLiveEffect.Active;
                obs = PerformanceTuning.ReadSystemEnhancements();
                Check(obs[(int)SystemEnhancementPart.MemoryIntegrity].State == "ready", "Kernel-live MemoryIntegrity did not resolve ready when active");
                Check(obs[(int)SystemEnhancementPart.AudioIdle].State == "pending-reboot", "AudioIdle jumped to ready before boot/wake transition");
                Check(obs[(int)SystemEnhancementPart.NetworkThrottling].State == "pending-reboot", "NetworkThrottling jumped to ready before boot/wake transition");

                // 2) 模拟快速启动（BootId 不变，但 BootTimeBias/LastWakeTime 变化）：Inactive 转 not-effective，Active 转 ready
                SystemEnhancementLiveState.TransitionStampForTest = () => wakeAfter;
                SystemEnhancementLiveState.ReadForTest = part => EnhancementLiveEffect.Inactive;
                obs = PerformanceTuning.ReadSystemEnhancements();
                Check(obs[(int)SystemEnhancementPart.MemoryIntegrity].State == "not-effective", "MemoryIntegrity stayed pending-reboot after Fast Startup");
                Check(obs[(int)SystemEnhancementPart.Hypervisor].State == "not-effective", "Hypervisor stayed pending-reboot after Fast Startup");
                Check(obs[(int)SystemEnhancementPart.AudioIdle].State == "not-effective", "AudioIdle stayed pending-reboot after Fast Startup");
                Check(obs[(int)SystemEnhancementPart.NetworkThrottling].State == "not-effective", "NetworkThrottling stayed pending-reboot after Fast Startup");

                SystemEnhancementLiveState.ReadForTest = part => EnhancementLiveEffect.Active;
                obs = PerformanceTuning.ReadSystemEnhancements();
                Check(obs[(int)SystemEnhancementPart.AudioIdle].State == "ready", "AudioIdle did not resolve ready after Fast Startup");
                Check(obs[(int)SystemEnhancementPart.NetworkThrottling].State == "ready", "NetworkThrottling did not resolve ready after Fast Startup");

                // 3) !requested 恢复路径：restore-pending-reboot 在未生效时保持等待且不误变成 restore-failed，确认 Inactive 后转为 restored
                Settings.SaveStr("EnvVbsPartsV1", "0");
                Settings.SaveStr("EnvMultimediaPartsV1", "0");
                Settings.Save("EnvAudioIdleV1", false);
                SystemEnhancementLiveState.TransitionStampForTest = () => wakeAfter;
                foreach (string prefix in new[] { "EnvEnhancementV1.MemoryIntegrity", "EnvEnhancementV1.NetworkThrottling", "EnvAudioIdleV1" })
                {
                    Settings.SaveStr(prefix + "State", "restored");
                    Settings.SaveStr(prefix + "Boot", boot1);
                    Settings.SaveStr(prefix + "Wake", wakeAfter);
                }
                SystemEnhancementLiveState.ReadForTest = part => EnhancementLiveEffect.Active;
                obs = PerformanceTuning.ReadSystemEnhancements();
                Check(obs[(int)SystemEnhancementPart.MemoryIntegrity].State == "restore-pending-reboot", "Disabled MemoryIntegrity falsely left restore-pending-reboot while still active");
                Check(obs[(int)SystemEnhancementPart.NetworkThrottling].State == "restore-pending-reboot", "Disabled NetworkThrottling falsely left restore-pending-reboot");
                Check(obs[(int)SystemEnhancementPart.AudioIdle].State == "restore-pending-reboot", "Disabled AudioIdle falsely left restore-pending-reboot");

                SystemEnhancementLiveState.ReadForTest = part => EnhancementLiveEffect.Inactive;
                obs = PerformanceTuning.ReadSystemEnhancements();
                Check(obs[(int)SystemEnhancementPart.MemoryIntegrity].State == "restored", "Disabled MemoryIntegrity did not resolve restored when kernel Inactive");
                Check(obs[(int)SystemEnhancementPart.NetworkThrottling].State == "restore-pending-reboot", "Registry restore jumped to restored before boot/wake transition");

                string wakeAfterRestore = SystemEnhancementLiveState.FormatTransitionStamp(9000000UL, 222222UL);
                SystemEnhancementLiveState.TransitionStampForTest = () => wakeAfterRestore;
                obs = PerformanceTuning.ReadSystemEnhancements();
                Check(obs[(int)SystemEnhancementPart.NetworkThrottling].State == "restored", "Disabled NetworkThrottling stuck in restore-pending-reboot after Fast Startup");
                Check(obs[(int)SystemEnhancementPart.AudioIdle].State == "restored", "Disabled AudioIdle stuck in restore-pending-reboot after Fast Startup");
                var bundle = PerformanceTuning.ReadEnvironmentBundle(obs);
                Check(!bundle.RestartRequired && bundle.State == "off", "Environment bundle still reported pending restart or restore-failed after restore confirmation");

                // 4) 行 152 保护：!requested 但 state 残留 configured 时，若实际已 Inactive 不应误报 restore-failed
                Settings.SaveStr("EnvEnhancementV1.HypervisorState", "configured");
                Settings.SaveStr("EnvEnhancementV1.HypervisorBoot", boot1);
                Settings.SaveStr("EnvEnhancementV1.HypervisorWake", wakeAfterRestore);
                obs = PerformanceTuning.ReadSystemEnhancements();
                Check(obs[(int)SystemEnhancementPart.Hypervisor].State == "off", "Inactive unrequested part falsely turned into restore-failed");

                // 5) 纯判定函数验证：Hypervisor / AudioIdle / Multimedia / VBS 策略锁定
                Check(SystemEnhancementLiveState.ResolveHypervisorEffect(new byte[] { 1, 0, 0 }, true, "off", false) == EnhancementLiveEffect.Active, "Absent hypervisor must be Active");
                Check(SystemEnhancementLiveState.ResolveHypervisorEffect(new byte[] { 1, 0, 1 }, true, "off", false) == EnhancementLiveEffect.Inactive, "Real host with active hypervisor must resolve Inactive");
                Check(SystemEnhancementLiveState.ResolveHypervisorEffect(new byte[] { 1, 0, 1 }, true, "off", true) == EnhancementLiveEffect.Unknown, "VM guest with BCD off must preserve Unknown safety");
                Check(SystemEnhancementLiveState.ResolveHypervisorEffect(new byte[] { 1, 0, 1 }, true, "auto", true) == EnhancementLiveEffect.Inactive, "Active hypervisor with BCD auto must resolve Inactive");

                Check(SystemEnhancementLiveState.EvaluateAudioIdle(new[] { "b:AAAAAA==" }, 4) == EnhancementLiveEffect.Active, "Zeroed AudioIdle with running Audiosrv must be Active");
                Check(SystemEnhancementLiveState.EvaluateAudioIdle(new[] { "b:AQAAAA==" }, 4) == EnhancementLiveEffect.Inactive, "Non-zero AudioIdle must be Inactive");
                Check(SystemEnhancementLiveState.EvaluateMultimediaTargets(new[] { "s:High", "d:6" }, new[] { "s:High", "d:6" }, 4) == EnhancementLiveEffect.Active, "Matching MMCSS targets must be Active");
                Check(SystemEnhancementLiveState.EvaluateMultimediaTargets(new[] { "s:High", "d:2" }, new[] { "s:High", "d:6" }, 4) == EnhancementLiveEffect.Inactive, "Mismatched MMCSS target must be Inactive");
                Check(SystemEnhancementLiveState.EvaluateMultimediaTargets(new[] { "s:High", "d:6" }, new[] { "s:High", "d:6" }, 1) == EnhancementLiveEffect.Inactive, "Stopped MMCSS service must be Inactive");

                Check(VbsTweak.ClassifyBlockedState(VbsParts.MemoryIntegrity, -1, 1, -1, 0, 0) == "policy-forced", "HVCI policy==1 must report policy-forced");
                Check(VbsTweak.ClassifyBlockedState(VbsParts.MemoryIntegrity, -1, 3, -1, 0, 0) == null, "HVCI policy==3 (NotConfigured) must not block");
                Check(VbsTweak.ClassifyBlockedState(VbsParts.VirtualizationSecurity, -1, -1, 1, 0, 0) == "policy-forced", "RequirePlatformSecurityFeatures > 0 must report policy-forced");
            }
            finally
            {
                PerformanceTuning.BootForTest = prevBoot;
                PerformanceTuning.CpuMitigationsSupportedForTest = prevCpuSup;
                SystemEnhancementLiveState.ReadForTest = prevLive;
                SystemEnhancementLiveState.TransitionStampForTest = prevWake;
                PerformanceTuning.ResetForTest();
            }
        }

        private static void IrqAndMsiRobustness()
        {
            var ia = new InterruptAttribution();
            ia.SetTimingForTest(1.0, 1000000L);
            ia.AddModuleForTest(0x1000UL, 0x2000UL, "nvlddmkm.sys");
            IntPtr userData = Marshal.AllocHGlobal(16);
            try
            {
                Marshal.WriteInt64(userData, 0, 100L);
                Marshal.WriteInt64(userData, 8, 0x1100L);
                var rec = new Native.EventRecord();
                rec.EventHeader.ProviderId = new Guid("ce1dbfb4-137e-4da6-87b0-3f59aa102cbc");
                rec.EventHeader.EventDescriptor.Opcode = 68;
                rec.EventHeader.Flags = 0x0240; // 64-bit + EVENT_HEADER_FLAG_PROCESSOR_INDEX (0x0200)
                rec.EventHeader.TimeStamp = 150L;
                rec.UserDataLength = 16;
                rec.UserData = userData;

                rec.BufferContext = 3u;
                ia.RecordEventForTest(ref rec);
                rec.BufferContext = 64u;
                ia.RecordEventForTest(ref rec);
                rec.BufferContext = 65u;
                ia.RecordEventForTest(ref rec);
                rec.BufferContext = 128u;
                ia.RecordEventForTest(ref rec);

                // 未设 0x0200 时仅低 8 位是 ProcessorNumber，高位 Alignment 不得污染核心编号
                rec.EventHeader.Flags = 0x0040;
                rec.BufferContext = (0x08u << 8) | 5u;
                Check(InterruptAttribution.ProcessorIndex(ref rec) == 5, "Legacy BufferContext alignment polluted ProcessorIndex");
                ia.RecordEventForTest(ref rec);

                List<DriverInterrupt> folded = ia.FoldDriversForTest();
                Check(folded.Count == 1, "Folded driver count mismatch");
                DriverInterrupt drv = folded[0];
                Check(drv.Dpc == 5 && drv.CpuMask == ((1UL << 3) | (1UL << 5)) && drv.CpuMaskTruncated,
                    "Low 64-bit mask or truncation flag mismatch");
                Check(drv.HasProcessor(3) && drv.HasProcessor(5) && drv.HasProcessor(64) && drv.HasProcessor(65) && drv.HasProcessor(128) && !drv.HasProcessor(66),
                    "Processors >= 64 lost attribution bits");
                Check(drv.CpuMaskText() == "3,5,64-65,128", "Multi-word CpuMaskText mismatch: " + drv.CpuMaskText());
            }
            finally
            {
                Marshal.FreeHGlobal(userData);
            }

            // MsiModeTweak 缺失 MSISupported 或缺失键时应安全跳过且不误判为已禁用
            var missingValue = MsiModeTweak.BuildCandidate("PCI\\VEN_10DE&DEV_2860\\0", "oem.inf;GPU A;", null, true, null);
            var missingKey = MsiModeTweak.BuildCandidate("PCI\\VEN_1002&DEV_150E\\0", "oem.inf;GPU B", "Friendly B", false, null);
            var enabled = MsiModeTweak.BuildCandidate("PCI\\VEN_8086&DEV_56A0\\0", "GPU C", null, true, 1);
            var disabled = MsiModeTweak.BuildCandidate("PCI\\VEN_10DE&DEV_2684\\0", "oem.inf;GPU D", null, true, 0);
            Check(missingValue.HasKey && !missingValue.Value.HasValue && missingValue.Description == "GPU A", "Missing MSISupported candidate malformed");
            Check(!missingKey.HasKey && !missingKey.Value.HasValue && missingKey.Description == "Friendly B", "Missing MSI key candidate malformed");
            List<MsiModeTweak.Candidate> foundDisabled = MsiModeTweak.DisabledFrom(new[] { missingValue, missingKey, enabled, disabled });
            Check(foundDisabled.Count == 1 && foundDisabled[0].InstanceId == disabled.InstanceId,
                "DisabledFrom must only include explicit MSISupported=0");
        }

        private static int Main()
        {
            try { Settings.UseTransientStoreForCurrentProcess(); Logger.WritesEnabled = false;
                SharedBudget(); AutomaticPhaseCycle(); PrivacyReceipt(); SuppressionPhases(); ReconcileLogsOnlyExhaustion(); HistoricalBudgets(); SuppressionActualRecovery(); StandbyStableCycle(); BackgroundJournalDebt(); RecoveryOwnerReporters(); DanglingIntentWithoutReceipt();
                UserRestoreBudget(); StandbyMemoryControlContracts(); SystemEnhancementLiveResolution(); IrqAndMsiRobustness();
                Console.WriteLine("PASS ConsumerRecoveryChecks checks=" + checks + " production_methods=true transient_settings=true native_writes=0 product_started=false"); return 0; }
            catch (Exception error) { Console.Error.WriteLine(error); return 1; }
        }
    }
}
