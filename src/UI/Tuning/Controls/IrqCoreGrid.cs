using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace PaviseApp
{
    // 中断选核专用。物理核只负责分组，命中、选择和中断计数始终按逻辑处理器。
    internal sealed class IrqCoreGrid : Control
    {
        private const int Columns = 8, Rows = 4;
        private sealed class Group
        {
            internal int[] Cpus;
            internal Rectangle Bounds;
            internal int Ordinal;
        }
        private sealed class Band
        {
            internal string Title, Summary;
            internal readonly List<Group> Groups = new List<Group>();
            internal bool Smt;
            internal string Kind;
        }
        private sealed class Row
        {
            internal Band Band;
            internal int Size;
            internal readonly List<Group> Groups = new List<Group>();
        }

        private readonly List<Row> rows = new List<Row>();
        private readonly List<int> order = new List<int>();
        private Rectangle[] tiles = new Rectangle[0];
        private double?[] load;
        private IrqCounts[] data;
        private bool isrKnown, dpcKnown, module, physical;
        private ulong reserved;
        private int page, focus, hot = -1, suggested;
        private bool keyboard;
        private int metric, heading;
        private long peakIsr, peakDpc;
        private readonly ToolTip tip = new ToolTip { InitialDelay = 180, ReshowDelay = 90, AutoPopDelay = 12000 };
        internal int Metric
        {
            get { return metric; }
            set { if (value >= 0 && value <= 2 && value != metric) { metric = value; Invalidate(); } }
        }
        internal bool HasIsrPeak { get { return peakIsr > 0; } }
        internal bool HasDpcPeak { get { return peakDpc > 0; } }
        private Rectangle previous, next, legend;
        internal Action Changed;
        internal bool Editable { get; private set; }
        internal ulong Mask { get; private set; }
        private static int S(int value) { return Theme.S(value); }
        private static string T(string zh, string en) { return Lang.Text(zh, en); }
        private static bool Has(ulong mask, int cpu) { return cpu >= 0 && cpu < 64 && (mask & (1UL << cpu)) != 0; }

        internal IrqCoreGrid()
        {
            DoubleBuffered = true;
            TabStop = true;
            SetStyle(ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            AccessibleName = T("逻辑核负载和中断分布", "Logical CPU utilization and interrupts");
            AccessibleDescription = T("方向键移动，空格选择，翻页键切换核心组", "Arrows to move, Space to toggle, Page Up or Page Down to navigate");
        }

        internal void Bind(double?[] values, IrqCounts[] cells, bool isr, bool dpc, bool editable, ulong mask,
            bool driver, ulong gameCores, int recommendation)
        {
            int count = values == null ? IrqProcessorTimes.Count() : values.Length;
            load = values;
            data = cells;
            module = driver;
            isrKnown = isr && cells != null && cells.Length == count;
            dpcKnown = dpc && cells != null && cells.Length == count;
            peakIsr = peakDpc = 0;
            if (isrKnown || dpcKnown)
                foreach (var item in data)
                {
                    if (isrKnown) peakIsr = Math.Max(peakIsr,item.Isr);
                    if (dpcKnown) peakDpc = Math.Max(peakDpc,item.Dpc);
                }
            tip.SetToolTip(this,null);
            AccessibleDescription = T("方向键移动，空格选择，翻页键切换核心组", "Arrows to move, Space to toggle, Page Up or Page Down to navigate");
            Editable = editable && count <= 64 && !CpuTopology.MultiGroup;
            Mask = mask;
            reserved = gameCores;
            suggested = recommendation;
            tiles = new Rectangle[count];
            rows.Clear();
            order.Clear();
            BuildRows(count);
            focus = page = 0;
            hot = -1;
            keyboard = false;
            Cursor = Cursors.Default;
            Arrange();
            Invalidate();
        }

        private void BuildRows(int count)
        {
            var cores = CpuTopology.PhysicalCoreMasks();
            ulong seen = 0;
            physical = count > 0 && count <= 64 && !CpuTopology.MultiGroup && CpuTopology.TopologySourcesAgree && !CpuTopology.AllMaskReconciled;
            foreach (ulong core in cores)
            {
                if ((seen & core) != 0 || core == 0 || CpuTopology.CountSetBits(core) > Columns) physical = false;
                seen |= core;
            }
            physical &= seen == CpuTopology.AllMask && seen == (count >= 64 ? ulong.MaxValue : (1UL << count) - 1);
            var all = new Band { Title = physical ? Lang.T("core.band.all") : T("逻辑处理器", "Logical processors") };
            if (!physical)
            {
                // 多处理器组或拓扑未确认时只显示原始逻辑编号，不根据编号猜测 SMT。
                for (int i = 0; i < count; i++) all.Groups.Add(new Group { Cpus = new[] { i } });
                AddBand(all);
                return;
            }
            var perf = new Band { Title = Lang.T("core.band.perf"), Kind = "P" };
            var eff = new Band { Title = Lang.T("core.band.eff"), Kind = "E" };
            bool hybrid = CpuTopology.Hybrid && CpuTopology.CoreTypesConfirmed;
            foreach (ulong core in cores)
            {
                var ids = new List<int>();
                for (int cpu = 0; cpu < count; cpu++) if (Has(core, cpu)) ids.Add(cpu);
                Band band = all;
                if (hybrid && (core & CpuTopology.PerfMask) == core && (core & CpuTopology.EffMask) == 0) band = perf;
                if (hybrid && (core & CpuTopology.EffMask) == core && (core & CpuTopology.PerfMask) == 0) band = eff;
                band.Groups.Add(new Group { Cpus = ids.ToArray() });
                if (ids.Count > 1) band.Smt = true;
            }
            AddBand(perf);
            AddBand(eff);
            AddBand(all);
        }

        private void AddBand(Band band)
        {
            if (band.Groups.Count == 0) return;
            int total = 0, ordinal = 0;
            Row row = null;
            foreach (var group in band.Groups)
            {
                if (row == null || row.Size + group.Cpus.Length > Columns)
                {
                    row = new Row { Band = band };
                    rows.Add(row);
                }
                group.Ordinal = ordinal++;
                row.Groups.Add(group);
                row.Size += group.Cpus.Length;
                total += group.Cpus.Length;
                order.AddRange(group.Cpus);
            }
            band.Summary = physical ? Lang.F(band.Smt ? "core.band.meta.smt" : "core.band.meta.solo", band.Groups.Count, total)
                : total + T(" 逻辑核 · 物理拓扑未确认", " logical CPUs · physical topology unconfirmed");
        }

        internal IEnumerable<int> Selection()
        {
            for (int i = 0; i < 64; i++) if (Has(Mask, i)) yield return i;
        }

        internal void SelectOnly(int cpu)
        {
            if (!Editable || cpu < 0 || cpu >= tiles.Length) return;
            Mask = 1UL << cpu;
            MoveTo(order.IndexOf(cpu));
            if (Changed != null) Changed();
        }

        internal void ClearSelection()
        {
            if (!Editable || Mask == 0) return;
            Mask = 0;
            if (Changed != null) Changed();
            Invalidate();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) tip.Dispose();
            base.Dispose(disposing);
        }

        private void Toggle(int cpu)
        {
            if (cpu < 0 || cpu >= tiles.Length) return;
            focus = order.IndexOf(cpu);
            if (Editable)
            {
                Mask ^= 1UL << cpu;
                if (Changed != null) Changed();
            }
            Invalidate();
        }

        private int PageCount { get { return (rows.Count + Rows - 1) / Rows; } }
        private int StartRow { get { return page * Rows; } }
        private int EndRow { get { return Math.Min(rows.Count, StartRow + Rows); } }

        private void ChangePage(int index)
        {
            if (index < 0 || index >= PageCount || page == index) return;
            page = index;
            tip.SetToolTip(this,null);
            hot = -1;
            focus = order.IndexOf(rows[StartRow].Groups[0].Cpus[0]);
            Arrange();
            Invalidate();
        }

        private void MoveTo(int index)
        {
            if (index < 0 || index >= order.Count) return;
            int remaining = index;
            int row = 0;
            while (remaining >= rows[row].Size) remaining -= rows[row++].Size;
            ChangePage(row / Rows);
            focus = index;
            hot = -1;
            Invalidate();
        }

        private void MoveRow(int offset)
        {
            int column = focus, row = 0;
            while (column >= rows[row].Size) column -= rows[row++].Size;
            if (row + offset < 0 || row + offset >= rows.Count) return;
            int start = focus - column + (offset > 0 ? rows[row].Size : -rows[row - 1].Size);
            MoveTo(start + Math.Min(column, rows[row + offset].Size - 1));
        }

        protected override bool IsInputKey(Keys key)
        {
            return key == Keys.Left || key == Keys.Right || key == Keys.Up || key == Keys.Down
                || key == Keys.PageUp || key == Keys.PageDown || base.IsInputKey(key);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (order.Count == 0) { base.OnKeyDown(e); return; }
            keyboard = true;
            hot = -1;
            switch (e.KeyCode)
            {
                case Keys.Left: MoveTo(focus - 1); break;
                case Keys.Right: MoveTo(focus + 1); break;
                case Keys.Up: MoveRow(-1); break;
                case Keys.Down: MoveRow(1); break;
                case Keys.PageDown: ChangePage(page + 1); break;
                case Keys.PageUp: ChangePage(page - 1); break;
                case Keys.Space: Toggle(order[focus]); break;
                default: base.OnKeyDown(e); return;
            }
            tip.SetToolTip(this,null);
            AccessibleDescription = Details(order[focus]);
            e.SuppressKeyPress = true;
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            if (e.Delta != 0) ChangePage(page + (e.Delta > 0 ? -1 : 1));
        }

        private int Hit(Point p)
        {
            for (int r = StartRow; r < EndRow; r++)
                foreach (var group in rows[r].Groups)
                    foreach (int cpu in group.Cpus)
                        if (tiles[cpu].Contains(p)) return cpu;
            return -1;
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            keyboard = false;
            if (previous.Contains(e.Location)) ChangePage(page - 1);
            else if (next.Contains(e.Location)) ChangePage(page + 1);
            else
            {
                int cpu = Hit(e.Location);
                if (cpu < 0) return;
                Focus();
                keyboard = false;
                Toggle(cpu);
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int cpu = Hit(e.Location);
            Cursor = (Editable && cpu >= 0) || (page > 0 && previous.Contains(e.Location))
                || (page + 1 < PageCount && next.Contains(e.Location)) ? Cursors.Hand : Cursors.Default;
            if (hot != cpu || keyboard)
            {
                keyboard = false;
                hot = cpu;
                tip.SetToolTip(this,cpu < 0 || (load == null && data == null) ? null : Details(cpu));
                Invalidate();
            }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            tip.SetToolTip(this,null);
            hot = -1;
            Invalidate();
        }

        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); keyboard = true; Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
        protected override void OnResize(EventArgs e) { base.OnResize(e); Arrange(); }

        private const TextFormatFlags BaseFlags = TextFormatFlags.SingleLine | TextFormatFlags.NoPadding |
            TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis;
        private const TextFormatFlags Center = TextFormatFlags.HorizontalCenter;
        private const TextFormatFlags RightSide = TextFormatFlags.Right;
        private static void TextAt(Graphics g, string s, Font font, Rectangle bounds, Color ink, TextFormatFlags side = TextFormatFlags.Left)
        {
            if (bounds.Width > 0 && bounds.Height > 0)
                TextRenderer.DrawText(g, s, font, bounds, ink, BaseFlags | side);
        }

        private static int TextWidth(Graphics g, string s, Font font)
        {
            return TextRenderer.MeasureText(g, s, font, new Size(int.MaxValue, int.MaxValue),
                TextFormatFlags.SingleLine | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix).Width;
        }

        private bool NewBand(int row) { return row == StartRow || rows[row - 1].Band != rows[row].Band; }

        private void Arrange()
        {
            if (rows == null || rows.Count == 0 || Width <= 0 || Height <= 0) return;
            Array.Clear(tiles,0,tiles.Length);
            int lines = EndRow-StartRow, captions = 0, paired = 0, columns = 1;
            for (int r=StartRow;r<EndRow;r++)
            {
                if (NewBand(r)) captions++;
                if (rows[r].Band.Smt) paired++;
                columns = Math.Max(columns,rows[r].Size);
            }
            if (rows.Count > 1) columns = Columns;
            else columns = Math.Max(4,columns);
            bool compact = Height < S(285);
            int gap = S(compact ? 5 : 7), rail = S(compact ? 10 : 12);
            heading = S(compact ? 25 : 31);
            int foot = PageCount > 1 ? S(23) : 1;
            int height = Math.Min(S(97),(Height-foot-captions*heading-paired*rail-lines*gap)/lines);
            int y=0;
            for(int r=StartRow;r<EndRow;r++)
            {
                Row row=rows[r];
                if (NewBand(r)) y+=heading;
                int x=0, above=row.Band.Smt ? rail : 0;
                foreach(var group in row.Groups)
                {
                    int left=x*(Width+gap)/columns;
                    foreach(int cpu in group.Cpus)
                    {
                        int a=x*(Width+gap)/columns;
                        int b=(++x)*(Width+gap)/columns-gap;
                        tiles[cpu]=new Rectangle(a,y+above,b-a,height);
                    }
                    group.Bounds=new Rectangle(left,y,x*(Width+gap)/columns-gap-left,height+above);
                }
                y+=height+above+gap;
            }
            previous=next=Rectangle.Empty;
            legend=new Rectangle(0,Height-foot,Width,foot);
            if (PageCount > 1)
            {
                legend.Width -= S(120);
                previous = new Rectangle(legend.Right,legend.Top,S(30),foot);
                next = new Rectangle(Width-S(30),legend.Top,S(30),foot);
            }
        }


        private static void Plate(Graphics g, Rectangle bounds, Color fill, Color edge, bool lit)
        {
            bounds.Width--; bounds.Height--;
            if (bounds.Width < 2 || bounds.Height < 2) return;
            using (var path = Theme.TechPath(bounds, S(5)))
            {
                if (lit)
                    using (var glow = new Pen(Col.Alpha(edge, Theme.LightMode ? 27 : 45), S(4)))
                        g.DrawPath(glow, path);
                using (var brush = new SolidBrush(fill)) g.FillPath(brush, path);
                using (var pen = new Pen(edge, lit ? Math.Max(1.3f, S(2) * .75f) : 1f)) g.DrawPath(pen, path);
            }
        }

        private string Details(int cpu)
        {
            string details = "CPU " + cpu + "   " + T("全机负载 ", "CPU load ") +
                (load != null && load[cpu].HasValue ? load[cpu].Value.ToString("F1")+"%" : "—") +
                "    ISR " + (isrKnown ? data[cpu].Isr.ToString("N0") : "—") +
                "    " + (module ? "DPC " : T("DPC 驱动关联 ", "DPC by driver ")) + (dpcKnown ? data[cpu].Dpc.ToString("N0") : "—");
            if (Has(reserved,cpu)) details += T("     游戏预留", "     Game reserved");
            if (cpu == suggested) details += T("     建议核心", "     Suggested");
            return details;
        }

        private void DrawBand(Graphics g, Row row)
        {
            int top = row.Groups[0].Bounds.Top-heading;
            Color color = row.Band.Kind == "E" ? IrqArt.Blue : Theme.Accent;
            var tag = new Rectangle(0,top+(heading-S(16))/2,S(18),S(16));
            Plate(g,tag,Col.Lerp(Theme.Card,color,.18f),Theme.Card,false);
            TextAt(g,row.Band.Kind ?? (physical ? "C" : "L"),Theme.UI(8f,true),tag,color,Center);
            var font = Theme.UI(9.6f,true);
            int width = TextWidth(g,row.Band.Title,font);
            var area = new Rectangle(S(24),top,width+S(2),heading);
            TextAt(g,row.Band.Title,font,area,Theme.Fg);
            var dim = Theme.UI(8.2f,false);
            int divider = area.Right+S(9), y=top+heading/2;
            int left = divider+S(10);
            int end = left+TextWidth(g,row.Band.Summary,dim)+S(14);
            using(var pen=new Pen(Theme.StrokeHi)) g.DrawLine(pen,divider,y-S(6),divider,y+S(6));
            TextAt(g,row.Band.Summary,dim,new Rectangle(left,top,Width-left,heading),Theme.Dim);
            if (end < Width) using (var line=new Pen(Theme.Stroke)) g.DrawLine(line,end,y,Width,y);
        }

        private void DrawGroup(Graphics g, Group group, string kind)
        {
            var r=group.Bounds;
            if (group.Cpus.Length>1)
            {
                int h=tiles[group.Cpus[0]].Top-r.Top, mid=r.Left+r.Width/2, y=r.Top+h/2;
                int inset=Math.Max(S(14),r.Width/(group.Cpus.Length*2));
                using (var line=new Pen(Theme.StrokeHi))
                {
                    foreach(int side in new[]{-1,1})
                    {
                        int x=side<0 ? r.Left+inset : r.Right-inset;
                        g.DrawLine(line,x,y,x,r.Top+h-1);
                        g.DrawLine(line,x,y,mid+side*S(14),y);
                    }
                }
                TextAt(g,(kind ?? "C")+group.Ordinal,Theme.Mono(7.1f),new Rectangle(mid-S(14),y-S(8),S(28),S(16)),Theme.Dim,Center);
            }
            foreach (int cpu in group.Cpus) DrawCpu(g,cpu);
        }

        private void DrawCpu(Graphics g, int cpu)
        {
            Rectangle r=tiles[cpu];
            if (r.Width < S(20) || r.Height < S(12)) return;
            bool chosen=Has(Mask,cpu), hover=cpu==hot;
            bool peak=metric == 2 ? peakDpc>0 && data[cpu].Dpc==peakDpc : peakIsr>0 && data[cpu].Isr==peakIsr;
            Color highlight=metric==2 ? IrqArt.Blue : IrqArt.Amber;
            Color accent=chosen || hover ? Theme.Accent : peak ? highlight : Theme.StrokeHi;
            Color fill=Col.Lerp(Theme.Card,Theme.Bg,.45f);
            if (chosen || hover || peak) fill=Col.Lerp(fill,accent,hover ? .19f : .12f);
            Plate(g,r,fill,accent,false);
            Color ink=chosen ? Theme.Accent : peak ? highlight : Theme.Fg;
            bool empty=load==null && data==null;
            bool known=metric==0 ? load!=null && load[cpu].HasValue : metric==1 ? isrKnown : dpcKnown;
            string id="CPU "+cpu;
            if (empty) TextAt(g,id,Theme.UI(9.7f,true),r,chosen || hover ? Theme.Accent : Theme.Dim,Center);
            else
            {
                double ratio=0;
                string text="—";
                if (known)
                {
                    if (metric==0)
                    {
                        double percent = Math.Round(load[cpu].Value,MidpointRounding.AwayFromZero);
                        ratio=percent/100;
                        text=percent.ToString("F0")+"%";
                    }
                    else
                    {
                        long n=metric==1 ? data[cpu].Isr : data[cpu].Dpc;
                        ratio=n/(double)Math.Max(1,metric==1 ? peakIsr : peakDpc);
                        text=n.ToString();
                    }
                }
                int pad=S(8), h=Math.Min(S(31),r.Height-S(8));
                var title=new Rectangle(r.X+pad,r.Y+(r.Height-h)/2-S(4),r.Width-pad*2,h);
                var nf=Theme.UI(10f,true);
                var cf=Theme.UI(8.3f,true);
                if (TextWidth(g,id,cf)+S(4)+TextWidth(g,text,nf)>title.Width)
                {
                    cf=Theme.UI(7.8f,true);
                    nf=Theme.UI(8.7f,true);
                    if (TextWidth(g,id,cf)+S(3)+TextWidth(g,text,nf)>title.Width) id=cpu.ToString();
                }
                int w=TextWidth(g,id,cf)+S(2);
                TextAt(g,id,cf,new Rectangle(title.X,title.Y,w,h),chosen || peak ? ink : Theme.Dim);
                title.X+=w; title.Width-=w;
                TextAt(g,text,nf,title,known ? ink : Theme.Faint,RightSide);
                if (known && r.Height>=S(28))
                {
                    int track=r.Width-2*pad, ticks=Math.Max(1,track/S(5));
                    int lit=ratio<=0 ? 0 : Math.Max(1,(int)Math.Round(ticks*ratio));
                    int y=r.Bottom-Math.Min(S(14),r.Height/4);
                    using (var on=new SolidBrush(chosen ? Theme.Accent : peak || metric==1 ? highlight : IrqArt.Blue))
                    using (var off=new SolidBrush(Theme.Stroke))
                    for(int j=0;j<ticks;j++)
                    {
                        int x=j*track/ticks;
                        g.FillRectangle(j<lit ? on : off,r.Left+pad+x,y,(j+1)*track/ticks-x-Math.Max(1,S(1)),S(3));
                    }
                }
            }
            if (peak)
                using(var dot=new SolidBrush(highlight))
                    g.FillEllipse(dot,r.Left+S(4),r.Top+S(3),S(5),S(5));
            if (suggested==cpu)
                using(var dot=new SolidBrush(Theme.Accent))
                    g.FillEllipse(dot,r.Left+S(peak ? 12 : 4),r.Top+S(3),S(5),S(5));
            if (chosen)
            {
                int x=r.Right-1, y=r.Top;
                using (var brush=new SolidBrush(Theme.Accent))
                    g.FillPolygon(brush,new[] {new Point(x-S(18),y), new Point(x-S(5),y),new Point(x,y+S(5)),new Point(x,y+S(13)),new Point(x-S(7),y+S(13))});
                IrqArt.Draw(g,"check",new Rectangle(x-S(13),y+S(1),S(10),S(10)),Theme.OnAccent);
            }
            if (Focused && keyboard && order[focus]==cpu)
                ControlPaint.DrawFocusRectangle(g,Rectangle.Inflate(r,-S(3),-S(3)),ink,fill);
        }

        private void DrawLegend(Graphics g)
        {
            if(PageCount<=1) return;
            int cpu=hot>=0 ? hot : Focused && keyboard ? order[focus] : -1;
            if (cpu>=0) TextAt(g,Details(cpu),Theme.UI(8.1f,false),legend,Theme.Dim);
            TextAt(g,"‹",Theme.UI(12f,true),previous,page==0 ? Theme.Faint : Theme.Accent,Center);
            TextAt(g,(page+1)+" / "+PageCount,Theme.Mono(9f),
                new Rectangle(previous.Right,previous.Top,next.Left-previous.Right,legend.Height),Theme.Dim,Center);
            TextAt(g,"›",Theme.UI(12f,true),next,page+1==PageCount ? Theme.Faint : Theme.Accent,Center);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if (rows.Count == 0 || Height <= S(100) || Width <= S(160)) return;
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            for (int r = StartRow; r < EndRow; r++)
            {
                Row row = rows[r];
                if (NewBand(r)) DrawBand(g, row);
                foreach (var group in row.Groups) DrawGroup(g, group, row.Band.Kind);
            }
            DrawLegend(g);
        }
    }
}
