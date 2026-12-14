using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Threading;
using System.Windows.Forms;

namespace PaviseApp
{
    internal partial class PanelForm
    {
        private sealed class GpuOcRow
        {
            internal Label Title, Hint;
            internal ValueSlider Slider;
            internal string Reason = "";
            internal string Range = "";
        }

        private sealed class GpuOcSnapshot
        {
            internal bool Active, Startup;
            internal string Status = "", Suspend = "";
            internal GpuOcProfile Current = new GpuOcProfile();
            internal GpuOcProfile Applied = new GpuOcProfile();
            internal GpuOcProfile[] Slots = new GpuOcProfile[GpuOverclock.SlotCount];
            internal int ActiveSlot;
        }

        private const int GpuOcRowCore = 0, GpuOcRowMem = 1, GpuOcRowVolt = 2, GpuOcRowPower = 3, GpuOcRowTemp = 4, GpuOcRowLock = 5;
        private const int GpuOcHistorySeconds = 60;

        private RoundPanel gpuOcBar, gpuOcBanner, gpuOcMonitorCard, gpuOcFanCard, gpuOcProfileCard;
        private Label gpuOcName, gpuOcStatus, gpuOcMessage, gpuOcBannerTitle, gpuOcBannerText;
        private Label gpuOcFanTitle, gpuOcFanNote, gpuOcCurveHint, gpuOcProfileTitle, gpuOcSlotHint;
        private Label gpuOcStartupTitle, gpuOcStartupDesc, gpuOcSafety;
        private PillButton gpuOcApply, gpuOcReset, gpuOcBannerButton, gpuOcCurveAdd, gpuOcCurveRemove, gpuOcSave, gpuOcClear;
        private DBPanel gpuOcScroll, gpuOcContent;
        private ReadoutStrip gpuOcReadouts;
        private TechTabs gpuOcTabs;
        private RoundPanel[] gpuOcClockPanels;
        private Label gpuOcNoCurve, gpuOcWarning;
        private GpuOcRow[] gpuOcRows;
        private GpuOcRow gpuOcFanFixed;
        private Toggle gpuOcLockToggle, gpuOcStartup;
        private TierPicker gpuOcFanMode;
        private HistoryGraph gpuOcFanHistory;
        private Label gpuOcFanLive, gpuOcFanTemp, gpuOcFanCaption;
        private GpuFanRotor gpuOcRotor;
        private sealed class GpuFanRotor : DBPanel
        {
            private UiClock.VisibleFrame frames;
            private float velocity, target;
            private int livePercent = -1;
            internal float Angle { get; private set; }
            internal float Trail { get { return Math.Max(0f, (velocity - 720f) / 1440f); } }

            protected override void OnHandleCreated(EventArgs e)
            {
                base.OnHandleCreated(e);
                frames = new UiClock.VisibleFrame(this, OnFrame);
            }

            protected override void OnHandleDestroyed(EventArgs e)
            {
                if (frames != null) frames.Dispose();
                frames = null;
                base.OnHandleDestroyed(e);
            }

            internal void SetReading(int rpm, int percent)
            {
                float level = Math.Min(100f, rpm >= 0 ? rpm / 32f : percent);
                float turns = level <= 0 ? 0f :
                    level <= 30 ? level / 30f :
                    level <= 50 ? 1f + (level - 30) / 20f :
                    level <= 80 ? 2f + (level - 50) / 15f :
                    4f + (level - 80) / 10f;
                target = 360f * turns;
                bool redraw = livePercent != percent || (target == 0 && velocity != 0);
                livePercent = percent;
                if (target == 0) velocity = 0;
                else if (frames != null && frames.Active && !UiClock.Frozen && !UiClock.Suspended)
                    UiClock.Wake(2);
                if (redraw) Invalidate();
            }

            private void OnFrame(object sender, EventArgs e)
            {
                if (UiClock.Frozen || UiClock.Suspended || target <= 0) return;
                Advance(UiClock.DeltaScale * UiClock.BaselineFrameMs / 1000f);
                UiClock.Wake(2);
            }

            private void Advance(float seconds)
            {
                velocity += (target - velocity) * (1f - (float)Math.Exp(-seconds * 5f));
                if (Math.Abs(target - velocity) < 0.002f) velocity = target;
                Angle = (Angle + velocity * seconds) % 360f;
                Invalidate();
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                base.OnPaint(e);
                int size = Math.Min(ClientSize.Width, ClientSize.Height);
                if (size < 16) return;
                Graphics g = e.Graphics;
                GraphicsState state = g.Save();
                try
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.TranslateTransform(ClientSize.Width / 2f, ClientSize.Height / 2f);
                    g.ScaleTransform(size / 100f, size / 100f);
                    PaintGpuOcFan(g, size, livePercent, Angle, Trail);
                }
                finally { g.Restore(state); }
            }
        }
        private FanCurveEditor gpuOcCurve;
        private ProfileSlotBar gpuOcSlots;
        private RoundPanel gpuOcVfCard;
        private Label gpuOcVfTitle, gpuOcVfDesc, gpuOcVfUseLabel, gpuOcUvTitle, gpuOcUvDesc;
        private Toggle gpuOcVfUse;
        private VfCurveEditor gpuOcVf;
        private GpuOcRow gpuOcVfShift, gpuOcUvVolt, gpuOcUvFreq, gpuOcUvLower;
        private PillButton gpuOcVfReset, gpuOcUvApply;
        private int gpuOcVfShiftValue, gpuOcUvVoltPrevious;

        private GpuOcCaps gpuOcCaps;
        private string gpuOcUnavailable;
        private bool gpuOcProbed, gpuOcProbing, gpuOcPageActive, gpuOcBusy, gpuOcDraftEdited, gpuOcSyncing, gpuOcGap;
        private GpuOcProfile gpuOcDraft;
        private GpuOcSnapshot gpuOcSnapshot;
        private string gpuOcResult;
        private bool gpuOcResultFailed;
        private System.Windows.Forms.Timer gpuOcTimer;
        private int gpuOcTelemetryPending;
        private Action gpuOcChangedHandler;

        private void BuildGpuOverclockPage()
        {
            pageGraphics.AutoScroll = false;
            Native.Dark(pageGraphics);
            gpuOcSnapshot = gpuOcSnapshot ?? new GpuOcSnapshot();

            gpuOcBar = MakeConsolePanel(pageGraphics, 20, 10, ContentW, 56, true);
            gpuOcBar.Name = "GpuOcToolbar";
            gpuOcName = CardLabel(gpuOcBar, AutoText("正在读取显卡…", "Reading the GPU…"), 18, 8, 400, 22, 10.5f, true, Theme.Fg);
            gpuOcName.Name = "GpuOcName";
            gpuOcStatus = CardLabel(gpuOcBar, "", 18, 30, 400, 18, 8.5f, false, Theme.Dim);
            gpuOcStatus.Name = "GpuOcStatus";
            gpuOcMessage = CardLabel(gpuOcBar, "", 0, 0, 300, 36, 8.5f, false, Theme.Warning);
            gpuOcMessage.Name = "GpuOcMessage";
            gpuOcMessage.TextAlign = ContentAlignment.MiddleRight;
            gpuOcReset = new PillButton(AutoText("恢复默认", "Reset"), BtnKind.Normal) { Name = "GpuOcReset", Bg = Theme.Card, TabIndex = 1 };
            gpuOcReset.AccessibleDescription = AutoText("把显卡恢复为驱动默认设置", "Restore the GPU's driver defaults");
            gpuOcReset.Click += delegate { ResetGpuOc(); };
            gpuOcApply = new PillButton(AutoText("应用", "Apply"), BtnKind.Primary) { Name = "GpuOcApply", Bg = Theme.Card, TabIndex = 2 };
            gpuOcApply.AccessibleDescription = AutoText("把当前修改写入显卡", "Write the current changes to the GPU");
            gpuOcApply.Click += delegate { ApplyGpuOc(); };
            gpuOcBar.Controls.Add(gpuOcReset);
            gpuOcBar.Controls.Add(gpuOcApply);

            gpuOcScroll = new DBPanel { Name = "GpuOcScroll", BackColor = Theme.Bg, AutoScroll = true };
            Native.Dark(gpuOcScroll);
            pageGraphics.Controls.Add(gpuOcScroll);
            gpuOcContent = new DBPanel { Name = "GpuOcContent", BackColor = Theme.Bg };
            gpuOcScroll.Controls.Add(gpuOcContent);

            gpuOcTabs = new TechTabs { Name = "GpuOcTabs", AccessibleName = AutoText("显卡设置", "GPU settings") };
            gpuOcTabs.SetTabs(new[] {
                AutoText("频率与功耗", "Clocks"), AutoText("风扇控制", "Fan"),
                AutoText("电压曲线", "V/F curve"), AutoText("配置档", "Profiles")
            }, null);
            pageGraphics.Controls.Add(gpuOcTabs);
            gpuOcNoCurve = CardLabel(gpuOcContent, AutoText("此显卡不支持电压频率曲线。", "Voltage-frequency curves are unavailable on this GPU."), 0, 0, 400, 32, 9f, false, Theme.Dim);
            gpuOcWarning = CardLabel(gpuOcContent, AutoText("超频可能导致游戏或显卡驱动崩溃。", "Overclocking can crash games or the graphics driver."), 0, 0, 400, 24, 8.5f, false, Theme.Dim);
            gpuOcTabs.IndexChanged += delegate
            {
                gpuOcScroll.AutoScrollPosition = Point.Empty;
                if (gpuOcSlots.Mode != ProfileSlotMode.Load) SetGpuOcSlotMode(ProfileSlotMode.Load);
                LayoutGpuOcPage();
            };
            BuildGpuOcBanner();
            BuildGpuOcMonitor();
            BuildGpuOcClocks();
            BuildGpuOcFan();
            BuildGpuOcVfCurve();
            BuildGpuOcProfiles();

            if (gpuOcTimer == null)
            {
                gpuOcTimer = new System.Windows.Forms.Timer { Interval = 1000 };
                gpuOcTimer.Tick += delegate { QueueGpuOcTelemetry(); };
                base.Disposed += delegate
                {
                    gpuOcTimer.Stop();
                    gpuOcTimer.Dispose();
                    if (gpuOcChangedHandler != null) GpuOverclock.Changed -= gpuOcChangedHandler;
                    gpuOcChangedHandler = null;
                };
            }
            if (gpuOcChangedHandler == null)
            {
                gpuOcChangedHandler = delegate
                {
                    GpuOcSnapshot snapshot = ReadGpuOcSnapshot();
                    PostGpuOc(delegate { OnGpuOcServiceChanged(snapshot); });
                };
                GpuOverclock.Changed += gpuOcChangedHandler;
            }
            pageGraphics.SizeChanged += delegate { LayoutGpuOcPage(); };
            if (gpuOcProbed) ConfigureGpuOc();
            else SetGpuOcControlsEnabled(false);
            RefreshGpuOcState();
            LayoutGpuOcPage();
        }

        private void BuildGpuOcBanner()
        {
            gpuOcBanner = MakeConsolePanel(gpuOcContent, 0, 0, 600, 64, false);
            gpuOcBanner.Name = "GpuOcBanner";
            gpuOcBanner.Border = Theme.Warning;
            gpuOcBanner.Visible = false;
            gpuOcBannerTitle = CardLabel(gpuOcBanner, "", 18, 12, 400, 22, 10f, true, Theme.Warning);
            gpuOcBannerTitle.Name = "GpuOcBannerTitle";
            gpuOcBannerText = CardLabel(gpuOcBanner, "", 18, 36, 400, 20, 9f, false, Theme.Fg);
            gpuOcBannerText.Name = "GpuOcBannerText";
            gpuOcBannerText.AutoEllipsis = false;
            gpuOcBannerButton = new PillButton(AutoText("解除暂停", "Resume overclocking"), BtnKind.Normal) { Name = "GpuOcClearSuspend", Bg = Theme.Card };
            gpuOcBannerButton.AccessibleDescription = AutoText("确认显卡稳定后解除暂停，不会自动应用超频", "Confirm the GPU is stable and lift the pause; overclocking is not applied automatically");
            gpuOcBannerButton.Click += delegate { ClearGpuOcSuspend(); };
            gpuOcBanner.Controls.Add(gpuOcBannerButton);
        }

