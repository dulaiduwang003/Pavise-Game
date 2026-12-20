using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Windows.Forms;

namespace PaviseApp
{
    internal partial class PanelForm
    {
        private RoundPanel gpuOcWorkspace;
        private GpuBoardArt gpuOcArtwork;
        private GpuFanRotor gpuOcMiniRotor;
        private Label gpuOcDevice, gpuOcWatchDot, gpuOcWatchTitle, gpuOcFanSummary, gpuOcFanNow, gpuOcAutoClock;
        private PillButton gpuOcExpand, gpuOcUndo, gpuOcPick, gpuOcNew, gpuOcRename;
        private ValueSlider gpuOcNodeTemp, gpuOcNodeSpeed;
        private bool gpuOcLayingOut;
        private int gpuOcSelectedSlot;
        private readonly string[] gpuOcNames = new string[GpuOverclock.SlotCount];
        private readonly List<string> gpuOcChanges = new List<string>();

        private void BuildGpuOcMonitor()
        {
            gpuOcMonitorCard = MakeConsolePanel(pageGraphics, 0, 0, 400, 550, true);
            gpuOcMonitorCard.Name = "GpuOcMonitor";
            gpuOcArtwork = new GpuBoardArt { Name = "GpuOcBoardArt", AccessibleName = AutoText("显卡", "GPU") };
            gpuOcMonitorCard.Controls.Add(gpuOcArtwork);
            gpuOcDevice = CardLabel(gpuOcMonitorCard, "GPU", 0,0,160,20,9.5f,true,Theme.Dim);
            gpuOcName = CardLabel(gpuOcMonitorCard, AutoText("正在读取显卡…", "Reading the GPU…"), 0,0,180,38,18f,true,Theme.Fg);
            gpuOcName.Name = "GpuOcName";
            gpuOcStatus = CardLabel(gpuOcMonitorCard, "", 0,0,180,20,8.5f,false,Theme.Dim);
            gpuOcStatus.Name = "GpuOcStatus";
            gpuOcWatchDot = CardLabel(gpuOcMonitorCard, "●", 0,0,15,22,10f,true,Theme.Faint);
            gpuOcWatchTitle = CardLabel(gpuOcMonitorCard, AutoText("实时监控", "Live monitoring"), 0,0,180,24,10.5f,true,Theme.Fg);
            gpuOcExpand = new PillButton(AutoText("最近 60 秒   ↗", "Last 60 s   ↗")) { Name = "GpuOcExpand", Bg = Theme.Card };
            gpuOcMonitorCard.Controls.Add(gpuOcExpand);
            gpuOcReadouts = new ReadoutStrip
            {
                Name = "GpuOcReadouts", AccessibleName = AutoText("显卡实时读数", "GPU live readings"),
                Captions = new[] { AutoText("GPU 占用","GPU load"), AutoText("核心频率","Core clock"),
                    AutoText("核心温度","GPU temperature"), AutoText("显卡功耗","GPU power") },
                Details = new[] { AutoText("显存频率","Memory clock"), AutoText("核心电压","Core voltage"),
                    AutoText("核心峰温 · 60 秒","Peak temp · 60 s"), AutoText("显存温度","VRAM temp"), AutoText("显存占用","VRAM used"),
                    AutoText("最低","Min"), AutoText("平均","Avg"), AutoText("最高","Max") },
                Cursor = Cursors.Hand
            };
            gpuOcReadouts.AccessibleDescription = AutoText("缺少传感器读数时显示横线", "A dash means no sensor reading");
            gpuOcMonitorCard.Controls.Add(gpuOcReadouts);
            EventHandler expand = delegate
            {
                using (var view = gpuOcReadouts.DetailView())
                    PaviseDialog.Show(this, gpuOcWatchTitle.Text, AutoText("最近 60 秒的采样快照，缺失读数以横线或断点表示。",
                        "Last 60 seconds. Gaps and dashes indicate unavailable samples."), view, 810);
            };
            gpuOcExpand.Click += expand;
            gpuOcReadouts.Click += expand;
            gpuOcMiniRotor = new GpuFanRotor { Name = "GpuOcMiniRotor", BackColor = Theme.Card, TabStop = false, Cursor = Cursors.Hand };
            gpuOcMonitorCard.Controls.Add(gpuOcMiniRotor);
            gpuOcFanSummary = CardLabel(gpuOcMonitorCard, AutoText("风扇转速", "Fan speed"), 0,0,200,20,9f,false,Theme.Dim);
            gpuOcFanNow = CardLabel(gpuOcMonitorCard, "—", 0,0,200,24,11f,true,Theme.Fg);
            gpuOcMiniRotor.Click += delegate { gpuOcTabs.Index = 1; };
        }

