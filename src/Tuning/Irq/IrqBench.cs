using System;
using System.IO;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Threading;

namespace PaviseApp
{
    internal sealed class IrqBench
    {
        private const string Image = "Pavise.Dpc.Workload";
        private const string Child = "--internal-irq-load";
        private const string Permit = "PAVISE_IRQ_LAUNCH";
        private const string Raw = "PAVISE_BENCH_RAW";
        private const int WarmupMs = 3000;
        private const int CaptureDelayMs = 1700;
        private const int CaptureSeconds = 20;
        private const string Comparison = "ABBA";
        internal const string Mode = "comparison";
        internal int SegmentCount { get { return Comparison.Length; } }
        private const int Seconds = 24;
        private const int GameSeconds = 600;
        private const int GameFlags = 128;

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();
        private const int Flags = 8 | 16 | 32 | 64; // local messages, uncapped, gated, DPC load
        internal readonly List<Dictionary<string, object>> Runs = new List<Dictionary<string, object>>();
        internal IrqObservation Latest;
#if PAVISE_IRQ_CHECKS
        internal Action<Func<bool>, Action<int, int>> RunForChecks;
#endif
        private IrqCounts combined;
        private string slowest;
        private long slowestTicks;

        internal static bool TryRunChild(string[] args)
        {
            if (args == null || args.Length == 0 || args[0] != Child) return false;
            Environment.ExitCode = 2;
            bool game = args.Length == 3 && args[2] == "game";
            if ((!game && args.Length != 2) || args[1].Length != 32 || Environment.GetEnvironmentVariable(Permit) != args[1] ||
                !Console.IsOutputRedirected || !Console.IsErrorRedirected) return true;
            try
            {
                Environment.SetEnvironmentVariable(Permit, null);
                Environment.SetEnvironmentVariable("PAVISE_BENCH_TOKEN", null);
                // A GUI process has pipes here, but no console whose code page can be changed.
                var utf8 = new System.Text.UTF8Encoding(false);
                Console.SetOut(new StreamWriter(Console.OpenStandardOutput(), utf8) { AutoFlush = true });
                Console.SetError(new StreamWriter(Console.OpenStandardError(), utf8) { AutoFlush = true });
                using (Stream input = typeof(IrqBench).Assembly.GetManifestResourceStream(Image))
                using (var bytes = new MemoryStream())
                {
                    if (input == null || input.Length > 16 * 1024 * 1024) return true;
                    input.CopyTo(bytes);
                    var host = Assembly.Load(bytes.ToArray());
                    var fixedArgs = game
                        ? new[] { "--bench", "fps", GameSeconds.ToString(CultureInfo.InvariantCulture), "0", GameFlags.ToString(CultureInfo.InvariantCulture), "3323" }
                        : new[] { "--bench", "fps", Seconds.ToString(CultureInfo.InvariantCulture),
                            WarmupMs.ToString(CultureInfo.InvariantCulture), Flags.ToString(CultureInfo.InvariantCulture), "3323" };
                    Environment.ExitCode = (int)host.EntryPoint.Invoke(null, new object[] { fixedArgs });
                }
            }
            catch (Exception e) { Console.Error.WriteLine(e.GetBaseException().Message); }
            return true;
        }

        internal static string Title { get { return Lang.Text("中断测试", "Interrupt benchmark"); } }
        internal static string GameTitle { get { return Lang.Text("四角州行动", "Four Corners"); } }
        internal static string CloseGameFirst { get { return Lang.Text("请先关闭试玩窗口", "Close the play window first"); } }

        private const string Gate = @"Local\Pavise_DpcWorkload_V1";
        private static int gameOpen;
        internal static bool GameOpen { get { return Volatile.Read(ref gameOpen) != 0; } }