        private void BuildGpuOcMonitor()
        {
            gpuOcMonitorCard = MakeConsolePanel(pageGraphics, 0, 0, 600, 64, false);
            gpuOcMonitorCard.Name = "GpuOcMonitor";
            gpuOcReadouts = new ReadoutStrip { Name = "GpuOcReadouts", AccessibleName = AutoText("显卡实时读数", "GPU live readings") };
            gpuOcReadouts.SetCaptions(new[]
            {
                AutoText("核心频率", "Core clock"), AutoText("显存频率", "Memory clock"), AutoText("温度", "Temperature"),
                AutoText("功耗", "Power"), AutoText("GPU 占用", "GPU load"), AutoText("风扇", "Fan"), AutoText("显存占用", "VRAM used"),
                AutoText("核心电压", "Core voltage")
            });
            gpuOcMonitorCard.Controls.Add(gpuOcReadouts);
        }

        private GpuOcRow MakeGpuOcRow(Control parent, string name, string title, int step, int largeStep)
        {
            var row = new GpuOcRow();
            row.Title = CardLabel(parent, title, 0, 0, 200, 20, 9f, true, Theme.Fg);
            row.Hint = CardLabel(parent, "", 0, 0, 200, 20, 7.8f, false, Theme.Faint);
            row.Hint.TextAlign = ContentAlignment.MiddleRight;
            row.Slider = new ValueSlider { Name = name, Step = step, LargeStep = largeStep, Bg = Theme.Card, AccessibleName = title };
            row.Slider.Format = delegate { return "--"; };
            parent.Controls.Add(row.Slider);
            return row;
        }

        private void BuildGpuOcClocks()
        {
            gpuOcRows = new GpuOcRow[6];
            gpuOcClockPanels = new RoundPanel[gpuOcRows.Length];
            for (int i = 0; i < gpuOcRows.Length; i++)
            {
                RoundPanel panel = MakeConsolePanel(gpuOcContent, 0, 0, 600, 50, false);
                panel.Name = "GpuOcClockRow" + i;
                gpuOcClockPanels[i] = panel;
                CardLabel(panel, (i + 1).ToString("00"), 10, 8, 24, 16, 7f, false, Theme.Faint);
            }
            gpuOcRows[GpuOcRowCore] = MakeGpuOcRow(gpuOcClockPanels[GpuOcRowCore], "GpuOcCore", AutoText("核心频率", "Core clock"), 1, 25);
            gpuOcRows[GpuOcRowMem] = MakeGpuOcRow(gpuOcClockPanels[GpuOcRowMem], "GpuOcMem", AutoText("显存频率", "Memory clock"), 1, 25);
            gpuOcRows[GpuOcRowVolt] = MakeGpuOcRow(gpuOcClockPanels[GpuOcRowVolt], "GpuOcVoltage", AutoText("核心电压", "Core voltage"), 1, 5);
            gpuOcRows[GpuOcRowPower] = MakeGpuOcRow(gpuOcClockPanels[GpuOcRowPower], "GpuOcPower", AutoText("功耗上限", "Power limit"), 1, 5);
            gpuOcRows[GpuOcRowTemp] = MakeGpuOcRow(gpuOcClockPanels[GpuOcRowTemp], "GpuOcTemp", AutoText("温度上限", "Temperature limit"), 1, 5);
            gpuOcRows[GpuOcRowLock] = MakeGpuOcRow(gpuOcClockPanels[GpuOcRowLock], "GpuOcLock", AutoText("锁定核心频率", "Lock core clock"), 1, 25);
            gpuOcLockToggle = MakeSwitch(false, null);
            gpuOcLockToggle.Name = "GpuOcLockToggle";
            gpuOcLockToggle.Compact = true;
            gpuOcLockToggle.AccessibleName = AutoText("锁定核心频率", "Lock core clock");
            gpuOcClockPanels[GpuOcRowLock].Controls.Add(gpuOcLockToggle);
            gpuOcLockToggle.CheckedChanged += delegate
            {
                if (gpuOcSyncing) return;
                gpuOcRows[GpuOcRowLock].Slider.Enabled = gpuOcLockToggle.Checked && gpuOcLockToggle.Enabled;
                EditGpuOcDraft();
                LayoutGpuOcPage();
            };
            for (int i = 0; i < gpuOcRows.Length; i++)
            {
                gpuOcRows[i].Slider.TabIndex = i;
                gpuOcRows[i].Slider.ValueChanged += delegate { if (!gpuOcSyncing) EditGpuOcDraft(); };
            }
        }

        private void BuildGpuOcFan()
        {
            gpuOcFanCard = MakeConsolePanel(gpuOcContent, 0, 0, 600, 380, false);
            gpuOcFanCard.Name = "GpuOcFan";
            gpuOcFanTitle = CardLabel(gpuOcFanCard, AutoText("调速模式", "Fan mode"), 18, 12, 400, 22, 10f, true, Theme.Fg);
            gpuOcFanMode = new TierPicker
            {
                Name = "GpuOcFanMode",
                Labels = new[] { AutoText("自动", "Auto"), AutoText("固定转速", "Fixed speed"), AutoText("自定义曲线", "Custom curve") },
                StrongSelection = false,
                Index = 0,
                AccessibleName = AutoText("风扇模式", "Fan mode")
            };
            gpuOcFanMode.IndexChanged = delegate
            {
                if (gpuOcSyncing) return;
                EditGpuOcDraft();
                LayoutGpuOcPage();
            };
            gpuOcFanCard.Controls.Add(gpuOcFanMode);
            gpuOcFanHistory = new HistoryGraph(GpuOcHistorySeconds)
            {
                Name = "GpuOcFanHistory", Caption = AutoText("风扇转速 · 最近 60 秒", "Fan speed · Last 60 s"),
                AccessibleName = AutoText("风扇转速趋势", "Fan speed history")
            };
            gpuOcFanCard.Controls.Add(gpuOcFanHistory);
            gpuOcRotor = new GpuFanRotor { Name = "GpuOcRotor", BackColor = Theme.Card, TabStop = false };
            gpuOcFanCard.Controls.Add(gpuOcRotor);
            gpuOcFanCaption = CardLabel(gpuOcFanCard, AutoText("当前转速", "Current speed"), 0, 0, 180, 20, 9f, false, Theme.Dim);
            gpuOcFanLive = CardLabel(gpuOcFanCard, "--", 0, 0, 180, 36, 18f, true, Theme.Fg);
            gpuOcFanLive.Name = "GpuOcFanLive";
            gpuOcFanTemp = CardLabel(gpuOcFanCard, "GPU  --", 0, 0, 180, 20, 9f, false, Theme.Dim);
            gpuOcFanTemp.Name = "GpuOcFanTemp";
            gpuOcFanNote = CardLabel(gpuOcFanCard, AutoText("由显卡驱动按温度自动调节转速。", "The graphics driver adjusts fan speed by temperature."), 18, 0, 400, 40, 9f, false, Theme.Dim);
            gpuOcFanNote.Name = "GpuOcFanNote";
            gpuOcFanNote.AutoEllipsis = false;
            gpuOcFanFixed = MakeGpuOcRow(gpuOcFanCard, "GpuOcFanFixed", AutoText("目标转速", "Target speed"), 1, 5);
            gpuOcFanFixed.Slider.ValueChanged += delegate { if (!gpuOcSyncing) EditGpuOcDraft(); };
            gpuOcCurve = new FanCurveEditor { Name = "GpuOcFanCurve", Bg = Theme.Card, AccessibleName = AutoText("风扇曲线", "Fan curve") };
            gpuOcCurve.AccessibleDescription = AutoText("左右键选点，上下键调转速，Shift 加左右键调温度，Insert 加点，Delete 删点",
                "Left and Right select a point, Up and Down change speed, Shift with Left or Right changes temperature, Insert adds a point, Delete removes it");
            gpuOcCurve.SelectionChanged += delegate { SyncGpuOcCurveButtons(); };
            gpuOcCurve.CurveChanged += delegate
            {
                if (gpuOcSyncing) return;
                EditGpuOcDraft();
                SyncGpuOcCurveButtons();
            };
            gpuOcFanCard.Controls.Add(gpuOcCurve);
            gpuOcCurveAdd = new PillButton(AutoText("添加节点", "Add point"), BtnKind.Normal) { Name = "GpuOcCurveAdd", Bg = Theme.Card };
            gpuOcCurveAdd.Click += delegate { gpuOcCurve.AddPointNearSelection(); SyncGpuOcCurveButtons(); };
            gpuOcCurveRemove = new PillButton(AutoText("删除选中点", "Remove point"), BtnKind.Normal) { Name = "GpuOcCurveRemove", Bg = Theme.Card };
            gpuOcCurveRemove.Click += delegate { gpuOcCurve.RemoveSelected(); SyncGpuOcCurveButtons(); };
            gpuOcFanCard.Controls.Add(gpuOcCurveAdd);
            gpuOcFanCard.Controls.Add(gpuOcCurveRemove);
            gpuOcCurveHint = CardLabel(gpuOcFanCard, AutoText("拖动点调整，双击空白处加点，右键删点", "Drag points to adjust, double-click empty space to add, right-click to remove"), 0, 0, 300, 30, 7.8f, false, Theme.Faint);
            gpuOcCurveHint.Name = "GpuOcCurveHint";
            gpuOcCurveHint.TextAlign = ContentAlignment.MiddleLeft;
        }

