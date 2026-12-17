using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace PaviseApp
{
    internal partial class PanelForm
    {
        private RoundPanel irqHeader, irqBar;
        private DBPanel irqChip, irqLegend;
        private TechTabs irqSources, irqMetrics;
        private LibrarySearchSurface irqSearchBox;
        private TextBox irqSearch;
        private IrqPulseStrip irqStrip;
        private Label irqActionTitle, irqActionDetail, irqEmpty;
        private PillButton irqReport, irqGuide, irqClear, irqClearSearch;
        private string irqSymbol, irqSelectedModule;

        private static void IrqBounds(Control c, int x, int y, int w, int h)
        {
            c.SetBounds(Theme.S(x),Theme.S(y),Theme.S(Math.Max(w,1)),Theme.S(Math.Max(h,1)));
        }

        private Label IrqLabel(Control parent, string text, float size, bool bold)
        {
            var label=CardLabel(parent,text,0,0,1,1,size,bold,bold ? Theme.Fg : Theme.Dim);
            label.TextAlign=ContentAlignment.MiddleLeft;
            label.UseMnemonic=false;
            return label;
        }

        private static PillButton IrqButton(Control parent, string name, string text, Action click,
            string icon = null, bool primary = false, bool flat = false)
        {
            var b=new IrqActionButton(text,primary ? BtnKind.Primary : BtnKind.Normal) {
                Name=name, Bg=Theme.Card, Symbol=icon, Flat=flat };
            b.Click += delegate { click(); };
            parent.Controls.Add(b);
            return b;
        }

        private static DBPanel IrqDrawing(Control parent, Action<Graphics, Rectangle> draw)
        {
            var panel=new DBPanel { BackColor=Theme.Card, TabStop=false };
            panel.Paint += delegate(object s, PaintEventArgs e) { draw(e.Graphics,panel.ClientRectangle); };
            panel.SizeChanged += delegate { panel.Invalidate(); };
            parent.Controls.Add(panel);
            return panel;
        }

        private void BuildInterruptPage()
        {
            pageIrq.AutoScroll=false;
            irqLeft=MakeConsolePanel(pageIrq,0,0,1,1,true);
            irqLeft.Name="IrqDevices";
            var icon=IrqDrawing(irqLeft,(g,r) => IrqArt.Draw(g,"chip",r,Theme.Accent));
            IrqBounds(icon,16,18,19,19);
            irqTitle=IrqLabel(irqLeft,Lang.T("nav.irq"),12.2f,true);
            irqTitle.AccessibleName=Lang.T("nav.irq");
            irqReload=IrqButton(irqLeft,"IrqRefresh",AutoText("刷新设备","Refresh"),RefreshIrqInventory,"refresh");
            irqSources=new TechTabs { Name="IrqSources",BackColor=Theme.Card, DrawItem=PaintIrqSource };
            irqSources.SetTabs(new[] {AutoText("设备","Devices"),AutoText("驱动模块","Drivers")},null);
            irqSources.IndexChanged += delegate(int index)
            {
                if (irqBinding || (index==1)==irqDrivers) return;
                irqBinding=true;
                try { irqSearch.Clear(); }
                finally { irqBinding=false; }
                irqDrivers=index==1;
                BindIrqList();
            };
            irqLeft.Controls.Add(irqSources);
            irqSearchBox=new LibrarySearchSurface { Fill=Theme.Card, Border=Theme.StrokeHi, BackColor=Theme.Card, Radius=Theme.S(6) };
            irqLeft.Controls.Add(irqSearchBox);
            irqSearch=Theme.MakeTextBox(0,0,Theme.S(200));
            irqSearch.Name="IrqSearch";
            irqSearch.BorderStyle=BorderStyle.None;
            irqSearch.AccessibleName=AutoText("搜索设备或驱动","Search devices or drivers");
            irqSearch.HandleCreated += delegate { SendLibraryCue(irqSearch.Handle,5377,new IntPtr(1),irqSearch.AccessibleName); };
            irqSearch.TextChanged += delegate
            {
                irqClearSearch.Text=irqSearch.Text.Length>0 ? "×" : "/";
                if (!irqBinding) BindIrqList();
            };
            irqSearch.KeyDown += delegate(object s, KeyEventArgs e)
            {
                if(e.KeyCode==Keys.Escape) { irqSearch.Clear(); e.SuppressKeyPress=true; }
                if(e.KeyCode==Keys.Down && irqList.Items.Count>0) { irqList.Focus(); e.SuppressKeyPress=true; }
            };
            irqSearchBox.Controls.Add(irqSearch);
            irqClearSearch=IrqButton(irqSearchBox,"IrqClearSearch","/",delegate {irqSearch.Clear(); irqSearch.Focus();},null,false,true);
            irqClearSearch.AccessibleName=irqSearch.AccessibleName;
            irqList=new TechListBox { Name="IrqList",IntegralHeight=false,BorderStyle=BorderStyle.None,
                BackColor=Theme.Card,ForeColor=Theme.Fg,Font=Theme.UI(9f,false),DrawMode=DrawMode.OwnerDrawFixed,
                ItemHeight=Theme.S(55),AccessibleName=Lang.T("nav.irq") };
            irqList.DrawItem+=DrawIrqItem;
            irqList.KeyDown+=delegate(object s, KeyEventArgs e)
            {
                if (e.KeyCode==Keys.OemQuestion && e.Modifiers==Keys.None) {irqSearch.Focus();e.SuppressKeyPress=true;}
            };
            irqList.SelectedIndexChanged += delegate
            {
                if (irqBinding) return;
                RememberIrqSelection();
                UpdateIrqDetail();
            };
            irqHost=new TechListScrollHost(irqList) { BackColor=Theme.Card };
            irqLeft.Controls.Add(irqHost);
            irqEmpty=IrqLabel(irqLeft,AutoText("没有匹配项","No matches"),9.4f,false);
            irqEmpty.TextAlign=ContentAlignment.MiddleCenter;
            irqEmpty.BringToFront();

            irqHeader=MakeConsolePanel(pageIrq,0,0,1,1,true);
            irqHeader.Name="DeviceInterruptToolbar";
            irqChip=IrqDrawing(irqHeader,(g,r) => IrqArt.Board(g,r.Size,irqSymbol));
            irqIdentity=IrqLabel(irqHeader,"",12.4f,true);
            irqEvidence=IrqLabel(irqHeader,"",8.5f,false);
            irqBadge=IrqLabel(irqHeader,"",8.3f,true);
            irqHint=IrqLabel(irqHeader,"",8.1f,false);
            irqReport=IrqButton(irqHeader,"IrqReport",AutoText("测试报告","Test report"),delegate
            {
                if (irqBench!=null) PaviseDialog.Info(this,IrqBench.Title,irqBench.Summary());
            },"report",false,true);
            irqGuide=IrqButton(irqHeader,"IrqGuide",PanelText("使用教程","Guide","Guia"),ShowIrqGuide);
            irqStart=IrqButton(irqHeader,"IrqSample",AutoText("中断测试","Test IRQs"),IrqObserveClick,"pulse",true);
            irqStrip=new IrqPulseStrip { Name="IrqActivity",BackColor=Theme.Card };
            irqHeader.Controls.Add(irqStrip);
            irqStatus=IrqLabel(irqStrip,"",9f,false);
            irqStatus.BackColor=Theme.Card;

            irqRight=MakeConsolePanel(pageIrq,0,0,1,1,false);
            irqRight.Name="IrqDistribution";
            irqMetrics=new TechTabs { Name="IrqMetrics",BackColor=Theme.Card,DrawItem=PaintIrqMetric };
            irqMetrics.SetTabs(new[] { AutoText("核心负载","CPU load"),AutoText("ISR 分布","ISR activity"),AutoText("DPC 分布","DPC activity") },null);
            irqMetrics.IndexChanged += delegate(int value) { irqCores.Metric=value; irqLegend.Invalidate(); };
            irqRight.Controls.Add(irqMetrics);
            irqLegend=IrqDrawing(irqRight,PaintIrqLegend);
            irqCores=new IrqCoreGrid { Name="IrqCores",BackColor=Theme.Card };
            irqCores.Changed=UpdateIrqSelection;
            irqRight.Controls.Add(irqCores);

            irqBar=MakeConsolePanel(pageIrq,0,0,1,1,false);
            irqBar.Name="IrqActions";
            var target=IrqDrawing(irqBar,(g,r) =>
            {
                DsPaint.TechFrame(g,new Rectangle(0,0,r.Width-1,r.Height-1),Theme.S(6),
                    Col.Lerp(Theme.Card,Theme.Accent,.10f),Theme.Card);
                IrqArt.Draw(g,"target",Rectangle.Inflate(r,-Theme.S(7),-Theme.S(7)),Theme.Accent);
            });
            target.Name="IrqTarget";
            irqActionTitle=IrqLabel(irqBar,"",9.4f,true);
            irqActionDetail=IrqLabel(irqBar,"",8f,false);
            irqSelection=IrqLabel(irqBar,"",8.7f,true);
            irqSelection.TextAlign=ContentAlignment.MiddleRight;
            var tip=irqSelectionTip=new ToolTip { AutoPopDelay=15000 };
            irqSelection.Disposed += delegate {tip.Dispose();};
            irqClear=IrqButton(irqBar,"IrqClear","×",irqCores.ClearSelection,null,false,true);
            irqClear.AccessibleName=AutoText("清除选择","Clear selection");
            tip.SetToolTip(irqClear,irqClear.AccessibleName);
            irqSuggest=IrqButton(irqBar,"IrqSuggest",AutoText("采用建议","Use suggestion"),delegate { irqCores.SelectOnly(irqRecommended); });
            irqRestore=IrqButton(irqBar,"IrqRestore",AutoText("恢复原值","Restore"),() => IrqChange(true),"undo");
            irqApply=IrqButton(irqBar,"IrqApply",AutoText("预览分配","Preview"),() => IrqChange(false),"arrow",true);
            pageIrq.SizeChanged += delegate { LayoutIrq(); };
            LayoutIrq();
            UpdateIrqState();
        }

        private void LayoutIrq()
        {
            bool overflow=pageIrq.Height<Theme.S(500) || pageIrq.Width<Theme.S(980);
            if (pageIrq.AutoScroll!=overflow) pageIrq.AutoScroll=overflow;
            int w=Math.Max(980,Dpi.U(pageIrq.ClientSize.Width))-36;
            int h=Math.Max(500,Dpi.U(pageIrq.ClientSize.Height))-18;
            bool shortPage=h<560;
            int left=w*26/100, x=18+left+14, main=w-left-14;
            int gap=shortPage ? 8 : 10, bar=shortPage ? 55 : 63;
            int head=shortPage ? 136 : 157, top=shortPage ? 71 : 81;
            int body=h-head-bar-2*gap, tabs=shortPage ? 37 : 44;
            IrqBounds(irqLeft,18,9,left,h);
            IrqBounds(irqTitle,43,10,left-145,33);
            irqTitle.Text=TextRenderer.MeasureText(irqTitle.AccessibleName,irqTitle.Font).Width>irqTitle.Width
                ? Lang.T("v20.advanced.nav.irq") : irqTitle.AccessibleName;
            IrqBounds(irqReload,left-100,11,90,31);
            IrqBounds(irqSources,13,51,left-26,40);
            IrqBounds(irqSearchBox,14,100,left-28,34);
            irqSearch.SetBounds(Theme.S(34),(irqSearchBox.Height-irqSearch.Height)/2,Theme.S(left-96),irqSearch.Height);
            IrqBounds(irqClearSearch,left-59,4,25,26);
            IrqBounds(irqHost,10,143,left-16,h-154);
            IrqBounds(irqEmpty,15,150,left-30,40);
            IrqBounds(irqHeader,x,9,main,head);
            int chip=shortPage ? 124 : 142;
            IrqBounds(irqChip,1,2,chip,top-2);
            int testX=main-132, guideX=testX-87, reportX=guideX-112;
            IrqBounds(irqStart,testX,(top-36)/2,115,36);
            IrqBounds(irqGuide,guideX,(top-34)/2,78,34);
            IrqBounds(irqReport,reportX,(top-34)/2,104,34);
            int info=(irqBench==null ? guideX : reportX)-chip-21;
            IrqBounds(irqIdentity,chip+5,shortPage ? 3 : 7,info,25);
            IrqBounds(irqEvidence,chip+5,shortPage ? 28 : 34,info-119,19);
            IrqBounds(irqBadge,chip+info-106,shortPage ? 28 : 34,111,19);
            LayoutIrqEvidence();
            IrqBounds(irqHint,chip+5,shortPage ? 47 : 54,shortPage ? info : main-chip-25,20);
            IrqBounds(irqStrip,1,top,main-2,head-top-2);
            irqStatus.SetBounds(irqStrip.ChartX,Theme.S(5),irqStrip.Width-irqStrip.ChartX-Theme.S(14),irqStrip.Height-Theme.S(10));
            IrqBounds(irqRight,x,9+head+gap,main,body);
            IrqBounds(irqMetrics,16,3,Math.Min(374,main-300),tabs);
            IrqBounds(irqLegend,main-283,4,267,tabs-2);
            IrqBounds(irqCores,17,tabs+1,main-34,body-tabs-8);
            IrqBounds(irqBar,x,9+h-bar,main,bar);
            int by=(bar-36)/2;
            IrqBounds(irqBar.Controls["IrqTarget"],15,(bar-32)/2,32,32);
            IrqBounds(irqActionTitle,56,bar/2-22,main-605,22);
            IrqBounds(irqActionDetail,56,bar/2,main-605,21);
            IrqBounds(irqSuggest,main-539,by+1,117,34);
            IrqBounds(irqSelection,main-463,by,180,36);
            IrqBounds(irqClear,main-280,by+3,24,30);
            IrqBounds(irqRestore,main-246,by+1,99,34);
            IrqBounds(irqApply,main-136,by,120,36);
            if (irqCores!=null) UpdateIrqSelection();
        }

        private void LayoutIrqEvidence()
        {
            int width=TextRenderer.MeasureText(irqEvidence.Text,irqEvidence.Font).Width;
            irqEvidence.Width=Math.Max(1,Math.Min(width,irqIdentity.Width-Theme.S(119)));
            irqBadge.Left=irqEvidence.Left+(width==0 ? 0 : irqEvidence.Width+Theme.S(9));
        }

        private const TextFormatFlags IrqFlags=TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine |
            TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;

        private static void IrqTabFace(Graphics g, Rectangle box, bool current)
        {
            if (!current) return;
            using (var tint=new LinearGradientBrush(box,Theme.Card,Col.Lerp(Theme.Card,Theme.Accent,.11f),90f))
                g.FillRectangle(tint,box);
            using (var line=new SolidBrush(Theme.Accent))
                g.FillRectangle(line,box.Left,box.Bottom-Theme.S(2),box.Width,Theme.S(2));
        }

        private void PaintIrqSource(Graphics g, Rectangle r, int index, bool current, string text)
        {
            r.Width--;
            r.Height--;
            if (r.Width < 1 || r.Height < 1) return;
            int cut=Math.Max(1,Math.Min(Theme.S(9),Math.Min(r.Width,r.Height)/3));
            var fill=current ? Col.Lerp(Theme.Card,Theme.Accent,.12f) : Col.Lerp(Theme.Card,Theme.Inset,.5f);
            var edge=current ? Col.Lerp(Theme.Stroke,Theme.Accent,.75f) : Theme.Stroke;
            DsPaint.TechFrame(g,r,cut,fill,edge);
            if (current)
                using (var accent=new Pen(Theme.Accent,DsSpace.Line(2)))
                    g.DrawLine(accent,r.Right-cut,r.Top,r.Right,r.Top+cut);

            Color ink=current ? Theme.Accent : irqSources.Enabled ? Theme.Dim : Theme.Faint;
            string count=index==0 ? (irqInventory==null ? "—" : irqInventory.Devices.Count.ToString())
                : irqObservation==null ? "—" : irqObservation.Grid.Drivers.Count.ToString();
            Font labelFont=Theme.UI(9.1f,true), badgeFont=Theme.UI(7.7f,true);
            int badgeWidth=Math.Max(Theme.S(23),DsPaint.BadgeWidth(g,count,badgeFont));
            int gap=Theme.S(6), available=r.Width-badgeWidth-gap-Theme.S(16);
            if (available < 1) return;
            int labelWidth=TextRenderer.MeasureText(g,text,labelFont).Width;
            if (labelWidth>available)
            {
                labelFont=Theme.UI(8.1f,true);
                labelWidth=TextRenderer.MeasureText(g,text,labelFont).Width;
            }
            labelWidth=Math.Min(available,labelWidth);
            int x=r.Left+(r.Width-labelWidth-gap-badgeWidth)/2, badgeHeight=Theme.S(18);
            TextRenderer.DrawText(g,text,labelFont,new Rectangle(x,r.Top,labelWidth,r.Height),ink,IrqFlags);
            var badge=new Rectangle(x+labelWidth+gap,r.Top+(r.Height-badgeHeight)/2,badgeWidth,badgeHeight);
            DsPaint.Badge(g,badge,count,badgeFont,current);
        }

        private void PaintIrqMetric(Graphics g, Rectangle r, int index, bool current, string text)
        {
            IrqTabFace(g,r,current);
            Color ink=current ? Theme.Accent : irqMetrics.Enabled ? Theme.Dim : Theme.Faint;
            IrqArt.Draw(g,index==0 ? "gauge" : index==1 ? "pulse" : "bars",
                new Rectangle(r.Left+Theme.S(8),r.Top+(r.Height-Theme.S(16))/2,Theme.S(16),Theme.S(16)),ink);
            r.X+=Theme.S(31);
            r.Width-=Theme.S(33);
            var font=Theme.UI(9.8f,true);
            if (TextRenderer.MeasureText(g,text,font,new Size(int.MaxValue,int.MaxValue),IrqFlags).Width>r.Width) font=Theme.UI(8.2f,true);
            TextRenderer.DrawText(g,text,font,r,ink,IrqFlags);
        }

        private void PaintIrqLegend(Graphics g, Rectangle r)
        {
            bool dpc=irqCores.Metric==2;
            int x=r.Right;
            var font=Theme.UI(8f,false);
            Action<string,Color,bool> item=(text,ink,check) =>
            {
                int w=TextRenderer.MeasureText(g,text,font,new Size(int.MaxValue,int.MaxValue),IrqFlags).Width+Theme.S(2);
                x-=w;
                TextRenderer.DrawText(g,text,font,new Rectangle(x,r.Y,w,r.Height),Theme.Dim,IrqFlags);
                x-=Theme.S(17);
                if (check) IrqArt.Draw(g,"check",new Rectangle(x,(r.Height-Theme.S(13))/2,Theme.S(13),Theme.S(13)),ink);
                else using (var b=new SolidBrush(ink)) g.FillEllipse(b,x+Theme.S(5),r.Height/2-Theme.S(3),Theme.S(6),Theme.S(6));
                x-=Theme.S(12);
            };
            if (irqCores.Mask!=0 || (irqCores.Editable && irqObservation!=null)) item(AutoText("已选","Selected"),Theme.Accent,true);
            if (irqRecommended>=0) item(AutoText("建议","Suggested"),Theme.Accent,false);
            if (dpc ? irqCores.HasDpcPeak : irqCores.HasIsrPeak)
                item(dpc ? AutoText("DPC 峰值","Peak DPC") : AutoText("ISR 峰值","Peak ISR"),dpc ? IrqArt.Blue : IrqArt.Amber,false);
        }

        private void DrawIrqItem(object sender, DrawItemEventArgs e)
        {
            if (e.Index<0 || e.Index>=irqList.Items.Count) return;
            var item=irqList.Items[e.Index];
            var device=item as IrqEndpoint;
            bool selected=(e.State & DrawItemState.Selected)!=0;
            bool locked=device==null || device.Device.IsPinned || !IrqPolicy.CanManuallyAssign(device);
            var g=e.Graphics;
            var row=e.Bounds;
            var state=g.Save();
            g.SmoothingMode=SmoothingMode.AntiAlias;
            Color ink=selected ? Theme.Accent : Theme.Dim;
            using (var normal=new SolidBrush(Theme.Card)) g.FillRectangle(normal,row);
            if (selected)
            {
                var box=new Rectangle(row.Left,row.Top,row.Width-1,row.Height-2);
                using(var path=Theme.TechPath(box,Theme.S(8)))
                using(var bg=new LinearGradientBrush(box,Col.Lerp(Theme.Card,Theme.Accent,.18f),Col.Lerp(Theme.Card,Theme.Accent,.075f),0f))
                    g.FillPath(bg,path);
                using(var mark=new SolidBrush(ink)) g.FillRectangle(mark,row.Left,row.Top,Theme.S(2),row.Height-Theme.S(8));
            }
            int center=row.Y+row.Height/2;
            var icon=new Rectangle(row.Left+Theme.S(11),center-Theme.S(15),Theme.S(30),Theme.S(30));
            DsPaint.TechFrame(g,icon,Theme.S(6),Col.Lerp(Theme.Card,ink,selected ? .16f : .07f),
                Col.Lerp(Theme.Card,ink,selected ? .42f : .22f));
            IrqArt.Draw(g,IrqArt.Symbol(device),Rectangle.Inflate(icon,-Theme.S(6),-Theme.S(6)),ink);
            if (locked || selected)
                IrqArt.Draw(g,selected ? "next" : "lock",new Rectangle(row.Right-Theme.S(21),center-Theme.S(7),Theme.S(13),Theme.S(14)),
                    selected ? Theme.Accent : Theme.Faint);
            string title=device==null ? (string)item : device.DifferentDisplayName
                ? "PnP "+device.Device.Name+AutoText("  ·  名称不一致","  ·  Name mismatch") : device.Device.Name;
            string detail="";
            if (device!=null)
            {
                detail=string.IsNullOrEmpty(device.Image) ? device.Device.Service : device.Image;
                if (device.Device.IsPinned) detail+="  ·  CPU "+InterruptCpuSet.FormatMask(device.Device.Mask);
            }
            else if (irqObservation!=null)
            {
                IrqCounts[] cells;
                if (irqObservation.Grid.Drivers.TryGetValue(title,out cells))
                {
                    var totals=IrqCounts.Sum(cells);
                    detail="ISR "+totals.Isr.ToString("N0")+"    DPC "+totals.Dpc.ToString("N0");
                }
            }
            var line=new Rectangle(row.X+Theme.S(51),center-Theme.S(21),row.Width-Theme.S(78),Theme.S(21));
            TextRenderer.DrawText(g,title,Theme.UI(9.1f,true),line,selected ? Theme.Accent : Theme.Fg,IrqFlags);
            line.Y+=Theme.S(21);
            TextRenderer.DrawText(g,detail,Theme.UI(8f,false),line,ink,IrqFlags);
            g.Restore(state);
        }

        private string IrqSuggestionText()
        {
            var load=irqObservation==null ? null : irqObservation.Load;
            if (irqRecommended<0 || load==null || irqRecommended>=load.Length) return "";
            string text=AutoText("负载 ","Load ")+load[irqRecommended].Value.ToString("F0")+"%";
            foreach(ulong core in CpuTopology.PhysicalCoreMasks())
            {
                if ((core & (1UL<<irqRecommended))==0 || CpuTopology.CountSetBits(core)!=2) continue;
                for(int i=0;i<load.Length;i++)
                    if(i!=irqRecommended && (core & (1UL<<i))!=0 && load[i].HasValue)
                        return text+"   ·   "+AutoText("同核线程 ","SMT sibling ")+load[i].Value.ToString("F0")+"%";
            }
            return text;
        }
    }
}