        internal static bool LaunchGame(GameMode gameMode)
        {
            if (Interlocked.CompareExchange(ref gameOpen, 1, 0) != 0) return false;
            Mutex gameGate = null;
            Process process = null;
            GameDetection session = null;
            try
            {
                // Keep the named object open for the entire child lifetime. The benchmark
                // uses the same atomic create, so concurrent launches cannot both succeed.
                bool created;
                gameGate = new Mutex(false, Gate, out created);
                if (!created) { FinishGame(gameMode, null, null, gameGate); return false; }
                using (var stream = typeof(IrqBench).Assembly.GetManifestResourceStream(Image))
                    if (stream == null) throw new InvalidOperationException("DPC workload unavailable");
                string key = Guid.NewGuid().ToString("N");
                var start = new ProcessStartInfo(Assembly.GetExecutingAssembly().Location, Child + " " + key + " game") {
                    CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true,
                    StandardOutputEncoding = System.Text.Encoding.UTF8, StandardErrorEncoding = System.Text.Encoding.UTF8
                };
                start.EnvironmentVariables[Permit] = key;
                start.EnvironmentVariables["PAVISE_BENCH_LANG"] = Lang.CodeOf(Lang.Cur);
                start.EnvironmentVariables.Remove(Raw);
                start.EnvironmentVariables.Remove("PAVISE_BENCH_WINDOW");
                process = Process.Start(start);
                if (process == null) throw new InvalidOperationException("Game launch failed");
                session = gameMode.RegisterStandaloneGame(process);
                new Thread(() =>
                {
                    try
                    {
                        var error = process.StandardError.ReadToEndAsync();
                        process.StandardOutput.ReadToEnd();
                        process.WaitForExit();
                        error.Wait(3000);
                    }
                    catch (Exception error) { Logger.LogFailure("Game process", error); }
                    finally { FinishGame(gameMode, session, process, gameGate); }
                }) { IsBackground = true, Name = "Pavise.Game" }.Start();
                return true;
            }
            catch
            {
                try
                {
                    if (process != null)
                    {
                        if (!process.HasExited)
                        {
                            process.Kill();
                            process.WaitForExit(3000);
                        }
                    }
                }
                catch (Exception error) { Logger.LogFailure("Game process cleanup", error); }
                finally { FinishGame(gameMode, session, process, gameGate); }
                throw;
            }
        }

        private static void FinishGame(GameMode gameMode, GameDetection session, Process process, Mutex gameGate)
        {
            try { if (session != null) gameMode.EndStandaloneGame(session); }
            catch (Exception error) { Logger.LogFailure("Game session cleanup", error); }
            finally
            {
                if (process != null) process.Dispose();
                if (gameGate != null) gameGate.Dispose();
                Volatile.Write(ref gameOpen, 0);
            }
        }

        internal void Run(Func<bool> cancel, Action<int, int> progress)
        {
#if PAVISE_IRQ_CHECKS
            if (RunForChecks != null) { RunForChecks(cancel, progress); return; }
#endif
            bool created;
            if (GameOpen) throw new InvalidOperationException(CloseGameFirst);
            using (var gate = new Mutex(true, Gate, out created))
            {
                if (!created) throw new InvalidOperationException("DPC test busy");
                try
                {
                    using (var stream = typeof(IrqBench).Assembly.GetManifestResourceStream(Image))
                        if (stream == null) throw new InvalidOperationException("DPC workload unavailable");
                    RunSegments(cancel, progress, Measure);
                }
                finally { gate.ReleaseMutex(); }
            }
        }