        private void BuildGpuOcVfCurve()
        {
            gpuOcVfCard = MakeConsolePanel(gpuOcContent, 0, 0, 600, 520, false);
            gpuOcVfCard.Name = "GpuOcVfCard";
            gpuOcVfCard.Visible = false;
            gpuOcVfTitle = CardLabel(gpuOcVfCard, AutoText("电压-频率曲线", "Voltage-frequency curve"), 18, 12, 400, 22, 10f, true, Theme.Fg);
            gpuOcVfUseLabel = CardLabel(gpuOcVfCard, AutoText("使用曲线", "Use the curve"), 0, 0, 200, 22, 9f, false, Theme.Fg);
            gpuOcVfUseLabel.TextAlign = ContentAlignment.MiddleRight;
            gpuOcVfUse = MakeSwitch(false, null);
            gpuOcVfUse.Name = "GpuOcVfUse";
            gpuOcVfUse.Compact = true;
            gpuOcVfUse.AccessibleName = AutoText("使用电压-频率曲线", "Use the voltage-frequency curve");
            gpuOcVfUse.CheckedChanged += delegate
            {
                if (gpuOcSyncing) return;
                UseGpuOcVfCurve(gpuOcVfUse.Checked);
            };
            gpuOcVfCard.Controls.Add(gpuOcVfUse);
            gpuOcVfDesc = CardLabel(gpuOcVfCard, AutoText("开启后由曲线代替核心频率偏移。点选后上下拖动改频率，Shift 点选连选一段，在空白处拖框可多选，方向键上下每次 15 MHz。",
                "When on, the curve replaces the core clock offset. Select a point and drag it up or down, Shift-click to select a range, drag a box over empty space to select several; Up and Down change 15 MHz at a time."),
                18, 40, 400, 34, 8.5f, false, Theme.Dim);
            gpuOcVfDesc.AutoEllipsis = false;
            gpuOcVf = new VfCurveEditor { Name = "GpuOcVfCurve", Bg = Theme.Card, AccessibleName = AutoText("电压-频率曲线", "Voltage-frequency curve") };
            gpuOcVf.AccessibleDescription = gpuOcVfDesc.Text;
            gpuOcVf.CurveChanged += delegate
            {
                if (gpuOcSyncing) return;
                SyncGpuOcVfShift();
                EditGpuOcDraft();
            };
            gpuOcVfCard.Controls.Add(gpuOcVf);
            gpuOcVfShift = MakeGpuOcRow(gpuOcVfCard, "GpuOcVfShift", AutoText("整体平移", "Shift whole curve"), VfCurveEditor.StepMHz, VfCurveEditor.StepMHz * 5);
            gpuOcVfShift.Slider.ValueChanged += delegate
            {
                if (gpuOcSyncing) return;
                int value = VfCurveEditor.Snap(gpuOcVfShift.Slider.Value);
                int delta = value - gpuOcVfShiftValue;
                gpuOcVfShiftValue = value;
                if (value != gpuOcVfShift.Slider.Value) { gpuOcSyncing = true; try { gpuOcVfShift.Slider.SetSilently(value); } finally { gpuOcSyncing = false; } }
                if (delta != 0) gpuOcVf.ShiftAll(delta);
            };
            gpuOcVfReset = new PillButton(AutoText("重置曲线", "Reset curve"), BtnKind.Normal) { Name = "GpuOcVfReset", Bg = Theme.Card };
            gpuOcVfReset.AccessibleDescription = AutoText("不再使用曲线，改回核心频率偏移", "Stop using the curve and go back to the core clock offset");
            gpuOcVfReset.Click += delegate { UseGpuOcVfCurve(false); };
            gpuOcVfCard.Controls.Add(gpuOcVfReset);
            gpuOcUvTitle = CardLabel(gpuOcVfCard, AutoText("降压向导", "Undervolt wizard"), 18, 0, 400, 20, 9f, true, Theme.Fg);
            gpuOcUvDesc = CardLabel(gpuOcVfCard, AutoText("选一个电压点和目标频率：该电压及以上锁定在目标频率，以下的点按偏移跟随且不超过目标频率。",
                "Pick a voltage point and a target clock: that voltage and above are held at the target, lower points follow the offset and never exceed the target."),
                18, 0, 400, 34, 8.5f, false, Theme.Dim);
            gpuOcUvDesc.AutoEllipsis = false;
            gpuOcUvVolt = MakeGpuOcRow(gpuOcVfCard, "GpuOcUvVoltage", AutoText("电压", "Voltage"), 1, 25);
            gpuOcUvVolt.Slider.ValueChanged += delegate
            {
                if (gpuOcSyncing) return;
                int snapped = SnapGpuOcVoltage(gpuOcUvVolt.Slider.Value, gpuOcUvVoltPrevious);
                gpuOcUvVoltPrevious = snapped;
                if (snapped != gpuOcUvVolt.Slider.Value) { gpuOcSyncing = true; try { gpuOcUvVolt.Slider.SetSilently(snapped); } finally { gpuOcSyncing = false; } }
            };
            gpuOcUvFreq = MakeGpuOcRow(gpuOcVfCard, "GpuOcUvFreq", AutoText("目标频率", "Target clock"), VfCurveEditor.StepMHz, VfCurveEditor.StepMHz * 5);
            gpuOcUvLower = MakeGpuOcRow(gpuOcVfCard, "GpuOcUvLower", AutoText("以下点的偏移", "Offset below"), VfCurveEditor.StepMHz, VfCurveEditor.StepMHz * 5);
            gpuOcUvApply = new PillButton(AutoText("生成降压曲线", "Build undervolt curve"), BtnKind.Normal) { Name = "GpuOcUvApply", Bg = Theme.Card };
            gpuOcUvApply.AccessibleDescription = gpuOcUvDesc.Text;
            gpuOcUvApply.Click += delegate { BuildGpuOcUndervolt(); };
            gpuOcVfCard.Controls.Add(gpuOcUvApply);
        }

        private void BuildGpuOcProfiles()
        {
            gpuOcProfileCard = MakeConsolePanel(gpuOcContent, 0, 0, 600, 260, false);
            gpuOcProfileCard.Name = "GpuOcProfiles";
            gpuOcProfileTitle = CardLabel(gpuOcProfileCard, AutoText("配置档", "Profiles"), 18, 12, 400, 22, 10f, true, Theme.Fg);
            gpuOcSlots = new ProfileSlotBar { Name = "GpuOcSlots", Bg = Theme.Card, AccessibleName = AutoText("配置档", "Profiles") };
            gpuOcSlots.SlotInvoked += OnGpuOcSlot;
            gpuOcProfileCard.Controls.Add(gpuOcSlots);
            gpuOcSave = new PillButton(AutoText("保存", "Save"), BtnKind.Normal) { Name = "GpuOcSaveSlot", Bg = Theme.Card };
            gpuOcSave.AccessibleDescription = AutoText("先点保存，再点一个配置档位置", "Click Save, then choose a profile slot");
            gpuOcSave.Click += delegate { SetGpuOcSlotMode(gpuOcSlots.Mode == ProfileSlotMode.Save ? ProfileSlotMode.Load : ProfileSlotMode.Save); };
            gpuOcClear = new PillButton(AutoText("清除", "Clear"), BtnKind.Normal) { Name = "GpuOcClearSlot", Bg = Theme.Card };
            gpuOcClear.AccessibleDescription = AutoText("先点清除，再点要清空的配置档", "Click Clear, then choose the profile to empty");
            gpuOcClear.Click += delegate { SetGpuOcSlotMode(gpuOcSlots.Mode == ProfileSlotMode.Clear ? ProfileSlotMode.Load : ProfileSlotMode.Clear); };
            gpuOcProfileCard.Controls.Add(gpuOcSave);
            gpuOcProfileCard.Controls.Add(gpuOcClear);
            gpuOcSlotHint = CardLabel(gpuOcProfileCard, "", 0, 0, 300, 32, 8.5f, false, Theme.Dim);
            gpuOcSlotHint.Name = "GpuOcSlotHint";
            gpuOcSlotHint.TextAlign = ContentAlignment.MiddleLeft;
            gpuOcStartupTitle = CardLabel(gpuOcProfileCard, AutoText("启动时应用超频", "Apply overclock at startup"), 18, 0, 400, 20, 9f, true, Theme.Fg);
            gpuOcStartupDesc = CardLabel(gpuOcProfileCard, AutoText("Pavise 启动后自动应用上次应用的设置。上次没有正常退出时不会应用。",
                "Pavise applies the last applied settings when it starts. Skipped if Pavise did not exit normally last time."), 18, 0, 400, 34, 8.5f, false, Theme.Dim);
            gpuOcStartupDesc.AutoEllipsis = false;
            gpuOcStartup = MakeSwitch(false, null);
            gpuOcStartup.Name = "GpuOcApplyAtStartup";
            gpuOcStartup.Compact = true;
            gpuOcStartup.AccessibleName = gpuOcStartupTitle.Text;
            gpuOcStartup.AccessibleDescription = gpuOcStartupDesc.Text;
            gpuOcStartup.CheckedChanged += delegate
            {
                if (gpuOcSyncing) return;
                GpuOverclock.ApplyAtStartup = gpuOcStartup.Checked;
                gpuOcSnapshot.Startup = gpuOcStartup.Checked;
            };
            gpuOcProfileCard.Controls.Add(gpuOcStartup);
            gpuOcSafety = CardLabel(gpuOcProfileCard, AutoText("超频可能导致游戏或显卡驱动崩溃。Pavise 退出、关机、异常退出后再启动或检测到显卡驱动重置时，会把显卡恢复为默认设置。",
                "Overclocking can crash games or the graphics driver. Pavise restores the GPU's defaults when it exits, when Windows shuts down, on the next start after an abnormal exit, and when a graphics driver reset is detected."),
                18, 0, 400, 40, 8f, false, Theme.Faint);
            gpuOcSafety.Name = "GpuOcSafetyNote";
            gpuOcSafety.AutoEllipsis = false;
        }

        private static int GpuOcTextHeight(Label label, int width)
        {
            Size size = TextRenderer.MeasureText(label.Text, label.Font, new Size(Math.Max(1, Theme.S(width)), int.MaxValue), TextFormatFlags.TextBoxControl | TextFormatFlags.WordBreak);
            return Dpi.U(size.Height) + 2;
        }

        private static int GpuOcButtonWidth(PillButton button, int minimum)
        {
            return Math.Max(minimum, Dpi.U(TextRenderer.MeasureText(button.Text, DsType.Font(DsText.Body, true)).Width) + 32);
        }

        private static void GpuOcBounds(Control control, int x, int y, int w, int h)
        {
            control.SetBounds(Theme.S(x), Theme.S(y), Theme.S(Math.Max(1, w)), Theme.S(Math.Max(1, h)));
        }

        private void LayoutGpuOcPage()
        {
            if (gpuOcBar == null || gpuOcBar.IsDisposed || pageGraphics == null) return;
            int pageW = Math.Max(480, Dpi.U(pageGraphics.ClientSize.Width));
            int pageH = Math.Max(200, Dpi.U(pageGraphics.ClientSize.Height));
            int side = 20, bar = Dpi.U(SystemInformation.VerticalScrollBarWidth);
            int barW = pageW - side - Math.Max(side, bar + 12);
            int readoutH = Dpi.U(gpuOcReadouts.MeasureHeight(Theme.S(barW - 36)));
            int monitorH = readoutH + 20;
            GpuOcBounds(gpuOcMonitorCard, side, 12, barW, monitorH);
            GpuOcBounds(gpuOcReadouts, 18, 10, barW - 36, readoutH);
            int barTop = 12 + monitorH + 12;
            GpuOcBounds(gpuOcBar, side, barTop, barW, 56);
            GpuOcBounds(gpuOcTabs, side, barTop + 66, barW, 34);
            int applyW = GpuOcButtonWidth(gpuOcApply, 112), resetW = GpuOcButtonWidth(gpuOcReset, 112);
            GpuOcBounds(gpuOcApply, barW - 16 - applyW, 11, applyW, 34);
            GpuOcBounds(gpuOcReset, barW - 16 - applyW - 10 - resetW, 11, resetW, 34);
            int buttonsW = applyW + resetW + 10;
            int messageW = Math.Min(320, Math.Max(80, (barW - buttonsW - 60) / 2 - 20));
            int messageX = barW - 16 - buttonsW - 14 - messageW;
            GpuOcBounds(gpuOcMessage, messageX, 10, messageW, 36);
            int nameW = Math.Max(80, messageX - 18 - 12);
            GpuOcBounds(gpuOcName, 18, 7, nameW, 24);
            GpuOcBounds(gpuOcStatus, 18, 31, nameW, 18);

            int scrollTop = barTop + 112;
            GpuOcBounds(gpuOcScroll, side, scrollTop, pageW - side - 8, Math.Max(40, pageH - scrollTop - 4));
            int cw = barW;
            int y = 0, gap = 14;

            if (gpuOcBanner.Visible)
            {
                bool button = gpuOcBannerButton.Visible;
                int textW = cw - 36 - (button ? 160 : 0);
                int textH = Math.Max(20, GpuOcTextHeight(gpuOcBannerText, textW));
                int h = Math.Max(button ? 66 : 50, 36 + textH + 12);
                GpuOcBounds(gpuOcBanner, 0, y, cw, h);
                GpuOcBounds(gpuOcBannerTitle, 18, 12, textW, 22);
                GpuOcBounds(gpuOcBannerText, 18, 36, textW, textH);
                GpuOcBounds(gpuOcBannerButton, cw - 18 - 140, (h - 34) / 2, 140, 34);
                y += h + gap;
            }

            int tab = gpuOcTabs.Index;
            bool curve = gpuOcCaps != null && gpuOcCaps.CurveSupported && gpuOcCaps.Curve.Length >= 2;
            foreach (RoundPanel panel in gpuOcClockPanels) panel.Visible = tab == 0;
            gpuOcFanCard.Visible = tab == 1;
            gpuOcVfCard.Visible = tab == 2 && curve;
            gpuOcNoCurve.Visible = tab == 2 && !curve;
            gpuOcProfileCard.Visible = tab == 3;
            gpuOcWarning.Visible = tab == 0;
            int available = pageH - scrollTop - 12;
            switch (tab)
            {
                case 0:
                    y = LayoutGpuOcClocks(cw, y, available);
                    break;
                case 1:
                    GpuFanMode mode = CurrentGpuOcFanMode();
                    int fanH = mode == GpuFanMode.Curve ? Math.Max(310, Math.Min(540, available))
                        : mode == GpuFanMode.Fixed ? Math.Max(294, Math.Min(394, available)) : Math.Max(240, Math.Min(340, available));
                    if (cw < 720) fanH += 50;
                    LayoutGpuOcFanCard(cw, fanH, mode);
                    GpuOcBounds(gpuOcFanCard, 0, y, cw, fanH);
                    y += fanH;
                    break;
                case 2:
                    int vfH = curve ? LayoutGpuOcVfCard(cw, available) : 44;
                    if (curve) GpuOcBounds(gpuOcVfCard, 0, y, cw, vfH);
                    else GpuOcBounds(gpuOcNoCurve, 12, y, cw - 24, vfH);
                    y += vfH;
                    break;
                case 3:
                    int profileH = LayoutGpuOcProfileCard(cw);
                    GpuOcBounds(gpuOcProfileCard, 0, y, cw, profileH);
                    y += profileH;
                    break;
            }
            y += 6;
            gpuOcContent.SetBounds(gpuOcScroll.AutoScrollPosition.X, gpuOcScroll.AutoScrollPosition.Y, Theme.S(cw), Theme.S(y));
        }

