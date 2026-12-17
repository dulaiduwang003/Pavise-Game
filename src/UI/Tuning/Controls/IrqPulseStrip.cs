using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace PaviseApp
{
    internal sealed class IrqPulseStrip : Control
    {
        private IrqCounts[] cells;
        private IrqCounts totals;
        private bool isrKnown, dpcKnown, module;
        private double seconds;
        private long maximum;
        internal bool ShowChart;
        private static int S(int value) { return Theme.S(value); }

        internal IrqPulseStrip()
        {
            DoubleBuffered = true;
            SetStyle(ControlStyles.ResizeRedraw,true);
            AccessibleRole = AccessibleRole.Graphic;
        }

        internal void Bind(IrqCounts[] values, bool isr, bool dpc, bool driver, double duration)
        {
            cells = values;
            isrKnown = cells != null && isr;
            dpcKnown = cells != null && dpc;
            module = driver;
            seconds = duration;
            totals = cells == null ? new IrqCounts() : IrqCounts.Sum(cells);
            maximum = 0;
            if (cells != null)
                foreach (var item in cells)
                    maximum = Math.Max(maximum,Math.Max(isrKnown ? item.Isr : 0, dpcKnown ? item.Dpc : 0));
            AccessibleName = "ISR " + Summary(isrKnown,totals.Isr,totals.IsrTicks) + "   " +
                (module ? "DPC " : Lang.Text("DPC 驱动关联 ", "DPC by driver ")) + Summary(dpcKnown,totals.Dpc,totals.DpcTicks);
            Invalidate();
        }

        private static string Summary(bool known, long count, long ticks)
        {
            return known ? count.ToString("N0") + " · " + IrqCounts.Milliseconds(ticks).ToString("N2") + " ms" : "—";
        }

        private const TextFormatFlags Flags = TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter |
            TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding;
        private static int Measure(Graphics g, string text, Font font)
        {
            return TextRenderer.MeasureText(g,text,font,new Size(int.MaxValue,int.MaxValue),Flags).Width;
        }

        private void DrawValue(Graphics g, int x, int w, bool first)
        {
            Color ink = first ? IrqArt.Amber : IrqArt.Blue;
            bool known = first ? isrKnown : dpcKnown;
            int mid = Height*43/100, start = x+S(16), end = x+w-S(16);
            using(var dot = new SolidBrush(ink)) g.FillEllipse(dot,start,mid-S(12),S(6),S(6));
            var title = new Rectangle(start+S(12),mid-S(20),S(34),S(21));
            TextRenderer.DrawText(g,first ? "ISR" : "DPC",Theme.UI(9.3f,true),title,ink,Flags);
            string caption = module ? Lang.Text("驱动模块", "Driver modules") :
                first ? Lang.Text("设备中断", "Device interrupts") : Lang.Text("驱动关联", "Driver association");
            title.X += S(first ? 29 : 35);
            title.Width = end-title.X;
            TextRenderer.DrawText(g,caption,Theme.UI(8f,false),title,Theme.Dim,Flags);
            string n = known ? (first ? totals.Isr : totals.Dpc).ToString("N0") : "—";
            string time = known ? IrqCounts.Milliseconds(first ? totals.IsrTicks : totals.DpcTicks).ToString("N2")+" ms" : "";
            var tf = Theme.UI(8f,false);
            int tw = Measure(g,time,tf)+S(2);
            int available = end-start-tw-S(7);
            float size = Height < S(70) ? 14 : 16;
            while (size > 9 && Measure(g,n,Theme.UI(size,true)) > available) size--;
            int h = Math.Min(S(32),Height-mid);
            var nf = Theme.UI(size,true);
            int nw = Measure(g,n,nf);
            if (nw > available) { available = end-start; time = ""; }
            TextRenderer.DrawText(g,n,nf,new Rectangle(start,mid,available,h),known ? Theme.Fg : Theme.Faint,Flags);
            string unit = Lang.Text("次","events");
            if (known && nw+S(4)+Measure(g,unit,tf) <= available)
                TextRenderer.DrawText(g,unit,tf,new Rectangle(start+nw+S(4),mid+S(3),available-nw-S(4),h),Theme.Dim,Flags);
            TextRenderer.DrawText(g,time,tf,new Rectangle(end-tw,mid+S(3),tw,h),Theme.Dim,Flags | TextFormatFlags.Right);
        }

        private void DrawChart(Graphics g, Rectangle box)
        {
            if (cells == null || cells.Length == 0 || (!isrKnown && !dpcKnown)) return;
            int count = cells.Length, top = S(25), bottom = Height-S(19);
            if (bottom <= top || box.Width <= 0) return;
            var caption = new Rectangle(box.Left,S(3),box.Width,S(21));
            var font = Theme.UI(8f,false);
            string duration = seconds.ToString("0.#")+" s   "+Lang.Text("采样窗口","Capture window");
            int tw = Measure(g,duration,font);
            TextRenderer.DrawText(g,duration,font,caption,Theme.Dim,Flags | TextFormatFlags.Right);
            caption.Width = Math.Max(1,caption.Width-tw-S(6));
            TextRenderer.DrawText(g,Lang.Text("各核事件次数","Events by CPU"),font,caption,Theme.Dim,Flags);
            using(var line = new Pen(Theme.StrokeHi)) g.DrawLine(line,box.Left,bottom,box.Right,bottom);
            // Preserve logical CPU indices. If two bars no longer fit, the grid still
            // provides all individual values, without mixing neighbouring processors.
            if (box.Width < 2*count) return;
            int interval=1;
            while ((long)interval*box.Width < (long)S(32)*count) interval*=2;
            using(var track = new SolidBrush(Col.Lerp(Theme.Card,Theme.Stroke,.47f)))
            using(var a = new SolidBrush(IrqArt.Amber))
            using(var b = new SolidBrush(IrqArt.Blue))
            for(int i=0;i<count;i++)
            {
                int left=box.Left+i*box.Width/count, dx=box.Left+(i+1)*box.Width/count-left;
                int w=Math.Max(1,(dx-Math.Min(S(4),dx-2))/2);
                int x=left+dx/2-w;
                g.FillRectangle(track,x,top,w*2,bottom-top);
                if (isrKnown && cells[i].Isr>0)
                {
                    int h=Math.Max(1,(int)Math.Round((bottom-top)*(double)cells[i].Isr/maximum));
                    g.FillRectangle(a,x, bottom-h,w,h);
                }
                if (dpcKnown && cells[i].Dpc>0)
                {
                    int h=Math.Max(1,(int)Math.Round((bottom-top)*(double)cells[i].Dpc/maximum));
                    g.FillRectangle(b,x+w,bottom-h,w,h);
                }
                if (i == count-1 || (i%interval == 0 && (count-1-i)*(long)box.Width >= (long)S(21)*count))
                {
                    int cx=Math.Max(box.Left+S(6),Math.Min(box.Right-S(8),x+w));
                    TextRenderer.DrawText(g,i.ToString(),Theme.Mono(7.1f),new Rectangle(cx-S(13),bottom,S(26),Height-bottom),
                        Theme.Dim,Flags | TextFormatFlags.HorizontalCenter);
                }
            }
        }

        internal int ChartX { get { return Width/4*2 + S(18); } }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if (Width<S(300) || Height<S(40)) return;
            var g=e.Graphics;
            int part=Width/4;
            using(var pen=new Pen(Theme.Stroke))
            {
                g.DrawLine(pen,0,0,Width,0);
                for(int x=part;x<=part*2;x+=part) g.DrawLine(pen,x,S(12),x,Height-S(12));
            }
            DrawValue(g,0,part,true);
            DrawValue(g,part,part,false);
            if (ShowChart) DrawChart(g,new Rectangle(ChartX,0,Width-ChartX-S(20),Height));
        }
    }
}