        private void LayoutGpuOcMonitor(int w, int h, bool compact)
        {
            gpuOcReadouts.Compact = compact;
            gpuOcArtwork.Visible = gpuOcDevice.Visible = gpuOcWatchDot.Visible = gpuOcWatchTitle.Visible = !compact;
            gpuOcFanSummary.Visible = gpuOcFanNow.Visible = gpuOcMiniRotor.Visible = !compact;
            if (compact)
            {
                gpuOcName.Font = Theme.UI(11f,true);
                GpuOcBounds(gpuOcName,12,5,w / 2 - 7,24);
                GpuOcBounds(gpuOcStatus,w / 2,5,w / 2 - 155,24);
                GpuOcBounds(gpuOcExpand,w - 145,4,132,26);
                GpuOcBounds(gpuOcReadouts,10,33,w - 20,h - 36);
                return;
            }
            int head = Math.Max(73, Math.Min(135, h - 466)), art = Math.Min(w * 56 / 100, head * 2);
            int text = w - art - 22, center = head / 2;
            GpuOcBounds(gpuOcArtwork,w-art-9,9,art,head-8);
            GpuOcBounds(gpuOcDevice,17,center-37,text,20);
            Font font = Theme.UI(19f,true);
            for (int n=18; n>=10 && TextRenderer.MeasureText(gpuOcName.Text,font).Width > Theme.S(text); n--) font=Theme.UI(n,true);
            gpuOcName.Font = font;
            GpuOcBounds(gpuOcName,16,center-19,text,37);
            GpuOcBounds(gpuOcStatus,17,center+18,text,20);
            GpuOcBounds(gpuOcWatchDot,13,head+11,17,24);
            GpuOcBounds(gpuOcWatchTitle,31,head+11,w-187,24);
            GpuOcBounds(gpuOcExpand,w-146,head+9,130,28);
            GpuOcBounds(gpuOcReadouts,16,head+46,w-32,h-head-113);
            GpuOcBounds(gpuOcMiniRotor,16,h-59,50,50);
            GpuOcBounds(gpuOcFanSummary,77,h-55,w-93,20);
            GpuOcBounds(gpuOcFanNow,77,h-34,w-93,23);
        }

        private static void PaintGpuTab(Graphics g, Rectangle box, int i, bool current, string text)
        {
            Color ink = current ? Theme.Accent : Theme.Dim;
            if (current)
            {
                using (var b = new LinearGradientBrush(box, Theme.Card, Col.Lerp(Theme.Card, Theme.Accent, .1f), 90f))
                    g.FillRectangle(b, box);
                using (var b = new SolidBrush(Theme.Accent)) g.FillRectangle(b, box.Left, box.Bottom-Theme.S(3), box.Width, Theme.S(3));
            }
            int side = Theme.S(18);
            GpuGlyph.Draw(g, i+7, new Rectangle(box.Left+Theme.S(8), box.Top+(box.Height-side)/2, side,side),ink);
            box.X += Theme.S(33); box.Width -= Theme.S(36);
            Font f = Theme.UI(10.3f, true);
            if (TextRenderer.MeasureText(g,text,f).Width > box.Width) f=Theme.UI(8.7f,true);
            TextRenderer.DrawText(g, text,f,box,ink,TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis);
        }

        private void LayoutGpuOcPage()
        {
            if (gpuOcLayingOut || gpuOcBar == null || gpuOcBar.IsDisposed || gpuOcReadouts == null) return;
            gpuOcLayingOut = true;
            try
            {
                int pageW = Math.Max(480,Dpi.U(pageGraphics.ClientSize.Width)), pageH = Math.Max(285,Dpi.U(pageGraphics.ClientSize.Height));
                bool compact = pageW < 975 || pageH < 510;
                int left = compact ? pageW - 36 : Math.Min(456, pageW * 34 / 100);
                int h = compact ? 91 : pageH - 18;
                GpuOcBounds(gpuOcMonitorCard,18,9,left,h);
                LayoutGpuOcMonitor(left,h,compact);
                int x = compact ? 18 : left+32, top = compact ? 108 : 9;
                int w = pageW-18-x, bottom = pageH-9, barH = w < 610 ? 94 : 65;
                int body = bottom - top - barH - 11;
                GpuOcBounds(gpuOcWorkspace,x,top,w,body);
                int reset = GpuOcButtonWidth(gpuOcReset,110);
                GpuOcBounds(gpuOcTabs,12,2,Math.Min(494,w-38-reset),50);
                GpuOcBounds(gpuOcReset,w-reset-13,10,reset,32);
                int available = Math.Max(35,body-57);
                GpuOcBounds(gpuOcScroll,3,52,w-6,available);
                GpuOcBounds(gpuOcBar,x,bottom-barH,w,barH);
                LayoutGpuOcActions(w,barH);
                int cw = w-8;
                int needed = LayoutGpuOcBody(cw,available);
                if (needed > available)
                {
                    cw -= Dpi.U(SystemInformation.VerticalScrollBarWidth)+2;
                    needed = LayoutGpuOcBody(cw,available);
                }
                gpuOcContent.Size = new Size(Theme.S(cw), Theme.S(needed));
                gpuOcScroll.AutoScrollMinSize = new Size(0, Theme.S(needed));
                if (gpuOcProfileCard.Visible) PositionGpuOcMenu();
            }
            finally { gpuOcLayingOut = false; }
        }