        private GpuFanMode CurrentGpuOcFanMode()
        {
            return gpuOcFanMode == null ? GpuFanMode.Auto : (GpuFanMode)Math.Max(0, Math.Min(2, gpuOcFanMode.Index));
        }

        private int LayoutGpuOcClocks(int w, int y, int available)
        {
            int pitch = Math.Max(50, Math.Min(62, (available - 26) / gpuOcRows.Length));
            int h = pitch - 7;
            int sliderX = Math.Max(240, w * 43 / 100);
            for (int i = 0; i < gpuOcRows.Length; i++)
            {
                GpuOcRow row = gpuOcRows[i];
                GpuOcBounds(gpuOcClockPanels[i], 0, y, w, h);
                GpuOcBounds(row.Title, 40, (h - 38) / 2, sliderX - 48, 20);
                row.Hint.TextAlign = ContentAlignment.MiddleLeft;
                GpuOcBounds(row.Hint, 40, (h - 38) / 2 + 20, sliderX - 48, 18);
                bool locked = i == GpuOcRowLock;
                row.Slider.Visible = !locked || gpuOcLockToggle.Checked;
                GpuOcBounds(row.Slider, sliderX, (h - 32) / 2, w - sliderX - (locked ? 80 : 16), 32);
                if (locked) GpuOcBounds(gpuOcLockToggle, w - 60, (h - 24) / 2, 44, 24);
                y += pitch;
            }
            GpuOcBounds(gpuOcWarning, 4, y, w - 8, 24);
            return y + 24;
        }

        private void LayoutGpuOcRow(GpuOcRow row, int titleX, int y, int w)
        {
            LayoutGpuOcRowAt(row, 18, titleX - 18, y, w - 36);
        }

        private void LayoutGpuOcRowAt(GpuOcRow row, int x, int titleIndent, int y, int width)
        {
            int hintW = Math.Min(320, Math.Max(100, width / 2));
            GpuOcBounds(row.Title, x + titleIndent, y, width - hintW - 8 - titleIndent, 20);
            GpuOcBounds(row.Hint, x + width - hintW, y, hintW, 20);
            GpuOcBounds(row.Slider, x, y + 24, width, 32);
        }

        private int LayoutGpuOcVfCard(int w, int available)
        {
            int inner = w - 36;
            GpuOcBounds(gpuOcVfTitle, 18, 12, inner - 260, 22);
            GpuOcBounds(gpuOcVfUse, w - 18 - 44, 11, 44, 24);
            GpuOcBounds(gpuOcVfUseLabel, w - 18 - 44 - 8 - 240, 12, 240, 22);
            int y = 42;
            int descH = Math.Max(18, GpuOcTextHeight(gpuOcVfDesc, inner));
            GpuOcBounds(gpuOcVfDesc, 18, y, inner, descH);
            y += descH + 8;
            int uvH = Math.Max(18, GpuOcTextHeight(gpuOcUvDesc, inner));
            int controlsH = inner >= 760 ? 166 : 384;
            int chartH = Math.Max(164, Math.Min(340, available - y - controlsH - uvH));
            GpuOcBounds(gpuOcVf, 18, y, inner, chartH);
            y += chartH + 14;
            int resetW = GpuOcButtonWidth(gpuOcVfReset, 112);
            if (inner >= 760)
            {
                gpuOcVfShift.Hint.TextAlign = ContentAlignment.MiddleLeft;
                GpuOcBounds(gpuOcVfShift.Title, 18, y, 210, 20);
                GpuOcBounds(gpuOcVfShift.Hint, 18, y + 20, 210, 18);
                GpuOcBounds(gpuOcVfShift.Slider, 240, y, inner - resetW - 246, 32);
                GpuOcBounds(gpuOcVfReset, w - 18 - resetW, y, resetW, 32);
                y += 46;
            }
            else
            {
                gpuOcVfShift.Hint.TextAlign = ContentAlignment.MiddleRight;
                LayoutGpuOcRowAt(gpuOcVfShift, 18, 0, y, inner - resetW - 24);
                GpuOcBounds(gpuOcVfReset, w - 18 - resetW, y + 24, resetW, 32);
                y += 72;
            }
            GpuOcBounds(gpuOcUvTitle, 18, y, inner, 20);
            GpuOcBounds(gpuOcUvDesc, 18, y + 22, inner, uvH);
            y += 22 + uvH + 8;
            int buttonW = GpuOcButtonWidth(gpuOcUvApply, 132);
            GpuOcRow[] rows = { gpuOcUvVolt, gpuOcUvFreq, gpuOcUvLower };
            if (inner >= 760)
            {
                int colW = (inner - buttonW - 16 * 3) / 3;
                for (int i = 0; i < rows.Length; i++) LayoutGpuOcRowAt(rows[i], 18 + i * (colW + 16), 0, y, colW);
                GpuOcBounds(gpuOcUvApply, w - 18 - buttonW, y + 24, buttonW, 32);
                y += 66;
            }
            else
            {
                foreach (GpuOcRow row in rows) { LayoutGpuOcRowAt(row, 18, 0, y, inner); y += 66; }
                GpuOcBounds(gpuOcUvApply, 18, y, buttonW, 32);
                y += 44;
            }
            return y + 10;
        }

        private void UpdateGpuOcFan(GpuTelemetry t)
        {
            bool rpm = t.FanRpm >= 0;
            int speed = rpm ? t.FanRpm : t.FanPercent;
            string unit = rpm ? "RPM" : "%";
            if (speed >= 0 && gpuOcFanHistory.Unit != unit)
            {
                gpuOcFanHistory.Clear();
                gpuOcFanHistory.Unit = unit;
                gpuOcFanHistory.FixedMax = rpm ? 0 : 100;
                gpuOcFanHistory.MinimumScale = rpm ? 500 : 100;
            }
            if (gpuOcGap && gpuOcFanHistory.Count > 0) gpuOcFanHistory.Push(double.NaN);
            gpuOcFanHistory.Push(speed);
            gpuOcRotor.SetReading(t.FanRpm, t.FanPercent);
            gpuOcFanLive.Text = speed < 0 ? AutoText("暂无读数", "No data") : GpuOcKnown(speed, rpm ? " RPM" : "%");
            gpuOcFanTemp.Text = "GPU  " + GpuOcKnown(t.TempC, " °C");
        }

        private static void PaintGpuOcFan(Graphics g, int size, int percent, float angle, float trail)
        {
            Color accent = Theme.Accent;
            using (var well = new SolidBrush(Color.FromArgb(9, 12, 17)))
            using (var track = new Pen(Color.FromArgb(62, 71, 84), 2.4f))
            using (var arc = new Pen(accent, 2.4f))
            using (var rim = new Pen(Col.Alpha(accent, 110), 0.8f))
            using (var blade = new LinearGradientBrush(new PointF(-17, -35), new PointF(9, -12),
                Color.FromArgb(133, 149, 169), Color.FromArgb(31, 38, 50)))
            using (var edge = new Pen(Color.FromArgb(151, 165, 184), 0.65f))
            using (var facet = new SolidBrush(Color.FromArgb(100, 5, 11, 21)))
            using (var light = new SolidBrush(accent))
            using (var shape = new GraphicsPath())
            {
                g.FillEllipse(well, -45, -45, 90, 90);
                g.DrawEllipse(rim, -43, -43, 86, 86);
                for (int i = 0; i < 20; i++)
                {
                    float start = -90 + i * 18;
                    g.DrawArc(track, -47, -47, 94, 94, start, 15);
                    float fill = Math.Min(1f, (percent - i * 5) / 5f);
                    if (fill > 0) g.DrawArc(arc, -47, -47, 94, 94, start, fill * 15);
                }
                var rotorState = g.Save();
                g.RotateTransform(angle);
                shape.AddBezier(-5, -10, -8, -18, -19, -21, -25, -30);
                shape.AddLine(-25, -30, -15, -37);
                shape.AddLine(-15, -37, -5, -40);
                shape.AddBezier(-5, -40, 3, -34, 9, -22, 4, -10);
                shape.CloseFigure();
                PointF[] fold = { new PointF(-24,-30), new PointF(-6,-32), new PointF(3,-11), new PointF(-4,-11) };
                PointF[] stripe = { new PointF(-22,-30), new PointF(-14,-36), new PointF(-6,-38),
                    new PointF(-9,-35), new PointF(-16,-33) };
                for (int i = 0; i < 7; i++)
                {
                    g.FillPath(blade, shape);
                    g.FillPolygon(facet, fold);
                    g.DrawBezier(edge, -5, -40, 3, -34, 9, -22, 4, -10);
                    g.FillPolygon(light, stripe);
                    g.RotateTransform(360f / 7);
                }
                if (215 * trail >= 1)
                {
                    using (var streak = new Pen(accent, 2.3f))
                    {
                        for (int j = 0; j < 12; j++)
                        {
                            int alpha = (int)((215 - j * 17) * trail);
                            if (alpha == 0) break;
                            streak.Color = Col.Alpha(accent, alpha);
                            g.DrawArc(streak, -41, -41, 82, 82, -103 - (j + 1) * 9, 9.2f);
                        }
                        float sweep = 22f * trail;
                        double arcPixels = size * 0.38 * sweep * Math.PI / 180;
                        if (sweep >= 1f && arcPixels >= 1)
                        {
                            streak.Color = Col.Alpha(accent, (int)(100 * trail));
                            for (int j = 0; j < 7; j++)
                                g.DrawArc(streak, -38, -38, 76, 76, j * 360f / 7 - 125 - sweep, sweep);
                        }
                    }
                }
                g.Restore(rotorState);
                g.FillEllipse(well, -14, -14, 28, 28);
                g.DrawEllipse(edge, -13, -13, 26, 26);
                g.DrawArc(rim, -11, -11, 22, 22, 130, 210);
                g.FillPolygon(light, new PointF[] { new PointF(4,-9), new PointF(-6,1),
                    new PointF(-1,1), new PointF(-4,9), new PointF(6,-2), new PointF(1,-2) });
            }
        }

