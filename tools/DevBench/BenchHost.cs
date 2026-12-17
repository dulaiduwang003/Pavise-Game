using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using System.Diagnostics;

namespace PaviseApp
{
    internal static class BenchHost
    {
        internal const string Argument = "--bench";
        internal const string LoadArgument = "--bench-load";
        internal const int MaxLoadSeconds = 900, MaxLoadThreads = 256, LoadPeriodMs = 8;
        internal const string TokenVariable = "PAVISE_BENCH_TOKEN";
        internal const int MaxSeconds = 600, MaxWarmupMs = 60000;
        private const int MinimumMarkerIntervalMs = 45;

        [STAThread]
        private static int Main(string[] args)
        {
#if PAVISE_PLAY_PREVIEW
            try
            {
                using (var preferences = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\PaviseAuto", false))
                    Environment.SetEnvironmentVariable("PAVISE_BENCH_LANG", preferences == null ? "zh" : preferences.GetValue("Lang", "zh") as string);
            }
            catch (System.Security.SecurityException) { }
            catch (UnauthorizedAccessException) { }
            if (Array.IndexOf(args, "--mini") >= 0 || Array.IndexOf(args, "--tiny") >= 0) Environment.SetEnvironmentVariable("PAVISE_BENCH_WINDOW", "2");
            else if (Array.IndexOf(args, "--window") >= 0) Environment.SetEnvironmentVariable("PAVISE_BENCH_WINDOW", "1");
            args = new[] { Argument, "fps", "600", "0", "128", "3323" };
#endif
            if (args.Length == 0 || (args[0] != Argument && args[0] != LoadArgument))
            {
                Console.Error.WriteLine("Usage: PaviseDevBench.exe --bench fps <seconds> <warmup-ms> <flags> <seed>");
                Console.Error.WriteLine("       PaviseDevBench.exe --bench-load <seconds> <threads> <duty-percent>");
                return 2;
            }
            if (args[0] == LoadArgument) return RunLoad(args);
            string token = Environment.GetEnvironmentVariable(TokenVariable);
            Dictionary<string, object> result;
            try { result = Run(args); }
            catch (Exception ex) { result = Failure("exception", ex.GetType().Name + ": " + ex.Message); }
            result["token"] = token ?? "";
            try
            {
                Console.Out.WriteLine(McpJson.Write(result));
                Console.Out.Flush();
            }
            catch { return 3; }
            return Equals(result["status"], "ok") ? 0 : 1;
        }

        internal static bool TryParseLoad(string[] args, out int seconds, out int threads, out int dutyPercent)
        {
            seconds = threads = dutyPercent = 0;
            return args.Length == 4
                && int.TryParse(args[1], NumberStyles.None, CultureInfo.InvariantCulture, out seconds) && seconds >= 1 && seconds <= MaxLoadSeconds
                && int.TryParse(args[2], NumberStyles.None, CultureInfo.InvariantCulture, out threads) && threads >= 1 && threads <= MaxLoadThreads
                && int.TryParse(args[3], NumberStyles.None, CultureInfo.InvariantCulture, out dutyPercent) && dutyPercent >= 1 && dutyPercent <= 100;
        }

        internal static bool LoadAheadOfDuty(long busyTicks, long elapsedTicks, int dutyPercent)
        {
            return busyTicks * 100 >= elapsedTicks * dutyPercent;
        }

        private static int RunLoad(string[] args)
        {
            int seconds, threads, dutyPercent;
            if (!TryParseLoad(args, out seconds, out threads, out dutyPercent)) return 2;
            try { System.Diagnostics.Process.GetCurrentProcess().PriorityClass = System.Diagnostics.ProcessPriorityClass.Normal; } catch { }
            long busyTicks = System.Diagnostics.Stopwatch.Frequency * LoadPeriodMs * dutyPercent / 100000;
            int idleMs = Math.Max(0, LoadPeriodMs - LoadPeriodMs * dutyPercent / 100);
            var clock = System.Diagnostics.Stopwatch.StartNew();
            long endTicks = System.Diagnostics.Stopwatch.Frequency * seconds;
            for (int i = 0; i < threads; i++)
            {
                int offset = i;
                var thread = new System.Threading.Thread(delegate()
                {
                    System.Threading.Thread.Sleep(offset % LoadPeriodMs);
                    uint state = (uint)(offset * 2654435761u + 1);
                    long start = clock.ElapsedTicks, busyTotal = 0;
                    while (clock.ElapsedTicks < endTicks)
                    {
                        long begin = clock.ElapsedTicks, until = begin + busyTicks;
                        while (clock.ElapsedTicks < until) state = state * 1664525u + 1013904223u;
                        busyTotal += clock.ElapsedTicks - begin;
                        if (idleMs > 0 && LoadAheadOfDuty(busyTotal, clock.ElapsedTicks - start, dutyPercent)) System.Threading.Thread.Sleep(idleMs);
                    }
                    GC.KeepAlive(state);
                }, 64 * 1024);
                thread.IsBackground = true;
                thread.Start();
            }
            System.Threading.Thread.Sleep(seconds * 1000);
            return 0;
        }

        private sealed class Pressure : IDisposable
        {
            private volatile bool stop;
            internal readonly int Count;
            private readonly bool interactive;
            internal Pressure(bool enabled, bool interactive)
            {
                if (!enabled) return;
                this.interactive = interactive;
                Count = interactive ? Math.Min(6, Environment.ProcessorCount / 4)
                    : Math.Max(1, Math.Min(Environment.ProcessorCount - 2, 62));
                for (int i = 0; i < Count; ++i)
                    new Thread(Work, 128 * 1024) { IsBackground = true, Priority = ThreadPriority.BelowNormal }.Start(i);
            }

            private void Work(object index)
            {
                uint v = (uint)(int)index + 1;
                var stream = new uint[262144];
                Thread.Sleep((int)index % 16);
                long stopAt = Stopwatch.GetTimestamp() + (interactive ? 90 : 45) * Stopwatch.Frequency;
                long period = Stopwatch.Frequency / 50;
                while (!stop && Stopwatch.GetTimestamp() < stopAt)
                {
                    int busy = interactive ? 4 + (int)(v % 10) : 17;
                    long end = Stopwatch.GetTimestamp() + period * busy / 20;
                    do
                    {
                        for (int i = 0; i < stream.Length; i++)
                            stream[i] = v = unchecked((v ^ stream[i]) * 1664525u + 1013904223u);
                    } while (!stop && Stopwatch.GetTimestamp() < end);
                    Thread.Sleep(20 - busy);
                }
            }
            public void Dispose() { stop = true; }
        }

        private static Dictionary<string, object> Run(string[] args)
        {
            int seconds, warmupMs, flags;
            uint seed;
            if (args.Length != 6 || args[1].Trim().ToLowerInvariant() != "fps"
                || !int.TryParse(args[2], NumberStyles.None, CultureInfo.InvariantCulture, out seconds) || seconds < 1 || seconds > MaxSeconds
                || !int.TryParse(args[3], NumberStyles.None, CultureInfo.InvariantCulture, out warmupMs) || warmupMs > MaxWarmupMs
                || !int.TryParse(args[4], NumberStyles.None, CultureInfo.InvariantCulture, out flags)
                || !uint.TryParse(args[5], NumberStyles.None, CultureInfo.InvariantCulture, out seed))
                return Failure("arguments", "invalid bench arguments");
            try { System.Diagnostics.Process.GetCurrentProcess().PriorityClass = System.Diagnostics.ProcessPriorityClass.Normal; } catch { }
            string reason;
            using (NativeBench native = NativeBench.Load(out reason))
            {
                if (native == null) return Failure("native", reason);
                var config = new NativeBench.Config
                {
                    Size = NativeBench.ConfigSize, Genre = 0, Seconds = seconds, WarmupMs = warmupMs, Flags = flags, Seed = seed
                };
                int capacity = (int)Math.Min(3000000L, seconds * 6000L + 1000);
                var frames = new NativeBench.Frame[capacity];
                int latencyCapacity = Math.Max(4096, seconds * 1000 / MinimumMarkerIntervalMs + 2);
                var latencies = new NativeBench.Latency[latencyCapacity];
                var outcome = new NativeBench.Outcome { Size = NativeBench.OutcomeSize, Adapter = "" };
                int status, workers;
                using (var pressure = new Pressure((flags & 64) != 0, (flags & 128) != 0))
                {
                    workers = pressure.Count;
                    status = native.Run(ref config, frames, capacity, latencies, latencyCapacity, ref outcome);
                }
                if (status == NativeBench.StatusOk && (outcome.Frames >= capacity || outcome.Latencies >= latencyCapacity))
                    return Failure("sample-capacity", "Benchmark sample storage exhausted.");
                if (Environment.GetEnvironmentVariable("PAVISE_BENCH_RAW") == "1")
                {
                    var csv = new System.Text.StringBuilder();
                    csv.AppendLine("type,qpc_or_posted,frame_ms_or_received,cpu_ms_or_presented");
                    csv.AppendFormat(CultureInfo.InvariantCulture, "clock,{0},{1},{2}\n", outcome.Frequency, outcome.LostForeground, seed);
                    for (int i = 0; i < outcome.Frames && i < frames.Length; i++)
                        csv.AppendFormat(CultureInfo.InvariantCulture, "frame,{0},{1:R},{2:R}\n", frames[i].Qpc, frames[i].FrameMs, frames[i].CpuMs);
                    for (int i = 0; i < outcome.Latencies && i < latencies.Length; i++)
                        csv.AppendFormat(CultureInfo.InvariantCulture, "input,{0},{1},{2}\n", latencies[i].Posted, latencies[i].Received, latencies[i].Presented);
                    Console.Error.Write(csv.ToString());
                }
                var result = Describe(seconds, flags, status, outcome, frames, latencies);
                result["pressureThreads"] = workers;
                if ((flags & (64 | 128)) != 0)
                {
                    result["loopbackCommands"] = outcome.Commands;
                    result["loopbackSnapshots"] = outcome.Snapshots;
                    result["simulatedRttMs"] = outcome.Snapshots == 0 ? null : (int?)outcome.RttMs;
                    result["loopbackAvailable"] = outcome.LinkFailed == 0 && outcome.Snapshots > 0;
                }
                if ((flags & 128) != 0)
                {
                    result["activeFrames"] = outcome.ActiveFrames;
                    result["shots"] = outcome.Shots;
                    result["hits"] = outcome.Hits;
                    result["kills"] = outcome.Kills;
                    result["deaths"] = outcome.Deaths;
                    result["controlPercent"] = outcome.ControlPercent;
                }
                return result;
            }
        }

        private static Dictionary<string, object> Describe(int seconds, int flags, int status, NativeBench.Outcome outcome, NativeBench.Frame[] frames, NativeBench.Latency[] latencies)
        {
            int frameCount = Math.Max(0, Math.Min(outcome.Frames, frames.Length));
            int latencyCount = Math.Max(0, Math.Min(outcome.Latencies, latencies.Length));
            var frameMs = new float[frameCount];
            var cpuMs = new float[frameCount];
            for (int i = 0; i < frameCount; i++) { frameMs[i] = frames[i].FrameMs; cpuMs[i] = frames[i].CpuMs; }
            var posted = new long[latencyCount];
            var received = new long[latencyCount];
            var presented = new long[latencyCount];
            for (int i = 0; i < latencyCount; i++) { posted[i] = latencies[i].Posted; received[i] = latencies[i].Received; presented[i] = latencies[i].Presented; }
            BenchStats stats = BenchStats.From(frameMs, cpuMs, frameCount, posted, received, presented, latencyCount, outcome.Frequency);
            var result = new Dictionary<string, object>(StringComparer.Ordinal)
            {
                { "status", StatusKey(status) },
                { "genre", "fps" },
                { "seconds", seconds },
                { "flags", flags },
                { "stage", outcome.Stage },
                { "hr", "0x" + outcome.Hr.ToString("x8", CultureInfo.InvariantCulture) },
                { "adapter", outcome.Adapter ?? "" },
                { "software", outcome.Software != 0 },
                { "width", outcome.Width },
                { "height", outcome.Height },
                { "tearing", outcome.Tearing != 0 },
                { "workers", outcome.Workers },
                { "draws", outcome.Draws },
                { "occluded", outcome.Occluded },
                { "frames", stats.Frames },
                { "firstQpc", frameCount == 0 ? 0L : frames[0].Qpc },
                { "lastQpc", frameCount == 0 ? 0L : frames[frameCount-1].Qpc },
                { "frequency", outcome.Frequency },
                { "averageFps", Round(stats.AverageFps) },
                { "low1Fps", Round(stats.Low1Fps) },
                { "low01Fps", Round(stats.Low01Fps) },
                { "medianFrameMs", Round(stats.MedianFrameMs) },
                { "stutters", stats.Stutters },
                { "averageCpuMs", Round(stats.AverageCpuMs) },
                { "latencySamples", stats.LatencySamples },
                { "latencyMedianMs", Round(stats.LatencyMedianMs) },
                { "latencyP95Ms", Round(stats.LatencyP95Ms) },
                { "deliveryMedianMs", Round(stats.DeliveryMedianMs) }
            };
            return result;
        }

        private static string StatusKey(int status)
        {
            switch (status)
            {
            case NativeBench.StatusOk: return "ok";
            case NativeBench.StatusBadConfig: return "bad-config";
            case NativeBench.StatusLoad: return "load-failed";
            case NativeBench.StatusWindow: return "window-failed";
            case NativeBench.StatusDevice: return "device-failed";
            case NativeBench.StatusShader: return "shader-failed";
            case NativeBench.StatusLostForeground: return "lost-foreground";
            case NativeBench.StatusMemory: return "out-of-memory";
            case NativeBench.StatusClosed: return "closed";
            case NativeBench.StatusUserInput: return "user-input";
            case NativeBench.StatusStartupTimeout: return "startup-timeout";
            default: return "unknown";
            }
        }

        private static double Round(double value) { return value < 0 ? -1 : Math.Round(value, 2); }

        private static Dictionary<string, object> Failure(string status, string reason)
        {
            return new Dictionary<string, object>(StringComparer.Ordinal) { { "status", status }, { "reason", reason ?? "" } };
        }
    }
}