        internal void RunSegments(Func<bool> cancel, Action<int, int> progress, Action<bool, Func<bool>> measure)
        {
            for (int i = 0; i < Comparison.Length; i++)
            {
                if (cancel()) throw new OperationCanceledException();
                bool trace = Comparison[i] == 'B';
                progress(i + 1, SegmentCount);
                Logger.InfoFormat("中断测试 第 {0}/{1} 轮，ETW={2}", "IRQ benchmark segment {0}/{1}, ETW={2}", i + 1, SegmentCount, trace);
                measure(trace, cancel);
            }
            if (cancel()) throw new OperationCanceledException();
            if (Runs.Count != SegmentCount || Latest == null || !Latest.Complete)
                throw new InvalidDataException(Lang.Text("中断测试数据不完整", "Incomplete benchmark data"));
            Latest.FromBenchmark = true;
        }

#if PAVISE_IRQ_CHECKS
        internal Action<int, string, string, IrqObservation> Record;
        internal string EmbeddedHost;
#endif
        private void Measure(bool trace, Func<bool> cancel)
        {
            string key = Guid.NewGuid().ToString("N");
            string exe = Assembly.GetExecutingAssembly().Location;
#if PAVISE_IRQ_CHECKS
            if (EmbeddedHost != null) exe = EmbeddedHost;
#endif
            var start = new ProcessStartInfo(exe, Child + " " + key) {
                CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true,
                StandardOutputEncoding = System.Text.Encoding.UTF8, StandardErrorEncoding = System.Text.Encoding.UTF8
            };
            start.EnvironmentVariables[Permit] = key;
            start.EnvironmentVariables["PAVISE_BENCH_LANG"] = Lang.CodeOf(Lang.Cur);
            start.EnvironmentVariables.Remove(Raw);
#if PAVISE_IRQ_CHECKS
            if (Record != null) start.EnvironmentVariables[Raw] = "1";
#endif
            using (var parent = Process.GetCurrentProcess())
            using (var game = Process.Start(start))
            {
                var timer = Stopwatch.StartNew();
                var output = game.StandardOutput.ReadToEndAsync();
                var raw = game.StandardError.ReadToEndAsync();
                IrqObservation report = null;
                double cpu = 0;
                try
                {
                    bool created;
                    using (var release = new EventWaitHandle(false, EventResetMode.ManualReset,
                        @"Local\PaviseBenchRelease-" + game.Id, out created))
                    {
                        if (!created) throw new IOException("DPC gate collision");
                        while (!game.WaitForExit(100))
                        {
                            if (cancel()) throw new OperationCanceledException();
                            if (timer.ElapsedMilliseconds > 15000) throw StartupTimeout();
                            game.Refresh();
                            if (game.MainWindowHandle == IntPtr.Zero || GetForegroundWindow() != game.MainWindowHandle || timer.ElapsedMilliseconds < 2200) continue;
                            release.Set();
                            if (trace)
                            {
                                // 在预热时读取设备清单，避免占用 24 秒帧区间内的采样余量。
                                long begin = timer.ElapsedMilliseconds + WarmupMs + CaptureDelayMs;
                                TimeSpan used = parent.TotalProcessorTime;
                                try
                                {
                                    report = IrqObservation.Capture(CaptureSeconds, cancel, () =>
                                    {
                                        while (timer.ElapsedMilliseconds < begin && !game.WaitForExit(50))
                                            if (cancel()) throw new OperationCanceledException();
                                    }, () => game.HasExited);
                                }
                                catch (OperationCanceledException)
                                {
                                    // Read the child's exit status to distinguish Esc from loss of foreground.
                                    if (cancel() || !game.HasExited) throw;
                                }
                                cpu = (parent.TotalProcessorTime - used).TotalMilliseconds;
                            }
                            break;
                        }
                        while (!game.WaitForExit(100))
                        {
                            if (cancel()) throw new OperationCanceledException();
                            if (timer.Elapsed.TotalSeconds > Seconds + 22)
                                throw new TimeoutException(Lang.Text("测试窗口未按时结束", "The benchmark window did not finish in time"));
                        }
                    }
                    if (cancel()) throw new OperationCanceledException();
                    if (!output.Wait(3000) || !raw.Wait(3000))
                        throw new TimeoutException(Lang.Text("等待测试结果超时", "Timed out waiting for benchmark results"));
#if PAVISE_IRQ_CHECKS
                    if (Record != null) Record(Runs.Count + 1, output.Result, raw.Result, report);
#endif
                    if (string.IsNullOrWhiteSpace(output.Result))
                        throw new InvalidOperationException(Lang.Text("台架未返回结果，退出码 ", "No benchmark result, exit code ") +
                            game.ExitCode + " " + raw.Result.Substring(0, Math.Min(128, raw.Result.Length)));
                    AcceptResult(McpJson.ParseStrict(output.Result) as Dictionary<string, object>, game.ExitCode, trace, report, cpu);
                }
                finally
                {
                    if (!game.HasExited)
                    {
                        // Only the process just created by this test may be closed.
                        try { game.CloseMainWindow(); if (!game.WaitForExit(1200)) game.Kill(); }
                        catch (InvalidOperationException) { }
                    }
                }
            }
        }

        private static TimeoutException StartupTimeout()
        {
            return new TimeoutException(Lang.Text("测试窗口启动超时，请保持全屏前台", "Benchmark startup timed out. Keep it in the foreground."));
        }