        private void LayoutGpuOcFanCard(int w, int h, GpuFanMode mode)
        {
            bool supported = gpuOcCaps != null && gpuOcCaps.FanSupported;
            bool fixedMode = supported && mode == GpuFanMode.Fixed;
            bool curve = supported && mode == GpuFanMode.Curve;
            bool narrow = w < 720;
            int pickerW = narrow ? w - 36 : Math.Min(420, w / 2);
            GpuOcBounds(gpuOcFanTitle, 18, 18, narrow ? w - 36 : w - pickerW - 48, 24);
            GpuOcBounds(gpuOcFanMode, w - 18 - pickerW, narrow ? 49 : 14, pickerW, 32);
            int y = narrow ? 95 : 59;
            gpuOcFanNote.Visible = !fixedMode && !curve;
            gpuOcFanFixed.Title.Visible = gpuOcFanFixed.Hint.Visible = gpuOcFanFixed.Slider.Visible = fixedMode;
            gpuOcCurve.Visible = gpuOcCurveAdd.Visible = gpuOcCurveRemove.Visible = gpuOcCurveHint.Visible = curve;
            gpuOcFanHistory.Visible = gpuOcRotor.Visible = !curve;
            gpuOcFanCaption.Visible = !curve || w >= 600;
            if (curve)
            {
                int buttonsY = h - 48;
                GpuOcBounds(gpuOcCurve, 18, y, w - 36, buttonsY - 10 - y);
                int addW = GpuOcButtonWidth(gpuOcCurveAdd, 96), removeW = GpuOcButtonWidth(gpuOcCurveRemove, 106);
                GpuOcBounds(gpuOcCurveAdd, 18, buttonsY, addW, 32);
                GpuOcBounds(gpuOcCurveRemove, 26 + addW, buttonsY, removeW, 32);
                int hintX = 38 + addW + removeW;
                gpuOcCurveHint.Visible = w >= 830;
                GpuOcBounds(gpuOcCurveHint, hintX, buttonsY, w - hintX - 306, 32);
                gpuOcFanLive.Font = DsType.Font(DsText.Body, true);
                gpuOcFanLive.TextAlign = gpuOcFanTemp.TextAlign = ContentAlignment.MiddleRight;
                gpuOcFanCaption.TextAlign = ContentAlignment.MiddleRight;
                GpuOcBounds(gpuOcFanCaption, w - 292, buttonsY, 100, 32);
                GpuOcBounds(gpuOcFanLive, w - 190, buttonsY, 84, 32);
                GpuOcBounds(gpuOcFanTemp, w - 104, buttonsY, 86, 32);
                return;
            }
            if (fixedMode)
            {
                LayoutGpuOcRow(gpuOcFanFixed, 18, y, w);
                y += 76;
            }
            else
            {
                int noteH = Math.Max(20, GpuOcTextHeight(gpuOcFanNote, w - 36));
                GpuOcBounds(gpuOcFanNote, 18, y, w - 36, noteH);
                y += noteH + 16;
            }
            int chartX = narrow ? 176 : Math.Min(338, w * 35 / 100);
            int center = (y + h - 18) / 2;
            int diameter = Math.Min(Math.Min(146, chartX - 162), h - y - 32);
            gpuOcRotor.Visible = !narrow;
            GpuOcBounds(gpuOcRotor, 20, center - diameter / 2, diameter, diameter);
            int x = narrow ? 18 : diameter + 38;
            int labelW = chartX - x - 8;
            gpuOcFanLive.Font = Theme.UI(labelW < 142 ? 13f : 17f, true);
            gpuOcFanLive.TextAlign = gpuOcFanTemp.TextAlign = ContentAlignment.MiddleLeft;
            gpuOcFanCaption.TextAlign = ContentAlignment.MiddleLeft;
            GpuOcBounds(gpuOcFanCaption, x, center - 43, labelW, 20);
            GpuOcBounds(gpuOcFanLive, x, center - 21, labelW, 40);
            GpuOcBounds(gpuOcFanTemp, x, center + 23, labelW, 20);
            GpuOcBounds(gpuOcFanHistory, chartX, y, w - chartX - 18, h - y - 18);
        }

        private int LayoutGpuOcProfileCard(int w)
        {
            GpuOcBounds(gpuOcProfileTitle, 18, 12, w - 36, 22);
            GpuOcBounds(gpuOcSlots, 18, 44, w - 36, 58);
            int saveW = GpuOcButtonWidth(gpuOcSave, 104), clearW = GpuOcButtonWidth(gpuOcClear, 104);
            GpuOcBounds(gpuOcSave, 18, 114, saveW, 32);
            GpuOcBounds(gpuOcClear, 18 + saveW + 8, 114, clearW, 32);
            int hintX = 18 + saveW + 8 + clearW + 14;
            GpuOcBounds(gpuOcSlotHint, hintX, 114, w - hintX - 18, 32);
            int y = 164;
            int textW = w - 36 - 70;
            GpuOcBounds(gpuOcStartupTitle, 18, y, textW, 20);
            int descH = Math.Max(18, GpuOcTextHeight(gpuOcStartupDesc, textW));
            GpuOcBounds(gpuOcStartupDesc, 18, y + 22, textW, descH);
            GpuOcBounds(gpuOcStartup, w - 18 - 46, y + 6, 46, 24);
            y += 22 + descH + 14;
            int safetyH = Math.Max(18, GpuOcTextHeight(gpuOcSafety, w - 36));
            GpuOcBounds(gpuOcSafety, 18, y, w - 36, safetyH);
            return y + safetyH + 16;
        }

        private void SetGpuOcPageActive(bool active)
        {
            if (gpuOcPageActive == active) return;
            gpuOcPageActive = active;
            if (gpuOcTimer == null) return;
            if (!active)
            {
                gpuOcTimer.Stop();
                gpuOcGap = true;
                if (gpuOcSlots != null && !gpuOcSlots.IsDisposed) SetGpuOcSlotMode(ProfileSlotMode.Load);
                return;
            }
            if (!gpuOcProbed || gpuOcCaps == null) ProbeGpuOc();
            else
            {
                QueueGpuOcTelemetry();
                gpuOcTimer.Start();
            }
        }

        private void PostGpuOc(Action action)
        {
            try
            {
                if (IsDisposed || Disposing || !IsHandleCreated) return;
                BeginInvoke((MethodInvoker)delegate
                {
                    if (IsDisposed || Disposing || gpuOcBar == null || gpuOcBar.IsDisposed) return;
                    action();
                });
            }
            catch (InvalidOperationException) { }
        }

        private static GpuOcSnapshot ReadGpuOcSnapshot()
        {
            var s = new GpuOcSnapshot();
            try
            {
                s.Active = GpuOverclock.Active;
                s.Applied = GpuOverclock.ActiveProfile;
                s.Status = GpuOverclock.Status;
                s.Suspend = GpuOverclock.SuspendReason;
                s.Startup = GpuOverclock.ApplyAtStartup;
                s.Current = GpuOverclock.Current;
                s.ActiveSlot = GpuOverclock.ActiveSlot;
                for (int i = 0; i < s.Slots.Length; i++) s.Slots[i] = GpuOverclock.Slot(i + 1);
            }
            catch (Exception error)
            {
                s.Status = error.GetType().Name;
            }
            return s;
        }

        private void ProbeGpuOc()
        {
            if (gpuOcProbing) return;
            gpuOcProbing = true;
            ThreadPool.QueueUserWorkItem(delegate
            {
                GpuOcCaps caps = null;
                string reason = "";
                try
                {
                    caps = GpuOverclock.Caps;
                    if (caps == null) reason = GpuOverclock.UnavailableReason;
                }
                catch (Exception error) { reason = error.GetType().Name; }
                GpuOcSnapshot snapshot = ReadGpuOcSnapshot();
                PostGpuOc(delegate
                {
                    gpuOcProbing = false;
                    gpuOcProbed = true;
                    gpuOcCaps = caps;
                    gpuOcUnavailable = string.IsNullOrEmpty(reason) ? AutoText("没有找到可超频的显卡", "No GPU that supports overclocking was found") : reason;
                    gpuOcSnapshot = snapshot;
                    gpuOcDraft = null;
                    ConfigureGpuOc();
                    RefreshGpuOcState();
                    LayoutGpuOcPage();
                    if (gpuOcPageActive && caps != null)
                    {
                        QueueGpuOcTelemetry();
                        gpuOcTimer.Start();
                    }
                });
            });
        }

        private string GpuOcClock(int value)
        {
            bool offset = gpuOcCaps != null && gpuOcCaps.ClockKind == GpuClockKind.Offset;
            return (offset && value > 0 ? "+" : "") + value.ToString(CultureInfo.InvariantCulture) + " MHz";
        }

        private static string GpuOcPercent(int value)
        {
            return value.ToString(CultureInfo.InvariantCulture) + "%";
        }

        private static string GpuOcCelsius(int value)
        {
            return value.ToString(CultureInfo.InvariantCulture) + " °C";
        }

        private string GpuOcRange(Func<int, string> format, int min, int max, int? fallback)
        {
            string text = AutoText("范围 ", "Range ") + format(min) + " ~ " + format(max);
            if (fallback.HasValue) text += " · " + AutoText("默认 ", "Default ") + format(fallback.Value);
            return text;
        }

        private void ConfigureGpuOcRow(GpuOcRow row, bool supported, Func<int, string> format, int min, int max, int fallback, bool showDefault)
        {
            row.Slider.Format = format;
            row.Reason = supported ? "" : AutoText("此显卡不支持", "Not supported on this GPU");
            if (supported) row.Slider.SetRange(min, max, fallback);
            else
            {
                row.Slider.SetRange(0, 0, 0);
                row.Slider.Format = delegate { return "--"; };
            }
            row.Range = supported ? GpuOcRange(format, min, max, showDefault ? (int?)fallback : null) : row.Reason;
            row.Hint.Text = row.Range;
            row.Slider.AccessibleDescription = row.Hint.Text;
        }

        private void ConfigureGpuOc()
        {
            GpuOcCaps caps = gpuOcCaps;
            if (caps == null)
            {
                gpuOcName.Text = AutoText("显卡超频不可用", "GPU overclocking unavailable");
                SetGpuOcControlsEnabled(false);
                return;
            }
            gpuOcName.Text = string.IsNullOrEmpty(caps.Name) ? AutoText("显卡", "GPU") : caps.Name;
            bool offset = caps.ClockKind == GpuClockKind.Offset;
            gpuOcRows[GpuOcRowCore].Title.Text = offset ? AutoText("核心频率偏移", "Core clock offset") : AutoText("核心最高频率", "Maximum core clock");
            gpuOcRows[GpuOcRowMem].Title.Text = offset ? AutoText("显存频率偏移", "Memory clock offset") : AutoText("显存最高频率", "Maximum memory clock");
            gpuOcRows[GpuOcRowCore].Slider.AccessibleName = gpuOcRows[GpuOcRowCore].Title.Text;
            gpuOcRows[GpuOcRowMem].Slider.AccessibleName = gpuOcRows[GpuOcRowMem].Title.Text;
            ConfigureGpuOcRow(gpuOcRows[GpuOcRowCore], caps.CoreSupported, GpuOcClock, caps.CoreMin, caps.CoreMax, caps.CoreDefault, !caps.CoreDefaultUnknown);
            ConfigureGpuOcRow(gpuOcRows[GpuOcRowMem], caps.MemSupported, GpuOcClock, caps.MemMin, caps.MemMax, caps.MemDefault, !caps.MemDefaultUnknown);
            bool percentVolt = caps.VoltageKind == GpuVoltageKind.Percent;
            gpuOcRows[GpuOcRowVolt].Title.Text = percentVolt ? AutoText("核心电压 (%)", "Core voltage (%)") : AutoText("核心电压", "Core voltage");
            gpuOcRows[GpuOcRowVolt].Slider.AccessibleName = gpuOcRows[GpuOcRowVolt].Title.Text;
            ConfigureGpuOcRow(gpuOcRows[GpuOcRowVolt], caps.VoltageSupported, percentVolt ? (Func<int, string>)GpuOcPercent : GpuOcMillivolt,
                caps.VoltageMin, caps.VoltageMax, caps.VoltageDefault, !caps.VoltageDefaultUnknown);
            ConfigureGpuOcRow(gpuOcRows[GpuOcRowPower], caps.PowerSupported, GpuOcPercent, caps.PowerPercentMin, caps.PowerPercentMax, 100, true);
            ConfigureGpuOcRow(gpuOcRows[GpuOcRowTemp], caps.TempSupported, GpuOcCelsius, caps.TempMin, caps.TempMax, caps.TempDefault, true);
            ConfigureGpuOcRow(gpuOcRows[GpuOcRowLock], caps.LockSupported, delegate(int v) { return v.ToString(CultureInfo.InvariantCulture) + " MHz"; },
                caps.LockMin, caps.LockMax, caps.LockMax, false);
            int fanMax = caps.FanMax <= 0 ? 100 : caps.FanMax;
            ConfigureGpuOcRow(gpuOcFanFixed, caps.FanSupported, GpuOcPercent, caps.FanMin, fanMax, Math.Max(caps.FanMin, Math.Min(fanMax, 50)), false);
            gpuOcCurve.SetLimits(caps.FanMin, fanMax);
            ConfigureGpuOcVfCurve(caps);
            gpuOcFanNote.Text = caps.FanSupported ? AutoText("由显卡驱动按温度自动调节转速。", "The graphics driver adjusts fan speed by temperature.")
                : AutoText("此显卡不支持调节风扇。", "Fan control is not supported on this GPU.");
            if (gpuOcDraft == null) gpuOcDraft = gpuOcSnapshot.Current.ClampTo(caps);
            LoadGpuOcDraft();
            SetGpuOcControlsEnabled(true);
        }