        private int LayoutGpuOcBody(int w, int available)
        {
            int y = 0;
            if (gpuOcBannerMode != GpuOcBannerMode.Hidden)
            {
                bool button = gpuOcBannerMode == GpuOcBannerMode.Resume;
                int tw = w - 52 - (button ? 160 : 0);
                int lines = Math.Max(22,GpuOcTextHeight(gpuOcBannerText,tw));
                int h = Math.Max(66,48+lines);
                GpuOcBounds(gpuOcBanner,8,0,w-16,h);
                GpuOcBounds(gpuOcBannerTitle,14,8,tw,22);
                GpuOcBounds(gpuOcBannerText,14,32,tw,lines);
                GpuOcBounds(gpuOcBannerButton,w-173,(h-34)/2,140,34);
                y = h+7;
            }
            available -= y;
            int tab = gpuOcTabs.Index;
            bool curve = gpuOcCaps != null && gpuOcCaps.CurveSupported && gpuOcCaps.Curve.Length > 1;
            foreach (DBPanel row in gpuOcClockPanels) row.Visible = tab == 0;
            gpuOcFanCard.Visible = tab == 1;
            gpuOcVfCard.Visible = tab == 2 && curve;
            gpuOcNoCurve.Visible = tab == 2 && !curve;
            if (tab == 0) return LayoutGpuOcClocks(w,y,available);
            if (tab == 1)
            {
                int fh = Math.Max(344,available);
                LayoutGpuOcFanCard(w,fh,CurrentGpuOcFanMode());
                GpuOcBounds(gpuOcFanCard,0,y,w,fh);
                return y+fh;
            }
            if (!curve) { GpuOcBounds(gpuOcNoCurve,14,y+10,w-28,40); return y+55; }
            int vh = LayoutGpuOcVfCard(w,available);
            GpuOcBounds(gpuOcVfCard,0,y,w,vh);
            return y+vh;
        }

        private int LayoutGpuOcClocks(int w, int y, int available)
        {
            int pitch = Math.Max(61, available / 6);
            int sx = Math.Min(202,Math.Max(132,w*26/100));
            for (int i = 0; i < gpuOcRows.Length; i++)
            {
                GpuOcRow row = gpuOcRows[i];
                int center = pitch / 2;
                bool locked = i == GpuOcRowLock;
                GpuOcBounds(gpuOcClockPanels[i],9,y,w-18,pitch);
                y+=pitch;
                row.Title.Font = Theme.UI(10f, true);
                if (TextRenderer.MeasureText(row.Title.Text, row.Title.Font).Width > Theme.S(sx-33))
                    row.Title.Font = Theme.UI(8.8f, true);
                GpuOcBounds(row.Title,33,center-22,sx-33,23);
                GpuOcBounds(row.Hint,9,center+2,sx-9,21);
                row.Hint.TextAlign = ContentAlignment.MiddleLeft;
                row.Slider.ValueBoxWidth = w < 630 ? 124 : 151;
                if (i == GpuOcRowPower)
                {
                    bool readOnly = gpuOcCaps != null && gpuOcCaps.PowerLimitReadOnly;
                    gpuOcDefaultPower.Visible = gpuOcEnforcedPower.Visible = readOnly;
                    row.Undo.Visible = !readOnly;
                    if (readOnly)
                    {
                        row.Slider.Visible = false;
                        int currentLeft = w - 69 - row.Slider.ValueBoxWidth;
                        GpuOcBounds(gpuOcDefaultPower,sx,center-14,currentLeft-sx,28);
                        GpuOcBounds(gpuOcEnforcedPower,currentLeft,center-14,row.Slider.ValueBoxWidth,28);
                        continue;
                    }
                }
                row.Slider.Visible = !locked || gpuOcLockToggle.Checked;
                GpuOcBounds(row.Slider,sx,center-27,w-sx-(locked ? 87 : 69),54);
                if (locked)
                {
                    gpuOcAutoClock.Visible = !gpuOcLockToggle.Checked;
                    GpuOcBounds(gpuOcAutoClock,w-236,center-13,143,26);
                    GpuOcBounds(gpuOcLockToggle,w-78,center-12,44,24);
                }
                else GpuOcBounds(row.Undo,w-61,center-15,32,30);
            }
            return y;
        }

