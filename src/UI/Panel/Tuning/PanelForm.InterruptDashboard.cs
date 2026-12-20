using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace PaviseApp
{
    internal partial class PanelForm
    {
        private RoundPanel irqHeader, irqBar;
        private DBPanel irqChip;
        private LibrarySearchSurface irqSearchBox;
        private TextBox irqSearch;
        private Label irqActionTitle, irqActionDetail, irqEmpty;
        private PillButton irqGuide, irqClear, irqClearSearch;
        private string irqSymbol;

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
            irqGuide=IrqButton(irqHeader,"IrqGuide",PanelText("使用教程","Guide","Guia"),ShowIrqGuide);
            irqStatus=IrqLabel(irqHeader,"",9f,false);
            irqStatus.Name="IrqStatus";
            irqStatus.BackColor=Theme.Card;

            irqRight=MakeConsolePanel(pageIrq,0,0,1,1,false);
            irqRight.Name="IrqDistribution";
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
            irqRestore=IrqButton(irqBar,"IrqRestore",AutoText("恢复原值","Restore"),() => IrqChange(true),"undo");
            irqApply=IrqButton(irqBar,"IrqApply",AutoText("应用分配","Apply"),() => IrqChange(false),"arrow",true);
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
            int head=shortPage ? 104 : 118, top=shortPage ? 71 : 81;
            int body=h-head-bar-2*gap;
            IrqBounds(irqLeft,18,9,left,h);
            IrqBounds(irqTitle,43,10,left-145,33);
            irqTitle.Text=TextRenderer.MeasureText(irqTitle.AccessibleName,irqTitle.Font).Width>irqTitle.Width
                ? Lang.T("v20.advanced.nav.irq") : irqTitle.AccessibleName;
            IrqBounds(irqReload,left-100,11,90,31);
            IrqBounds(irqSearchBox,14,51,left-28,34);
            irqSearch.SetBounds(Theme.S(34),(irqSearchBox.Height-irqSearch.Height)/2,Theme.S(left-96),irqSearch.Height);
            IrqBounds(irqClearSearch,left-59,4,25,26);
            IrqBounds(irqHost,10,94,left-16,h-105);
            IrqBounds(irqEmpty,15,101,left-30,40);
            IrqBounds(irqHeader,x,9,main,head);
            int chip=shortPage ? 124 : 142;
            IrqBounds(irqChip,1,2,chip,top-2);
            int guideX=main-95;
            IrqBounds(irqGuide,guideX,(top-34)/2,78,34);
            int info=guideX-chip-21;
            IrqBounds(irqIdentity,chip+5,shortPage ? 3 : 7,info,25);
            IrqBounds(irqEvidence,chip+5,shortPage ? 28 : 34,info-119,19);
            IrqBounds(irqBadge,chip+info-106,shortPage ? 28 : 34,111,19);
            LayoutIrqEvidence();
            IrqBounds(irqHint,chip+5,shortPage ? 47 : 54,info,20);
            IrqBounds(irqStatus,17,top+2,main-34,head-top-8);
            IrqBounds(irqRight,x,9+head+gap,main,body);
            IrqBounds(irqCores,17,10,main-34,body-18);
            IrqBounds(irqBar,x,9+h-bar,main,bar);
            int by=(bar-36)/2;
            IrqBounds(irqBar.Controls["IrqTarget"],15,(bar-32)/2,32,32);
            IrqBounds(irqActionTitle,56,bar/2-22,main-605,22);
            IrqBounds(irqActionDetail,56,bar/2,main-605,21);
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

        private void DrawIrqItem(object sender, DrawItemEventArgs e)
        {
            if (e.Index<0 || e.Index>=irqList.Items.Count) return;
            var device=irqList.Items[e.Index] as IrqEndpoint;
            if (device==null) return;
            bool selected=(e.State & DrawItemState.Selected)!=0;
            bool locked=device.Device.IsPinned || !IrqPolicy.CanManuallyAssign(device);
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
            string title=device.DifferentDisplayName
                ? "PnP "+device.Device.Name+AutoText("  ·  名称不一致","  ·  Name mismatch") : device.Device.Name;
            string detail=string.IsNullOrEmpty(device.Image) ? device.Device.Service : device.Image;
            if (device.Device.IsPinned) detail+="  ·  CPU "+InterruptCpuSet.FormatMask(device.Device.Mask);
            var line=new Rectangle(row.X+Theme.S(51),center-Theme.S(21),row.Width-Theme.S(78),Theme.S(21));
            TextRenderer.DrawText(g,title,Theme.UI(9.1f,true),line,selected ? Theme.Accent : Theme.Fg,IrqFlags);
            line.Y+=Theme.S(21);
            TextRenderer.DrawText(g,detail,Theme.UI(8f,false),line,ink,IrqFlags);
            g.Restore(state);
        }
    }
}
