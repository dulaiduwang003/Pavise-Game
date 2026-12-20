using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace PaviseApp
{
    // 中断选核专用。物理核只负责分组，命中和选择始终按逻辑处理器。
    internal sealed class IrqCoreGrid : Control
    {
        private sealed class Group
        {
            internal int[] Cpus;
            internal Rectangle Bounds;
            internal bool Cache;
        }
        private sealed class Band
        {
            internal string Title, Summary;
            internal readonly List<Group> Groups = new List<Group>();
            internal bool Smt;
        }
        private sealed class Row
        {
            internal Band Band;
            internal int Size, Top;
            internal readonly List<Group> Groups = new List<Group>();
        }

        private readonly List<Band> bands = new List<Band>();
        private readonly List<Row> rows = new List<Row>();
        private readonly List<int> pageStarts = new List<int>();
        private readonly List<int> order = new List<int>();
        private Rectangle[] tiles = new Rectangle[0];
        private bool physical;
        private int page, focus, hot = -1;
        private bool keyboard;
        private readonly ToolTip tip = new ToolTip { InitialDelay = 180, ReshowDelay = 90, AutoPopDelay = 12000 };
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
            AccessibleName = T("逻辑处理器", "Logical processors");
            AccessibleDescription = T("方向键移动，空格选择，翻页键切换核心组", "Arrows to move, Space to toggle, Page Up or Page Down to navigate");
        }

        internal void Bind(int count, bool editable, ulong mask)
        {
            tip.SetToolTip(this,null);
            AccessibleDescription = T("方向键移动，空格选择，翻页键切换核心组", "Arrows to move, Space to toggle, Page Up or Page Down to navigate");
            Editable = editable && count <= 64 && !CpuTopology.MultiGroup;
            Mask = mask;
            tiles = new Rectangle[count];
            bands.Clear();
            order.Clear();
            BuildBands(count);
            focus = page = 0;
            hot = -1;
            keyboard = false;
            Cursor = Cursors.Default;
            Reflow();
            Invalidate();
        }

        private void BuildBands(int count)
        {
            var cores = CpuTopology.PhysicalCoreMasks();
            ulong seen = 0;
            physical = count > 0 && count <= 64 && !CpuTopology.MultiGroup && CpuTopology.TopologySourcesAgree && !CpuTopology.AllMaskReconciled;
            foreach (ulong core in cores)
            {
                if ((seen & core) != 0 || core == 0 || CpuTopology.CountSetBits(core) > 8) physical = false;
                seen |= core;
            }
            physical &= seen == CpuTopology.AllMask && seen == (count >= 64 ? ulong.MaxValue : (1UL << count) - 1);
            var all = new Band { Title = !physical ? T("逻辑处理器", "Logical processors")
                : CpuTopology.CoreTypesConfirmed ? Lang.T("core.band.all") : T("处理器核心 · 类型未确认", "CPU cores · type unconfirmed") };
            if (!physical)
            {
                // 多处理器组或拓扑未确认时只显示原始逻辑编号，不根据编号猜测 SMT。
                for (int i = 0; i < count; i++) all.Groups.Add(new Group { Cpus = new[] { i } });
                AddBand(all);
                return;
            }
            var perf = new Band { Title = Lang.T("core.band.perf") };
            var eff = new Band { Title = Lang.T("core.band.eff") };
            bool hybrid = CpuTopology.Hybrid && CpuTopology.CoreTypesConfirmed;
            ulong cache = CpuTopology.CacheHeavyMask();
            foreach (ulong core in cores)
            {
                var ids = new List<int>();
                for (int cpu = 0; cpu < count; cpu++) if (Has(core, cpu)) ids.Add(cpu);
                Band band = all;
                if (hybrid && (core & CpuTopology.PerfMask) == core && (core & CpuTopology.EffMask) == 0) band = perf;
                if (hybrid && (core & CpuTopology.EffMask) == core && (core & CpuTopology.PerfMask) == 0) band = eff;
                band.Groups.Add(new Group { Cpus = ids.ToArray(), Cache = (cache & core) != 0 });
                if (ids.Count > 1) band.Smt = true;
            }
            AddBand(perf);
            AddBand(eff);
            AddBand(all);
        }

        private void AddBand(Band band)
        {
            if (band.Groups.Count == 0) return;
            bands.Add(band);
            int total = 0;
            foreach (var group in band.Groups)
            {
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

        private int PageCount { get { return pageStarts.Count; } }
        private int StartRow { get { return PageCount == 0 ? 0 : pageStarts[page]; } }
        private int EndRow { get { return page + 1 < PageCount ? pageStarts[page + 1] : rows.Count; } }

        private int PageForRow(int row)
        {
            int index = 0;
            while (index + 1 < PageCount && pageStarts[index + 1] <= row) index++;
            return index;
        }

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
            ChangePage(PageForRow(row));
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
                tip.SetToolTip(this, cpu >= 0 ? Details(cpu) : null);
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
        protected override void OnResize(EventArgs e) { base.OnResize(e); Reflow(); }

        private const TextFormatFlags BaseFlags = TextFormatFlags.SingleLine | TextFormatFlags.NoPadding |
            TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis;
        private const TextFormatFlags Center = TextFormatFlags.HorizontalCenter;
        private static void TextAt(Graphics g, string s, Font font, Rectangle bounds, Color ink, TextFormatFlags side = TextFormatFlags.Left)
        {
            if (bounds.Width > 0 && bounds.Height > 0)
                TextRenderer.DrawText(g, s, font, bounds, ink, BaseFlags | side);
        }

        private bool NewBand(int row) { return row == StartRow || rows[row - 1].Band != rows[row].Band; }

        // 与核心范围共用卡片尺寸。先按宽度放置完整的物理核，再按可用高度分页。
        private void Reflow()
        {
            rows.Clear();
            pageStarts.Clear();
            hot = -1;
            tip.SetToolTip(this, null);
            int focusRow = 0, position = 0;
            foreach (var band in bands)
            {
                Row row = null;
                int x = 0;
                foreach (var group in band.Groups)
                {
                    int width = CoreMatrix.GroupWidth(group.Cpus.Length);
                    if (row == null || x + width > Width)
                    {
                        row = new Row { Band = band };
                        rows.Add(row);
                        x = 0;
                    }
                    if (focus >= position && focus < position + group.Cpus.Length) focusRow = rows.Count - 1;
                    row.Groups.Add(group);
                    row.Size += group.Cpus.Length;
                    position += group.Cpus.Length;
                    x += width + S(CoreMatrix.GroupGap);
                }
            }
            Paginate(Height - 1);
            if (PageCount > 1) Paginate(Height - S(23));
            page = PageForRow(focusRow);
            Arrange();
        }

        private void Paginate(int available)
        {
            pageStarts.Clear();
            int bottom = 0;
            for (int r = 0; r < rows.Count; r++)
            {
                bool newBand = r == 0 || rows[r].Band != rows[r - 1].Band;
                int top = bottom + (newBand ? S(CoreMatrix.BandGap) + S(CoreMatrix.BandHead) : S(CoreMatrix.RowGap));
                if (r == 0 || top + CoreMatrix.GroupHeight > available)
                {
                    pageStarts.Add(r);
                    top = S(CoreMatrix.BandHead);
                }
                rows[r].Top = top;
                bottom = top + CoreMatrix.GroupHeight;
            }
        }

        private void Arrange()
        {
            Array.Clear(tiles, 0, tiles.Length);
            for (int r = StartRow; r < EndRow; r++)
            {
                int x = 0;
                foreach (var group in rows[r].Groups)
                {
                    group.Bounds = new Rectangle(x, rows[r].Top, CoreMatrix.GroupWidth(group.Cpus.Length), CoreMatrix.GroupHeight);
                    for (int i = 0; i < group.Cpus.Length; i++)
                        tiles[group.Cpus[i]] = CoreMatrix.CellBounds(group.Bounds, i);
                    x = group.Bounds.Right + S(CoreMatrix.GroupGap);
                }
            }
            int foot = PageCount > 1 ? S(23) : 1;
            previous = next = Rectangle.Empty;
            legend = new Rectangle(0, Height - foot, Width, foot);
            if (PageCount > 1)
            {
                legend.Width = Math.Max(0, Width - S(120));
                previous = new Rectangle(legend.Right, legend.Top, S(30), foot);
                next = new Rectangle(Width - S(30), legend.Top, S(30), foot);
            }
        }

        private static string Details(int cpu) { return "CPU " + cpu; }

        private void DrawGroup(Graphics g, Group group, string selectedTag)
        {
            bool any = false;
            foreach (int cpu in group.Cpus) if (Has(Mask, cpu)) { any = true; break; }
            string index = (physical ? "C" : "L") + group.Cpus[0].ToString("00");
            var tag = CoreMatrix.HeadTagFor(false, any, group.Cache, group.Cpus.Length > 1);
            CoreMatrix.DrawGroupHeader(g, group.Bounds, index, tag, selectedTag, group.Cache, any ? 1f : 0f);
            foreach (int cpu in group.Cpus)
            {
                bool chosen = Has(Mask, cpu);
                float amount = chosen ? 1f : hot == cpu && Editable ? .22f : 0f;
                CoreMatrix.DrawLogicalCpu(g, tiles[cpu], cpu, amount, Theme.Accent);
                if (Focused && keyboard && order[focus] == cpu)
                    ControlPaint.DrawFocusRectangle(g, tiles[cpu], Theme.Fg, BackColor);
            }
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
            string selectedTag = Lang.T("schedule.manual.selected");
            for (int r = StartRow; r < EndRow; r++)
            {
                Row row = rows[r];
                if (NewBand(r)) CoreMatrix.DrawBandHeader(g, row.Top - S(CoreMatrix.BandHead), Width, row.Band.Title, row.Band.Summary);
                foreach (var group in row.Groups) DrawGroup(g, group, selectedTag);
            }
            DrawLegend(g);
        }
    }
}