        private void LayoutGpuOcFanCard(int w, int h, GpuFanMode mode)
        {
            bool supported = gpuOcCaps != null && gpuOcCaps.FanSupported;
            bool fixedMode = supported && mode == GpuFanMode.Fixed;
            bool curve = supported && mode == GpuFanMode.Curve;
            bool narrow = w < 590;
            int pickX = narrow ? 12 : Math.Min(155, 30 + Dpi.U(TextRenderer.MeasureText(gpuOcFanTitle.Text, gpuOcFanTitle.Font).Width));
            gpuOcFanTitle.Visible = !narrow;
            GpuOcBounds(gpuOcFanTitle,16,14,Math.Max(1,pickX-24),29);
            GpuOcBounds(gpuOcFanMode,pickX,12,w-pickX-16,34);
            gpuOcFanNote.Visible = !fixedMode && !curve;
            gpuOcFanFixed.Title.Visible = gpuOcFanFixed.Hint.Visible = gpuOcFanFixed.Slider.Visible = fixedMode;
            gpuOcCurve.Visible = gpuOcCurveAdd.Visible = gpuOcCurveRemove.Visible = curve;
            gpuOcCurveHint.Visible = gpuOcNodeTemp.Visible = gpuOcNodeSpeed.Visible = curve;
            gpuOcFanHistory.Visible = !curve;
            int end = h - (curve ? 80 : fixedMode ? 86 : 66);
            GpuOcBounds(curve ? (Control)gpuOcCurve : gpuOcFanHistory, 16, 59, w - 32, end - 59);
            if (curve)
            {
                int add = GpuOcButtonWidth(gpuOcCurveAdd,88), remove = GpuOcButtonWidth(gpuOcCurveRemove,96);
                int fields = Math.Min(127,(w-58-add-remove)/2);
                GpuOcBounds(gpuOcCurveAdd,15,h-51,add,32);
                GpuOcBounds(gpuOcCurveRemove,23+add,h-51,remove,32);
                GpuOcBounds(gpuOcNodeTemp,w-2*fields-25,h-51,fields,32);
                GpuOcBounds(gpuOcNodeSpeed,w-fields-15,h-51,fields,32);
                gpuOcCurveHint.Visible = w-2*fields-add-remove > 153;
                GpuOcBounds(gpuOcCurveHint,33+add+remove,h-65,w-2*fields-68-add-remove,59);
                SyncGpuOcCurveButtons();
            }
            else if (fixedMode) LayoutGpuOcRow(gpuOcFanFixed,18,h-74,w);
            else GpuOcBounds(gpuOcFanNote,18,h-58,w-36,49);
        }

        private int LayoutGpuOcVfCard(int w, int available)
        {
            int inner = w-32;
            GpuOcBounds(gpuOcVfTitle,16,10,inner-226,23);
            GpuOcBounds(gpuOcVfUse,w-60,9,44,24);
            GpuOcBounds(gpuOcVfUseLabel,w-240,10,170,22);
            int dh = Math.Max(18,GpuOcTextHeight(gpuOcVfDesc,inner));
            GpuOcBounds(gpuOcVfDesc,16,38,inner,dh);
            int y = 45+dh, descH = Math.Max(20,GpuOcTextHeight(gpuOcUvDesc,inner));
            int reset = GpuOcButtonWidth(gpuOcVfReset,96);
            int button = GpuOcButtonWidth(gpuOcUvApply,121);
            bool wrap = inner-button < 361;
            int extra = wrap ? 41 : 0;
            int graph = Math.Max(150,available-y-descH-154-extra);
            GpuOcBounds(gpuOcVf,16,y,inner,graph);
            y += graph+10;
            GpuOcBounds(gpuOcVfShift.Title,16,y,127,34);
            gpuOcVfShift.Hint.Visible=false;
            GpuOcBounds(gpuOcVfShift.Slider,149,y,w-reset-178,34);
            GpuOcBounds(gpuOcVfReset,w-16-reset,y,reset,34);
            y+=43;
            GpuOcBounds(gpuOcUvTitle,16,y,inner,20);
            GpuOcBounds(gpuOcUvDesc,16,y+21,inner,descH);
            y+=26+descH;
            int each=(inner-(wrap?0:button+9)-18)/3;
            GpuOcRow[] rows = {gpuOcUvVolt,gpuOcUvFreq,gpuOcUvLower};
            for (int i=0;i<3;i++)
            {
                int x=16+i*(each+9);
                rows[i].Hint.Visible=false;
                rows[i].Slider.NumberOnly=rows[i].Slider.WithSteps=true;
                GpuOcBounds(rows[i].Title,x,y,each,20);
                GpuOcBounds(rows[i].Slider,x,y+22,each,34);
            }
            GpuOcBounds(gpuOcUvApply,w-16-button,y+22+extra,button,34);
            return y+66+extra;
        }
    }
}