        private void SetGpuOcControlsEnabled(bool enabled)
        {
            GpuOcCaps caps = gpuOcCaps;
            bool on = enabled && caps != null && !gpuOcBusy;
            bool[] supported = caps == null ? new bool[6] : new[] { caps.CoreSupported, caps.MemSupported, caps.VoltageSupported, caps.PowerSupported, caps.TempSupported, caps.LockSupported };
            bool curveOn = GpuOcCurveInUse;
            for (int i = 0; i < gpuOcRows.Length; i++)
                gpuOcRows[i].Slider.Enabled = on && supported[i] && (i != GpuOcRowLock || gpuOcLockToggle.Checked) && (i != GpuOcRowCore || !curveOn);
            GpuOcRow coreRow = gpuOcRows[GpuOcRowCore];
            coreRow.Hint.Text = curveOn ? AutoText("使用电压-频率曲线时由曲线代替", "Replaced by the voltage-frequency curve") : coreRow.Range;
            coreRow.Hint.ForeColor = curveOn ? Theme.Warning : Theme.Faint;
            bool vf = on && caps.CurveSupported;
            gpuOcVfUse.Enabled = vf;
            gpuOcVf.Enabled = vf && curveOn;
            gpuOcVfShift.Slider.Enabled = vf && curveOn;
            gpuOcVfReset.Enabled = vf && curveOn;
            gpuOcUvVolt.Slider.Enabled = gpuOcUvFreq.Slider.Enabled = gpuOcUvLower.Slider.Enabled = gpuOcUvApply.Enabled = vf;
            gpuOcLockToggle.Enabled = on && supported[GpuOcRowLock];
            bool fan = on && caps.FanSupported;
            gpuOcFanMode.Enabled = fan;
            gpuOcFanFixed.Slider.Enabled = fan;
            gpuOcCurve.Enabled = fan;
            gpuOcSlots.Enabled = on;
            gpuOcSave.Enabled = on;
            gpuOcClear.Enabled = on;
            gpuOcStartup.Enabled = caps != null;
            SyncGpuOcCurveButtons();
        }

        private void SyncGpuOcCurveButtons()
        {
            if (gpuOcCurve == null) return;
            bool on = gpuOcCurve.Enabled;
            gpuOcCurveAdd.Enabled = on && gpuOcCurve.PointCount < GpuOcProfile.FanCurveMaxPoints;
            gpuOcCurveRemove.Enabled = on && gpuOcCurve.PointCount > 2 && gpuOcCurve.SelectedIndex >= 0;
        }

        private void LoadGpuOcDraft()
        {
            GpuOcCaps caps = gpuOcCaps;
            GpuOcProfile p = gpuOcDraft;
            if (caps == null || p == null) return;
            gpuOcSyncing = true;
            try
            {
                gpuOcRows[GpuOcRowCore].Slider.SetSilently(p.Core ?? caps.CoreDefault);
                gpuOcRows[GpuOcRowMem].Slider.SetSilently(p.Mem ?? caps.MemDefault);
                gpuOcRows[GpuOcRowVolt].Slider.SetSilently(p.Voltage ?? caps.VoltageDefault);
                if (caps.CurveSupported)
                {
                    gpuOcVfUse.SetSilently(p.VfCurve != null);
                    gpuOcVf.SetOffsets(p.VfCurve != null ? GpuOcProfile.ExpandCurve(p.VfCurve, caps.Curve) : GpuOcUniform(p.Core ?? 0));
                    SyncGpuOcVfShift();
                }
                gpuOcRows[GpuOcRowPower].Slider.SetSilently(p.PowerPercent ?? 100);
                gpuOcRows[GpuOcRowTemp].Slider.SetSilently(p.TempLimit ?? caps.TempDefault);
                gpuOcLockToggle.SetSilently(p.LockedCore.HasValue);
                gpuOcRows[GpuOcRowLock].Slider.Visible = gpuOcLockToggle.Checked;
                gpuOcRows[GpuOcRowLock].Slider.SetSilently(p.LockedCore ?? caps.LockMax);
                gpuOcFanMode.Index = (int)p.FanMode;
                gpuOcFanFixed.Slider.SetSilently(p.FanFixed);
                gpuOcCurve.SetPoints(p.FanCurve);
            }
            finally { gpuOcSyncing = false; }
            SetGpuOcControlsEnabled(true);
            LayoutGpuOcPage();
        }

        private GpuOcProfile ReadGpuOcControls()
        {
            GpuOcCaps caps = gpuOcCaps;
            var p = new GpuOcProfile();
            if (caps == null) return p;
            int v = gpuOcRows[GpuOcRowCore].Slider.Value;
            if (caps.CoreSupported && v != gpuOcRows[GpuOcRowCore].Slider.Default) p.Core = v;
            v = gpuOcRows[GpuOcRowMem].Slider.Value;
            if (caps.MemSupported && v != gpuOcRows[GpuOcRowMem].Slider.Default) p.Mem = v;
            v = gpuOcRows[GpuOcRowVolt].Slider.Value;
            if (caps.VoltageSupported && v != gpuOcRows[GpuOcRowVolt].Slider.Default) p.Voltage = v;
            if (GpuOcCurveInUse)
            {
                p.Core = null;
                p.VfCurve = new List<GpuVfOffset>();
                int[] offsets = gpuOcVf.Offsets;
                for (int i = 0; i < caps.Curve.Length; i++) p.VfCurve.Add(new GpuVfOffset(caps.Curve[i].VoltageMv, offsets[i]));
            }
            v = gpuOcRows[GpuOcRowPower].Slider.Value;
            if (caps.PowerSupported && v != 100) p.PowerPercent = v;
            v = gpuOcRows[GpuOcRowTemp].Slider.Value;
            if (caps.TempSupported && v != caps.TempDefault) p.TempLimit = v;
            if (caps.LockSupported && gpuOcLockToggle.Checked) p.LockedCore = gpuOcRows[GpuOcRowLock].Slider.Value;
            p.FanMode = caps.FanSupported ? CurrentGpuOcFanMode() : GpuFanMode.Auto;
            p.FanFixed = gpuOcFanFixed.Slider.Value;
            int fanMax = caps.FanMax <= 0 ? 100 : caps.FanMax;
            List<GpuFanPoint> curve = GpuOcProfile.NormalizeCurve(gpuOcCurve.Points, caps.FanMin, fanMax);
            p.FanCurve = curve.Count >= 2 ? curve : GpuOcProfile.NormalizeCurve(GpuOcProfile.DefaultCurve(), caps.FanMin, fanMax);
            return p;
        }

        private void EditGpuOcDraft()
        {
            if (gpuOcCaps == null) return;
            gpuOcDraft = ReadGpuOcControls();
            gpuOcDraftEdited = true;
            if (gpuOcCaps.CurveSupported && !GpuOcCurveInUse)
            {
                gpuOcSyncing = true;
                try { gpuOcVf.SetOffsets(GpuOcUniform(gpuOcRows[GpuOcRowCore].Slider.Value)); SyncGpuOcVfShift(); }
                finally { gpuOcSyncing = false; }
            }
            gpuOcResult = null;
            RefreshGpuOcState();
        }

        private GpuOcProfile ExpectedGpuOc(GpuOcProfile draft)
        {
            GpuOcProfile p = draft.ClampTo(gpuOcCaps);
            if (gpuOcCaps.Vendor == GpuOcVendor.Amd && p.LockedCore.HasValue) p.Core = p.LockedCore;
            return p;
        }

        private bool GpuOcDirty
        {
            get
            {
                if (gpuOcCaps == null || gpuOcDraft == null) return false;
                GpuOcProfile applied = gpuOcSnapshot.Applied;
                GpuOcProfile expected = ExpectedGpuOc(gpuOcDraft);
                if (!gpuOcSnapshot.Active && expected.IsEmpty) return false;
                return !expected.SameAs(applied.ClampTo(gpuOcCaps));
            }
        }

        private void OnGpuOcServiceChanged(GpuOcSnapshot snapshot)
        {
            if (!gpuOcBusy && snapshot.Status != gpuOcSnapshot.Status) gpuOcResult = null;
            gpuOcSnapshot = snapshot;
            if (!gpuOcDraftEdited && !gpuOcBusy && gpuOcCaps != null)
            {
                gpuOcDraft = snapshot.Current.ClampTo(gpuOcCaps);
                LoadGpuOcDraft();
            }
            RefreshGpuOcState();
        }

