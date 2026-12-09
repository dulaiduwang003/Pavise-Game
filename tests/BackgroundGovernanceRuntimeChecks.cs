using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.IO;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Text;

namespace PaviseApp
{
    internal static class BackgroundGovernanceRuntimeChecks
    {
        private static int checks;
        internal static int PriorityQueries;
        private static void Check(bool pass, string message) { checks++; if (!pass) throw new InvalidOperationException(message); }
        private static int RunPriorityWorker()
        {
            IntPtr self = new IntPtr(-1);
            Console.WriteLine("ready");
            string line;
            while ((line = Console.ReadLine()) != null && line != "exit")
            {
                string[] request = line.Split(' ');
                bool ok = request[0] == "priority" ? Native.SetPriorityClass(self, uint.Parse(request[1]))
                    : request[0] == "spin" ? Spin(int.Parse(request[1]))
                    : request[0] == "boost" ? Native.TrySetBoostDisabled(self, request[1] == "1")
                    : Native.RestorePowerThrottling(self, int.Parse(request[1]), int.Parse(request[2]));
                Console.WriteLine(ok ? "ok" : "error " + System.Runtime.InteropServices.Marshal.GetLastWin32Error());
            }
            return 0;
        }

        // 让受测进程自己占用一段 CPU 模拟被改回普通档后仍在忙的后台
        private static bool Spin(int milliseconds)
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            long sink = 0;
            while (watch.ElapsedMilliseconds < milliseconds) sink += watch.ElapsedTicks & 1;
            return sink >= 0;
        }

