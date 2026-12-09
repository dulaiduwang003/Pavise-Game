using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace PaviseApp
{
    // 体检页的性能台架 顶部切换 系统体检 与 性能台架 台架面板盖在体检内容上面 不改体检自己的布局和状态
    // 子标签 测试 和 记录 执行见 BenchRunner 记录见 BenchHistory
    internal partial class PanelForm
    {
        private const int AuditTabsHeight = 44;
        private static readonly int[] BenchSecondsChoices = { 30, 60 };

        private TierPicker auditTabs;
        private DBPanel benchPanel;
        private TierPicker benchLengthPicker, benchModePicker, benchLoadPicker;
        private PillButton btnBenchStart;
        private BenchHeroCard benchHero;
        private BenchOptionsCard benchOptions;
        private const int BenchOptionLength = 0, BenchOptionMode = 1, BenchOptionLoad = 2;
        private BenchTabStrip benchTabs;
        private const int BenchTabTest = 0, BenchTabRecords = 1;
        private readonly List<BenchRecordRow> benchRecordRows = new List<BenchRecordRow>();
        // 展开的记录 按记录编号保存 重建列表时保持 第一次打开只展开最新一条
        private readonly HashSet<string> benchExpanded = new HashSet<string>(StringComparer.Ordinal);
        private bool benchExpandSeeded;
        private bool benchWasRunning, benchScrollToRecords;
        private BenchRunner benchRunner;
        private System.Windows.Forms.Timer benchClock;

        private BenchRunner Bench { get { return benchRunner ?? (benchRunner = CreateBenchRunner()); } }

        private BenchRunner CreateBenchRunner()
        {
            var runner = new BenchRunner(gameMode);
            runner.Changed += () =>
            {
                try { if (IsHandleCreated && !IsDisposed) BeginInvoke((Action)RefreshBenchPresentation); } catch (InvalidOperationException) { }
            };
            return runner;
        }

        private bool BenchSelected { get { return auditTabs != null && auditTabs.Index == 1; } }

        private void BuildBenchPanel()
        {
            auditTabs = new TierPicker
            {
                Name = "AuditTabs",
                Labels = new[] { Lang.Text("系统体检", "System checkup"), Lang.Text("性能台架", "Performance bench") },
                StrongSelection = true,
                Index = 0
            };
            auditTabs.IndexChanged = delegate { ShowAuditTab(); };
            pageAudit.Controls.Add(auditTabs);

            benchPanel = new DBPanel { Name = "BenchPanel", BackColor = Theme.Bg, AutoScroll = true, Visible = false };
            Native.Dark(benchPanel);
            pageAudit.Controls.Add(benchPanel);
            benchPanel.BringToFront();
            auditTabs.BringToFront();

            // 开始和取消是同一个按钮 运行时变成取消 底色跟卡片一致 切角处才不露底
            btnBenchStart = new PillButton(Lang.Text("开始测试", "Start bench"), BtnKind.Primary) { Name = "BenchStart", Size = new Size(Theme.S(132), Theme.S(38)), Bg = Theme.Card };
            btnBenchStart.Click += delegate { if (Bench.Running) Bench.Cancel(); else StartBenchFromUi(); };
            benchHero = new BenchHeroCard { Name = "BenchHero", Title = Lang.Text("性能台架", "Performance bench") };
            benchHero.Host(btnBenchStart);
            benchPanel.Controls.Add(benchHero);
            benchHero.Desc = Lang.Text(
                "用一段第一人称竞技场枪战（敌人跑动开火、曳光和手雷爆炸）测试，比较 Pavise 接管与不接管时的帧率、1% Low、卡顿和输入延迟。测试时全屏运行，期间请不要操作鼠标键盘；切走窗口这一次结果作废，连按两次 Esc 可以退出。",
                "Runs a first-person arena shootout (moving, shooting enemies, tracers and grenades) and compares frame rate, 1% low, stutter and input latency with and without Pavise. It runs full screen; do not touch the mouse or keyboard meanwhile, or the run is discarded. Press Esc twice to quit.");

            benchLengthPicker = new TierPicker { Name = "BenchLength", Labels = new[] { Lang.Text("快速 30 秒", "Quick 30 s"), Lang.Text("标准 60 秒", "Standard 60 s") }, Index = 0, Size = new Size(Theme.S(240), Theme.S(38)) };
            benchModePicker = new TierPicker { Name = "BenchMode", Labels = new[] { Lang.Text("开关对比", "On/off compare"), Lang.Text("只测当前", "Current only") }, Index = 0, Size = new Size(Theme.S(240), Theme.S(38)) };
            benchLoadPicker = new TierPicker { Name = "BenchLoad", Labels = new[] { Lang.Text("后台空闲", "Idle background"), Lang.Text("模拟后台负载", "Simulated load") }, Index = 0, Size = new Size(Theme.S(240), Theme.S(38)) };
            foreach (TierPicker picker in new[] { benchLengthPicker, benchModePicker, benchLoadPicker })
                picker.IndexChanged = delegate { RefreshBenchPresentation(); };
            benchOptions = new BenchOptionsCard { Name = "BenchOptions" };
            benchOptions.Add(Lang.Text("测试时长", "Duration"), benchLengthPicker);
            benchOptions.Add(Lang.Text("测试方式", "Method"), benchModePicker);
            benchOptions.Add(Lang.Text("后台环境", "Background"), benchLoadPicker);
            benchPanel.Controls.Add(benchOptions);

            benchTabs = new BenchTabStrip { Name = "BenchTabs", Labels = new[] { Lang.Text("测试", "Test"), Lang.Text("记录", "Records") }, Badges = new string[2] };
            benchTabs.AccessibleName = Lang.Text("性能台架", "Performance bench");
            benchTabs.IndexChanged = delegate { benchPanel.AutoScrollPosition = Point.Empty; LayoutBenchContent(); };
            benchPanel.Controls.Add(benchTabs);

            benchClock = new System.Windows.Forms.Timer { Interval = 1000 };
            benchClock.Tick += delegate { if (Bench.Running) RefreshBenchStatus(); else benchClock.Stop(); };
            ShowAuditTab();
        }

        private void ShowAuditTab()
        {
            if (benchPanel == null) return;
            bool bench = BenchSelected;
            benchPanel.Visible = bench;
            if (bench)
            {
                benchPanel.BringToFront();
                auditTabs.BringToFront();
                RefreshBenchPresentation();
            }
            LayoutAuditViewport();
        }

        // 体检布局的最后一步 台架切换条在最上面 台架面板盖住切换条以下的全部区域
        private void LayoutBenchPanel(int left, int width, int height)
        {
            if (auditTabs == null || benchPanel == null) return;
            auditTabs.SetBounds(left, Theme.S(10), Math.Min(Theme.S(300), width), Theme.S(34));
            int top = Theme.S(AuditTabsHeight + 8);
            benchPanel.SetBounds(left, top, width, Math.Max(1, height - top - Theme.S(8)));
            LayoutBenchContent();
        }

        private bool benchArranging;

        // 展开的记录按完整高度排
        private void LayoutBenchContent()
        {
            if (benchPanel == null || benchArranging) return;
            benchArranging = true;
            try
            {
                Point scroll = new Point(0, -benchPanel.AutoScrollPosition.Y);
                benchPanel.AutoScrollPosition = Point.Empty;
                int width = SettingsContentWidth(benchPanel);
                int gap = Theme.S(14);
                benchTabs.SetBounds(0, 0, width, benchTabs.PreferredHeight);
                benchTabs.Invalidate();
                int top = benchTabs.Bottom + gap;
                bool test = benchTabs.Index == BenchTabTest;
                benchHero.Visible = test;
                benchOptions.Visible = test;
                foreach (BenchRecordRow row in benchRecordRows) row.Visible = !test;
                if (test)
                {
                    benchHero.SetBounds(0, top, width, benchHero.PreferredHeightFor(width));
                    benchHero.PerformLayout();
                    benchHero.Invalidate();
                    benchOptions.SetBounds(0, benchHero.Bottom + gap, width, benchOptions.PreferredHeightFor(width));
                    benchOptions.PerformLayout();
                    benchOptions.Invalidate();
                    top = benchOptions.Bottom;
                }
                else
                    foreach (BenchRecordRow row in benchRecordRows)
                    {
                        row.SetBounds(0, top, width, row.PreferredHeightFor(width));
                        row.Invalidate();
                        top = row.Bottom + Theme.S(8);
                    }
                benchPanel.AutoScrollMinSize = new Size(0, top + Theme.S(12));
                benchPanel.AutoScrollPosition = scroll;
            }
            finally { benchArranging = false; }
        }

        private BenchPlan BenchPlanFromUi()
        {
            var plan = new BenchPlan();
            plan.Genres.Add(BenchGenre.Fps);
            plan.Seconds = BenchSecondsChoices[Math.Max(0, Math.Min(BenchSecondsChoices.Length - 1, benchLengthPicker.Index))];
            plan.Compare = benchModePicker.Index != 1;
            plan.BackgroundLoad = benchLoadPicker.Index == 1;
            return plan;
        }

        private void StartBenchFromUi()
        {
            string failure;
            if (!TryStartBench(BenchPlanFromUi(), out failure)) PaviseDialog.Warn(this, "PAVISE", BenchReasonText(failure));
        }

        // 界面和 MCP 共用 体检进行中不能开始 两者都会动对局状态
        private bool TryStartBench(BenchPlan plan, out string failure)
        {
            if (Volatile.Read(ref auditBusy) == 1) { failure = "checkup-running"; return false; }
            if (!Bench.TryStart(plan, BenchContext(), out failure)) return false;
            if (benchClock != null) benchClock.Start();
            RefreshBenchPresentation();
            return true;
        }

        private Dictionary<string, object> BenchContext()
        {
            return McpMap(
                "mode", gameMode.Preset == PerformancePreset.Competitive ? "competitive" : "smart",
                "guardEnabled", gameMode.Enabled,
                "backgroundGovernance", gameMode.SuppressBackground);
        }

        private void RefreshBenchPresentation()
        {
            if (benchPanel == null || benchPanel.IsDisposed) return;
            RefreshBenchStatus();
            if (BenchSelected) RenderBenchRecords();
            LayoutBenchContent();
            if (benchScrollToRecords && BenchSelected)
            {
                benchScrollToRecords = false;
                benchTabs.Index = BenchTabRecords;
                benchPanel.AutoScrollPosition = Point.Empty;
                LayoutBenchContent();
            }
        }

        private void RefreshBenchStatus()
        {
            if (benchHero == null) return;
            Dictionary<string, object> state = Bench.Snapshot();
            bool running = Equals(state["state"], "running");
            // 跑完一次切到记录 新的一条在最上面并展开 不论成败都把收起的主窗口带回前台
            bool finished = benchWasRunning && !running;
            if (finished && Equals(state["state"], "completed")) benchScrollToRecords = true;
            benchWasRunning = running;
            if (finished) BeginInvoke((Action)ShowPanel);
            btnBenchStart.Text = running ? Lang.T("dlg.cancel") : Lang.Text("开始测试", "Start bench");
            btnBenchStart.Invalidate();
            foreach (TierPicker picker in new[] { benchLengthPicker, benchModePicker, benchLoadPicker }) picker.Enabled = !running;
            benchOptions.SetSummary(BenchOptionLoad, benchLoadPicker.Index == 1
                ? Lang.Text("测试时旁边再跑一个普通优先级的占用程序，每个逻辑处理器约一半时间被占用，模拟开着浏览器、直播软件的情况。测试期间电脑会变卡，结果不能和后台空闲的记录直接比。", "Runs a normal-priority CPU load beside the bench, keeping every logical processor busy about half the time, like a browser and streaming software in the background. The PC is sluggish meanwhile, and results are not comparable with idle-background records.")
                : Lang.Text("只跑测试程序本身。后台越干净，接管与不接管的差距越小。", "Runs the bench alone. The cleaner the background, the smaller the gap between Pavise on and off."));
            benchOptions.SetSummary(BenchOptionMode, benchModePicker.Index != 1 ? Lang.Text("按 不接管、接管、接管、不接管 各跑一次，抵消机器越跑越热的偏差。不接管时撤掉 Pavise 运行中的全部功能。", "Runs off, on, on, off to cancel out the machine warming up. Off runs undo every running Pavise feature.")
                : Lang.Text("按当前守护状态只跑一次。", "Runs once in the current guard state."));
            string estimate = Lang.Text("预计用时 ", "Estimated ") + Clock(BenchRunner.EstimateSeconds(BenchPlanFromUi()));
            benchOptions.SetSummary(BenchOptionLength, estimate);
            string reason = state["reason"] as string;
            benchHero.Warning = false;
            benchHero.Progress = -1;
            if (running)
            {
                bool takeover = Equals(state["takeover"], true);
                int elapsed = (int)state["elapsedSeconds"], estimated = (int)state["estimatedSeconds"];
                benchHero.Status = Lang.Text("正在测试 第 ", "Running ") + state["step"] + "/" + state["steps"] + " · "
                    + (takeover ? Lang.Text("Pavise 接管", "Pavise on") : Lang.Text("不接管", "Pavise off")) + " · "
                    + Clock(elapsed) + " / " + Lang.Text("约 ", "about ") + Clock(estimated);
                benchHero.Progress = estimated > 0 ? Math.Min(1.0, elapsed / (double)estimated) : 0;
            }
            else if (Equals(state["state"], "failed") && reason != null)
            {
                benchHero.Status = Lang.Text("上次测试未完成：", "Last bench did not finish: ") + BenchReasonText(reason);
                benchHero.Warning = true;
            }
            else
                benchHero.Status = Lang.Text("准备就绪 · ", "Ready · ") + estimate;
            benchHero.Invalidate();
            benchOptions.Invalidate();
        }

        private static string Clock(int seconds)
        {
            seconds = Math.Max(0, seconds);
            return (seconds / 60).ToString(CultureInfo.InvariantCulture) + ":" + (seconds % 60).ToString("00", CultureInfo.InvariantCulture);
        }

        internal static string BenchGenreLabel(string key)
        {
            return key == "moba" ? "MOBA" : key == "aaa" ? "3A" : key == "fps" ? "FPS" : key ?? "";
        }

        internal static string BenchReasonText(string reason)
        {
            switch (reason)
            {
            case "guard-off": return Lang.Text("守护未开启，无法测出 Pavise 接管的效果，请先打开守护。", "The guard is off, so Pavise cannot take over the bench. Turn the guard on first.");
            case "guard-busy": return Lang.Text("Pavise 正在恢复或退出，请稍后再试。", "Pavise is restoring or shutting down. Try again shortly.");
            case "library-unavailable": return Lang.Text("游戏库暂时不可用，请稍后再试。", "The game library is unavailable right now. Try again shortly.");
            case "game-running": return Lang.Text("有游戏正在运行，请先退出游戏再测试。", "A game is running. Exit it before running the bench.");
            case "checkup-running": return Lang.Text("体检正在进行，请等体检结束。", "A checkup is running. Wait for it to finish.");
            case "already-running": return Lang.Text("台架正在运行。", "The bench is already running.");
            case "lost-foreground": return Lang.Text("测试窗口被切走，这次结果作废。", "The bench window lost focus, so this run was discarded.");
            case "takeover-failed": return Lang.Text("Pavise 没有接管测试程序，结果不能用于对比。", "Pavise did not take over the bench, so the comparison is not valid.");
            case "device-failed": case "shader-failed": return Lang.Text("显卡初始化失败，请更新显卡驱动后再试。", "Graphics initialization failed. Update the graphics driver and try again.");
            case "window-failed": case "load-failed": case "native": return Lang.Text("测试程序无法启动。", "The bench program could not start.");
            case "timeout": return Lang.Text("测试超时。", "The bench timed out.");
            case "closed": return Lang.Text("测试窗口被关闭。", "The bench window was closed.");
            default: return Lang.Text("测试未完成：", "The bench did not finish: ") + (reason ?? "");
            }
        }

        // 记录每次整块重建 记录不多
        private void RenderBenchRecords()
        {
            benchPanel.SuspendLayout();
            foreach (BenchRecordRow row in benchRecordRows) { benchPanel.Controls.Remove(row); row.Dispose(); }
            benchRecordRows.Clear();
            List<Dictionary<string, object>> records = BenchHistory.Load();
            string newest = records.Count > 0 ? records[0]["id"] as string : null;
            if (newest != null && (!benchExpandSeeded || benchScrollToRecords)) { benchExpanded.Add(newest); benchExpandSeeded = true; }
            benchTabs.Badges[BenchTabRecords] = records.Count > 0 ? records.Count.ToString(CultureInfo.InvariantCulture) : null;
            benchTabs.Invalidate();
            if (records.Count == 0)
                benchRecordRows.Add(new BenchRecordRow
                {
                    Name = "BenchEmpty", Eyebrow = "PAVISE BENCH", Title = Lang.Text("还没有测试记录", "No bench records yet"),
                    Empty = Lang.Text("在「测试」里跑一次，每次的结果都会作为一行出现在这里，点开可以看接管与不接管的逐项对比。",
                        "Run a bench from Test. Every run appears here as one row; open it to compare Pavise on and off item by item.")
                });
            for (int i = 0; i < records.Count; i++)
            {
                Dictionary<string, object> record = records[i];
                string id = record["id"] as string ?? i.ToString(CultureInfo.InvariantCulture);
                var row = new BenchRecordRow
                {
                    Name = "BenchRecord_" + id,
                    Key = id,
                    Eyebrow = (i == 0 ? Lang.Text("最新 · ", "LATEST · ") : "") + BenchRecord.Get(record, "time") + " · " + BenchRecord.Get(record, "version"),
                    Title = BenchRecordTitle(record) + " · " + BenchRecordLoad(record),
                    Warning = !Equals(BenchRecord.Get(record, "status"), "completed"),
                    Detail = BenchRecordDetail(record),
                    Note = Lang.Text("输入延迟指从输入发出到对应画面提交的系统延迟，不含键盘、鼠标和显示器自身的延迟。提升不到 3% 视为差异不明显。",
                        "Input latency is the system time from an input to the presented frame that reacts to it; it excludes keyboard, mouse and display latency. Changes under 3% count as no clear difference.")
                };
                var genres = BenchRecord.Get(record, "genres") as List<object>;
                var genre = genres != null && genres.Count > 0 ? genres[0] as Dictionary<string, object> : null;
                if (genre != null) row.Metrics.AddRange(BenchMetrics(genre));
                if (row.Metrics.Count == 0) row.Empty = Lang.Text("这次测试没有产生可用的数据。", "This run produced no usable data.");
                row.Expanded = benchExpanded.Contains(id);
                row.AccessibleName = row.Eyebrow + " " + row.Title;
                row.Toggled = delegate(BenchRecordRow changed)
                {
                    if (changed.Expanded) benchExpanded.Add(changed.Key); else benchExpanded.Remove(changed.Key);
                    LayoutBenchContent();
                };
                benchRecordRows.Add(row);
            }
            foreach (BenchRecordRow row in benchRecordRows) benchPanel.Controls.Add(row);
            benchPanel.ResumeLayout();
        }

        private static string BenchRecordLoad(Dictionary<string, object> record)
        {
            return Equals(BenchRecord.Get(record, "backgroundLoad"), true) ? Lang.Text("模拟后台负载", "Simulated load") : Lang.Text("后台空闲", "Idle background");
        }

        private static List<BenchMetric> BenchMetrics(Dictionary<string, object> genre)
        {
            var off = BenchRecord.Get(genre, "off") as Dictionary<string, object>;
            var on = BenchRecord.Get(genre, "on") as Dictionary<string, object>;
            var gain = BenchRecord.Get(genre, "gain") as Dictionary<string, object>;
            var list = new List<BenchMetric>
            {
                Metric(Lang.Text("平均帧率", "Average FPS"), "FPS", off, on, gain, "averageFps", "averageFpsPercent", "0.0", false),
                Metric("1% Low", "FPS", off, on, gain, "low1Fps", "low1FpsPercent", "0.0", false),
                Metric("0.1% Low", "FPS", off, on, gain, "low01Fps", "low01FpsPercent", "0.0", false),
                Metric(Lang.Text("卡顿次数", "Stutters"), "", off, on, null, "stutters", null, "0", true)
            };
            if (Number(off, "latencyMedianMs", "0.0") != "-" || Number(on, "latencyMedianMs", "0.0") != "-")
                list.Add(Metric(Lang.Text("输入延迟", "Input latency"), "ms", off, on, gain, "latencyMedianMs", "latencyMedianPercent", "0.0", true));
            return list;
        }

        private static BenchMetric Metric(string label, string unit, Dictionary<string, object> off, Dictionary<string, object> on, Dictionary<string, object> gain,
            string key, string gainKey, string format, bool lowerIsBetter)
        {
            var metric = new BenchMetric { Label = label, Unit = unit, LowerIsBetter = lowerIsBetter, NoticeablePercent = BenchRecord.NoticeablePercent };
            double value;
            if (off != null && BenchRecord.TryNumber(BenchRecord.Get(off, key), out value) && value >= 0) { metric.Off = value.ToString(format, CultureInfo.InvariantCulture); metric.OffValue = value; }
            if (on != null && BenchRecord.TryNumber(BenchRecord.Get(on, key), out value) && value >= 0) { metric.On = value.ToString(format, CultureInfo.InvariantCulture); metric.OnValue = value; }
            double percent;
            if (gainKey != null && gain != null && BenchRecord.TryNumber(BenchRecord.Get(gain, gainKey), out percent)) metric.Gain = percent;
            return metric;
        }

        // 记录展开后的第一行 模式 显卡 分辨率 基线说明 后台环境已经在标题里
        private static string BenchRecordDetail(Dictionary<string, object> record)
        {
            var parts = new List<string>();
            var context = BenchRecord.Get(record, "context") as Dictionary<string, object>;
            if (context != null) parts.Add(Equals(BenchRecord.Get(context, "mode"), "competitive") ? Lang.Text("竞技模式", "Competitive") : Lang.Text("智能模式", "Smart"));
            string adapter = BenchRecord.Get(record, "adapter") as string;
            if (!string.IsNullOrEmpty(adapter)) parts.Add(adapter);
            double w, h;
            if (BenchRecord.TryNumber(BenchRecord.Get(record, "width"), out w) && BenchRecord.TryNumber(BenchRecord.Get(record, "height"), out h))
                parts.Add(w.ToString("0", CultureInfo.InvariantCulture) + "×" + h.ToString("0", CultureInfo.InvariantCulture));
            // 不接管是纯净基线 运行中的功能全部撤掉 只有要重启才能撤的系统增强还在
            var persistent = context == null ? null : BenchRecord.Get(context, "persistentTweaks") as List<object>;
            if (persistent != null && persistent.Count > 0 && Equals(BenchRecord.Get(record, "compare"), true))
                parts.Add(string.Format(Lang.Text("基线仍含 {0} 项需重启才能撤销的系统增强", "Baseline still has {0} system enhancement(s) that need a restart to undo"), persistent.Count));
            if (context != null && Equals(BenchRecord.Get(context, "baselineDirty"), true) && Equals(BenchRecord.Get(record, "compare"), true))
                parts.Add(Lang.Text("基线未能完全撤掉运行中的功能，对比偏保守", "Baseline could not fully undo running features; the comparison is conservative"));
            return string.Join(" · ", parts.ToArray());
        }

        private static string BenchRecordTitle(Dictionary<string, object> record)
        {
            bool compare = Equals(BenchRecord.Get(record, "compare"), true);
            string title = compare ? Lang.Text("Pavise 接管 对比 不接管", "Pavise on vs off") : Lang.Text("当前状态", "Current state");
            if (!Equals(BenchRecord.Get(record, "status"), "completed"))
                title += Lang.Text("（未完成：", " (incomplete: ") + BenchReasonText(BenchRecord.Get(record, "reason") as string) + Lang.Text("）", ")");
            return title;
        }

        // 历史行的简短结论 每种类型的 1% Low 提升
        internal static string BenchRecordBrief(Dictionary<string, object> record)
        {
            var parts = new List<string>();
            var genres = BenchRecord.Get(record, "genres") as List<object>;
            if (genres == null) return "";
            foreach (object item in genres)
            {
                var genre = item as Dictionary<string, object>;
                if (genre == null) continue;
                string label = BenchGenreLabel(BenchRecord.Get(genre, "genre") as string);
                var gain = BenchRecord.Get(genre, "gain") as Dictionary<string, object>;
                double percent;
                if (gain != null && BenchRecord.TryNumber(BenchRecord.Get(gain, "low1FpsPercent"), out percent)) parts.Add(label + " 1% Low " + Signed(percent) + "%");
                else
                {
                    var single = (BenchRecord.Get(genre, "on") ?? BenchRecord.Get(genre, "off")) as Dictionary<string, object>;
                    double fps;
                    if (single != null && BenchRecord.TryNumber(BenchRecord.Get(single, "averageFps"), out fps)) parts.Add(label + " " + fps.ToString("0", CultureInfo.InvariantCulture) + " FPS");
                }
            }
            return string.Join("  ", parts.ToArray());
        }

        private static string Number(Dictionary<string, object> map, string metric, string format)
        {
            double value;
            if (map == null || !BenchRecord.TryNumber(BenchRecord.Get(map, metric), out value) || value < 0) return "-";
            return value.ToString(format, CultureInfo.InvariantCulture);
        }

        private static string Signed(double value)
        {
            return (value > 0 ? "+" : "") + value.ToString("0.0", CultureInfo.InvariantCulture);
        }

        private void StopBench()
        {
            if (benchRunner != null && benchRunner.Running) benchRunner.Cancel();
            if (benchClock != null) benchClock.Stop();
        }
    }
}