        private void RefreshGpuOcState()
        {
            if (gpuOcBar == null || gpuOcBar.IsDisposed) return;
            GpuOcSnapshot s = gpuOcSnapshot ?? new GpuOcSnapshot();
            GpuOcCaps caps = gpuOcCaps;
            bool suspended = s.Suspend.Length > 0;
            if (!gpuOcProbed) gpuOcStatus.Text = AutoText("打开本页时读取显卡能力", "GPU capabilities are read when this page opens");
            else if (caps == null) gpuOcStatus.Text = gpuOcUnavailable;
            else
            {
                string kind = caps.ClockKind == GpuClockKind.Offset ? AutoText("频率按偏移调节", "Clocks are offsets") : AutoText("频率按最高值调节", "Clocks are maximum values");
                gpuOcStatus.Text = s.Status + " · " + kind;
            }
            gpuOcStatus.ForeColor = suspended || s.Active && !s.Applied.SameAs(s.Current) ? Theme.Warning : s.Active ? Theme.Green : Theme.Dim;
            bool dirty = GpuOcDirty;
            if (gpuOcBusy) { gpuOcMessage.Text = AutoText("正在写入显卡…", "Writing to the GPU…"); gpuOcMessage.ForeColor = Theme.Dim; }
            else if (!string.IsNullOrEmpty(gpuOcResult)) { gpuOcMessage.Text = gpuOcResult; gpuOcMessage.ForeColor = gpuOcResultFailed ? Theme.Danger : Theme.Green; }
            else if (dirty && suspended) { gpuOcMessage.Text = AutoText("超频已暂停，解除后才能应用", "Overclocking is paused; resume it to apply"); gpuOcMessage.ForeColor = Theme.Warning; }
            else if (dirty) { gpuOcMessage.Text = AutoText("有修改未应用", "Changes not applied"); gpuOcMessage.ForeColor = Theme.Warning; }
            else gpuOcMessage.Text = "";
            gpuOcMessage.AccessibleName = gpuOcMessage.Text;
            gpuOcApply.Enabled = caps != null && !gpuOcBusy && dirty && !suspended;
            gpuOcReset.Enabled = caps != null && !gpuOcBusy;
            gpuOcApply.Busy = gpuOcBusy && gpuOcApply.Tag != null;
            gpuOcReset.Busy = gpuOcBusy && gpuOcReset.Tag != null;

            bool bannerWas = gpuOcBanner.Visible, buttonWas = gpuOcBannerButton.Visible;
            string bannerText = gpuOcBannerText.Text;
            if (suspended)
            {
                gpuOcBannerTitle.Text = AutoText("超频已暂停", "Overclocking paused");
                bool pending = s.Suspend == "restore-pending";
                gpuOcBannerText.Text = pending
                    ? AutoText("恢复未完成，已保留恢复记录。请在原显卡和驱动可用后点击“恢复默认”重试。", "Recovery is pending and the record was kept. Retry Reset when the original GPU and driver are available.")
                    : s.Suspend == "driver-reset"
                    ? AutoText("检测到显卡驱动重置，已完成恢复。确认稳定后可以解除暂停，解除后不会自动应用。", "Recovery completed after a driver reset. You can resume once stable. Nothing is applied automatically.")
                    : AutoText("上次超频期间 Pavise 没有正常退出，已完成恢复。确认稳定后可以解除暂停，解除后不会自动应用。", "Recovery completed after an abnormal exit. You can resume once stable. Nothing is applied automatically.");
                gpuOcBannerTitle.ForeColor = Theme.Warning;
                gpuOcBanner.Border = Theme.Warning;
                gpuOcBannerButton.Visible = !pending;
                gpuOcBannerButton.Enabled = !pending && !gpuOcBusy;
                gpuOcBanner.Visible = true;
            }
            else if (gpuOcProbed && caps == null)
            {
                gpuOcBannerTitle.Text = AutoText("无法超频", "Overclocking unavailable");
                gpuOcBannerText.Text = gpuOcUnavailable + AutoText("。目前支持 NVIDIA 和 AMD 独立显卡。", ". NVIDIA and AMD discrete GPUs are supported.");
                gpuOcBannerTitle.ForeColor = Theme.Dim;
                gpuOcBanner.Border = Theme.Stroke;
                gpuOcBannerButton.Visible = false;
                gpuOcBanner.Visible = true;
            }
            else gpuOcBanner.Visible = false;
            gpuOcBanner.Invalidate();

            gpuOcSyncing = true;
            try { gpuOcStartup.SetSilently(s.Startup); }
            finally { gpuOcSyncing = false; }
            var summaries = new string[GpuOverclock.SlotCount];
            for (int i = 0; i < summaries.Length; i++) summaries[i] = s.Slots[i] == null ? null : GpuOcSummary(s.Slots[i]);
            gpuOcSlots.SetSlots(summaries, s.ActiveSlot - 1);
            SyncGpuOcSlotHint();
            if (bannerWas != gpuOcBanner.Visible || buttonWas != gpuOcBannerButton.Visible || bannerText != gpuOcBannerText.Text) LayoutGpuOcPage();
        }

        private string GpuOcSummary(GpuOcProfile p)
        {
            var parts = new List<string>();
            if (p.Core.HasValue) parts.Add(GpuOcClock(p.Core.Value).Replace(" MHz", ""));
            if (p.Mem.HasValue) parts.Add(AutoText("显存 ", "Mem ") + GpuOcClock(p.Mem.Value).Replace(" MHz", ""));
            if (p.PowerPercent.HasValue) parts.Add(GpuOcPercent(p.PowerPercent.Value));
            if (p.TempLimit.HasValue) parts.Add(p.TempLimit.Value.ToString(CultureInfo.InvariantCulture) + "°C");
            if (p.Voltage.HasValue)
                parts.Add(AutoText("电压 ", "Voltage ") + (gpuOcCaps != null && gpuOcCaps.VoltageKind == GpuVoltageKind.Millivolt
                    ? GpuOcMillivolt(p.Voltage.Value) : "+" + GpuOcPercent(p.Voltage.Value)));
            if (p.VfCurve != null) parts.Add(AutoText("曲线", "Curve"));
            if (p.LockedCore.HasValue) parts.Add(AutoText("锁 ", "Lock ") + p.LockedCore.Value.ToString(CultureInfo.InvariantCulture));
            if (p.FanMode == GpuFanMode.Fixed) parts.Add(AutoText("风扇 ", "Fan ") + GpuOcPercent(p.FanFixed));
            else if (p.FanMode == GpuFanMode.Curve) parts.Add(AutoText("风扇曲线", "Fan curve"));
            return parts.Count == 0 ? AutoText("默认", "Default") : string.Join(" · ", parts.ToArray());
        }

        private void SetGpuOcSlotMode(ProfileSlotMode mode)
        {
            if (gpuOcSlots == null || gpuOcSlots.IsDisposed) return;
            gpuOcSlots.Mode = mode;
            gpuOcSave.Kind = mode == ProfileSlotMode.Save ? BtnKind.Primary : BtnKind.Normal;
            gpuOcClear.Kind = mode == ProfileSlotMode.Clear ? BtnKind.Danger : BtnKind.Normal;
            gpuOcSave.Invalidate();
            gpuOcClear.Invalidate();
            SyncGpuOcSlotHint();
            if (mode != ProfileSlotMode.Load && gpuOcSlots.CanFocus) gpuOcSlots.Focus();
        }

        private string gpuOcSlotNote;

        private void SyncGpuOcSlotHint()
        {
            ProfileSlotMode mode = gpuOcSlots.Mode;
            gpuOcSlotHint.ForeColor = mode == ProfileSlotMode.Load ? Theme.Dim : mode == ProfileSlotMode.Save ? Theme.Accent : Theme.Danger;
            gpuOcSlotHint.Text = mode == ProfileSlotMode.Save ? AutoText("选择要保存到的位置，再点一次保存取消", "Choose a slot to save to; click Save again to cancel")
                : mode == ProfileSlotMode.Clear ? AutoText("选择要清除的配置档，再点一次清除取消", "Choose a profile to clear; click Clear again to cancel")
                : !string.IsNullOrEmpty(gpuOcSlotNote) ? gpuOcSlotNote
                : AutoText("点编号读取配置档，读取后点应用生效", "Click a number to load a profile, then click Apply");
        }

        private void OnGpuOcSlot(int index)
        {
            if (gpuOcCaps == null || gpuOcBusy) return;
            int slot = index + 1;
            string number = slot.ToString(CultureInfo.InvariantCulture);
            ProfileSlotMode mode = gpuOcSlots.Mode;
            if (mode == ProfileSlotMode.Save)
            {
                bool ok = GpuOverclock.SaveSlot(slot, ExpectedGpuOc(ReadGpuOcControls()));
                gpuOcSlotNote = ok ? AutoText("已保存到配置档 ", "Saved to profile ") + number : AutoText("保存失败", "Could not save");
            }
            else if (mode == ProfileSlotMode.Clear)
            {
                bool ok = GpuOverclock.ClearSlot(slot);
                gpuOcSlotNote = ok ? AutoText("已清除配置档 ", "Cleared profile ") + number : AutoText("清除失败", "Could not clear");
            }
            else
            {
                GpuOcProfile stored = GpuOverclock.Slot(slot);
                if (stored == null) gpuOcSlotNote = AutoText("配置档 ", "Profile ") + number + AutoText(" 是空的，先点保存再选它", " is empty; click Save, then choose it");
                else if (stored.Bound && !stored.Matches(gpuOcCaps))
                    gpuOcSlotNote = AutoText("该配置档属于其他显卡，未读取", "This profile belongs to a different GPU and was not loaded.");
                else
                {
                    gpuOcDraft = stored.ClampTo(gpuOcCaps);
                    gpuOcDraftEdited = true;
                    gpuOcResult = null;
                    LoadGpuOcDraft();
                    gpuOcSlotNote = AutoText("已读取配置档 ", "Loaded profile ") + number + AutoText("，点应用生效", "; click Apply to use it");
                }
            }
            gpuOcSlots.Mode = ProfileSlotMode.Load;
            gpuOcSave.Kind = gpuOcClear.Kind = BtnKind.Normal;
            gpuOcSave.Invalidate();
            gpuOcClear.Invalidate();
            gpuOcSnapshot = ReadGpuOcSnapshotQuick(gpuOcSnapshot);
            RefreshGpuOcState();
        }

        private static GpuOcSnapshot ReadGpuOcSnapshotQuick(GpuOcSnapshot previous)
        {
            var s = new GpuOcSnapshot();
            if (previous != null) { s.Active = previous.Active; s.Status = previous.Status; s.Applied = previous.Applied; }
            s.Suspend = GpuOverclock.SuspendReason;
            s.Startup = GpuOverclock.ApplyAtStartup;
            s.Current = GpuOverclock.Current;
            s.ActiveSlot = GpuOverclock.ActiveSlot;
            for (int i = 0; i < s.Slots.Length; i++) s.Slots[i] = GpuOverclock.Slot(i + 1);
            return s;
        }

        private delegate bool GpuOcWork(out string reason);

        private void RunGpuOc(PillButton source, GpuOcWork work, Action<bool, string> done)
        {
            if (gpuOcBusy || gpuOcCaps == null) return;
            gpuOcBusy = true;
            gpuOcApply.Tag = source == gpuOcApply ? (object)true : null;
            gpuOcReset.Tag = source == gpuOcReset ? (object)true : null;
            SetGpuOcSlotMode(ProfileSlotMode.Load);
            SetGpuOcControlsEnabled(true);
            RefreshGpuOcState();
            ThreadPool.QueueUserWorkItem(delegate
            {
                bool ok;
                string reason;
                try { ok = work(out reason); }
                catch (Exception error) { ok = false; reason = error.GetType().Name; }
                if (ok) reason = "";
                GpuOcSnapshot snapshot = ReadGpuOcSnapshot();
                PostGpuOc(delegate
                {
                    gpuOcBusy = false;
                    gpuOcApply.Tag = gpuOcReset.Tag = null;
                    gpuOcSnapshot = snapshot;
                    done(ok, reason);
                    SetGpuOcControlsEnabled(true);
                    RefreshGpuOcState();
                });
            });
        }

        private void ApplyGpuOc()
        {
            if (gpuOcCaps == null) return;
            GpuOcProfile wanted = ReadGpuOcControls();
            RunGpuOc(gpuOcApply, delegate(out string reason)
            {
                bool ok = GpuOverclock.Apply(wanted, out reason);
                if (ok) MarkGpuOcSlot(true);
                return ok;
            }, delegate(bool ok, string reason)
            {
                gpuOcResultFailed = !ok;
                gpuOcResult = ok ? AutoText("已应用", "Applied") : AutoText("应用失败：", "Apply failed: ") + reason;
                if (ok)
                {
                    gpuOcDraftEdited = false;
                    gpuOcDraft = gpuOcSnapshot.Current.ClampTo(gpuOcCaps);
                    LoadGpuOcDraft();
                }
            });
        }

        private void ResetGpuOc()
        {
            if (gpuOcCaps == null) return;
            RunGpuOc(gpuOcReset, delegate(out string reason)
            {
                bool ok = GpuOverclock.Reset(out reason);
                if (ok) MarkGpuOcSlot(false);
                return ok;
            }, delegate(bool ok, string reason)
            {
                gpuOcResultFailed = !ok;
                gpuOcResult = ok ? AutoText("已完成恢复", "Recovery completed") : AutoText("恢复失败：", "Reset failed: ") + reason;
                if (!ok) return;
                gpuOcDraftEdited = false;
                gpuOcDraft = new GpuOcProfile().ClampTo(gpuOcCaps);
                LoadGpuOcDraft();
            });
        }