        private static void OrdinaryIdleReapply()
        {
            const long Second = TimeSpan.TicksPerSecond;
            Check(!SuppressionCore.OrdinaryReapplyBusy(0, 0, Second, Second), "The first audit must only record a CPU baseline");
            Check(SuppressionCore.OrdinaryReapplyBusy(0, Second, Second * 6 / 100, 2 * Second), "A process using 6% of a core was considered inactive");
            Check(SuppressionCore.OrdinaryReapplyBusy(0, Second, Second / 20, 2 * Second), "A process at the 5% threshold was considered inactive");
            Check(!SuppressionCore.OrdinaryReapplyBusy(0, Second, Second * 4 / 100, 2 * Second), "A nearly idle process was considered busy");
            foreach (uint changed in new[] { 0x4000u, 0x20u, 0x8000u })
                Check(SuppressionCore.OrdinaryReapplyAllowed(changed), "Eligible priority excluded from busy reapply: 0x" + changed.ToString("X"));
            foreach (uint kept in new[] { 0x40u, 0x80u, 0x100u, 0u })
                Check(!SuppressionCore.OrdinaryReapplyAllowed(kept), "Idle, high, realtime or unreadable priority was eligible for reapply: 0x" + kept.ToString("X"));
            Check(!SuppressionCore.OrdinaryReapplyBusy(5 * Second, Second, Second, 2 * Second), "A CPU counter that went backwards was trusted");
            Check(!SuppressionCore.OrdinaryReapplyBusy(0, 2 * Second, Second, 2 * Second), "A zero-length interval was trusted");

            int occurrence = 0;
            foreach (uint changed in new[] { 32u, 128u })
            {
                using (var worker = new OwnedWorker())
                {
                    var core = new SuppressionCore(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "reapply-" + occurrence++ + ".state"));
                    worker.Change("priority 32");
                    Acquire(core, worker);
                    Check(Native.GetPriorityClass(worker.Handle) == 64, "Reapply fixture did not start at Idle");
                    worker.Change("priority " + changed);
                    int before = PriorityQueries;
                    Check(core.Reconcile(worker.Pid, worker.Name, SuppressReason.Background, true), "Baseline audit lost the process");
                    Check(PriorityQueries == before, "Baseline audit queried native priority " + (PriorityQueries - before) + " times");
                    Check(Native.GetPriorityClass(worker.Handle) == changed, "The baseline audit rewrote priority before measuring CPU use");
                    Thread.Sleep(100);
                    before = PriorityQueries;
                    Check(core.Reconcile(worker.Pid, worker.Name, SuppressReason.Background, true), "Idle audit lost the process");
                    Check(PriorityQueries == before, "Inactive worker triggered a native priority query");
                    worker.Change("spin 400");
                    before = PriorityQueries;
                    Check(core.Reconcile(worker.Pid, worker.Name, SuppressReason.Background, true), "Busy audit lost the process");
                    Check(PriorityQueries == before + 1, "Busy worker did not get exactly one native priority query");
                    uint expected = changed == 32u ? 64u : changed;
                    Check(Native.GetPriorityClass(worker.Handle) == expected,
                        "Busy process changed to 0x" + changed.ToString("X") + " ended at 0x" + Native.GetPriorityClass(worker.Handle).ToString("X"));
                    Check(core.Release(worker.Pid, SuppressReason.Background), "Reapply fixture did not release");
                    Check(Native.GetPriorityClass(worker.Handle) == (changed == 32u ? 32u : changed), "Release after reapply did not restore the original priority");
                }
            }
        }

        private sealed class OwnedWorker : IDisposable
        {
            private readonly Process process;
            internal readonly string Name;
            internal readonly long Birth;
            internal int Pid { get { return process.Id; } }
            internal IntPtr Handle { get { return process.Handle; } }

            internal OwnedWorker()
            {
                var info = new ProcessStartInfo(typeof(BackgroundGovernanceRuntimeChecks).Assembly.Location, "--priority-worker");
                info.UseShellExecute = false;
                info.CreateNoWindow = true;
                info.WindowStyle = ProcessWindowStyle.Hidden;
                info.RedirectStandardInput = true;
                info.RedirectStandardOutput = true;
                process = Process.Start(info);
                try
                {
                    Check(process.StandardOutput.ReadLine() == "ready", "Owned process failed to start");
                    Name = Native.ImageName(Handle);
                    long cpu;
                    ulong io;
                    Check(Name != null && Native.QueryProcessSample(Handle, out Birth, out cpu, out io) && Birth > 0, "Owned process identity unreadable");
                }
                catch { Dispose(); throw; }
            }

            internal void Change(string command)
            {
                process.StandardInput.WriteLine(command);
                string result = process.StandardOutput.ReadLine();
                Check(result == "ok", "Owned process could not set " + command + " " + result);
            }

            internal void CheckPower(int wantedControl, int wantedState, string stage)
            {
                int control = -1, state = -1;
                bool matched = false;
                for (int attempt = 0; attempt < 40; attempt++)
                {
                    if (Native.TryQueryPowerThrottling(Handle, out control, out state)
                        && control == wantedControl && state == wantedState)
                    {
                        matched = true;
                        break;
                    }
                    Thread.Sleep(5);
                }
                Check(matched, stage + " wanted " + wantedControl + "/" + wantedState + " got " + control + "/" + state);
            }

            public void Dispose()
            {
                try
                {
                    if (process.HasExited) return;
                    process.StandardInput.WriteLine("exit");
                    if (!process.WaitForExit(2000)) process.Kill();
                }
                finally { process.Dispose(); }
            }
        }

        private static void Acquire(SuppressionCore core, OwnedWorker worker)
        {
            CheckAcquired(core, worker, core.Acquire(worker.Pid, worker.Name, SuppressReason.Background, null,
                SuppressionLevel.Isolated, worker.Birth));
        }

        private static void CheckAcquired(SuppressionCore core, OwnedWorker worker, AcquireResult result)
        {
            Check(result == AcquireResult.NewlyThrottled, "Native ordinary acquire failed: " + core.LastApplyError);
            Check(Native.QueryIoPriority(worker.Handle) == 0 && Native.QueryPagePriority(worker.Handle) == 1, "Native ordinary I/O and memory priorities were not applied");
        }

        private static void Release(SuppressionCore core, OwnedWorker worker)
        {
            Check(core.ReleaseIfCreation(worker.Pid, SuppressReason.Background, worker.Birth) && !core.BackgroundReleasePending,
                "Native ordinary release failed: " + core.LastApplyError);
        }

        private static int RestartedController(string[] args)
        {
            int pid = int.Parse(args[1]);
            long birth = long.Parse(args[2]);
            string journal = args[3];
            IntPtr handle = Native.OpenProcess(0x1000, false, pid);
            if (handle == IntPtr.Zero) throw new InvalidOperationException("Restarted controller could not open its fixture");
            string name;
            try
            {
                Check(Native.QueryProcessIdentityState(handle, birth) == 0, "Restarted controller saw a different target identity");
                name = Native.ImageName(handle);
            }
            finally { Native.CloseHandle(handle); }
            var core = new SuppressionCore(journal);
            Check(core.Acquire(pid, name, SuppressReason.Background, null, SuppressionLevel.Isolated, birth) == AcquireResult.NewlyThrottled,
                "Restarted controller failed to apply ordinary governance: " + core.LastApplyError);
            return 0;
        }

        private static void StartRestartedController(OwnedWorker worker, string journal)
        {
            string arguments = "--restart-controller " + worker.Pid + " " + worker.Birth + " \"" + journal + "\"";
            var info = new ProcessStartInfo(typeof(BackgroundGovernanceRuntimeChecks).Assembly.Location, arguments);
            info.UseShellExecute = false;
            info.CreateNoWindow = true;
            info.WindowStyle = ProcessWindowStyle.Hidden;
            info.RedirectStandardError = true;
            using (Process controller = Process.Start(info))
            {
                if (!controller.WaitForExit(15000))
                {
                    controller.Kill();
                    throw new InvalidOperationException("Restarted controller timed out");
                }
                Check(controller.ExitCode == 0, controller.StandardError.ReadToEnd());
            }
        }

        private static void NativeOrdinaryValues()
        {
            int occurrence = 0;
            foreach (uint raised in new[] { 32u, 128u })
            {
                using (var worker = new OwnedWorker())
                {
                    string journal = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "ordinary-" + occurrence++ + ".state");
                    var core = new SuppressionCore(journal);
                    worker.Change("priority " + (raised == 32u ? 128u : 32u));
                    worker.Change("boost 0");
                    if (Native.PowerThrottlingSupported)
                    {
                        worker.Change("qos 0 0");
                        worker.CheckPower(0, 0, "Original QoS");
                    }
                    Acquire(core, worker);
                    Check(Native.GetPriorityClass(worker.Handle) == 64, "First apply did not write Idle");
                    bool timerSupported = Native.PowerThrottlingSupported && Native.EcoQoSWantMask(true) == 5;
                    if (timerSupported) worker.CheckPower(5, 5, "First apply");
                    worker.Change("priority " + raised);
                    worker.Change("boost 1");
                    for (int audit = 0; audit < 4; audit++)
                    {
                        Check(core.Reconcile(worker.Pid, worker.Name, SuppressReason.Background, true), "Native audit lost the suppressed process");
                        Check(Native.GetPriorityClass(worker.Handle) == raised, "Audit rewrote the process's own CPU priority");
                        Check(Native.QueryBoostDisabled(worker.Handle) == 1, "Audit rewrote the process's own boost");
                    }
                    if (timerSupported)
                    {
                        worker.Change("qos 5 1");
                        worker.CheckPower(5, 1, "Software disabled the timer seal");
                        Check(core.Reconcile(worker.Pid, worker.Name, SuppressReason.Background, true), "Timer audit lost the suppressed process");
                        worker.CheckPower(5, 1, "Audit leaves timer bit changed by software");
                        worker.Change("qos 4 0");
                        worker.CheckPower(4, 0, "Software cleared Eco bit");
                        Check(core.Reconcile(worker.Pid, worker.Name, SuppressReason.Background, true), "Eco correction lost the suppressed process");
                        worker.CheckPower(5, 1, "Correction preserves freshly read timer control and state");
                        worker.Change("qos 0 0");
                        worker.CheckPower(0, 0, "Software removed timer control");
                        Check(core.Reconcile(worker.Pid, worker.Name, SuppressReason.Background, true), "Second Eco correction lost the suppressed process");
                        worker.CheckPower(1, 1, "Correction must leave timer control absent");
                        worker.Change("qos 5 1");
                        worker.CheckPower(5, 1, "Software set the timer control before release");
                    }
                    Release(core, worker);
                    Check(Native.GetPriorityClass(worker.Handle) == raised, "Release overwrote the process's own CPU priority");
                    Check(Native.QueryBoostDisabled(worker.Handle) == 1, "Release overwrote the process's own boost");
                    if (timerSupported) worker.CheckPower(4, 0, "Release preserves externally changed timer state");
                }
            }

            using (var worker = new OwnedWorker())
            {
                string journal = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "ordinary-retained.state");
                var core = new SuppressionCore(journal);
                worker.Change("priority 128");
                bool timerSupported = Native.PowerThrottlingSupported && Native.EcoQoSWantMask(true) == 5;
                if (timerSupported)
                {
                    worker.Change("qos 4 0");
                    worker.CheckPower(4, 0, "Original controlled timer bit");
                }
                Acquire(core, worker);
                Check(Native.GetPriorityClass(worker.Handle) == 64, "First apply did not leave Idle");
                if (timerSupported) worker.CheckPower(5, 5, "Original controlled timer bit was sealed");
                Release(core, worker);
                Check(Native.GetPriorityClass(worker.Handle) == 128, "Release did not restore owned Idle priority");
                if (timerSupported) worker.CheckPower(4, 0, "Release did not restore owned timer bit");
                Acquire(core, worker);
                Check(Native.GetPriorityClass(worker.Handle) == 64, "Reacquire after an identity-scoped exemption did not rewrite restored CPU priority");
                if (timerSupported) worker.CheckPower(5, 5, "Reacquire after an identity-scoped exemption did not reseal the restored timer");
                Release(core, worker);
                if (timerSupported) worker.CheckPower(4, 0, "Second release did not restore the timer bit");

                Check(!File.Exists(journal) && !File.Exists(journal + ".once"),
                    "A clean release must settle recovery without a persistent first-write list");
                StartRestartedController(worker, journal);
                Check(Native.GetPriorityClass(worker.Handle) == 64, "A new game controller must get an in-memory first write");
                if (timerSupported) worker.CheckPower(5, 5, "A new game controller must seal the timer");
                for (int recover = 0; recover < 20 && File.Exists(journal); recover++)
                {
                    SuppressionCore.HealFromCrash(journal);
                    if (File.Exists(journal)) Thread.Sleep(10);
                }
                Check(!File.Exists(journal), "Interrupted controller recovery did not settle");
                Check(Native.GetPriorityClass(worker.Handle) == 128, "Ownership journal did not restore Idle after controller exit");
                if (timerSupported) worker.CheckPower(4, 0, "Ownership journal did not restore timer after controller exit");
                var afterCrash = new SuppressionCore(journal);
                Acquire(afterCrash, worker);
                Check(Native.GetPriorityClass(worker.Handle) == 64, "The next game after recovery did not get a first CPU attempt");
                if (timerSupported) worker.CheckPower(5, 5, "The next game after recovery did not get a first timer attempt");
                Release(afterCrash, worker);
            }
        }

        private static void NativeOrdinarySessionsAndRelease()
        {
            bool timerSupported = Native.PowerThrottlingSupported && Native.EcoQoSWantMask(true) == 5;
            foreach (bool cpuChanged in new[] { false, true })
            foreach (bool timerChanged in new[] { false, true })
            using (var worker = new OwnedWorker())
            {
                string journal = Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                    "ordinary-round-" + cpuChanged + "-" + timerChanged + ".state");
                foreach (string suffix in new[] { ".once", ".once.tmp", ".once.stale.bak" })
                    File.WriteAllText(journal + suffix, "retired attempt record");
                var core = new SuppressionCore(journal);
                foreach (string suffix in new[] { ".once", ".once.tmp", ".once.stale.bak" })
                    Check(!File.Exists(journal + suffix), "Construction did not clean a retired first-write file");
                worker.Change("priority 128");
                if (timerSupported)
                {
                    worker.Change("qos 0 0");
                    worker.CheckPower(0, 0, "Fixture original timer");
                }

                Acquire(core, worker);
                Check(Native.GetPriorityClass(worker.Handle) == 64, "Game one did not write Idle");
                if (timerSupported) worker.CheckPower(5, 5, "Game one did not seal the timer");
                if (cpuChanged) worker.Change("priority 32");
                if (timerSupported && timerChanged)
                {
                    worker.Change("qos 5 1");
                    worker.CheckPower(5, 1, "Program changed the timer before governance was disabled");
                }
                for (int audit = 0; audit < 3; audit++)
                {
                    Check(core.Reconcile(worker.Pid, worker.Name, SuppressReason.Background, true), "Game one audit lost the process");
                    Check(Native.GetPriorityClass(worker.Handle) == (cpuChanged ? 32u : 64u), "Game one audit changed CPU priority");
                }

                core.SetFocusedResourceJobs(false, null);
                Check(core.Release(worker.Pid, SuppressReason.Background) && !core.BackgroundReleasePending,
                    "Disabling governance did not settle the background release");
                Check(Native.GetPriorityClass(worker.Handle) == (cpuChanged ? 32u : 128u), "Disabling governance restored the wrong CPU value");
                if (timerSupported) worker.CheckPower(timerChanged ? 4 : 0, 0, "Disabling governance restored the wrong timer value");

                core.SetFocusedResourceJobs(true, null);
                Acquire(core, worker);
                Check(Native.GetPriorityClass(worker.Handle) == (cpuChanged ? 32u : 64u), "Re-enabling governance rearmed the wrong CPU attempt");
                if (timerSupported) worker.CheckPower(5, timerChanged ? 1 : 5, "Re-enabling governance rearmed the wrong timer attempt");
                Release(core, worker);
                core.ResetOrdinaryBackgroundAttempts();
                Check(Native.GetPriorityClass(worker.Handle) == (cpuChanged ? 32u : 128u), "Game one exit did not settle CPU priority");
                if (timerSupported) worker.CheckPower(timerChanged ? 4 : 0, 0, "Game one exit did not settle timer");

                Acquire(core, worker);
                Check(Native.GetPriorityClass(worker.Handle) == 64, "Game two did not apply Idle to the same process instance");
                if (timerSupported) worker.CheckPower(5, 5, "Game two did not seal the same process instance");
                Release(core, worker);
                Check(Native.GetPriorityClass(worker.Handle) == (cpuChanged ? 32u : 128u), "Game two did not restore its own original CPU priority");
                if (timerSupported) worker.CheckPower(timerChanged ? 4 : 0, 0, "Game two did not restore its own original timer");
            }
        }

        private static bool OrdinaryOwnershipPending(SuppressionCore core, int pid)
        {
            var entries = (IDictionary)typeof(SuppressionCore).GetField("map", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(core);
            object entry = entries[pid];
            return entry != null && (bool)entry.GetType().GetField("OrdinaryOwnershipJournalPending").GetValue(entry);
        }

        private static void JournalPublishRetries()
        {
            for (int failures = 1; failures <= 5; failures++)
            {
                CheckJournalPublish("replace-io-" + failures, true, failures, failures < 5 ? failures + 1 : 5, failures < 5,
                    message => new IOException(message));
                CheckJournalPublish("replace-access-" + failures, true, failures, failures < 5 ? failures + 1 : 5, failures < 5,
                    message => new UnauthorizedAccessException(message));
            }
            CheckJournalPublish("replace-other", true, 1, 1, false, message => new InvalidOperationException(message));
            CheckJournalPublish("move-io", false, 4, 5, true, message => new IOException(message));
        }

        private static void CheckJournalPublish(string label, bool replace, int failures, int expectedAttempts, bool expectedSaved,
            Func<string, Exception> newFault)
        {
            const int caseAttempts = 5;
            for (int attempt = 1; attempt <= caseAttempts; attempt++)
            {
                string journal = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, label + "-" + attempt + ".state");
                IOException conflict = CheckJournalPublishAttempt(journal, label, replace, failures, expectedAttempts, expectedSaved, newFault);
                if (conflict == null) return;
                string message = label + " hit a real publish conflict (0x" + conflict.HResult.ToString("X8")
                    + ") on fixture attempt " + attempt + "/" + caseAttempts;
                if (attempt == caseAttempts) throw new IOException(message, conflict);
                Console.WriteLine("RETRY " + message);
            }
        }

        private static bool IsJournalPublishConflict(IOException error)
        {
            if (error == null || (error.HResult != unchecked((int)0x80070497)
                && error.HResult != unchecked((int)0x80070020))) return false;
            // 保存会吞掉发布异常 通过当前栈确认它来自文件操作
            var stack = new StackTrace();
            bool filePublish = false;
            for (int i = 0; i < stack.FrameCount; i++)
            {
                MethodBase method = stack.GetFrame(i).GetMethod();
                if (method == null) continue;
                if (method.DeclaringType == typeof(File) && (method.Name == "Replace" || method.Name == "InternalReplace"
                    || method.Name == "Move" || method.Name == "InternalMove")) filePublish = true;
                if (method.DeclaringType == typeof(SuppressionCore) && method.Name == "PublishJournalFile")
                    return filePublish;
            }
            return false;
        }

        private static IOException CheckJournalPublishAttempt(string journal, string label, bool replace, int failures,
            int expectedAttempts, bool expectedSaved, Func<string, Exception> newFault)
        {
            const string fault = "injected publish fault";
            string log = journal + ".log";
            string oldLog = Logger.LogPath;
            bool timerSupported = Native.PowerThrottlingSupported && Native.EcoQoSWantMask(true) == 5;
            string receipt = timerSupported ? "|ordinary-v1|3|" : "|ordinary-v1|1|";
            int attempts = 0;
            bool observingRealPublish = false;
            IOException conflict = null;
            int fixtureThread = Thread.CurrentThread.ManagedThreadId;
            EventHandler<FirstChanceExceptionEventArgs> observe = (sender, args) =>
            {
                if (!observingRealPublish || Thread.CurrentThread.ManagedThreadId != fixtureThread) return;
                IOException error = args.Exception as IOException;
                if (IsJournalPublishConflict(error)) conflict = error;
            };
            string firstContents = null;
            DateTime stamped = new DateTime(2020, 1, 2, 3, 4, 5, DateTimeKind.Utc);
            Logger.LogPath = log;
            try
            {
                using (var worker = new OwnedWorker())
                {
                    worker.Change("priority 32");
                    if (timerSupported) worker.Change("qos 0 0");
                    var core = new SuppressionCore(journal);
                    SuppressionCore.BeforeJournalPublishForTest = (temporary, destination, replacing) =>
                    {
                        observingRealPublish = false;
                        if (destination != journal || replace != replacing || conflict != null) return;
                        string contents = File.ReadAllText(temporary);
                        if (replace && !contents.Contains(receipt)) return;
                        attempts++;
                        if (attempts == 1)
                        {
                            firstContents = contents;
                            File.SetLastWriteTimeUtc(temporary, stamped);
                        }
                        else
                        {
                            Check(contents == firstContents && File.GetLastWriteTimeUtc(temporary) == stamped,
                                label + " rewrote the staged temporary file during publish retry");
                        }
                        if (attempts <= failures) throw newFault(fault);
                        observingRealPublish = expectedSaved && attempts == expectedAttempts;
                    };
                    AcquireResult result;
                    AppDomain.CurrentDomain.FirstChanceException += observe;
                    try
                    {
                        result = core.Acquire(worker.Pid, worker.Name, SuppressReason.Background, null,
                            SuppressionLevel.Isolated, worker.Birth);
                    }
                    finally { AppDomain.CurrentDomain.FirstChanceException -= observe; }
                    if (conflict != null) return conflict;
                    CheckAcquired(core, worker, result);
                    Check(attempts == expectedAttempts, label + " publish attempted " + attempts + " times");
                    Check(File.ReadAllText(journal).Contains(receipt) == expectedSaved, label + " persisted the wrong ownership");
                    Check(OrdinaryOwnershipPending(core, worker.Pid) == !expectedSaved, label + " left the wrong in-memory pending state");
                    string logs = File.Exists(log) ? File.ReadAllText(log) : "";
                    Check(logs.Contains(fault) == !expectedSaved, label + " logged the wrong publish outcome");
                    SuppressionCore.BeforeJournalPublishForTest = null;
                    Release(core, worker);
                    Check(Native.GetPriorityClass(worker.Handle) == 32, label + " did not restore ordinary priority");
                    if (timerSupported) worker.CheckPower(0, 0, label + " did not restore ordinary timer");
                }
            }
            finally
            {
                SuppressionCore.BeforeJournalPublishForTest = null;
                Logger.LogPath = oldLog;
            }
            return null;
        }

        private static void OrdinaryOwnershipFailure()
        {
            bool timerSupported = Native.PowerThrottlingSupported && Native.EcoQoSWantMask(true) == 5;
            string receipt = timerSupported ? "|ordinary-v1|3|" : "|ordinary-v1|1|";
            foreach (bool batched in new[] { false, true })
            foreach (string exit in new[] { "release-owned", "release-changed", "retry" })
            using (var worker = new OwnedWorker())
            {
                string journal = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "ownership-" + batched + "-" + exit + ".state");
                var core = new SuppressionCore(journal);
                worker.Change("priority 32");
                if (timerSupported) worker.Change("qos 0 0");
                string scenario = exit + (batched ? " (batched)" : " (immediate)");
                if (exit == "retry")
                {
                    Check(Native.TrySetIoPriority(worker.Handle, 1) && Native.TrySetPagePriority(worker.Handle, 3),
                        scenario + " could not set nondefault worker priorities");
                }
                int originalIo = Native.QueryIoPriority(worker.Handle);
                int originalPage = Native.QueryPagePriority(worker.Handle);
                Check(originalIo >= 0 && originalPage >= 0, scenario + " could not read initial worker priorities");
                if (exit == "retry")
                    Check(originalIo == 1 && originalPage == 3, scenario + " did not start with the requested priorities");

                int failures = 0;
                SuppressionCore.BeforeJournalPublishForTest = (temporary, destination, replacing) =>
                {
                    if (destination != journal || !File.ReadAllText(temporary).Contains(receipt)) return;
                    failures++;
                    throw new IOException("persistent ordinary ownership publish fault");
                };
                try
                {
                    if (batched)
                    {
                        core.BeginBackgroundJournalRound();
                        core.BeginBatch();
                        try
                        {
                            Check(core.Acquire(worker.Pid, worker.Name, SuppressReason.Background, null, SuppressionLevel.Isolated, worker.Birth)
                                == AcquireResult.NewlyThrottled, "The ordinary acquisition did not queue");
                        }
                        finally
                        {
                            SuppressionCore.BatchResult applied = core.EndBatch();
                            int checkpoints = core.EndBackgroundJournalRound(true);
                            Check(applied.WasApplied(worker.Pid) && checkpoints == 2, "The failed ownership checkpoint did not preserve the background apply");
                        }
                    }
                    else Acquire(core, worker);
                    Check(failures == 5 && OrdinaryOwnershipPending(core, worker.Pid)
                        && !File.ReadAllText(journal).Contains(receipt), exit + " must keep the failed ownership write pending");
                    Check(Native.GetPriorityClass(worker.Handle) == 64
                        && Native.QueryIoPriority(worker.Handle) == 0 && Native.QueryPagePriority(worker.Handle) == 1,
                        exit + " rolled back settings after an ownership failure");
                    if (timerSupported) worker.CheckPower(5, 5, exit + " must retain the written timer while pending");

                    bool changed = exit != "release-owned";
                    if (changed)
                    {
                        worker.Change("priority 128");
                        if (timerSupported) worker.Change("qos 5 1");
                        ReconcileOwnership(core, worker, batched);
                        Check(failures == 10 && OrdinaryOwnershipPending(core, worker.Pid),
                            exit + " did not retry the pending save on the next scan");
                        Check(Native.GetPriorityClass(worker.Handle) == 128, exit + " reapplied Idle over the program's priority");
                        if (timerSupported) worker.CheckPower(5, 1, exit + " resealed the program's timer");
                    }

                    if (exit == "retry")
                    {
                        SuppressionCore.BeforeJournalPublishForTest = null;
                        ReconcileOwnership(core, worker, batched);
                        Check(!OrdinaryOwnershipPending(core, worker.Pid) && File.ReadAllText(journal).Contains(receipt),
                            "The next scan did not persist the pending ownership");
                        Check(Native.GetPriorityClass(worker.Handle) == 128, "Retrying the ownership save reapplied Idle");
                        if (timerSupported) worker.CheckPower(5, 1, "Retrying the ownership save resealed the program's timer");
                    }

                    if (batched)
                    {
                        core.BeginBackgroundJournalRound();
                        try
                        {
                            core.SetFocusedResourceJobs(false, null);
                            Check(core.ReleaseReason(SuppressReason.Background) == 1, exit + " session release failed");
                        }
                        finally { core.EndBackgroundJournalRound(false); }
                    }
                    else Release(core, worker);
                    uint expectedCpu = changed ? 128u : 32u;
                    uint releasedCpu = Native.GetPriorityClass(worker.Handle);
                    int releasedIo = Native.QueryIoPriority(worker.Handle);
                    int releasedPage = Native.QueryPagePriority(worker.Handle);
                    bool pending = core.BackgroundReleasePending;
                    Check(!pending && releasedCpu == expectedCpu && releasedIo == originalIo && releasedPage == originalPage,
                        string.Format("{0} release expected CPU/I/O/page={1}/{2}/{3} and pending=False, got {4}/{5}/{6} and pending={7}",
                            scenario, expectedCpu, originalIo, originalPage, releasedCpu, releasedIo, releasedPage, pending));
                    if (timerSupported) worker.CheckPower(changed ? 4 : 0, 0, exit + " did not restore owned timer or preserve its changed state");
                }
                finally { SuppressionCore.BeforeJournalPublishForTest = null; }
            }
        }

        private static void ReconcileOwnership(SuppressionCore core, OwnedWorker worker, bool batched)
        {
            if (batched) core.BeginBackgroundJournalRound();
            try
            {
                Check(core.Reconcile(worker.Pid, worker.Name, SuppressReason.Background),
                    "Reconcile lost the process with pending ownership");
            }
            finally { if (batched) core.EndBackgroundJournalRound(true); }
        }

        private static void GlobalMigration()
        {
            const string key = "BackgroundGovernanceMode";
            Check(PolicyCatalog.ItemOf(key) == null, "Retired level is still exposed through the policy catalog");
            foreach (string formerLevel in new[] { "0", "1", "2" })
            {
                Check(Settings.SaveStrDurable(key, formerLevel), "Cannot seed a former governance level");
                foreach (bool enabled in new[] { false, true })
                {
                    Check(Settings.SaveDurable(PolicyCatalog.KeySuppress, enabled), "Cannot seed the governance master");
                    Check(PolicyResolver.Global().SuppressBackground == enabled && Settings.LoadStr(key, "") == formerLevel,
                        "A former level affected the governance master or was unexpectedly rewritten");
                }
            }
            Settings.Remove(PolicyCatalog.KeySuppress);
            Check(PolicyResolver.Global().SuppressBackground, "Missing master must default to on");
        }

        private static string Encode(string value)
        {
            return Convert.ToBase64String(Encoding.UTF8.GetBytes(value));
        }

        private static void GameProfileMigration()
        {
            string directory = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "governance-profile");
            Directory.CreateDirectory(directory);
            string path = Path.Combine(directory, GameProfileStore.FileName);
            const string key = "BackgroundGovernanceMode";
            GameProfile game = GameProfileStore.NewProfile("Migrated game", null);
            GameProfile other = GameProfileStore.NewProfile("Unchanged game", null);
            game.Overrides[PolicyCatalog.KeyBoost] = "0";
            string record = "O|" + Encode(game.Id) + "|" + Encode(key) + "|";
            string otherRecord = "O|" + Encode(other.Id) + "|" + Encode(key) + "|";
            File.WriteAllBytes(path, GameProfileStore.SnapshotBytes(new[] { game, other }));
            File.AppendAllText(path, record + Encode("1") + Environment.NewLine + otherRecord + Encode("0") + Environment.NewLine);
            string before = File.ReadAllText(path);

            var blocked = new GameProfileStore(directory);
            blocked.BeforeReplaceForTest = attempt => { throw new UnauthorizedAccessException("Cannot replace the test profile"); };
            List<GameProfile> loaded = blocked.LoadProfiles();
            Check(blocked.SaveFailed && !blocked.LoadFailed && !loaded[0].Overrides.ContainsKey(key)
                && File.ReadAllText(path) == before, "A failed migration must use the existing profile save failure path");

            var store = new GameProfileStore(directory);
            loaded = store.LoadProfiles(false);
            Check(!loaded[0].Overrides.ContainsKey(key) && File.ReadAllText(path) == before,
                "Read-only profile loading must defer the rewrite");
            loaded = store.LoadProfiles();
            Check(!store.LoadFailed && !store.SaveFailed && loaded.Count == 2
                && !loaded[0].Overrides.ContainsKey(key) && !loaded[1].Overrides.ContainsKey(key)
                && loaded[0].Overrides[PolicyCatalog.KeyBoost] == "0",
                "Reading the former per-game level must preserve other profile settings");
            string persisted = File.ReadAllText(path);
            Check(!persisted.Contains(record) && !persisted.Contains(otherRecord)
                && new GameProfileStore(directory).LoadProfiles()[0].Overrides[PolicyCatalog.KeyBoost] == "0",
                "Retired levels must be removed without losing other overrides");
        }

        // 首次压制和第一次纠正后各有两轮 4 秒快速复查 程序之后还反复改回 就按 20 到 30 秒的常规节奏 不再每 4 秒重压
        private static void DriftCorrectionCadence()
        {
            Type entryType = typeof(SuppressionCore).GetNestedType("Entry", BindingFlags.NonPublic);
            MethodInfo schedule = typeof(SuppressionCore).GetMethod("ScheduleAfterApply", BindingFlags.Static | BindingFlags.NonPublic);
            Check(entryType != null && schedule != null, "Suppression entry or scheduler not found");
            object entry = Activator.CreateInstance(entryType, true);
            Func<string, object> get = name => entryType.GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).GetValue(entry);
            Func<double> secondsAhead = () => (new DateTime((long)get("NextReconcileTicks"), DateTimeKind.Utc) - DateTime.UtcNow).TotalSeconds;
            const int pid = 4242;
            for (int apply = 1; apply <= 5; apply++)
            {
                schedule.Invoke(null, new object[] { entry, true, pid });
                double ahead = secondsAhead();
                int remaining = (int)get("FastReconcileRemaining");
                if (apply <= SuppressionCore.MaxFastReconcileArms)
                    Check(remaining == 2 && ahead > 3 && ahead <= 4.1, "Apply " + apply + " lost its fast follow-up: remaining=" + remaining + " ahead=" + ahead.ToString("F1"));
                else
                    Check(remaining == 0 && ahead >= 19.5 && ahead <= 31, "Repeated drift correction " + apply + " still re-armed fast checks: remaining=" + remaining + " ahead=" + ahead.ToString("F1"));
            }
            Check((int)get("FastReconcileArms") == SuppressionCore.MaxFastReconcileArms, "Fast check budget overflowed");
        }

        // 游戏优先级的轻量回读 每 3 秒最多一次 一分钟内纠正 3 次后不再提前核对 换进程重新计数
        private static void GamePriorityWatch()
        {
            var watch = new PriorityWatch();
            long now = DateTime.UtcNow.Ticks, second = TimeSpan.TicksPerSecond;
            Check(watch.TryBegin(100, 7, now), "First priority read was not allowed");
            Check(!watch.TryBegin(100, 7, now + 2 * second), "Priority was read again inside 3 seconds");
            Check(watch.TryBegin(100, 7, now + 3 * second), "Priority read was not allowed after 3 seconds");
            for (int i = 0; i < PriorityWatch.MaxCorrectionsPerMinute; i++) watch.RecordCorrection(now + 3 * second);
            Check(!watch.TryBegin(100, 7, now + 6 * second), "A game that keeps resetting its priority was still re-audited early");
            Check(watch.TryBegin(100, 7, now + 61 * second), "The correction budget did not recover after a minute");
            watch.RecordCorrection(now + 61 * second); watch.RecordCorrection(now + 61 * second); watch.RecordCorrection(now + 61 * second);
            Check(watch.TryBegin(200, 9, now + 62 * second), "A new game process inherited the old correction budget");
            Check(watch.TryBegin(100, 8, now + 66 * second), "A reused PID with a new creation time inherited the old budget");
            uint high = Native.HIGH_PRIORITY_CLASS, normal = 0x20, realtime = Native.REALTIME_PRIORITY_CLASS;
            Check(PriorityWatch.NeedsAudit(high, normal, 7, 7), "A priority reset to Normal was not flagged");
            Check(!PriorityWatch.NeedsAudit(high, high, 7, 7) && !PriorityWatch.NeedsAudit(high, realtime, 7, 7), "A satisfied priority was flagged");
            Check(!PriorityWatch.NeedsAudit(high, normal, 8, 7), "A different process with the same PID was flagged");
            Check(!PriorityWatch.NeedsAudit(high, 0, 7, 7), "An unreadable priority was flagged");
        }

        private static void SoftCpuSetsRoundTrip()
        {
            PolicyItem item = PolicyCatalog.ItemOf(PolicyCatalog.KeyBackgroundSoftCpuSets);
            Check(item != null && item.Kind == PolicyValueKind.Bool && item.Fallback == "0",
                "Soft CPU Sets policy item must exist and default to off");

            Check(Settings.SaveDurable(PolicyCatalog.KeySuppress, false)
                && Settings.SaveDurable(PolicyCatalog.KeyBackgroundSoftCpuSets, true),
                "Cannot seed soft CPU Sets opt-in policy");
            Check(!PolicyResolver.Global().EffBackgroundSoftCpuSets,
                "Soft CPU Sets must stay disabled when background governance master is off");
            Check(Settings.SaveDurable(PolicyCatalog.KeySuppress, true),
                "Cannot restore background governance master");
            Check(PolicyResolver.Global().EffBackgroundSoftCpuSets,
                "Soft CPU Sets must be enabled when both governance and opt-in flag are on");
            Settings.Remove(PolicyCatalog.KeyBackgroundSoftCpuSets);
            Settings.Remove(PolicyCatalog.KeySuppress);

            uint[] targetIds = CpuTopology.BackgroundCpuSetIds();
            if (targetIds == null || targetIds.Length == 0)
            {
                targetIds = CpuTopology.CpuSetIdsFor(1uL);
            }
            if (targetIds == null || targetIds.Length == 0)
            {
                return;
            }

            uint[] altIds = CpuTopology.CpuSetIdsFor(2uL);
            if (altIds == null || altIds.Length == 0 || new HashSet<uint>(altIds).SetEquals(targetIds))
            {
                altIds = CpuTopology.CpuSetIdsFor(CpuTopology.AllMask);
            }

            using (var worker = new OwnedWorker())
            {
                string journal = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "soft-cpusets-" + worker.Pid + ".state");
                var core = new SuppressionCore(journal);
                uint[] initial = Native.QueryCpuSets(worker.Handle);
                Check(initial != null && initial.Length == 0, "Fresh worker should start with empty OrigCpuSets");

                Acquire(core, worker);
                var candidates = new List<Tuple<int, long, string>>();
                candidates.Add(Tuple.Create(worker.Pid, worker.Birth, worker.Name));
                var exempt = new HashSet<int>();

                Check(core.SyncSoftBackgroundCpuSets(candidates, exempt, targetIds),
                    "Applying soft background CPU Sets failed");
                Check(core.HasSoftCpuSets(worker.Pid) && Native.CpuSetsMatch(worker.Handle, targetIds),
                    "Worker CPU Sets were not updated to target background CPU Sets");
                Check(File.Exists(journal) && File.ReadAllText(journal).Contains("|soft-cpusets|"),
                    "Soft CPU Sets ownership was not journaled in Pavise.suppression.state");

                Check(core.Reconcile(worker.Pid, worker.Name, SuppressReason.Background),
                    "Ordinary suppression reconcile failed while Soft CPU Sets was active");
                Check(Native.CpuSetsMatch(worker.Handle, targetIds),
                    "Ordinary suppression reconcile must not clobber active Soft CPU Sets");

                // Exempt background process must restore OrigCpuSets cleanly
                exempt.Add(worker.Pid);
                Check(core.SyncSoftBackgroundCpuSets(candidates, exempt, targetIds),
                    "Exempt restoration of soft CPU Sets failed");
                Check(!core.HasSoftCpuSets(worker.Pid) && Native.CpuSetsMatch(worker.Handle, initial),
                    "Exempt worker did not restore OrigCpuSets");

                // Re-apply and test synchronous RestoreSoftCpuSets (Smart switch-out / policy toggle off / exit)
                exempt.Clear();
                Check(core.SyncSoftBackgroundCpuSets(candidates, exempt, targetIds),
                    "Re-applying soft CPU Sets failed");
                Check(Native.CpuSetsMatch(worker.Handle, targetIds),
                    "Re-applied soft CPU Sets did not stick");
                Check(core.RestoreSoftCpuSets(), "RestoreSoftCpuSets failed");
                Check(!core.HasSoftCpuSets(worker.Pid) && Native.CpuSetsMatch(worker.Handle, initial),
                    "RestoreSoftCpuSets did not restore OrigCpuSets");

                // Re-apply and simulate abrupt crash -> HealFromCrash recovery
                Check(core.SyncSoftBackgroundCpuSets(candidates, exempt, targetIds),
                    "Crash-simulation soft CPU Sets apply failed");
                Check(Native.CpuSetsMatch(worker.Handle, targetIds) && File.Exists(journal),
                    "Crash-simulation worker did not retain soft CPU Sets and journal");
                Check(SuppressionCore.HealFromCrash(journal) >= 1,
                    "HealFromCrash did not heal soft CPU Sets journal entry");
                Check(Native.CpuSetsMatch(worker.Handle, initial) && !File.Exists(journal),
                    "HealFromCrash did not restore OrigCpuSets and clear journal");
            }

            if (altIds != null && altIds.Length > 0 && !new HashSet<uint>(altIds).SetEquals(targetIds))
            {
                using (var externalWorker = new OwnedWorker())
                {
                    string journal = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "soft-cpusets-yield-" + externalWorker.Pid + ".state");
                    var core = new SuppressionCore(journal);
                    Acquire(core, externalWorker);
                    var candidates = new List<Tuple<int, long, string>>();
                    candidates.Add(Tuple.Create(externalWorker.Pid, externalWorker.Birth, externalWorker.Name));
                    Check(core.SyncSoftBackgroundCpuSets(candidates, new HashSet<int>(), targetIds),
                        "Yield test failed initial soft CPU Sets apply");
                    Check(Native.TrySetCpuSets(externalWorker.Handle, altIds) && Native.CpuSetsMatch(externalWorker.Handle, altIds),
                        "Could not simulate external CPU Sets change");
                    Check(core.RestoreSoftCpuSets() && core.ReleaseReason(SuppressReason.Background) == 1,
                        "Release after external CPU Sets modification failed");
                    Check(Native.CpuSetsMatch(externalWorker.Handle, altIds),
                        "External CPU Sets modification was overwritten on restore instead of yielding");
                }
            }
        }

        private static int Main(string[] args)
        {
            if (args.Length == 1 && args[0] == "--priority-worker") return RunPriorityWorker();
            try
            {
                Settings.UseTransientStoreForCurrentProcess();
                if (args.Length == 4 && args[0] == "--restart-controller") return RestartedController(args);
                GlobalMigration(); GameProfileMigration();
                Check(BackgroundGovernancePolicy.FocusCpuRate == 1u,
                    "Focused CPU rate must be 0.01% of total CPU capacity regardless of logical processor count");
                Check(BackgroundGovernancePolicy.FocusIoBandwidth == 10L * 1024 * 1024, "Focused disk limit changed");
                Check(RecoveryRecordKeys.Contains(RetiredBackgroundCpuCap.ReceiptKey) && RecoveryRecordKeys.Contains(RetiredBackgroundCpuCap.LegacyReceiptKey),
                    "Retired CPU cap receipts must still be swept by reset and settings archival");
                NativeOrdinaryValues(); NativeOrdinarySessionsAndRelease();
                JournalPublishRetries(); OrdinaryOwnershipFailure(); OrdinaryIdleReapply(); DriftCorrectionCadence(); GamePriorityWatch();
                SoftCpuSetsRoundTrip();
                Console.WriteLine("PASS Background governance runtime: " + checks + " checks; native priority, timer, and soft CPU Sets on owned processes; isolated settings and profile storage"); return 0;
            }
            catch (Exception e) { Console.Error.WriteLine(e); return 1; }
        }
    }
}
