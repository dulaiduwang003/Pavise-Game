using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace PaviseApp
{
    internal static class FrameGenerationService
    {
        internal const string PreferenceKey = PolicyCatalog.KeyGameFrameGeneration;
        internal const string MultiplierKey = PolicyCatalog.KeyGameFrameMultiplier;
        internal const int Passthrough = 4, PausedAfterPassthrough = 5;
        private static readonly object Gate = new object();
        private static Target desired;
        private static Thread worker;
        private static EventWaitHandle stop;
        private static int helperPid;
        // 按窗口截取从 1903 起才有 更早的系统直接跳过
        internal const int MinimumOsBuild = 18362;
        private static bool unsupportedLogged;

        internal static bool OsSupported
        {
            get { int build = Native.OsBuild(); return build <= 0 || build >= MinimumOsBuild; }
        }

        private sealed class Target
        {
            internal string Profile;
            internal int Pid, Status, Captured, Original, Generated, Multiplier;
            internal long Birth;
            internal bool HasRates, AwaitingSummary;
        }

        private sealed class ProcessExit : WaitHandle
        {
            internal ProcessExit(Process process)
            {
                SafeWaitHandle = new SafeWaitHandle(process.Handle, false);
            }
        }

        internal static bool IsEnabled(GameProfile profile)
        {
            string value;
            return profile != null && profile.Overrides.TryGetValue(PreferenceKey, out value) && value == "1";
        }

        internal static int MultiplierFor(GameProfile profile)
        {
            string value;
            return profile != null && profile.Overrides.TryGetValue(MultiplierKey, out value) && value == "3" ? 3 : 2;
        }

        internal static int StatusFor(string profileId)
        {
            lock (Gate) return MatchesProfile(profileId) ? desired.Status : 0;
        }

        internal static bool TryGetRates(string profileId, out int captured, out int original, out int generated)
        {
            captured = original = generated = 0;
            lock (Gate)
            {
                if (!MatchesProfile(profileId) || !desired.HasRates) return false;
                captured = desired.Captured;
                original = desired.Original;
                generated = desired.Generated;
                return true;
            }
        }

        private static bool MatchesProfile(string profileId)
        {
            return desired != null && string.Equals(desired.Profile, profileId, StringComparison.OrdinalIgnoreCase);
        }

        internal static bool OwnsProcess(int pid)
        {
            // 工作线程一直持有这个子进程的句柄 直到它退出
            return pid > 0 && pid == Volatile.Read(ref helperPid);
        }

        internal static void Request(string profile, int pid, long birth, int multiplier = 2)
        {
            lock (Gate)
            {
                if (profile == null || pid <= 4 || birth <= 0)
                {
                    if (desired == null) return;
                    desired = null;
                }
                else if (!OsSupported)
                {
                    if (!unsupportedLogged)
                    {
                        unsupportedLogged = true;
                        Logger.Info(Logger.Format("当前系统 {0} 不支持核显补帧 需 Windows 10 1903 或更高版本 已跳过", "Frame generation skipped: build {0} is older than Windows 10 1903", Native.OsBuild()));
                    }
                    if (desired == null) return;
                    desired = null;
                }
                else
                {
                    if (multiplier != 3) multiplier = 2;
                    if (MatchesProfile(profile) && desired.Pid == pid && desired.Birth == birth && desired.Multiplier == multiplier) return;
                    desired = new Target { Profile = profile, Pid = pid, Birth = birth, Multiplier = multiplier };
                }
                if (stop != null) stop.Set();
                if (worker == null && desired != null)
                {
                    worker = new Thread(Run) { IsBackground = true, Name = "Pavise frame generation" };
                    try { worker.Start(); }
                    catch (Exception e)
                    {
                        worker = null;
                        desired.Status = 2;
                        Logger.Warn(Logger.Format("核显补帧工作线程启动失败：{0}", "Frame generation worker failed to start: {0}", e.Message));
                    }
                }
            }
        }

        internal static bool WaitForStop(int timeout)
        {
            Thread current;
            lock (Gate) current = worker;
            return current == null || current.Join(Math.Max(0, timeout));
        }

        private static void Run()
        {
            while (true)
            {
                Target current;
                lock (Gate) current = desired;
                if (current != null)
                {
                    try { RunChild(current); }
                    catch (Exception error)
                    {
                        lock (Gate) if (current == desired) current.Status = 2;
                        Logger.Warn(Logger.Format("核显补帧失败，目标 PID {0}，原因：{1}", "Frame generation failed for PID {0}: {1}", current.Pid, error.Message));
                    }
                }
                lock (Gate)
                {
                    if (desired != null && current != desired) continue;
                    worker = null;
                    return;
                }
            }
        }

        private static void RunChild(Target target)
        {
            string eventName = @"Local\Pavise.FrameGen." + Guid.NewGuid().ToString("N");
            using (var signal = new EventWaitHandle(false, EventResetMode.ManualReset, eventName))
            {
                lock (Gate)
                {
                    if (target != desired) return;
                    stop = signal;
                }
                try
                {
                    string exe = FrameGenerationPayload.GetExecutablePath();
                    int parent;
                    using (Process self = Process.GetCurrentProcess()) parent = self.Id;
                    var start = new ProcessStartInfo(exe, string.Format(CultureInfo.InvariantCulture,
                        "--managed {0} {1} {2} {3} {4}", parent, target.Pid, eventName, target.Birth, target.Multiplier));
                    start.UseShellExecute = false;
                    start.CreateNoWindow = true;
                    start.RedirectStandardOutput = true;
                    start.WorkingDirectory = Environment.SystemDirectory;
                    using (Process child = new Process { StartInfo = start })
                    {
                        child.OutputDataReceived += delegate(object sender, DataReceivedEventArgs args)
                        {
                            Receive(target, args.Data);
                        };
                        if (signal.WaitOne(0)) return;
                        if (!child.Start()) throw new IOException("Could not start the frame generation helper.");
                        Volatile.Write(ref helperPid, child.Id);
                        try
                        {
                            child.BeginOutputReadLine();
                            using (var exited = new ProcessExit(child))
                                WaitHandle.WaitAny(new WaitHandle[] { signal, exited });
                        }
                        finally
                        {
                            if (!child.HasExited)
                            {
                                signal.Set();
                                if (!child.WaitForExit(1800))
                                {
                                    try { child.Kill(); }
                                    catch (InvalidOperationException) { if (!child.HasExited) throw; }
                                    catch (System.ComponentModel.Win32Exception) { if (!child.HasExited) throw; }
                                    child.WaitForExit();
                                }
                            }
                            Volatile.Write(ref helperPid, 0);
                        }
                        child.WaitForExit(); // Drain the final asynchronous status lines before publishing the exit result.
                        lock (Gate) if (target != desired) return;
                        int code = child.ExitCode;
                        if (code != 0) throw new IOException("Native helper exit code " + code.ToString(CultureInfo.InvariantCulture));
                        lock (Gate) target.Status = 0;
                    }
                }
                finally
                {
                    Volatile.Write(ref helperPid, 0);
                    lock (Gate) stop = null;
                }
            }
        }

        private static void Receive(Target target, string line)
        {
            if (line == null) return;
            if (line.StartsWith("summary ", StringComparison.Ordinal))
            {
                LogSummary(target, line);
                return;
            }
            lock (Gate)
            {
                // 已退役的 helper 在替换者就位时仍可能有未读完的 stdout
                if (line == "active") target.AwaitingSummary = true;
                if (target != desired) return;
                if (line == "active")
                {
                    target.Status = 1;
                    target.HasRates = false;
                }
                else if (line == "waiting") target.Status = 0;
                else if (line == "paused")
                    target.Status = target.Status == Passthrough || target.Status == PausedAfterPassthrough ? PausedAfterPassthrough : 3;
                else if (line == "passthrough")
                {
                    target.Status = Passthrough;
                    target.HasRates = false;
                }
                else if (target.Status == 1 && line.StartsWith("fps ", StringComparison.Ordinal))
                {
                    string[] fields = line.Split(' ');
                    int captured, original, generated;
                    if (fields.Length != 4 || !Rate(fields[1], out captured) || !Rate(fields[2], out original)
                        || !Rate(fields[3], out generated)) return;
                    target.Captured = captured;
                    target.Original = original;
                    target.Generated = generated;
                    target.HasRates = true;
                }
            }
        }

        private static void LogSummary(Target target, string line)
        {
            string[] parts = line.Split(' ');
            int factor;
            if (parts.Length != 9 || !Rate(parts[2], out factor) || factor != target.Multiplier) return;
            switch (parts[1])
            {
                case "pause": case "stop": case "exit": case "window": case "error": case "passthrough": break;
                default: return;
            }
            ulong[] counts = new ulong[6];
            for (int i = 0; i < counts.Length; i++)
                if (!ulong.TryParse(parts[i + 3], NumberStyles.None, CultureInfo.InvariantCulture, out counts[i])) return;
            lock (Gate)
            {
                if (!target.AwaitingSummary) return;
                target.AwaitingSummary = false;
            }
            Logger.InfoFormat(
                "核显补帧会话摘要 PID={0} 创建时间={1} 倍率={2}× 活跃毫秒={3} 捕获={4} 提交原帧={5} 跳过原帧={6} 提交补帧={7} 跳过补帧={8} 结束原因={9}",
                "Frame generation session summary PID={0} birth={1} factor={2}× activeMs={3} captured={4} originalsSubmitted={5} originalsSkipped={6} generatedSubmitted={7} generatedSkipped={8} reason={9}",
                target.Pid, target.Birth, factor, counts[0], counts[1], counts[2], counts[3], counts[4], counts[5], parts[1]);
        }

        private static bool Rate(string value, out int rate)
        {
            return int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out rate) && rate >= 0;
        }
    }
}
