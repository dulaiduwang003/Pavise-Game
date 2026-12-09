using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace PaviseApp
{
    internal sealed class BenchPlan
    {
        internal readonly List<BenchGenre> Genres = new List<BenchGenre>();
        internal int Seconds = 30;
        // 对比模式 每种类型按 关 开 开 关 的顺序各跑一次 抵消越跑越热带来的偏差
        internal bool Compare = true;
        internal bool MeasureInput = true;
        // 测试用 隐藏窗口 软件渲染 输入改为发给自己的消息 不碰前台
        internal bool Headless;
        internal int WarmupMs = 8000;
        // 正式运行前先完整跑一轮不计入结果 让着色器 缓存 显卡和 CPU 频率先热起来 第一轮不接管不吃亏
        internal bool Prewarm = true;
        internal const int PrewarmSeconds = 15;
        // 接管那几次 等 Pavise 全部定下来再从那一刻起预热 最多等这么久 超时照测但记进结果
        // 线程提优开局两分钟内认出的提交线程要过了加载期再复查一次 之后还要追加主逻辑线程 正常要三分钟左右
        internal int TakeoverSettleLimitMs = 300000;
        // 对比模式下每一次都先让被测程序满负荷跑这么久再预热计时 接管和不接管的起跑条件一样
        // 否则接管那几次总在跑了三分钟之后才测 笔记本的睿频功耗预算早已耗尽 温度也上来了 成绩被压低 看起来像负优化
        internal int SoakMs = 180000;
        // 模拟后台负载 每次运行旁边起一个普通优先级的占用程序 每个逻辑处理器约一半时间被占用
        internal bool BackgroundLoad;
        internal const int LoadDutyPercent = 50;
    }

    // 台架的执行 在后台线程依次启动 Pavise.exe --bench 子进程 需要接管的那几次交给 GameMode
    // 每次运行之间等上一局恢复完成 结束后把结果整理成一条记录存进 BenchHistory
    internal sealed class BenchRunner
    {
        internal enum Phase { Idle, Running, Completed, Failed, Cancelled }

        private readonly GameMode mode;
        private readonly object sync = new object();
        private Thread worker;
        private volatile bool cancel;
        private Process child;
        private Phase phase = Phase.Idle;
        private int step, steps;
        private string currentGenre, reason, lastRecordId, stage;
        private bool currentTakeover;
        private DateTime startedUtc;
        private int estimatedSeconds;

        // 状态变化时在后台线程上通知 界面自己切回界面线程
        internal event Action Changed;

        internal BenchRunner(GameMode mode) { this.mode = mode; }

        internal const int MinSeconds = 10, MaxSeconds = 120;

        internal bool Running { get { lock (sync) return phase == Phase.Running; } }

        internal Dictionary<string, object> Snapshot()
        {
            lock (sync)
            {
                int elapsed = phase == Phase.Running ? (int)(DateTime.UtcNow - startedUtc).TotalSeconds : 0;
                return new Dictionary<string, object>(StringComparer.Ordinal)
                {
                    { "state", PhaseKey(phase) },
                    { "step", step },
                    { "steps", steps },
                    { "genre", currentGenre },
                    { "takeover", currentTakeover },
                    { "stage", stage },
                    { "elapsedSeconds", elapsed },
                    { "estimatedSeconds", estimatedSeconds },
                    { "reason", reason },
                    { "recordId", lastRecordId }
                };
            }
        }

        internal static string PhaseKey(Phase value)
        {
            switch (value)
            {
            case Phase.Running: return "running";
            case Phase.Completed: return "completed";
            case Phase.Failed: return "failed";
            case Phase.Cancelled: return "cancelled";
            default: return "idle";
            }
        }

        // 每次运行的预计秒数 预热 测量 加上启动和恢复的余量 接管那几次再加上等功能生效的时间 开头的预热轮另算
        internal const int SettleAllowanceSeconds = 180;

        internal static int EstimateSeconds(BenchPlan plan)
        {
            int runs = plan.Genres.Count * (plan.Compare ? 4 : 1);
            int total = runs * (plan.Seconds + plan.WarmupMs / 1000 + 4);
            // 对比模式每一次都预载 只测一次且接管时等功能生效
            total += plan.Compare ? runs * Math.Max(plan.SoakMs / 1000, SettleAllowanceSeconds) : (plan.Genres.Count > 0 ? SettleAllowanceSeconds : 0);
            if (plan.Prewarm) total += BenchPlan.PrewarmSeconds + 4;
            return total;
        }

        internal bool TryStart(BenchPlan plan, Dictionary<string, object> context, out string failure)
        {
            if (plan == null || plan.Genres.Count == 0) { failure = "no-genre"; return false; }
            if (plan.Seconds < MinSeconds || plan.Seconds > MaxSeconds) { failure = "bad-seconds"; return false; }
            string takeoverReason;
            if ((plan.Compare || mode.Enabled) && !mode.CanTakeOverBench(out takeoverReason)) { failure = takeoverReason; return false; }
            lock (sync)
            {
                if (phase == Phase.Running) { failure = "already-running"; return false; }
                phase = Phase.Running;
                step = 0;
                steps = plan.Genres.Count * (plan.Compare ? 4 : 1);
                currentGenre = null;
                stage = null;
                reason = null;
                startedUtc = DateTime.UtcNow;
                estimatedSeconds = EstimateSeconds(plan);
                cancel = false;
                worker = new Thread(() => Run(plan, context)) { IsBackground = true, Name = "Pavise bench" };
            }
            Notify();
            worker.Start();
            failure = null;
            return true;
        }

        internal void Cancel()
        {
            cancel = true;
            Process running;
            lock (sync) running = child;
            if (running != null) { try { running.Kill(); } catch { } }
        }

        private void SetStage(string value)
        {
            lock (sync) stage = value;
            Notify();
        }

        private void Notify()
        {
            Action changed = Changed;
            if (changed != null) { try { changed(); } catch { } }
        }

        private void Run(BenchPlan plan, Dictionary<string, object> context)
        {
            var runs = new List<Dictionary<string, object>>();
            string failure = null;
            mode.BeginBenchRun();
            if (context != null) context["persistentTweaks"] = PersistentTweaks();
            try
            {
                if (plan.Prewarm && plan.Genres.Count > 0 && !cancel)
                {
                    lock (sync) { stage = "prewarm"; currentGenre = BenchHost.Key(plan.Genres[0]); currentTakeover = false; }
                    Notify();
                    Dictionary<string, object> warm = RunOnce(plan, plan.Genres[0], false, true);
                    string warmStatus = warm["status"] as string;
                    if (warmStatus == "closed") cancel = true;
                    else if (warmStatus != "ok" && !cancel) failure = warmStatus;
                }
                foreach (BenchGenre genre in plan.Genres)
                {
                    if (failure != null || cancel) break;
                    bool[] order = plan.Compare ? new[] { false, true, true, false } : new[] { mode.Enabled };
                    foreach (bool takeover in order)
                    {
                        if (cancel) break;
                        lock (sync) { step++; currentGenre = BenchHost.Key(genre); currentTakeover = takeover; stage = "run"; }
                        Notify();
                        Dictionary<string, object> result = RunOnce(plan, genre, takeover, false);
                        runs.Add(result);
                        if (!takeover && context != null && Equals(result["baselineClean"], false)) context["baselineDirty"] = true;
                        string status = result["status"] as string;
                        // 测试窗口里按 Esc 等于取消 不保存记录
                        if (status == "closed") { cancel = true; break; }
                        if (status != "ok") { failure = status; break; }
                    }
                    if (failure != null || cancel) break;
                }
            }
            catch (Exception ex)
            {
                failure = "exception";
                Logger.WarnFormat("性能台架异常：{0}", "Bench failed: {0}", ex.GetType().Name + ": " + ex.Message);
            }
            finally
            {
                mode.EndBenchRun();
            }
            Phase outcome = cancel ? Phase.Cancelled : failure != null ? Phase.Failed : Phase.Completed;
            string recordId = null;
            if (outcome != Phase.Cancelled && runs.Count > 0)
            {
                Dictionary<string, object> record = BenchRecord.Build(plan, context, runs, outcome == Phase.Completed ? null : failure);
                recordId = record["id"] as string;
                if (!BenchHistory.Add(record)) Logger.Warn("性能台架记录保存失败", "Saving the bench record failed");
            }
            lock (sync)
            {
                phase = outcome;
                reason = cancel ? "cancelled" : failure;
                lastRecordId = recordId;
                child = null;
            }
            Logger.InfoFormat("性能台架结束：{0} {1}", "Bench finished: {0} {1}", PhaseKey(outcome), failure ?? "");
            Notify();
        }

        // prewarm 为 true 时是开头那一轮 只测 PrewarmSeconds 秒 不再预热 结果不进记录
        private Dictionary<string, object> RunOnce(BenchPlan plan, BenchGenre genre, bool takeover, bool prewarm)
        {
            WaitRestored(20000);
            // 不接管的那次是纯净基线 被测程序启动前就撤掉 Pavise 运行中的全部功能 预热期间已经生效
            bool clean = false;
            if (!takeover)
            {
                mode.BeginBenchBaseline();
                // 电源计划 计时器精度等全局环境撤回需要时间 等撤干净再开测 撤不干净也测 但记进结果
                var clock = Stopwatch.StartNew();
                while (!(clean = mode.BenchBaselineClean) && clock.ElapsedMilliseconds < 30000 && !cancel) Thread.Sleep(200);
            }
            try
            {
                Dictionary<string, object> result = RunOnceCore(plan, genre, takeover,
                    prewarm ? BenchPlan.PrewarmSeconds : plan.Seconds, prewarm ? 0 : plan.WarmupMs, prewarm || !plan.Compare ? 0 : plan.SoakMs);
                if (!takeover && result != null) result["baselineClean"] = clean;
                return result;
            }
            finally { if (!takeover) mode.EndBenchBaseline(); }
        }

        // 要重启才能撤掉的系统增强 基线里也还在 记进记录
        internal static List<object> PersistentTweaks()
        {
            var list = new List<object>();
            try
            {
                PerformanceTuning.SystemEnhancementObservation[] parts = PerformanceTuning.ReadSystemEnhancements();
                foreach (SystemEnhancementPart part in PerformanceTuning.SystemEnhancementParts)
                    if (parts[(int)part] != null && parts[(int)part].Requested) list.Add(part.ToString());
            }
            catch { }
            try { if (GlobalTimerResTweak.EnabledByPavise) list.Add("GlobalTimerResolution"); } catch { }
            try { if (MsiModeTweak.EnabledByPavise) list.Add("MsiMode"); } catch { }
            try { if (MemCompressTweak.EnabledByPavise) list.Add("MemoryCompression"); } catch { }
            try { if (GpuIrqCheck.HasResidue) list.Add("GpuIrqAffinity"); } catch { }
            return list;
        }

        // soakMs 大于 0 时 放行前被测程序至少要满负荷跑这么久 接管时还要等功能全部生效
        private Dictionary<string, object> RunOnceCore(BenchPlan plan, BenchGenre genre, bool takeover, int seconds, int warmupMs, int soakMs)
        {
            int flags = NativeBench.FlagUncapped;
            bool gated = takeover || soakMs > 0;
            if (gated) flags |= NativeBench.FlagWaitRelease;
            if (plan.Headless) flags |= NativeBench.FlagHidden | NativeBench.FlagWarp | (plan.MeasureInput ? NativeBench.FlagPostInput : 0);
            else if (plan.MeasureInput) flags |= NativeBench.FlagInjectInput;
            string token = Guid.NewGuid().ToString("N");
            var start = new ProcessStartInfo(Application.ExecutablePath, BenchHost.Arguments(genre, seconds, warmupMs, flags, 20261208u))
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true
            };
            start.EnvironmentVariables[BenchHost.TokenVariable] = token;
            // 后台负载先于被测程序启动 预热期间就已经在争抢 结束或失败时一律结束它
            Process load = null;
            if (plan.BackgroundLoad)
            {
                var loadStart = new ProcessStartInfo(LoadExecutable(),
                    BenchHost.LoadArguments(Math.Min(BenchHost.MaxLoadSeconds, warmupMs / 1000 + seconds + 20 + Math.Max(soakMs, takeover ? plan.TakeoverSettleLimitMs : 0) / 1000), Math.Min(BenchHost.MaxLoadThreads, Environment.ProcessorCount), BenchPlan.LoadDutyPercent))
                {
                    UseShellExecute = false, CreateNoWindow = true
                };
                try { load = Process.Start(loadStart); }
                catch (Exception ex) { return Failure(genre, takeover, "load-failed", ex.GetType().Name); }
                if (load == null) return Failure(genre, takeover, "load-failed", null);
            }
            Process process;
            try { process = Process.Start(start); }
            catch (Exception ex) { StopLoad(load); return Failure(genre, takeover, "start-failed", ex.GetType().Name); }
            if (process == null) { StopLoad(load); return Failure(genre, takeover, "start-failed", null); }
            lock (sync) child = process;
            EventWaitHandle release = null;
            try
            {
                var output = process.StandardOutput.ReadToEndAsync();
                process.StandardError.ReadToEndAsync();
                bool takeoverStarted = false, takeoverConfirmed = false, foreignSession = false;
                string takeoverFailure = null;
                // 被测程序按自己的进程号找这个事件 放行前它照常渲染 Pavise 才能识别它的线程
                if (gated)
                {
                    try { release = new EventWaitHandle(false, EventResetMode.ManualReset, ReleaseEventName(process.Id)); }
                    catch (Exception ex) { try { process.Kill(); } catch { } return Failure(genre, takeover, "start-failed", "release " + ex.GetType().Name); }
                }
                if (takeover)
                {
                    long creation = Creation(process);
                    if (!mode.TryBeginBenchTakeover(process.Id, creation, Application.ExecutablePath, out takeoverFailure)) takeoverFailure = takeoverFailure ?? "takeover-refused";
                    else takeoverStarted = true;
                }
                // 接管没能开始时不用等功能生效 但预载照旧 和不接管的那几次一样
                bool settledKnown = !takeoverStarted;
                bool released = release == null;
                if (!released) SetStage(takeoverStarted ? "settle" : "soak");
                string settleIssue = null;
                long donePass = -1;
                long settledMs = -1, releasedMs = 0;
                int limitMs = warmupMs + seconds * 1000 + 60000 + Math.Max(soakMs, takeover ? plan.TakeoverSettleLimitMs : 0);
                var clock = Stopwatch.StartNew();
                while (!process.WaitForExit(200))
                {
                    if (takeoverStarted && !takeoverConfirmed && mode.BenchSessionActive) takeoverConfirmed = true;
                    if (!settledKnown)
                    {
                        // 每项功能都有了结论才算定下来 有功能确定没能生效时不再干等 但这一次记为没有全部生效
                        // 全部有结论后 还要等会话再跑完一轮 同一轮里后做的步骤也落地了才算
                        SessionSettle settle = takeoverConfirmed ? mode.ReadSessionSettle() : SessionSettle.NoSession();
                        bool timedOut = clock.ElapsedMilliseconds >= plan.TakeoverSettleLimitMs;
                        if (!settle.Done) donePass = -1;
                        else if (donePass < 0) donePass = settle.Pass;
                        if ((settle.Done && settle.Pass > donePass) || timedOut)
                        {
                            settledKnown = true;
                            settledMs = clock.ElapsedMilliseconds;
                            settleIssue = settle.Settled ? null : settle.Done ? "failed:" + settle.Failed : "timeout:" + settle.Pending;
                            if (settleIssue == null) Logger.InfoFormat("性能台架：Pavise 接管已全部生效，用时 {0} 毫秒", "Bench: Pavise settled after {0} ms", settledMs);
                            else Logger.WarnFormat("性能台架：Pavise 接管未能全部生效（{0}），照常测试", "Bench: Pavise did not fully settle ({0}); measuring anyway", settleIssue);
                            if (!released && clock.ElapsedMilliseconds < soakMs) SetStage("soak");
                        }
                    }
                    // 功能定下来 而且预载够了才放行 两种状态都从满负荷跑了同样久之后开始预热
                    if (!released && settledKnown && clock.ElapsedMilliseconds >= soakMs)
                    {
                        released = true;
                        releasedMs = clock.ElapsedMilliseconds;
                        SetStage("run");
                        try { release.Set(); } catch { }
                        Logger.InfoFormat("性能台架：被测程序已满负荷运行 {0} 毫秒，开始预热", "Bench: bench program ran under full load for {0} ms; warming up", releasedMs);
                    }
                    if (!takeover && mode.IsActive) foreignSession = true;
                    if (cancel || clock.ElapsedMilliseconds > limitMs) { try { process.Kill(); } catch { } process.WaitForExit(5000); break; }
                }
                if (takeoverStarted && !takeoverConfirmed && mode.BenchSessionActive) takeoverConfirmed = true;
                mode.EndBenchTakeover();
                if (cancel) return Failure(genre, takeover, "cancelled", null);
                if (clock.ElapsedMilliseconds > limitMs) return Failure(genre, takeover, "timeout", null);
                if (!output.Wait(3000)) return Failure(genre, takeover, "no-output", null);
                Dictionary<string, object> result = Parse(output.Result, token);
                if (result == null) return Failure(genre, takeover, "bad-output", null);
                result["takeover"] = takeover;
                result["takeoverConfirmed"] = takeoverConfirmed;
                if (gated) result["preloadMs"] = releasedMs;
                if (takeover && takeoverStarted)
                {
                    result["settleMs"] = settledMs;
                    result["settled"] = settledMs >= 0 && settleIssue == null;
                    if (settleIssue != null) result["settleIssue"] = settleIssue;
                }
                if (takeover && takeoverFailure != null) { result["status"] = "takeover-failed"; result["reason"] = takeoverFailure; }
                else if (takeover && !takeoverConfirmed) { result["status"] = "takeover-failed"; result["reason"] = "not-detected"; }
                else if (foreignSession) { result["status"] = "game-running"; }
                return result;
            }
            finally
            {
                mode.EndBenchTakeover();
                lock (sync) child = null;
                process.Dispose();
                if (release != null) release.Dispose();
                StopLoad(load);
            }
        }

        // 模拟负载要像浏览器一样是个独立的后台程序 用 Pavise.exe 本身会和被测程序同路径
        // 后台治理按路径认游戏家族 会把它当成游戏的一部分保护起来 测不到后台压制
        // 复制一份改名放到临时目录再运行 名字不能以 Pavise 开头 否则会被当成 Pavise 自己的程序放过 复制失败就退回本体
        private static string LoadExecutable()
        {
            string self = Application.ExecutablePath;
            try
            {
                string dir = Path.Combine(Path.GetTempPath(), "PaviseBenchLoad");
                string copy = Path.Combine(dir, "BenchBackgroundLoad.exe");
                Directory.CreateDirectory(dir);
                var source = new FileInfo(self);
                var target = new FileInfo(copy);
                if (!target.Exists || target.Length != source.Length || target.LastWriteTimeUtc != source.LastWriteTimeUtc)
                {
                    File.Copy(self, copy, true);
                    File.SetLastWriteTimeUtc(copy, source.LastWriteTimeUtc);
                }
                string config = self + ".config";
                if (File.Exists(config)) File.Copy(config, copy + ".config", true);
                return copy;
            }
            catch (IOException) { return self; }
            catch (UnauthorizedAccessException) { return self; }
        }

        private static void StopLoad(Process load)
        {
            if (load == null) return;
            try { if (!load.HasExited) load.Kill(); } catch { }
            try { load.WaitForExit(3000); } catch { }
            load.Dispose();
        }

        private void WaitRestored(int timeoutMs)
        {
            var clock = Stopwatch.StartNew();
            while (!mode.BenchRestoreSettled && clock.ElapsedMilliseconds < timeoutMs && !cancel) Thread.Sleep(200);
        }

        internal static string ReleaseEventName(int pid)
        {
            return "Local\\PaviseBenchRelease-" + pid.ToString(CultureInfo.InvariantCulture);
        }

        private static Dictionary<string, object> Parse(string text, string token)
        {
            if (string.IsNullOrEmpty(text)) return null;
            string line = text.Trim();
            int newline = line.LastIndexOf('\n');
            if (newline >= 0) line = line.Substring(newline + 1).Trim();
            try
            {
                var result = McpJson.Parse(line) as Dictionary<string, object>;
                if (result == null) return null;
                object received;
                if (!result.TryGetValue("token", out received) || !string.Equals(received as string, token, StringComparison.Ordinal)) return null;
                result.Remove("token");
                return result;
            }
            catch (FormatException) { return null; }
        }

        private static Dictionary<string, object> Failure(BenchGenre genre, bool takeover, string status, string detail)
        {
            return new Dictionary<string, object>(StringComparer.Ordinal)
            {
                { "status", status }, { "genre", BenchHost.Key(genre) }, { "takeover", takeover }, { "reason", detail ?? "" }
            };
        }

        private static long Creation(Process process)
        {
            long created, exited, kernel, user;
            try { return GetProcessTimes(process.Handle, out created, out exited, out kernel, out user) ? created : 0; }
            catch { return 0; }
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GetProcessTimes(IntPtr process, out long creation, out long exit, out long kernel, out long user);
    }
}
