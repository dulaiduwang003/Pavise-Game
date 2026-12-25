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
            internal PillButton Undo;
            internal string Reason = "";
            internal string Range = "";
        }

        private sealed class GpuOcSnapshot
        {
            internal bool Active, Startup;
            internal string Status = "", Suspend = "", PriorityNotice = "";
            internal GpuOcProfile Current = new GpuOcProfile();
            internal GpuOcProfile Applied = new GpuOcProfile();
            internal GpuOcProfile[] Slots = new GpuOcProfile[GpuOverclock.SlotCount];
            internal readonly bool[] Occupied = new bool[GpuOverclock.SlotCount];
            internal int ActiveSlot;

            internal void ReadSlots()
            {
                ActiveSlot = GpuOverclock.AppliedSlot;
                for (int i = 0; i < Slots.Length; i++)
                    Slots[i] = GpuOverclock.ReadSlot(i + 1, out Occupied[i]);
            }
        }

        private const int GpuOcRowCore = 0, GpuOcRowMem = 1, GpuOcRowVolt = 2, GpuOcRowPower = 3, GpuOcRowTemp = 4, GpuOcRowLock = 5;
        private const int GpuOcHistorySeconds = 60;
        private const string GpuOcRiskKey = "GpuOcRiskAcknowledgedV1";
        private bool gpuOcRiskAcknowledged;

        // 父页面隐藏时子控件的 Visible 都是 false，后台刷新也要按实际提示状态预留空间。
        private enum GpuOcBannerMode { Hidden, Notice, Resume }
        private GpuOcBannerMode gpuOcBannerMode;
        private RoundPanel gpuOcBar, gpuOcBanner, gpuOcMonitorCard, gpuOcFanCard, gpuOcProfileCard;
        private Label gpuOcName, gpuOcStatus, gpuOcMessage, gpuOcBannerTitle, gpuOcBannerText;
        private Label gpuOcFanTitle, gpuOcFanNote, gpuOcCurveHint, gpuOcProfileTitle, gpuOcSlotHint;
        private Label gpuOcStartupTitle, gpuOcStartupDesc, gpuOcSafety;
        private PillButton gpuOcApply, gpuOcReset, gpuOcBannerButton, gpuOcCurveAdd, gpuOcCurveRemove, gpuOcSave, gpuOcClear;
        private DBPanel gpuOcScroll, gpuOcContent;
        private ReadoutStrip gpuOcReadouts;
        private TechTabs gpuOcTabs;
        private DBPanel[] gpuOcClockPanels;
        private Label gpuOcNoCurve;
        private Label gpuOcDefaultPower, gpuOcEnforcedPower;
        private GpuOcRow[] gpuOcRows;
        private GpuOcRow gpuOcFanFixed;
        private Toggle gpuOcLockToggle, gpuOcStartup;
        private TierPicker gpuOcFanMode;
        private HistoryGraph gpuOcFanHistory;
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
        private string gpuOcVfHelp;
        private Toggle gpuOcVfUse;
        private VfCurveEditor gpuOcVf;
        private GpuOcRow gpuOcVfShift, gpuOcUvVolt, gpuOcUvFreq, gpuOcUvLower;
        private PillButton gpuOcVfReset, gpuOcUvApply;
        private int gpuOcVfShiftValue, gpuOcUvVoltPrevious;

        private GpuOcCaps gpuOcCaps, gpuOcCalibratedCaps;
        private string gpuOcUnavailable;
        private bool gpuOcProbed, gpuOcProbing, gpuOcPageActive, gpuOcBusy, gpuOcDraftEdited, gpuOcSyncing, gpuOcGap;
        private bool gpuOcKeepLivePower;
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

            gpuOcWorkspace = MakeConsolePanel(pageGraphics, 0, 0, 720, 525, false);
            gpuOcWorkspace.Name = "GpuOcWorkspace";
            gpuOcBar = MakeConsolePanel(pageGraphics, 0, 0, 720, 65, false);
            gpuOcBar.Name = "GpuOcToolbar";
            gpuOcMessage = CardLabel(gpuOcBar, "", 0, 0, 300, 36, 8.5f, false, Theme.Warning);
            gpuOcMessage.Name = "GpuOcMessage";
            gpuOcMessage.TextAlign = ContentAlignment.MiddleRight;
            gpuOcReset = new PillButton(AutoText("恢复默认", "Reset"), BtnKind.Normal) { Name = "GpuOcReset", Bg = Theme.Card, TabIndex = 1 };
            gpuOcReset.AccessibleDescription = AutoText("把显卡恢复为驱动默认设置", "Restore the GPU's driver defaults");
            gpuOcReset.Click += delegate
            {
                if (PaviseDialog.Confirm(this, gpuOcReset.Text, gpuOcReset.AccessibleDescription + Environment.NewLine +
                    AutoText("未应用的修改会被清除，已保存的配置档将保留。", "Pending edits will be cleared. Saved profiles are kept."), DlgKind.Warn)) ResetGpuOc();
            };
            gpuOcApply = new PillButton(AutoText("应用更改", "Apply"), BtnKind.Primary) { Name = "GpuOcApply", Bg = Theme.Card, TabIndex = 2 };
            gpuOcApply.AccessibleDescription = AutoText("把当前修改写入显卡", "Write the current changes to the GPU");
            gpuOcApply.Click += delegate { ApplyGpuOc(); };
            gpuOcWorkspace.Controls.Add(gpuOcReset);
            gpuOcBar.Controls.Add(gpuOcApply);

            gpuOcScroll = new DBPanel { Name = "GpuOcScroll", BackColor = Theme.Card, AutoScroll = true };
            Native.Dark(gpuOcScroll);
            gpuOcWorkspace.Controls.Add(gpuOcScroll);
            gpuOcContent = new DBPanel { Name = "GpuOcContent", BackColor = Theme.Card };
            gpuOcScroll.Controls.Add(gpuOcContent);

            gpuOcTabs = new TechTabs { Name = "GpuOcTabs", BackColor = Theme.Card, DrawItem = PaintGpuTab, AccessibleName = AutoText("显卡设置", "GPU settings") };
            gpuOcTabs.SetTabs(new[] {
                AutoText("频率与功耗", "Clocks"), AutoText("风扇控制", "Fan"),
                AutoText("电压曲线", "V/F curve")
            }, null);
            gpuOcWorkspace.Controls.Add(gpuOcTabs);
            gpuOcNoCurve = CardLabel(gpuOcContent, AutoText("此显卡不支持电压频率曲线。", "Voltage-frequency curves are unavailable on this GPU."), 0, 0, 400, 32, 9f, false, Theme.Dim);
            gpuOcTabs.IndexChanged += delegate
            {
                gpuOcScroll.AutoScrollPosition = Point.Empty;
                gpuOcProfileCard.Visible = false;
                LayoutGpuOcPage();
                if (gpuOcTabs.Index == 2 && GpuOcCurveInUse) CalibrateGpuOcCurve(null);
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
            gpuOcClockPanels = new DBPanel[gpuOcRows.Length];
            int[] symbols = {4,5,3,0,2,6};
            for (int i = 0; i < gpuOcRows.Length; i++)
            {
                int id = i;
                var panel = new DBPanel { BackColor = Theme.Card, Name = "GpuOcClockRow" + i };
                gpuOcClockPanels[i] = panel;
                gpuOcContent.Controls.Add(panel);
                panel.Paint += delegate(object sender, PaintEventArgs args)
                {
                    using (var line = new Pen(Theme.Stroke)) args.Graphics.DrawLine(line, 4,0,panel.Width-4,0);
                    GpuOcRow row = gpuOcRows[id];
                    GpuGlyph.Draw(args.Graphics, symbols[id], new Rectangle(Theme.S(10), panel.Height/2-Theme.S(19), Theme.S(17),Theme.S(17)),
                        row != null && row.Slider.Modified ? Theme.Accent : Theme.Dim);
                };
            }
            gpuOcRows[GpuOcRowCore] = MakeGpuOcRow(gpuOcClockPanels[GpuOcRowCore], "GpuOcCore", AutoText("核心频率", "Core clock"), 1, 25);
            gpuOcRows[GpuOcRowMem] = MakeGpuOcRow(gpuOcClockPanels[GpuOcRowMem], "GpuOcMem", AutoText("显存频率", "Memory clock"), 1, 25);
            gpuOcRows[GpuOcRowVolt] = MakeGpuOcRow(gpuOcClockPanels[GpuOcRowVolt], "GpuOcVoltage", AutoText("核心电压", "Core voltage"), 1, 5);
            gpuOcRows[GpuOcRowPower] = MakeGpuOcRow(gpuOcClockPanels[GpuOcRowPower], "GpuOcPower", AutoText("功耗上限", "Power limit"), 1, 5);
            gpuOcDefaultPower = CardLabel(gpuOcClockPanels[GpuOcRowPower], "", 0, 0, 144, 26, 9f, false, Theme.Dim);
            gpuOcEnforcedPower = CardLabel(gpuOcClockPanels[GpuOcRowPower], "", 0, 0, 144, 26, 10f, true, Theme.Fg);
            gpuOcDefaultPower.Name = "GpuOcDefaultPower";
            gpuOcEnforcedPower.Name = "GpuOcEnforcedPower";
            gpuOcDefaultPower.TextAlign = gpuOcEnforcedPower.TextAlign = ContentAlignment.MiddleCenter;
            gpuOcRows[GpuOcRowTemp] = MakeGpuOcRow(gpuOcClockPanels[GpuOcRowTemp], "GpuOcTemp", AutoText("温度上限", "Temperature limit"), 1, 5);
            gpuOcRows[GpuOcRowLock] = MakeGpuOcRow(gpuOcClockPanels[GpuOcRowLock], "GpuOcLock", AutoText("锁定核心频率", "Lock core clock"), 1, 25);
            gpuOcAutoClock = CardLabel(gpuOcClockPanels[GpuOcRowLock], AutoText("自动", "Auto"), 0,0,92,24,9f,false,Theme.Dim);
            gpuOcAutoClock.TextAlign = ContentAlignment.MiddleRight;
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
                int rowIndex = i;
                GpuOcRow row = gpuOcRows[i];
                row.Title.Font = Theme.UI(10f, true);
                row.Hint.Font = Theme.UI(8.6f, false);
                row.Slider.WithSteps = row.Slider.ShowScale = true;
                if (i != GpuOcRowLock)
                {
                    row.Undo = new GpuUndoButton { Name = "GpuOcUndoRow" + i, Bg = Theme.Card, AccessibleName = AutoText("撤销修改", "Undo") + " " + row.Title.Text };
                    row.Undo.Click += delegate { UndoGpuOcRow(rowIndex); };
                    gpuOcClockPanels[i].Controls.Add(row.Undo);
                }
                gpuOcRows[i].Slider.TabIndex = i;
                gpuOcRows[i].Slider.ValueChanged += delegate(object sender, EventArgs args)
                {
                    if (gpuOcSyncing) return;
                    if (sender == gpuOcRows[GpuOcRowPower].Slider) gpuOcKeepLivePower = false;
                    EditGpuOcDraft();
                };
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
            gpuOcFanFixed.Slider.WithSteps = true;
            gpuOcFanFixed.Slider.ValueBoxWidth = 147;
            gpuOcNodeTemp = MakeNodeInput(true);
            gpuOcNodeSpeed = MakeNodeInput(false);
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
                if (gpuOcVfUse.Checked) CalibrateGpuOcCurve(null);
            };
            gpuOcVfCard.Controls.Add(gpuOcVfUse);
            gpuOcVfDesc = CardLabel(gpuOcVfCard, AutoText("开启后由曲线代替核心频率偏移。点选后上下拖动改频率，Shift 点选连选一段，在空白处拖框可多选，方向键上下每次 15 MHz。",
                "When on, the curve replaces the core clock offset. Select a point and drag it up or down, Shift-click to select a range, drag a box over empty space to select several; Up and Down change 15 MHz at a time."),
                18, 40, 400, 34, 8.5f, false, Theme.Dim);
            gpuOcVfDesc.AutoEllipsis = false;
            gpuOcVfHelp = gpuOcVfDesc.Text;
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
            gpuOcUvApply.Click += delegate { CalibrateGpuOcCurve(BuildGpuOcUndervolt); };
            gpuOcVfCard.Controls.Add(gpuOcUvApply);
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

        private GpuFanMode CurrentGpuOcFanMode()
        {
            return gpuOcFanMode == null ? GpuFanMode.Auto : (GpuFanMode)Math.Max(0, Math.Min(2, gpuOcFanMode.Index));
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

        private void UpdateGpuOcFan(GpuTelemetry t, int missing)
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
            if (missing >= GpuOcHistorySeconds - 1) gpuOcFanHistory.Clear();
            else if (gpuOcFanHistory.Count > 0)
                for (int i = 0; i < missing; i++) gpuOcFanHistory.Push(double.NaN);
            gpuOcFanHistory.Push(speed);
            gpuOcMiniRotor.SetReading(t.FanRpm, t.FanPercent);
            gpuOcFanNow.Text = speed < 0 ? "—" : (rpm ? GpuOcKnown(t.FanRpm, " RPM") + (t.FanPercent >= 0 ? "  /  " : "") : "")
                + (t.FanPercent >= 0 ? GpuOcKnown(t.FanPercent, "%") : "");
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

        // 只在用户进入页面时提示。构建界面和离屏截图都不应消耗首次确认。
        private bool ConfirmGpuOcRisk()
        {
            if (shotMode || gpuOcRiskAcknowledged) return true;
            if (Settings.Load(GpuOcRiskKey, false))
            {
                gpuOcRiskAcknowledged = true;
                return true;
            }
            if (!Visible || !IsHandleCreated || !IsWindowEnabled(Handle) || WindowState == FormWindowState.Minimized) return false;

            string title = AutoText("显卡超频风险提示", "GPU overclocking risks");
            string body = AutoText("频率、电压、功耗或风扇设置不当可能导致显卡过热、花屏、系统崩溃或数据丢失，严重时可能损坏硬件。",
                "Incorrect clock, voltage, power or fan settings can cause overheating, visual artifacts, crashes or data loss. In severe cases, hardware may be damaged.")
                + "\r\n\r\n" + AutoText("请先保存工作。每次只小幅调整一项，确认稳定后再继续。如出现异常，请停止调节并选择「恢复默认」。",
                "Save your work first. Change one setting at a time in small steps and check stability. If problems occur, stop and select Reset.")
                + "\r\n\r\n" + AutoText("进入此页面不会更改显卡设置。", "Opening this page does not change GPU settings.");
            if (!PaviseDialog.Confirm(this, title, body, DlgKind.Warn, AutoText("我已了解", "I understand"), Lang.T("dlg.cancel")))
                return false;

            gpuOcRiskAcknowledged = true;
            bool saved;
            if (!Settings.SaveDurable(GpuOcRiskKey, true) || !Settings.TryLoadBool(GpuOcRiskKey, false, out saved) || !saved)
                Logger.Info(Logger.Text("显卡超频风险提示已确认，但确认状态未能保存", "Could not save the GPU overclocking risk acknowledgement"));
            return true;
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
                if (gpuOcProfileCard != null) gpuOcProfileCard.Visible = false;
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
                s.PriorityNotice = GpuOverclock.PriorityAlert;
                s.Current = GpuOverclock.Current;
                s.ReadSlots();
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
                        if (gpuOcTabs.Index == 2 && GpuOcCurveInUse) CalibrateGpuOcCurve(null);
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
            row.Range = supported ? GpuOcRange(format, min, max, showDefault && fallback >= min && fallback <= max ? (int?)fallback : null) : row.Reason;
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
            string name = string.IsNullOrEmpty(caps.Name) ? AutoText("显卡", "GPU") : caps.Name;
            string vendor = caps.Vendor == GpuOcVendor.Nvidia ? "NVIDIA GeForce" : "AMD Radeon";
            gpuOcDevice.Text = vendor;
            gpuOcName.Text = name.StartsWith(vendor + " ", StringComparison.OrdinalIgnoreCase) ? name.Substring(vendor.Length).TrimStart() : name;
            gpuOcName.AccessibleName = name;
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
            if (caps.PowerLimitReadOnly)
            {
                var power = gpuOcRows[GpuOcRowPower];
                power.Reason = AutoText("由驱动管理，无法调节", "Driver controlled (read only)");
                power.Hint.Text = power.Slider.AccessibleDescription = power.Reason;
                gpuOcDefaultPower.Text = AutoText("默认 ", "Default ") + FormatPowerWatts(caps.PowerDefaultRaw / 1000.0);
                PresentEnforcedPower(-1);
            }
            ConfigureGpuOcRow(gpuOcRows[GpuOcRowTemp], caps.TempSupported, GpuOcCelsius, caps.TempMin, caps.TempMax, caps.TempDefault, true);
            ConfigureGpuOcRow(gpuOcRows[GpuOcRowLock], caps.LockSupported, delegate(int v) { return v.ToString(CultureInfo.InvariantCulture) + " MHz"; },
                caps.LockMin, caps.LockMax, caps.LockMax, false);
            int fanMax = caps.FanMax <= 0 ? 100 : caps.FanMax;
            ConfigureGpuOcRow(gpuOcFanFixed, caps.FanSupported, GpuOcPercent, caps.FanMin, fanMax, Math.Max(caps.FanMin, Math.Min(fanMax, 50)), false);
            gpuOcCurve.SetLimits(caps.FanMin, fanMax);
            ConfigureGpuOcVfCurve(caps);
            gpuOcFanNote.Text = caps.FanSupported ? AutoText("由显卡驱动按温度自动调节转速。", "The graphics driver adjusts fan speed by temperature.")
                : AutoText("此显卡不支持调节风扇。", "Fan control is not supported on this GPU.");
            if (gpuOcDraft == null) gpuOcDraft = CurrentGpuOcDraft(gpuOcSnapshot);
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
            gpuOcNew.Enabled = gpuOcPick.Enabled = on;
            gpuOcUndo.Enabled = on && GpuOcDirty;
            gpuOcStartup.Enabled = caps != null;
            SyncGpuOcCurveButtons();
        }

        private void SyncGpuOcCurveButtons()
        {
            if (gpuOcCurve == null) return;
            bool on = gpuOcCurve.Enabled;
            gpuOcCurveAdd.Enabled = on && gpuOcCurve.PointCount < GpuOcProfile.FanCurveMaxPoints;
            gpuOcCurveRemove.Enabled = on && gpuOcCurve.PointCount > 2 && gpuOcCurve.SelectedIndex >= 0;
            SyncNodeInputs();
        }

        private string GpuOcPowerProfileError()
        {
            return gpuOcCaps.PowerLimitReadOnly
                ? AutoText("当前驱动只支持查看功耗上限，未载入配置", "The power limit is read-only with this driver. Profile not loaded.")
                : AutoText("功耗上限超出当前范围，未载入配置", "Power limit outside current range. Profile not loaded.");
        }

        private GpuOcProfile CurrentGpuOcDraft(GpuOcSnapshot snapshot)
        {
            gpuOcKeepLivePower = snapshot.Active;
            if (gpuOcCaps.AcceptsPower(snapshot.Current.PowerPercent)) return snapshot.Current.ClampTo(gpuOcCaps);
            gpuOcResultFailed = true;
            gpuOcResult = GpuOcPowerProfileError();
            return new GpuOcProfile().ClampTo(gpuOcCaps);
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
                    gpuOcVf.SetOffsets(p.VfCurve != null ? GpuOcProfile.ExpandCurve(GpuOcProfile.Rebase(p.VfCurve, caps), caps.Curve) : GpuOcUniform(p.Core ?? 0));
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

        // An untouched slider can show a clamped fallback (e.g. a 95% power cap).
        // Keep an explicitly saved default when another row changes. Moving back
        // to a genuine default still releases that setting as before.
        private int? ReadGpuOcSlider(int row, int? previous, int fallback)
        {
            ValueSlider slider = gpuOcRows[row].Slider;
            if (slider.Value != slider.Default || previous == slider.Value) return slider.Value;
            if (previous.HasValue && slider.Default != fallback) return slider.Value;
            return null;
        }

        private GpuOcProfile ReadGpuOcControls()
        {
            GpuOcCaps caps = gpuOcCaps;
            var p = new GpuOcProfile();
            if (caps == null) return p;
            GpuOcProfile previous = gpuOcDraft ?? new GpuOcProfile();
            if (caps.CoreSupported) p.Core = ReadGpuOcSlider(GpuOcRowCore, previous.Core, caps.CoreDefault);
            if (caps.MemSupported) p.Mem = ReadGpuOcSlider(GpuOcRowMem, previous.Mem, caps.MemDefault);
            if (caps.VoltageSupported) p.Voltage = ReadGpuOcSlider(GpuOcRowVolt, previous.Voltage, caps.VoltageDefault);
            if (caps.PowerSupported) p.PowerPercent = ReadGpuOcSlider(GpuOcRowPower, previous.PowerPercent, 100);
            if (caps.TempSupported) p.TempLimit = ReadGpuOcSlider(GpuOcRowTemp, previous.TempLimit, caps.TempDefault);
            if (GpuOcCurveInUse)
            {
                p.Core = null;
                p.VfCurve = GpuOcProfile.FromOffsets(caps.Curve, gpuOcVf.Offsets, previous.VfCurve);
            }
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
                gpuOcSelectedSlot = snapshot.ActiveSlot;
                gpuOcDraft = CurrentGpuOcDraft(snapshot);
                LoadGpuOcDraft();
            }
            else if (gpuOcDraftEdited && gpuOcKeepLivePower && !gpuOcBusy && gpuOcDraft != null)
            {
                gpuOcDraft.PowerPercent = snapshot.Active ? snapshot.Applied.PowerPercent : null;
                gpuOcRows[GpuOcRowPower].Slider.SetSilently(gpuOcDraft.PowerPercent ?? 100);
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
                gpuOcStatus.Text = s.Status;
                gpuOcStatus.AccessibleDescription = kind;
            }
            gpuOcStatus.ForeColor = suspended || s.PriorityNotice.Length > 0 || s.Active && !s.Applied.SameAs(s.Current) ? Theme.Warning : s.Active ? Theme.Green : Theme.Dim;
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

            GpuOcBannerMode bannerMode = GpuOcBannerMode.Notice;
            string bannerText = gpuOcBannerText.Text;
            string curveHelp = gpuOcVfHelp;
            if (caps != null && caps.CurveSupported && caps.CurveBaseUncertain)
            {
                string note = GpuOcCurveCalibrationDeferred
                    ? AutoText("为保留当前核心偏移或锁频，暂不校准。灰线为估算的出厂频率。", "Calibration is paused to keep the current core offset or clock lock. The gray line shows estimated stock clocks.")
                    : AutoText("灰线为估算的出厂频率。", "The gray line shows estimated stock clocks.");
                curveHelp = note + Environment.NewLine + curveHelp;
            }
            bool curveHelpChanged = gpuOcVfDesc.Text != curveHelp;
            if (curveHelpChanged) gpuOcVfDesc.Text = gpuOcVf.AccessibleDescription = curveHelp;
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
                if (!pending) bannerMode = GpuOcBannerMode.Resume;
            }
            else if (gpuOcProbed && caps == null)
            {
                gpuOcBannerTitle.Text = AutoText("无法超频", "Overclocking unavailable");
                gpuOcBannerText.Text = gpuOcUnavailable + AutoText("。目前支持 NVIDIA 和 AMD 独立显卡。", ". NVIDIA and AMD discrete GPUs are supported.");
                gpuOcBannerTitle.ForeColor = Theme.Dim;
                gpuOcBanner.Border = Theme.Stroke;
            }
            else if (s.Active && s.PriorityNotice.Length > 0)
            {
                gpuOcBannerTitle.Text = AutoText("超频设置冲突 · Pavise 优先", "Tuning conflict · Pavise priority");
                gpuOcBannerText.Text = s.PriorityNotice;
                gpuOcBannerTitle.ForeColor = Theme.Warning;
                gpuOcBanner.Border = Theme.Warning;
            }
            else if (!gpuOcBusy && gpuOcResultFailed && !string.IsNullOrEmpty(gpuOcResult))
            {
                gpuOcBannerTitle.Text = AutoText("未完成更改", "Changes incomplete");
                gpuOcBannerText.Text = gpuOcResult;
                gpuOcBannerTitle.ForeColor = Theme.Danger;
                gpuOcBanner.Border = Theme.Danger;
            }
            else bannerMode = GpuOcBannerMode.Hidden;
            bool modeChanged = gpuOcBannerMode != bannerMode;
            bool bannerChanged = modeChanged || bannerText != gpuOcBannerText.Text;
            gpuOcBannerMode = bannerMode;
            gpuOcBannerButton.Visible = bannerMode == GpuOcBannerMode.Resume;
            gpuOcBannerButton.Enabled = bannerMode == GpuOcBannerMode.Resume && !gpuOcBusy;
            gpuOcBanner.Visible = bannerMode != GpuOcBannerMode.Hidden;
            if (bannerMode != GpuOcBannerMode.Hidden && (modeChanged || suspended && bannerChanged))
            {
                gpuOcScroll.AutoScrollPosition = Point.Empty;
                // 后台收到新的恢复提示时，同步更新导航保存的位置，避免返回时又滚回旧位置。
                if (!pageGraphics.Visible && pagePositions.ContainsKey((int)PageId.Graphics))
                    SavePagePosition(pageGraphics);
            }
            gpuOcBanner.Invalidate();

            gpuOcSyncing = true;
            try
            {
                gpuOcStartup.SetSilently(s.Startup);
            }
            finally { gpuOcSyncing = false; }
            SyncGpuOcActions(s, dirty);
            if (curveHelpChanged || bannerChanged) LayoutGpuOcPage();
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

        private static GpuOcSnapshot ReadGpuOcSnapshotQuick(GpuOcSnapshot previous)
        {
            var s = new GpuOcSnapshot();
            if (previous != null) { s.Active = previous.Active; s.Status = previous.Status; s.Applied = previous.Applied; }
            s.Suspend = GpuOverclock.SuspendReason;
            s.Startup = GpuOverclock.ApplyAtStartup;
            if (previous != null) s.PriorityNotice = previous.PriorityNotice;
            s.Current = GpuOverclock.Current;
            s.ReadSlots();
            return s;
        }

        private delegate bool GpuOcWork(out string reason);

        private void RunGpuOc(PillButton source, GpuOcWork work, Action<bool, string> done)
        {
            if (gpuOcBusy || gpuOcCaps == null) return;
            gpuOcBusy = true;
            gpuOcApply.Tag = source == gpuOcApply ? (object)true : null;
            gpuOcReset.Tag = source == gpuOcReset ? (object)true : null;
            gpuOcProfileCard.Visible = false;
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
                    PresentGpuOcLockRefusal();
                    SetGpuOcControlsEnabled(true);
                    RefreshGpuOcState();
                });
            });
        }

        private void PresentGpuOcLockRefusal()
        {
            GpuOcRow row = gpuOcRows[GpuOcRowLock];
            if (gpuOcCaps == null || !gpuOcCaps.LockUnavailable || row.Reason.Length != 0) return;
            if (gpuOcDraft != null) gpuOcDraft.LockedCore = null;
            ConfigureGpuOcRow(row, false, GpuOcClock, 0, 0, 0, false);
            gpuOcLockToggle.SetSilently(false);
            row.Slider.Visible = false;
            LayoutGpuOcPage();
        }

        private void ApplyGpuOc(Action<bool, string> completed = null)
        {
            if (gpuOcCaps == null) return;
            GpuOcProfile wanted = ReadGpuOcControls();
            bool keepLivePower = gpuOcKeepLivePower;
            RunGpuOc(gpuOcApply, delegate(out string reason)
            {
                bool ok = GpuOverclock.ApplyDraft(wanted, keepLivePower, out reason);
                if (ok) MarkGpuOcSlot(true);
                return ok;
            }, delegate(bool ok, string reason)
            {
                gpuOcResultFailed = !ok;
                gpuOcResult = ok ? AutoText("已应用", "Applied") : AutoText("应用失败：", "Apply failed: ") + reason;
                if (ok)
                {
                    gpuOcSlotNote = null;
                    gpuOcSelectedSlot = gpuOcSnapshot.ActiveSlot;
                    gpuOcDraftEdited = false;
                    gpuOcDraft = CurrentGpuOcDraft(gpuOcSnapshot);
                    LoadGpuOcDraft();
                }
                else if (gpuOcSnapshot.Active && gpuOcSnapshot.Suspend.Length == 0)
                    gpuOcSlotNote = AutoText("已保留原配置和本次修改，点击应用重试", "Previous profile and draft kept. Click Apply to retry.");
                if (completed != null) completed(ok, reason);
                // 只在用户点应用时提供出口 MCP 等调用方只拿到失败原因
                else if (!ok && GpuOverclock.LegacyRestoreBlocked) PostGpuOc(OfferAbandonLegacyGpu);
            });
        }

        // 旧版实验室留下的显卡设置刚刚手动重试仍恢复不了 由用户决定是否放弃这份旧记录
        private void OfferAbandonLegacyGpu()
        {
            if (gpuOcBusy || gpuOcCaps == null || !GpuOverclock.LegacyRestoreBlocked) return;
            string title = AutoText("旧版显卡设置无法恢复", "Previous GPU settings cannot be restored");
            // 葡语按整句查表 两段分别翻译
            string body = AutoText("旧版 Pavise 改过的显卡功耗上限或锁频一直恢复不了，所以超频无法应用。",
                    "Settings that an older Pavise changed (GPU power limit or clock lock) cannot be restored, so overclocking cannot be applied.")
                + Environment.NewLine + Environment.NewLine
                + AutoText("放弃这份旧记录后可以正常超频，但 Pavise 不会再把这些旧设置改回去：NVIDIA 显卡重启电脑或重装驱动后会回到默认，AMD 显卡请在 Adrenalin 的性能调优里恢复默认。旧记录内容会写进日志。",
                    "If you discard the old record, overclocking works again, but Pavise will no longer change those old settings back: NVIDIA GPUs return to defaults after a restart or driver reinstall; on AMD GPUs, reset performance tuning to default in Adrenalin. The old record is written to the log.");
            if (!PaviseDialog.Confirm(this, title, body, DlgKind.Warn, AutoText("放弃旧记录并应用", "Discard and apply"), Lang.T("dlg.cancel"))) return;
            RunGpuOc(gpuOcApply, delegate(out string reason) { return GpuOverclock.AbandonLegacyGpu(out reason); },
                delegate(bool ok, string reason)
                {
                    if (!ok)
                    {
                        gpuOcResultFailed = true;
                        gpuOcResult = AutoText("应用失败：", "Apply failed: ") + reason;
                        return;
                    }
                    PostGpuOc(delegate { ApplyGpuOc(); });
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
                gpuOcSlotNote = null;
                gpuOcKeepLivePower = false;
                gpuOcSelectedSlot = 0;
                gpuOcDraftEdited = false;
                gpuOcDraft = new GpuOcProfile().ClampTo(gpuOcCaps);
                LoadGpuOcDraft();
            });
        }

        private static void MarkGpuOcSlot(bool applied)
        {
            int match = applied ? GpuOverclock.AppliedSlot : 0;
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
            if (gpuOcNodeTemp.Editing || gpuOcNodeSpeed.Editing) { gpuOcNodeTemp.EndEdit(false); gpuOcNodeSpeed.EndEdit(false); return true; }
            if (gpuOcProfileCard.Visible) { gpuOcProfileCard.Visible = false; gpuOcPick.Focus(); return true; }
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
                        var t = new GpuTelemetry { IncludeDashboardSensors = true };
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

        // 切换到曲线只改变草稿。按已应用的配置判断，保留偏移或锁频，解除后仍可以校准。
        private bool GpuOcCurveCalibrationDeferred
        {
            get
            {
                return gpuOcSnapshot != null && gpuOcSnapshot.Active
                    && (gpuOcSnapshot.Applied.Core.HasValue || gpuOcSnapshot.Applied.LockedCore.HasValue);
            }
        }

        private void CalibrateGpuOcCurve(Action then)
        {
            GpuOcCaps caps = gpuOcCaps;
            if (caps == null || !caps.CurveSupported || !caps.CurveBaseUncertain || gpuOcCalibratedCaps == caps || gpuOcBusy
                || GpuOcCurveCalibrationDeferred)
            {
                if (then != null) then();
                return;
            }
            gpuOcCalibratedCaps = caps;
            RunGpuOc(null, delegate(out string reason) { return GpuOverclock.CalibrateCurve(out reason); }, delegate(bool ok, string reason)
            {
                if (ok) RefreshGpuOcVfStock();
                else
                {
                    gpuOcResultFailed = true;
                    gpuOcResult = reason;
                }
                if (then != null) then();
            });
        }

        // 只换出厂曲线 保留编辑中的偏移和降压向导里填的值
        private void RefreshGpuOcVfStock()
        {
            GpuOcCaps caps = gpuOcCaps;
            if (caps == null || !caps.CurveSupported) return;
            int[] offsets = GpuOcCurveInUse && gpuOcDraft != null && gpuOcDraft.VfCurve != null
                ? GpuOcProfile.ExpandCurve(GpuOcProfile.Rebase(gpuOcDraft.VfCurve, caps), caps.Curve) : gpuOcVf.Offsets;
            bool was = gpuOcSyncing;
            gpuOcSyncing = true;
            try
            {
                gpuOcVf.SetCurve(caps.Curve, caps.CurveOffsetMin, caps.CurveOffsetMax);
                gpuOcVf.SetOffsets(offsets);
            }
            finally { gpuOcSyncing = was; }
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

        private void PresentEnforcedPower(double watts)
        {
            gpuOcEnforcedPower.Text = AutoText("当前 ", "Current ") + (watts > 0 ? FormatPowerWatts(watts) : "--");
        }

        private void PresentGpuOcTelemetry(GpuTelemetry t)
        {
            if (gpuOcReadouts == null || gpuOcReadouts.IsDisposed) return;
            if (gpuOcCaps != null && gpuOcCaps.PowerLimitReadOnly) PresentEnforcedPower(t.EnforcedPowerLimitW);
            gpuOcWatchDot.ForeColor = t.CoreMHz >= 0 || t.TempC >= 0 || t.LoadPercent >= 0 || t.PowerW >= 0 ? Theme.Accent : Theme.Faint;
            int missing = gpuOcReadouts.Present(t, gpuOcGap);
            gpuOcVf.SetLive(t.VoltageMv, t.CoreMHz);
            UpdateGpuOcFan(t, missing);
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
