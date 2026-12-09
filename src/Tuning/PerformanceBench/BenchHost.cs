using System;
using System.Collections.Generic;
using System.Globalization;

namespace PaviseApp
{
    // 只有 FPS 一种场景 记录里仍按类型分组 旧记录里可能有已经去掉的 moba 和 aaa
    internal enum BenchGenre { Fps = 0 }

    // --bench 子进程 由运行中的 Pavise 启动 只跑一次被测程序 把结果写成一行 JSON 交回父进程
    // 进程一开始就转进这里 不建托盘 不读设置 不占单实例锁 不启动守护
    internal static class BenchHost
    {
        internal const string Argument = "--bench";
        // 模拟后台负载的子进程 普通优先级 每条线程忙一阵歇一阵 用来模拟开着浏览器 直播软件时的 CPU 争抢
        internal const string LoadArgument = "--bench-load";
        internal const int MaxLoadSeconds = 900, MaxLoadThreads = 256, LoadPeriodMs = 8;
        internal const string TokenVariable = "PAVISE_BENCH_TOKEN";
        internal const int MaxSeconds = 600, MaxWarmupMs = 60000, LatencyCapacity = 4096;

        internal static string Key(BenchGenre genre)
        {
            return "fps";
        }

        internal static bool TryParseGenre(string key, out BenchGenre genre)
        {
            switch ((key ?? "").Trim().ToLowerInvariant())
            {
            case "fps": genre = BenchGenre.Fps; return true;
            default: genre = BenchGenre.Fps; return false;
            }
        }

        internal static string Arguments(BenchGenre genre, int seconds, int warmupMs, int flags, uint seed)
        {
            return string.Join(" ", Argument, Key(genre), seconds.ToString(CultureInfo.InvariantCulture), warmupMs.ToString(CultureInfo.InvariantCulture),
                flags.ToString(CultureInfo.InvariantCulture), seed.ToString(CultureInfo.InvariantCulture));
        }

        // 不是台架参数时返回 false 交给正常启动流程
        internal static bool TryRun(string[] args, out int exitCode)
        {
            exitCode = 0;
            if (args != null && args.Length != 0 && args[0] == LoadArgument) { exitCode = RunLoad(args); return true; }
            if (args == null || args.Length == 0 || args[0] != Argument) return false;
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
            catch { exitCode = 3; return true; }
            exitCode = Equals(result["status"], "ok") ? 0 : 1;
            return true;
        }

        internal static string LoadArguments(int seconds, int threads, int dutyPercent)
        {
            return string.Join(" ", LoadArgument, seconds.ToString(CultureInfo.InvariantCulture), threads.ToString(CultureInfo.InvariantCulture),
                dutyPercent.ToString(CultureInfo.InvariantCulture));
        }

        internal static bool TryParseLoad(string[] args, out int seconds, out int threads, out int dutyPercent)
        {
            seconds = threads = dutyPercent = 0;
            return args != null && args.Length == 4 && args[0] == LoadArgument
                && int.TryParse(args[1], NumberStyles.None, CultureInfo.InvariantCulture, out seconds) && seconds >= 1 && seconds <= MaxLoadSeconds
                && int.TryParse(args[2], NumberStyles.None, CultureInfo.InvariantCulture, out threads) && threads >= 1 && threads <= MaxLoadThreads
                && int.TryParse(args[3], NumberStyles.None, CultureInfo.InvariantCulture, out dutyPercent) && dutyPercent >= 1 && dutyPercent <= 100;
        }

        // 到时间自己退出 台架提前结束时由启动它的 Pavise 结束它 即使 Pavise 崩了也不会一直占着 CPU
        private static int RunLoad(string[] args)
        {
            int seconds, threads, dutyPercent;
            if (!TryParseLoad(args, out seconds, out threads, out dutyPercent)) return 2;
            // 父进程在对局中会降到低于正常 子进程会跟着继承 这里明确回到普通优先级 才像一个普通的后台程序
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
                    // 错开起点 各条线程不同时忙
                    System.Threading.Thread.Sleep(offset % LoadPeriodMs);
                    uint state = (uint)(offset * 2654435761u + 1);
                    while (clock.ElapsedTicks < endTicks)
                    {
                        long until = clock.ElapsedTicks + busyTicks;
                        while (clock.ElapsedTicks < until) state = state * 1664525u + 1013904223u;
                        if (idleMs > 0) System.Threading.Thread.Sleep(idleMs);
                    }
                    GC.KeepAlive(state);
                }, 64 * 1024);
                thread.IsBackground = true;
                thread.Start();
            }
            System.Threading.Thread.Sleep(seconds * 1000);
            return 0;
        }

        private static Dictionary<string, object> Run(string[] args)
        {
            BenchGenre genre;
            int seconds, warmupMs, flags;
            uint seed;
            if (args.Length != 6 || !TryParseGenre(args[1], out genre)
                || !int.TryParse(args[2], NumberStyles.None, CultureInfo.InvariantCulture, out seconds) || seconds < 1 || seconds > MaxSeconds
                || !int.TryParse(args[3], NumberStyles.None, CultureInfo.InvariantCulture, out warmupMs) || warmupMs > MaxWarmupMs
                || !int.TryParse(args[4], NumberStyles.None, CultureInfo.InvariantCulture, out flags)
                || !uint.TryParse(args[5], NumberStyles.None, CultureInfo.InvariantCulture, out seed))
                return Failure("arguments", "invalid bench arguments");
            // 和从桌面启动的游戏一样从普通优先级开始 不继承启动它的 Pavise 当时的优先级 接管时再由 Pavise 调高
            try { System.Diagnostics.Process.GetCurrentProcess().PriorityClass = System.Diagnostics.ProcessPriorityClass.Normal; } catch { }
            string reason;
            NativeBench.RunFunction run = NativeBench.Load(out reason);
            if (run == null) return Failure("native", reason);
            var config = new NativeBench.Config
            {
                Size = NativeBench.ConfigSize, Genre = (int)genre, Seconds = seconds, WarmupMs = warmupMs, Flags = flags, Seed = seed
            };
            int capacity = (int)Math.Min(3000000L, seconds * 6000L + 1000);
            var frames = new NativeBench.Frame[capacity];
            var latencies = new NativeBench.Latency[LatencyCapacity];
            var outcome = new NativeBench.Outcome { Size = NativeBench.OutcomeSize, Adapter = "" };
            int status = run(ref config, frames, capacity, latencies, LatencyCapacity, ref outcome);
            return Describe(genre, seconds, flags, status, outcome, frames, latencies);
        }

        internal static Dictionary<string, object> Describe(BenchGenre genre, int seconds, int flags, int status, NativeBench.Outcome outcome, NativeBench.Frame[] frames, NativeBench.Latency[] latencies)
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
                { "genre", Key(genre) },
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

        internal static string StatusKey(int status)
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
