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
    // 选项 开始与取消 进度 最近一次结果和历史记录都在这里 执行见 BenchRunner 记录见 BenchHistory
    internal partial class PanelForm
    {
        private const int AuditTabsHeight = 44;
        private static readonly int[] BenchSecondsChoices = { 30, 60 };

        private TierPicker auditTabs;
        private DBPanel benchPanel;
        private TierPicker benchLengthPicker, benchModePicker, benchLoadPicker;
        private PillButton btnBenchStart;
        private SettingsWorkspaceTile benchHeroTile, benchLengthTile, benchModeTile, benchLoadTile;
        private readonly List<SettingsWorkspaceTile> benchResultTiles = new List<SettingsWorkspaceTile>();
        private readonly List<SettingsWorkspaceTile> benchHistoryTiles = new List<SettingsWorkspaceTile>();
        private Label lblBenchFootnote;
        // 台架页里的二级标签 开始测试 测试结果 历史记录 每次只显示一组 不用一路往下滚
        private TierPicker benchTabs;
        private bool benchWasRunning;
        private const int BenchTabStart = 0, BenchTabResult = 1, BenchTabHistory = 2;
        private BenchRunner benchRunner;
        private string benchSelectedRecordId;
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

        // 卡片和设置页同一套 每行左边图标 标题 说明 右边放选择器或按钮
        private SettingsWorkspaceTile AddBenchTile(string name, string title, string summary, string icon, Control host)
        {
            var tile = new SettingsWorkspaceTile { Name = name, Title = title, Desc = summary, Summary = summary, IconKey = icon, CompactRow = true };
            if (host != null) { tile.Host(host); host.AccessibleName = host.AccessibleName ?? title; }
            tile.PresentationChanged = LayoutBenchContent;
            benchPanel.Controls.Add(tile);
            return tile;
        }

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
            benchHeroTile = AddBenchTile("BenchHero", Lang.Text("性能台架", "Performance bench"), "", "monitoring", btnBenchStart);
            benchHeroTile.Desc = Lang.Text(
                "用一段第一人称竞技场枪战（敌人跑动开火、曳光和手雷爆炸）测试，比较 Pavise 接管与不接管时的帧率、1% Low、卡顿和输入延迟。测试时全屏运行，期间请不要操作鼠标键盘；切走窗口这一次结果作废，连按两次 Esc 可以退出。",
                "Runs a first-person arena shootout (moving, shooting enemies, tracers and grenades) and compares frame rate, 1% low, stutter and input latency with and without Pavise. It runs full screen; do not touch the mouse or keyboard meanwhile, or the run is discarded. Press Esc twice to quit.");

            benchLengthPicker = new TierPicker { Name = "BenchLength", Labels = new[] { Lang.Text("快速 30 秒", "Quick 30 s"), Lang.Text("标准 60 秒", "Standard 60 s") }, Index = 0, Size = new Size(Theme.S(240), Theme.S(38)) };
            benchModePicker = new TierPicker { Name = "BenchMode", Labels = new[] { Lang.Text("开关对比", "On/off compare"), Lang.Text("只测当前", "Current only") }, Index = 0, Size = new Size(Theme.S(240), Theme.S(38)) };
            benchLoadPicker = new TierPicker { Name = "BenchLoad", Labels = new[] { Lang.Text("后台空闲", "Idle background"), Lang.Text("模拟后台负载", "Simulated load") }, Index = 0, Size = new Size(Theme.S(240), Theme.S(38)) };
            foreach (TierPicker picker in new[] { benchLengthPicker, benchModePicker, benchLoadPicker })
                picker.IndexChanged = delegate { RefreshBenchPresentation(); };
            benchLengthTile = AddBenchTile("BenchLengthTile", Lang.Text("测试时长", "Duration"), "", "clock", benchLengthPicker);
            benchModeTile = AddBenchTile("BenchModeTile", Lang.Text("测试方式", "Method"), "", "maintenance", benchModePicker);
            benchLoadTile = AddBenchTile("BenchLoadTile", Lang.Text("后台环境", "Background"), "", "monitoring", benchLoadPicker);

            benchTabs = new TierPicker
            {
                Name = "BenchTabs",
                Labels = new[] { Lang.Text("开始测试", "Start"), Lang.Text("测试结果", "Result"), Lang.Text("历史记录", "History") },
                Index = BenchTabStart
            };
            benchTabs.IndexChanged = delegate { LayoutBenchContent(); };
            benchPanel.Controls.Add(benchTabs);
            lblBenchFootnote = CardLabel(benchPanel, Lang.Text("输入延迟指从输入发出到对应画面提交的系统延迟，不含键盘、鼠标和显示器自身的延迟。提升不到 3% 视为差异不明显。",
                "Input latency is the system time from an input to the presented frame that reacts to it; it excludes keyboard, mouse and display latency. Gains under 3% count as no clear difference."),
                8, 0, 600, 34, 7.6f, false, Theme.Faint);
            lblBenchFootnote.AutoEllipsis = false;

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

        // 选项一组 结果一组 历史一组 组内用分隔线 组间留空
        private void LayoutBenchContent()
        {
            if (benchPanel == null || benchArranging) return;
            benchArranging = true;
            try
            {
                Point scroll = new Point(0, -benchPanel.AutoScrollPosition.Y);
                benchPanel.AutoScrollPosition = Point.Empty;
                int width = SettingsContentWidth(benchPanel);
                benchTabs.SetBounds(0, 0, Math.Min(Theme.S(420), width), Theme.S(36));
                int top = benchTabs.Bottom + Theme.S(12);
                int tab = benchTabs.Index;
                SettingsWorkspaceTile[] start = { benchHeroTile, benchLengthTile, benchModeTile, benchLoadTile };
                foreach (SettingsWorkspaceTile tile in start) tile.Visible = tab == BenchTabStart;
                foreach (SettingsWorkspaceTile tile in benchResultTiles) tile.Visible = tab == BenchTabResult;
                foreach (SettingsWorkspaceTile tile in benchHistoryTiles) tile.Visible = tab == BenchTabHistory;
                bool hasResult = benchResultTiles.Count > 0 && benchResultTiles[0].Name != "BenchEmpty";
                lblBenchFootnote.Visible = tab == BenchTabResult && hasResult;
                if (tab == BenchTabStart) top = StackBenchTiles(start, top, width);
                else if (tab == BenchTabResult)
                {
                    top = StackBenchTiles(benchResultTiles.ToArray(), top, width);
                    if (hasResult)
                    {
                        lblBenchFootnote.SetBounds(Theme.S(8), top + Theme.S(8), Math.Max(1, width - Theme.S(16)), Theme.S(34));
                        top = lblBenchFootnote.Bottom;
                    }
                }
                else top = StackBenchTiles(benchHistoryTiles.ToArray(), top, width);
                benchPanel.AutoScrollMinSize = new Size(0, top + Theme.S(12));
                benchPanel.AutoScrollPosition = scroll;
            }
            finally { benchArranging = false; }
        }

        private static int StackBenchTiles(SettingsWorkspaceTile[] tiles, int top, int width)
        {
            for (int i = 0; i < tiles.Length; i++)
            {
                SettingsWorkspaceTile tile = tiles[i];
                tile.SetBounds(0, top, width, tile.MeasureHeight(width));
                tile.BottomSeparator = i < tiles.Length - 1;
                tile.ArrangeContent();
                top = tile.Bottom;
            }
            return top;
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
            benchSelectedRecordId = null;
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
            if (BenchSelected) RenderBenchResults();
            LayoutBenchContent();
        }

        private void RefreshBenchStatus()
        {
            if (benchHeroTile == null) return;
            Dictionary<string, object> state = Bench.Snapshot();
            bool running = Equals(state["state"], "running");
            // 跑完一次直接切到结果
            if (benchWasRunning && !running && Equals(state["state"], "completed") && benchTabs != null) benchTabs.Index = BenchTabResult;
            benchWasRunning = running;
            btnBenchStart.Text = running ? Lang.T("dlg.cancel") : Lang.Text("开始测试", "Start bench");
            btnBenchStart.Invalidate();
            foreach (TierPicker picker in new[] { benchLengthPicker, benchModePicker, benchLoadPicker }) picker.Enabled = !running;
            benchLoadTile.Summary = benchLoadPicker.Index == 1
                ? Lang.Text("测试时旁边再跑一个普通优先级的占用程序，每个逻辑处理器约一半时间被占用，模拟开着浏览器、直播软件的情况。测试期间电脑会变卡，结果不能和后台空闲的记录直接比。", "Runs a normal-priority CPU load beside the bench, keeping every logical processor busy about half the time, like a browser and streaming software in the background. The PC is sluggish meanwhile, and results are not comparable with idle-background records.")
                : Lang.Text("只跑测试程序本身。后台越干净，接管与不接管的差距越小。", "Runs the bench alone. The cleaner the background, the smaller the gap between Pavise on and off.");
            benchModeTile.Summary = benchModePicker.Index != 1 ? Lang.Text("按 不接管、接管、接管、不接管 各跑一次，抵消机器越跑越热的偏差。", "Runs off, on, on, off to cancel out the machine warming up.")
                : Lang.Text("按当前守护状态只跑一次。", "Runs once in the current guard state.");
            string estimate = Lang.Text("预计用时 ", "Estimated ") + Clock(BenchRunner.EstimateSeconds(BenchPlanFromUi()));
            benchLengthTile.Summary = estimate;
            string reason = state["reason"] as string;
            if (running)
            {
                bool takeover = Equals(state["takeover"], true);
                benchHeroTile.Summary = Lang.Text("正在测试 第 ", "Running ") + state["step"] + "/" + state["steps"] + " · "
                    + (takeover ? Lang.Text("Pavise 接管", "Pavise on") : Lang.Text("不接管", "Pavise off")) + " · "
                    + Clock((int)state["elapsedSeconds"]) + " / " + Lang.Text("约 ", "about ") + Clock((int)state["estimatedSeconds"]);
            }
            else if (Equals(state["state"], "failed") && reason != null)
                benchHeroTile.Summary = Lang.Text("上次测试未完成：", "Last bench did not finish: ") + BenchReasonText(reason);
            else
                benchHeroTile.Summary = benchHeroTile.Desc;
            benchHeroTile.Invalidate();
            benchLengthTile.Invalidate();
            benchModeTile.Invalidate();
            benchLoadTile.Invalidate();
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

        // 结果和历史每次整块重建 记录不多 卡片也不多
        private void RenderBenchResults()
        {
            benchPanel.SuspendLayout();
            foreach (SettingsWorkspaceTile tile in benchResultTiles) { benchPanel.Controls.Remove(tile); tile.Dispose(); }
            foreach (SettingsWorkspaceTile tile in benchHistoryTiles) { benchPanel.Controls.Remove(tile); tile.Dispose(); }
            benchResultTiles.Clear();
            benchHistoryTiles.Clear();
            List<Dictionary<string, object>> records = BenchHistory.Load();
            Dictionary<string, object> selected = null;
            foreach (Dictionary<string, object> record in records)
                if (benchSelectedRecordId == null || Equals(record["id"], benchSelectedRecordId)) { selected = record; break; }
            if (selected == null)
                benchResultTiles.Add(AddBenchTile("BenchEmpty", Lang.Text("还没有测试记录", "No bench records yet"),
                    Lang.Text("开始一次测试后，结果和历史记录会显示在这里。", "Results and history appear here after the first bench."), "logs", null));
            else
            {
                benchResultTiles.Add(AddBenchTile("BenchResultHeader", BenchRecordTitle(selected), BenchRecordHeader(selected), "monitoring", null));
                var genres = BenchRecord.Get(selected, "genres") as List<object>;
                if (genres != null)
                    foreach (object item in genres)
                    {
                        var genre = item as Dictionary<string, object>;
                        if (genre == null) continue;
                        benchResultTiles.Add(AddBenchTile("BenchResult_" + BenchRecord.Get(genre, "genre"), BenchGenreTitle(genre), BenchGenreSummary(genre), "handheld", null));
                    }
            }
            if (records.Count == 0)
                benchHistoryTiles.Add(AddBenchTile("BenchHistoryEmpty", Lang.Text("还没有测试记录", "No bench records yet"),
                    Lang.Text("开始一次测试后，结果和历史记录会显示在这里。", "Results and history appear here after the first bench."), "logs", null));
            foreach (Dictionary<string, object> record in records)
            {
                string id = record["id"] as string;
                bool current = selected != null && Equals(selected["id"], id);
                PillButton view = new PillButton(current ? Lang.Text("当前", "Shown") : Lang.Text("查看", "View"), current ? BtnKind.Primary : BtnKind.Normal)
                {
                    Size = new Size(Theme.S(84), Theme.S(34)), Enabled = !current, Bg = Theme.Card
                };
                view.Click += delegate { benchSelectedRecordId = id; benchTabs.Index = BenchTabResult; RefreshBenchPresentation(); };
                benchHistoryTiles.Add(AddBenchTile("BenchHistory_" + id, BenchRecordHeader(record), BenchRecordBrief(record), "logs", view));
            }
            benchPanel.ResumeLayout();
        }

        private static string BenchRecordTitle(Dictionary<string, object> record)
        {
            bool compare = Equals(BenchRecord.Get(record, "compare"), true);
            string title = compare ? Lang.Text("Pavise 接管 对比 不接管", "Pavise on vs off") : Lang.Text("当前状态", "Current state");
            if (Equals(BenchRecord.Get(record, "backgroundLoad"), true)) title += Lang.Text(" · 模拟后台负载", " · simulated load");
            if (!Equals(BenchRecord.Get(record, "status"), "completed"))
                title += Lang.Text("（未完成：", " (incomplete: ") + BenchReasonText(BenchRecord.Get(record, "reason") as string) + Lang.Text("）", ")");
            return title;
        }

        // 标题写类型和最关键的 1% Low 变化 说明里写全部指标
        private static string BenchGenreTitle(Dictionary<string, object> genre)
        {
            string label = BenchGenreLabel(BenchRecord.Get(genre, "genre") as string);
            var gain = BenchRecord.Get(genre, "gain") as Dictionary<string, object>;
            string low = GainText(gain, "low1FpsPercent");
            return low.Length > 0 ? label + "   1% Low" + low : label;
        }

        private static string BenchGenreSummary(Dictionary<string, object> genre)
        {
            var off = BenchRecord.Get(genre, "off") as Dictionary<string, object>;
            var on = BenchRecord.Get(genre, "on") as Dictionary<string, object>;
            var gain = BenchRecord.Get(genre, "gain") as Dictionary<string, object>;
            var text = new StringBuilder();
            text.Append(Lang.Text("平均帧率 ", "Average ")).Append(Pair(off, on, "averageFps", "0.0")).Append(GainText(gain, "averageFpsPercent"));
            text.Append(" · 1% Low ").Append(Pair(off, on, "low1Fps", "0.0"));
            text.Append(" · 0.1% Low ").Append(Pair(off, on, "low01Fps", "0.0")).Append(GainText(gain, "low01FpsPercent"));
            text.Append(Lang.Text(" · 卡顿 ", " · Stutters ")).Append(Pair(off, on, "stutters", "0"));
            if (Number(off, "latencyMedianMs", "0.0") != "-" || Number(on, "latencyMedianMs", "0.0") != "-")
                text.Append(Lang.Text(" · 输入延迟 ", " · Input latency ")).Append(Pair(off, on, "latencyMedianMs", "0.0")).Append(" ms").Append(GainText(gain, "latencyMedianPercent"));
            return text.ToString();
        }

        internal static string BenchRecordHeader(Dictionary<string, object> record)
        {
            var text = new StringBuilder();
            text.Append(BenchRecord.Get(record, "time"));
            text.Append(" · ").Append(BenchRecord.Get(record, "version"));
            var context = BenchRecord.Get(record, "context") as Dictionary<string, object>;
            if (context != null) text.Append(" · ").Append(Equals(BenchRecord.Get(context, "mode"), "competitive") ? Lang.Text("竞技模式", "Competitive") : Lang.Text("智能模式", "Smart"));
            string adapter = BenchRecord.Get(record, "adapter") as string;
            if (!string.IsNullOrEmpty(adapter)) text.Append(" · ").Append(adapter);
            double w, h;
            if (BenchRecord.TryNumber(BenchRecord.Get(record, "width"), out w) && BenchRecord.TryNumber(BenchRecord.Get(record, "height"), out h))
                text.Append(" · ").Append(w.ToString("0", CultureInfo.InvariantCulture)).Append('×').Append(h.ToString("0", CultureInfo.InvariantCulture));
            if (!Equals(BenchRecord.Get(record, "status"), "completed")) text.Append(" · ").Append(Lang.Text("未完成", "incomplete"));
            return text.ToString();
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

        private static string Pair(Dictionary<string, object> off, Dictionary<string, object> on, string metric, string format)
        {
            string a = Number(off, metric, format), b = Number(on, metric, format);
            if (off != null && on != null) return a + " → " + b;
            return on != null ? b : a;
        }

        private static string Number(Dictionary<string, object> map, string metric, string format)
        {
            double value;
            if (map == null || !BenchRecord.TryNumber(BenchRecord.Get(map, metric), out value) || value < 0) return "-";
            return value.ToString(format, CultureInfo.InvariantCulture);
        }

        private static string GainText(Dictionary<string, object> gain, string key)
        {
            double percent;
            if (gain == null || !BenchRecord.TryNumber(BenchRecord.Get(gain, key), out percent)) return "";
            if (Math.Abs(percent) < BenchRecord.NoticeablePercent) return Lang.Text("（差异不明显）", " (no clear difference)");
            return Lang.Text("（", " (") + Signed(percent) + "%" + Lang.Text("）", ")");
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