        internal void AcceptResult(Dictionary<string,object> row, int exitCode, bool trace, IrqObservation report, double cpu)
        {
            object status;
            if (row == null || !row.TryGetValue("status", out status) || status == null)
                throw new InvalidDataException(Lang.Text("中断测试数据不完整", "Incomplete benchmark data"));
            if (Equals(status, "closed")) throw new OperationCanceledException();
            if (Equals(status, "startup-timeout")) throw StartupTimeout();
            if (Equals(status, "lost-foreground"))
                throw new InvalidOperationException(Lang.Text("已切出全屏，测试结果作废", "Lost foreground. Result discarded."));
            if (Equals(status, "user-input"))
                throw new InvalidOperationException(Lang.Text("检测到按键或鼠标操作，请勿操作测试窗口", "Input detected. Leave the benchmark window untouched."));
            if (exitCode != 0 || !Equals(status, "ok"))
                throw new InvalidOperationException(Lang.Format("测试进程异常结束，状态 {0}，退出码 {1}", "Benchmark ended with status {0}, exit code {1}", status, exitCode));
            Func<string, double> value = k => (double)row[k];
            if (!Equals(row["software"], false) || value("flags") != Flags || value("seconds") != Seconds || value("occluded") != 0 ||
                value("pressureThreads") < 1 || value("frames") < 120 || value("latencySamples") < 80 ||
                value("frequency") != Stopwatch.Frequency ||
                (value("lastQpc") - value("firstQpc")) / Stopwatch.Frequency < Seconds - 0.5)
                throw new InvalidDataException(Lang.Text("前台帧或输入样本不足", "Insufficient foreground frames or input samples"));
            if (Runs.Count != 0)
                foreach (string field in new[] { "adapter", "width", "height", "workers", "pressureThreads", "tearing" })
                    if (!Equals(Runs[0][field], row[field]))
                        throw new InvalidDataException(Lang.Format("测试环境发生变化（{0}）", "Benchmark environment changed ({0})", field));
            row["trace"] = trace;
            row["mode"] = Mode;
            row["latency_source"] = "window_message_to_present_return";
            if (trace)
            {
                if (report == null || !report.Complete || report.Trace.Lossy || report.Trace.Incomplete)
                    throw new InvalidDataException(report != null && !string.IsNullOrEmpty(report.Problem)
                        ? report.Problem : Lang.Text("ETW 采集未完成", "ETW capture did not complete"));
                if (report.Seconds < CaptureSeconds || report.From <= value("firstQpc") || report.Until >= value("lastQpc"))
                    throw new InvalidDataException(Lang.Text("ETW 采样时间与有效帧区间不匹配", "ETW capture fell outside the measured frames"));
                if (report.Load == null || report.Load.Length != report.Grid.Total.Length || Array.Exists(report.Load, x => !x.HasValue))
                    throw new InvalidDataException(Lang.Text("部分逻辑核的负载不可用", "Some CPU counters are unavailable"));
                var total = IrqCounts.Sum(report.Grid.Total);
                if (total.Isr == 0 || total.Dpc == 0)
                    throw new InvalidDataException(Lang.Text("未采集到有效的 ISR 或 DPC 事件", "Missing ISR or DPC events"));
                combined.Merge(total);
                row["isr"] = total.Isr;
                row["dpc"] = total.Dpc;
                row["dpc_ms"] = IrqCounts.Milliseconds(total.DpcTicks);
                row["max_dpc_us"] = IrqCounts.Milliseconds(total.MaxDpcTicks) * 1000;
                row["dpc_500us_or_more"] = total.LongDpc;
                row["events_lost"] = report.Trace.EventsLost;
                row["buffers_lost"] = report.Trace.BuffersLost;
                row["qpc_from"] = report.From;
                row["qpc_until"] = report.Until;
                row["parent_cpu_ms"] = cpu;
                row["consumer_ms"] = report.Grid.ConsumerTime100ns / 10000.0;
                double sum = 0;
                foreach (double? busy in report.Load) sum += busy.Value;
                row["cpu_percent"] = sum / report.Load.Length;
                foreach (var entry in report.Grid.Drivers)
                {
                    var counts = IrqCounts.Sum(entry.Value);
                    if (counts.MaxDpcTicks > slowestTicks) { slowest = entry.Key; slowestTicks = counts.MaxDpcTicks; }
                }
                Latest = report;
            }
            Runs.Add(row);
        }

        private double Mean(string field, bool on)
        {
            double sum = 0;
            int n = 0;
            foreach (var row in Runs) if ((bool)row["trace"] == on) { sum += (double)row[field]; n++; }
            return sum / n;
        }

        private string Pair(string name)
        {
            return Mean(name, false).ToString("F2") + "  →  " + Mean(name, true).ToString("F2");
        }

        internal string Summary()
        {
            return Lang.Text("极限负载 · 关闭采集 → 开启采集（每组两次）", "Extreme load · capture off → on (two runs per group)") +
                "\r\nFPS    " + Pair("averageFps") + "\r\n1% Low    " + Pair("low1Fps") +
                "\r\n0.1% Low    " + Pair("low01Fps") +
                "\r\n" + Lang.Text("窗口消息到 Present 返回 P95（毫秒）   ", "Message to Present return P95 (ms)   ") + Pair("latencyP95Ms") +
                "\r\nCPU    " + Mean("cpu_percent", true).ToString("F1") + "%    " + Runs[0]["width"] + " × " + Runs[0]["height"] +
                "\r\n\r\n" + Lang.Text("两段 ETW 合计    ", "Both ETW windows    ") + "ISR " + combined.Isr + "    DPC " + combined.Dpc +
                "\r\nDPC ≥ 500 μs    " + combined.LongDpc + "    Max " + (1000 * IrqCounts.Milliseconds(slowestTicks)).ToString("F1") + " μs    " + slowest +
                "\r\n" + Lang.Text("逐核分布为最后一段实测。窗口消息不含外设及屏幕延迟。", "CPU distribution shows the last capture. Excludes peripheral and display latency.");
        }
    }
}