        private static void MarkGpuOcSlot(bool applied)
        {
            string current = applied ? GpuOverclock.Current.Encode() : null;
            int match = 0;
            for (int i = 1; applied && i <= GpuOverclock.SlotCount && match == 0; i++)
            {
                GpuOcProfile stored = GpuOverclock.Slot(i);
                if (stored != null && stored.Encode() == current) match = i;
            }
            Settings.SaveStr(GpuOverclock.SlotKey, match > 0 ? match.ToString(CultureInfo.InvariantCulture) : "");
        }

        private void ClearGpuOcSuspend()
        {
            gpuOcBannerButton.Enabled = false;
            ThreadPool.QueueUserWorkItem(delegate
            {
                try { GpuOverclock.ClearSuspend(); }
                catch { }
                GpuOcSnapshot snapshot = ReadGpuOcSnapshot();
                PostGpuOc(delegate
                {
                    gpuOcSnapshot = snapshot;
                    gpuOcResult = null;
                    RefreshGpuOcState();
                });
            });
        }

        private bool CancelGpuOcInteraction()
        {
            if (gpuOcRows == null || curPage != pageGraphics) return false;
            var rows = new List<GpuOcRow>(gpuOcRows) { gpuOcVfShift, gpuOcUvVolt, gpuOcUvFreq, gpuOcUvLower };
            foreach (GpuOcRow row in rows)
                if (row.Slider.Editing) { row.Slider.EndEdit(false); return true; }
            if (gpuOcFanFixed.Slider.Editing) { gpuOcFanFixed.Slider.EndEdit(false); return true; }
            if (gpuOcSlots.Mode != ProfileSlotMode.Load) { SetGpuOcSlotMode(ProfileSlotMode.Load); return true; }
            return false;
        }

        private void QueueGpuOcTelemetry()
        {
            if (!gpuOcPageActive || gpuOcCaps == null || IsDisposed || !IsHandleCreated) return;
            if (Interlocked.CompareExchange(ref gpuOcTelemetryPending, 1, 0) != 0) return;
            try
            {
                ThreadPool.QueueUserWorkItem(delegate
                {
                    try
                    {
                        var t = new GpuTelemetry();
                        bool ok = GpuOverclock.ReadTelemetry(t);
                        bool active = GpuOverclock.Active;
                        string status = GpuOverclock.Status, suspend = GpuOverclock.SuspendReason;
                        PostGpuOc(delegate
                        {
                            if (!gpuOcPageActive) return;
                            PresentGpuOcTelemetry(ok ? t : new GpuTelemetry());
                            if (active != gpuOcSnapshot.Active || status != gpuOcSnapshot.Status || suspend != gpuOcSnapshot.Suspend) RefreshGpuOcSnapshotAsync();
                        });
                    }
                    finally { Interlocked.Exchange(ref gpuOcTelemetryPending, 0); }
                });
            }
            catch { Interlocked.Exchange(ref gpuOcTelemetryPending, 0); }
        }

        private static string GpuOcMillivolt(int value)
        {
            return value.ToString(CultureInfo.InvariantCulture) + " mV";
        }

        private bool GpuOcCurveInUse
        {
            get { return gpuOcCaps != null && gpuOcCaps.CurveSupported && gpuOcVfUse != null && gpuOcVfUse.Checked; }
        }

        private int[] GpuOcUniform(int offset)
        {
            var result = new int[gpuOcCaps == null ? 0 : gpuOcCaps.Curve.Length];
            for (int i = 0; i < result.Length; i++) result[i] = offset;
            return result;
        }

        private void ConfigureGpuOcVfCurve(GpuOcCaps caps)
        {
            bool show = caps.CurveSupported && caps.Curve.Length >= 2;
            if (!show) return;
            gpuOcVf.SetCurve(caps.Curve, caps.CurveOffsetMin, caps.CurveOffsetMax);
            Func<int, string> signed = delegate(int v) { return (v > 0 ? "+" : "") + v.ToString(CultureInfo.InvariantCulture) + " MHz"; };
            ConfigureGpuOcRow(gpuOcVfShift, true, signed, caps.CurveOffsetMin, caps.CurveOffsetMax, 0, false);
            gpuOcVfShift.Hint.Text = gpuOcVfShift.Range = AutoText("所有点一起加减", "Moves every point together");
            int vLow = caps.Curve[0].VoltageMv, vHigh = caps.Curve[caps.Curve.Length - 1].VoltageMv;
            int fLow = int.MaxValue, fHigh = 0;
            foreach (GpuVfPoint point in caps.Curve) { fLow = Math.Min(fLow, point.FreqMHz); fHigh = Math.Max(fHigh, point.FreqMHz); }
            int start = SnapGpuOcVoltage(Math.Max(vLow, Math.Min(vHigh, 875)), int.MaxValue);
            ConfigureGpuOcRow(gpuOcUvVolt, true, GpuOcMillivolt, vLow, vHigh, start, false);
            ConfigureGpuOcRow(gpuOcUvFreq, true, delegate(int v) { return v.ToString(CultureInfo.InvariantCulture) + " MHz"; },
                VfCurveEditor.Snap(fLow), VfCurveEditor.Snap(Math.Min(fHigh + caps.CurveOffsetMax, 4000)), VfCurveEditor.Snap(GpuOcStockAt(start)), false);
            ConfigureGpuOcRow(gpuOcUvLower, true, signed, caps.CurveOffsetMin, caps.CurveOffsetMax, 0, false);
            foreach (GpuOcRow row in new[] { gpuOcUvVolt, gpuOcUvFreq, gpuOcUvLower }) row.Hint.Text = "";
            gpuOcSyncing = true;
            try
            {
                gpuOcUvVolt.Slider.SetSilently(start);
                gpuOcUvVoltPrevious = start;
                gpuOcUvFreq.Slider.SetSilently(VfCurveEditor.Snap(GpuOcStockAt(start)));
                gpuOcUvLower.Slider.SetSilently(0);
            }
            finally { gpuOcSyncing = false; }
        }

        private int GpuOcStockAt(int voltage)
        {
            int freq = 0;
            foreach (GpuVfPoint point in gpuOcCaps.Curve) if (point.VoltageMv <= voltage) freq = point.FreqMHz;
            return freq;
        }

        private int SnapGpuOcVoltage(int value, int previous)
        {
            GpuVfPoint[] curve = gpuOcCaps.Curve;
            if (curve.Length == 0) return value;
            if (value > previous)
            {
                foreach (GpuVfPoint point in curve) if (point.VoltageMv >= value) return point.VoltageMv;
                return curve[curve.Length - 1].VoltageMv;
            }
            if (value < previous)
            {
                for (int i = curve.Length - 1; i >= 0; i--) if (curve[i].VoltageMv <= value) return curve[i].VoltageMv;
                return curve[0].VoltageMv;
            }
            int best = curve[0].VoltageMv;
            foreach (GpuVfPoint point in curve) if (Math.Abs(point.VoltageMv - value) < Math.Abs(best - value)) best = point.VoltageMv;
            return best;
        }

        private void SyncGpuOcVfShift()
        {
            int[] offsets = gpuOcVf.Offsets;
            var counts = new Dictionary<int, int>();
            int mode = 0, best = 0;
            foreach (int o in offsets)
            {
                int n;
                counts.TryGetValue(o, out n);
                counts[o] = ++n;
                if (n > best) { best = n; mode = o; }
            }
            gpuOcVfShiftValue = mode;
            bool was = gpuOcSyncing;
            gpuOcSyncing = true;
            try { gpuOcVfShift.Slider.SetSilently(mode); }
            finally { gpuOcSyncing = was; }
        }

        private void UseGpuOcVfCurve(bool use)
        {
            if (gpuOcCaps == null || !gpuOcCaps.CurveSupported) return;
            gpuOcSyncing = true;
            try
            {
                gpuOcVfUse.SetSilently(use);
                gpuOcVf.SetOffsets(GpuOcUniform(VfCurveEditor.Snap(gpuOcRows[GpuOcRowCore].Slider.Value)));
                if (!use) gpuOcRows[GpuOcRowCore].Slider.SetSilently(gpuOcCaps.CoreDefault);
                SyncGpuOcVfShift();
            }
            finally { gpuOcSyncing = false; }
            if (!use) gpuOcVf.SetOffsets(GpuOcUniform(gpuOcCaps.CoreDefault));
            EditGpuOcDraft();
            SetGpuOcControlsEnabled(true);
        }

        private void BuildGpuOcUndervolt()
        {
            GpuOcCaps caps = gpuOcCaps;
            if (caps == null || !caps.CurveSupported) return;
            List<GpuVfOffset> curve = GpuOcProfile.Undervolt(caps.Curve, gpuOcUvVolt.Slider.Value, gpuOcUvFreq.Slider.Value, gpuOcUvLower.Slider.Value);
            gpuOcSyncing = true;
            try
            {
                gpuOcVfUse.SetSilently(true);
                gpuOcVf.SetOffsets(GpuOcProfile.ExpandCurve(curve, caps.Curve));
                SyncGpuOcVfShift();
            }
            finally { gpuOcSyncing = false; }
            EditGpuOcDraft();
            SetGpuOcControlsEnabled(true);
        }

        private void RefreshGpuOcSnapshotAsync()
        {
            ThreadPool.QueueUserWorkItem(delegate
            {
                GpuOcSnapshot snapshot = ReadGpuOcSnapshot();
                PostGpuOc(delegate { OnGpuOcServiceChanged(snapshot); });
            });
        }

        private static string GpuOcKnown(int value, string unit)
        {
            return value < 0 ? "--" : value.ToString(CultureInfo.InvariantCulture) + unit;
        }

        private void PresentGpuOcTelemetry(GpuTelemetry t)
        {
            if (gpuOcReadouts == null || gpuOcReadouts.IsDisposed) return;
            gpuOcReadouts.SetValue(0, GpuOcKnown(t.CoreMHz, " MHz"));
            gpuOcReadouts.SetValue(1, GpuOcKnown(t.MemMHz, " MHz"));
            gpuOcReadouts.SetValue(2, GpuOcKnown(t.TempC, " °C"));
            gpuOcReadouts.SetValue(3, t.PowerW < 0 ? "--" : t.PowerW.ToString("0", CultureInfo.InvariantCulture) + " W");
            gpuOcReadouts.SetValue(4, GpuOcKnown(t.LoadPercent, "%"));
            gpuOcReadouts.SetValue(5, t.FanPercent >= 0 ? GpuOcKnown(t.FanPercent, "%") : GpuOcKnown(t.FanRpm, " RPM"));
            string vram = "--";
            if (t.VramUsedMb >= 0 && t.VramTotalMb > 0)
                vram = (t.VramUsedMb / 1024.0).ToString("0.0", CultureInfo.InvariantCulture) + " / " + (t.VramTotalMb / 1024.0).ToString("0.#", CultureInfo.InvariantCulture) + " GB";
            else if (t.VramUsedMb >= 0) vram = (t.VramUsedMb / 1024.0).ToString("0.0", CultureInfo.InvariantCulture) + " GB";
            gpuOcReadouts.SetValue(6, vram);
            gpuOcReadouts.SetValue(7, GpuOcKnown(t.VoltageMv, " mV"));
            gpuOcVf.SetLive(t.VoltageMv, t.CoreMHz);
            UpdateGpuOcFan(t);
            gpuOcGap = false;
            gpuOcCurve.CurrentTemp = t.TempC;
        }

#if PAVISE_GPU_OC_CHECKS
        internal void PresentGpuOcTelemetryForTest(GpuTelemetry t) { PresentGpuOcTelemetry(t); }
        internal void ProbeGpuOcForTest() { ProbeGpuOc(); }
        internal bool GpuOcReadyForTest { get { return gpuOcProbed && !gpuOcBusy; } }
#endif
    }
}
