using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace PaviseApp
{
    internal sealed class CoreMatrix : Control
    {
        private sealed class Cell
        {
            public int Cpu;

            public Rectangle Rect;

            public bool Sibling;
        }

        private sealed class Group
        {
            public int Index;

            public ulong Mask;

            public Rectangle Rect;

            public readonly List<Cell> Cells = new List<Cell>();
        }

        private sealed class Band
        {
            public string Title;

            public string Meta;

            public int TitleY;

            public readonly List<Group> Groups = new List<Group>();
        }

        internal enum HeadTag
        {
            None,
            Exclusive,
            Primary,
            Cache,
            Smt
        }

        private const int CellW = 30;

        private const int CellH = 30;

        private const int GroupPad = 3;

        private const int GroupHead = 15;

        private const int GroupGap = 7;

        private const int RowGap = 7;

        private const int BandHead = 26;

        private const int BandGap = 16;

        private readonly List<Band> bands = new List<Band>();

        private ulong selected;

        private ulong allMask;

        private ulong cacheHeavy;

        private int laidOutFor;

        private readonly Motion[] cellOn = new Motion[64];
        private readonly int[] animatingCells = new int[64];
        private int animatingCount;
        private UiClock.VisibleFrame frames;

        public string PrimaryTag;

        public bool MarkExclusive = true;

        public bool ShowCoreTypeStatus = true;

        private bool editable;

        private int focusCpu;

        private int hoveredCpu = -1;

        private ToolTip cpuTips;

        private ulong acePlacementMask, renderPlacementMask, placementOverlapMask;
        private bool placementRunning;
        private string aceMismatchKey, renderMismatchKey;

        private int CellWpx
        {
            get
            {
                return Theme.S(CellW);
            }
        }

        private int CellHpx
        {
            get
            {
                return Theme.S(CellH);
            }
        }

        public ulong DisabledMask { get; set; }

        public bool ShowDisabledPattern { get; set; }

        internal Func<int, string> CpuHint { get; set; }

        public bool SingleSelection { get; set; }

        public ulong SchedulingGameMask { get; set; }

        public ulong SchedulingIsolationMask { get; set; }

        public bool SchedulingOverlay { get; set; }

        public Color SelectionColor { get; set; }

        internal static Color GameColor
        {
            get
            {
                return Theme.Accent;
            }
        }

        internal static Color IsolationColor
        {
            get
            {
                return Theme.Accent2;
            }
        }

        internal static Color AceMarkerColor { get { return Theme.Fg; } }

        internal static Color RenderMarkerColor { get { return Theme.Green; } }

        internal void SetPlacementMarkers(ulong aceMask, ulong renderMask, bool running, string aceMismatchKey, string renderMismatchKey)
        {
            if (acePlacementMask == aceMask && renderPlacementMask == renderMask && placementRunning == running
                && this.aceMismatchKey == aceMismatchKey && this.renderMismatchKey == renderMismatchKey) return;
            acePlacementMask = aceMask;
            renderPlacementMask = renderMask;
            placementRunning = running;
            this.aceMismatchKey = aceMismatchKey;
            this.renderMismatchKey = renderMismatchKey;
            UpdatePlacementOverlap();
            if (hoveredCpu >= 0) RefreshCpuTip();
            Invalidate();
        }

        private void UpdatePlacementOverlap()
        {
            ulong ace = acePlacementMask & allMask, render = renderPlacementMask & allMask;
            placementOverlapMask = ace & render;
            if (ace == 0 || render == 0 || !TopologyCountsConfirmed) return;
            foreach (ulong core in CpuTopology.PhysicalCoreMasks())
                if ((core & ace) != 0 && (core & render) != 0) placementOverlapMask |= core & allMask;
        }

        internal string PlacementHint(int cpu)
        {
            if ((uint)cpu >= 64) return null;
            ulong bit = 1UL << cpu;
            bool ace = (acePlacementMask & allMask & bit) != 0, render = (renderPlacementMask & allMask & bit) != 0;
            if (!ace && !render) return null;
            var lines = new List<string>(4);
            if (ace)
            {
                lines.Add(Lang.T(placementRunning ? "core.marker.ace.actual" : "core.marker.ace.planned"));
                if (placementRunning && !string.IsNullOrEmpty(aceMismatchKey))
                    lines.Add(Lang.F("core.marker.actual.differs", Lang.T(aceMismatchKey)));
            }
            if (render)
            {
                lines.Add(Lang.T(placementRunning ? "core.marker.render.actual" : "core.marker.render.planned"));
                if (placementRunning && !string.IsNullOrEmpty(renderMismatchKey))
                    lines.Add(Lang.F("core.marker.actual.differs", Lang.T(renderMismatchKey)));
            }
            if ((placementOverlapMask & bit) != 0) lines.Add(Lang.T("core.marker.conflict"));
            return string.Join(Environment.NewLine, lines);
        }

        public ulong Selected
        {
            get
            {
                return selected;
            }
            set
            {
                ulong valueMask = value & allMask;
                if (valueMask != selected)
                {
                    selected = valueMask;
                    SyncCells();
                    Invalidate();
                }
            }
        }

        internal Rectangle FocusedCellBounds
        {
            get
            {
                foreach (Band band in bands)
                {
                    foreach (Group group in band.Groups)
                    {
                        foreach (Cell cell in group.Cells)
                        {
                            if (cell.Cpu == focusCpu)
                            {
                                return cell.Rect;
                            }
                        }
                    }
                }
                return Rectangle.Empty;
            }
        }

        public bool Editable
        {
            get
            {
                return editable;
            }
            set
            {
                editable = value;
                base.TabStop = value;
                Cursor = (value ? Cursors.Hand : Cursors.Default);
            }
        }

        public event Action<ulong> SelectionChanged;

        internal event Action<Rectangle> FocusedCellChanged;

        internal event Action<int> DisabledCpuClicked;

        public CoreMatrix()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
            BackColor = Theme.Bg;
            allMask = CpuTopology.AllMask;
            selected = allMask;
            for (int i = 0; i < 64; i++)
            {
                cellOn[i].Speed = 0.34f;
            }
            SnapCells();
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            frames = new UiClock.VisibleFrame(this, OnFrame);
        }

        protected override void OnVisibleChanged(EventArgs e)
        {
            if (Visible)
            {
                SnapCells();
                Invalidate();
            }
            base.OnVisibleChanged(e);
        }

        protected override void OnHandleDestroyed(EventArgs e)
        {
            if (frames != null) { frames.Dispose(); frames = null; }
            base.OnHandleDestroyed(e);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && cpuTips != null)
            {
                cpuTips.Dispose();
                cpuTips = null;
            }
            base.Dispose(disposing);
        }

        private void OnFrame(object s, EventArgs e)
        {
            if (animatingCount == 0) return;
            for (int i = animatingCount - 1; i >= 0; i--)
            {
                int cpu = animatingCells[i];
                cellOn[cpu].Step();
                if (cellOn[cpu].Value == cellOn[cpu].Target)
                    animatingCells[i] = animatingCells[--animatingCount];
            }
            Invalidate();
        }

        private void SnapCells()
        {
            animatingCount = 0;
            for (int i = 0; i < 64; i++)
            {
                cellOn[i].Set(((selected & (ulong)(1L << i)) != 0) ? 1f : 0f);
            }
        }

        private void SyncCells()
        {
            if (frames == null || !frames.Active || UiClock.Suspended || UiClock.Frozen)
            {
                SnapCells();
                return;
            }
            animatingCount = 0;
            for (int i = 0; i < 64; i++)
            {
                cellOn[i].To(((selected & (ulong)(1L << i)) != 0) ? 1f : 0f);
                if (cellOn[i].Value != cellOn[i].Target) animatingCells[animatingCount++] = i;
            }
            if (animatingCount != 0) UiClock.Wake();
        }

        internal void ShowSelectionImmediately(ulong mask)
        {
            selected = mask & allMask;
            if (SingleSelection && selected != 0) focusCpu = LowestIndex(selected);
            SnapCells();
            Invalidate();
        }

        internal void ToggleSelection(ulong mask)
        {
            if (!Editable || !base.Enabled)
            {
                return;
            }
            mask &= allMask & (~DisabledMask | Selected);
            if (mask != 0)
            {
                if (SingleSelection)
                {
                    mask &= ~DisabledMask;
                    if (mask == 0) return;
                    Selected = mask & (~mask + 1);
                }
                else Selected = (((Selected & mask) == mask) ? (Selected & ~mask) : (Selected | (mask & ~DisabledMask)));
                if (this.SelectionChanged != null)
                {
                    this.SelectionChanged(Selected);
                }
            }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (!Editable || !Enabled || e.Button != MouseButtons.Left)
            {
                return;
            }
            Focus();
            foreach (Band band in bands)
            {
                foreach (Group group in band.Groups)
                {
                    foreach (Cell cell in group.Cells)
                    {
                        if (cell.Rect.Contains(e.Location))
                        {
                            focusCpu = cell.Cpu;
                            SelectCpu(cell.Cpu);
                            return;
                        }
                    }
                    if (group.Rect.Contains(e.Location))
                    {
                        if (DisabledCpuClicked != null && (group.Mask & ~DisabledMask) == 0) SelectCpu(LowestIndex(group.Mask));
                        else ToggleSelection(group.Mask);
                        return;
                    }
                }
            }
        }

        private void SelectCpu(int cpu)
        {
            ulong mask = 1UL << cpu;
            if ((allMask & mask) == 0) return;
            if ((DisabledMask & mask) != 0 && DisabledCpuClicked != null)
            {
                DisabledCpuClicked(cpu);
                return;
            }
            ToggleSelection(mask);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int cpu = -1;
            if (CpuHint != null || (acePlacementMask | renderPlacementMask) != 0)
            {
                foreach (Band band in bands)
                    foreach (Group group in band.Groups)
                        foreach (Cell cell in group.Cells)
                            if (cell.Rect.Contains(e.Location)) cpu = cell.Cpu;
            }
            if (cpu == hoveredCpu) return;
            hoveredCpu = cpu;
            RefreshCpuTip();
        }

        private void RefreshCpuTip()
        {
            string hint = hoveredCpu < 0 || CpuHint == null ? null : CpuHint(hoveredCpu);
            string placement = hoveredCpu < 0 ? null : PlacementHint(hoveredCpu);
            if (string.IsNullOrEmpty(hint)) hint = placement;
            else if (!string.IsNullOrEmpty(placement)) hint += Environment.NewLine + placement;
            if (string.IsNullOrEmpty(hint))
            {
                if (cpuTips != null) cpuTips.SetToolTip(this, null);
                return;
            }
            if (cpuTips == null)
                cpuTips = new ToolTip { InitialDelay = 400, ReshowDelay = 100, AutoPopDelay = 8000, ShowAlways = true };
            cpuTips.SetToolTip(this, hint);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            hoveredCpu = -1;
            if (cpuTips != null) cpuTips.SetToolTip(this, null);
        }

        protected override bool IsInputKey(Keys keyData)
        {
            Keys keys = keyData & Keys.KeyCode;
            if (!Editable || (keys != Keys.Left && keys != Keys.Right && keys != Keys.Up && keys != Keys.Down && keys != Keys.Space))
            {
                return base.IsInputKey(keyData);
            }
            return true;
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (!Editable || !Enabled || e.Modifiers != 0)
            {
                return;
            }
            int focusCpuSnapshot = focusCpu;
            if (e.KeyCode == Keys.Space)
            {
                SelectCpu(focusCpu);
            }
            else
            {
                if (e.KeyCode != Keys.Left && e.KeyCode != Keys.Up && e.KeyCode != Keys.Right && e.KeyCode != Keys.Down)
                {
                    return;
                }
                int onKeyDownValue = ((e.KeyCode != Keys.Left && e.KeyCode != Keys.Up) ? 1 : (-1));
                for (int i = 0; i < 64; i++)
                {
                    focusCpu = (focusCpu + onKeyDownValue + 64) % 64;
                    if ((allMask & ~DisabledMask & (ulong)(1L << focusCpu)) != 0)
                    {
                        break;
                    }
                }
            }
            bool handled = (e.SuppressKeyPress = true);
            e.Handled = handled;
            if (focusCpu != focusCpuSnapshot && this.FocusedCellChanged != null)
            {
                this.FocusedCellChanged(FocusedCellBounds);
            }
            Invalidate();
        }

        protected override void OnGotFocus(EventArgs e)
        {
            base.OnGotFocus(e);
            Invalidate();
        }

        protected override void OnLostFocus(EventArgs e)
        {
            base.OnLostFocus(e);
            Invalidate();
        }

        private void DrawInputFocus(Graphics g)
        {
            if (!Editable || !Focused)
            {
                return;
            }
            foreach (Band band in bands)
            {
                foreach (Group group in band.Groups)
                {
                    foreach (Cell cell in group.Cells)
                    {
                        if (cell.Cpu == focusCpu)
                        {
                            ControlPaint.DrawFocusRectangle(g, cell.Rect, Theme.Fg, BackColor);
                        }
                    }
                }
            }
        }

        public int LayoutFor(int width)
        {
            return LayoutBands(width);
        }

        private int LayoutBands(int width)
        {
            allMask = CpuTopology.AllMask;
            UpdatePlacementOverlap();
            bands.Clear();
            laidOutFor = width;
            if (CpuTopology.MultiGroup)
            {
                cacheHeavy = 0;
                return AddBand(new List<ulong>(), UnknownCoreTitle(), width, 0);
            }
            bool physicalKnown = TopologyCountsConfirmed;
            ulong[] cores = CpuTopology.PhysicalCoreMasks();
            if (!physicalKnown)
            {
                var logical = new List<ulong>();
                for (int cpu = 0; cpu < 64; cpu++)
                    if ((allMask & (1UL << cpu)) != 0) logical.Add(1UL << cpu);
                cores = logical.ToArray();
            }
            if (cores.Length == 0) return Theme.S(40);
            cacheHeavy = physicalKnown ? CpuTopology.CacheHeavyMask() : 0;
            int y = 0;
            if (physicalKnown && CpuTopology.CoreTypesConfirmed && CpuTopology.Hybrid)
            {
                var performance = new List<ulong>();
                var efficiency = new List<ulong>();
                var unknown = new List<ulong>();
                foreach (ulong physical in cores)
                {
                    ulong core = physical & allMask;
                    if (core == 0) continue;
                    if ((core & CpuTopology.PerfMask) == core && (core & CpuTopology.EffMask) == 0) performance.Add(core);
                    else if ((core & CpuTopology.EffMask) == core && (core & CpuTopology.PerfMask) == 0) efficiency.Add(core);
                    else unknown.Add(core);
                }
                if (performance.Count > 0) y = AddBand(performance, Lang.T("core.band.perf"), width, y);
                if (efficiency.Count > 0) y = AddBand(efficiency, Lang.T("core.band.eff"), width, y == 0 ? 0 : y + Theme.S(BandGap));
                if (unknown.Count > 0) y = AddBand(unknown, UnknownCoreTitle(), width, y == 0 ? 0 : y + Theme.S(BandGap));
                return y;
            }
            ulong[] dies = physicalKnown ? CpuTopology.DieMasks() : new ulong[0];
            if (dies.Length >= 2)
            {
                for (int i = 0; i < dies.Length; i++)
                {
                    var groups = new List<ulong>();
                    foreach (ulong physical in cores)
                    {
                        ulong core = physical & allMask;
                        if (core != 0 && (core & dies[i]) != 0) groups.Add(core);
                    }
                    if (groups.Count == 0) continue;
                    bool cache = cacheHeavy != 0 && (dies[i] & cacheHeavy) != 0;
                    y = AddBand(groups, Lang.F(cache ? "core.band.ccd.cache" : "core.band.ccd", i), width,
                        y == 0 ? 0 : y + Theme.S(BandGap));
                }
                return y;
            }
            var all = new List<ulong>();
            foreach (ulong physical in cores)
                if ((physical & allMask) != 0) all.Add(physical & allMask);
            return AddBand(all, physicalKnown && CpuTopology.CoreTypesConfirmed ? Lang.T("core.band.all") : UnknownCoreTitle(), width, 0);
        }

        internal static bool TopologyCountsConfirmed
        {
            get { return CpuTopology.PhysicalCoreMasks().Length > 0 && !CpuTopology.MultiGroup && CpuTopology.TopologySourcesAgree && !CpuTopology.AllMaskReconciled; }
        }

        private string UnknownCoreTitle()
        {
            if (!ShowCoreTypeStatus) return Lang.T("core.band.all");
            return PerformancePolicy.Text("处理器核心 · 类型未确认", "CPU cores · type unconfirmed");
        }

        private int AddBand(List<ulong> groups, string title, int width, int y)
        {
            bool smt = false;
            foreach (ulong group in groups)
            {
                if (CpuTopology.CountSetBits(group) > 1)
                {
                    smt = true;
                    break;
                }
            }
            return AddBand(groups, title, width, y, smt);
        }

        private int AddBand(List<ulong> groups, string title, int width, int y, bool smt)
        {
            int addBandValue = 0;
            foreach (ulong group3 in groups)
            {
                addBandValue += CpuTopology.CountSetBits(group3);
            }
            Band band = new Band();
            band.Title = title;
            band.Meta = TopologyCountsConfirmed ? Lang.F(smt ? "core.band.meta.smt" : "core.band.meta.solo", groups.Count, addBandValue)
                : CpuTopology.MultiGroup ? PerformancePolicy.Text("多处理器组 · 核心范围与物理核数未确认", "Multiple processor groups · CPU range and physical core count unconfirmed")
                : addBandValue + PerformancePolicy.Text(" 逻辑核 · 物理核数未确认", " logical CPUs · physical core count unconfirmed");
            band.TitleY = y;
            Band band2 = band;
            y += Theme.S(BandHead);
            int addBandValue2 = 0;
            int addBandValue3 = Theme.S(GroupHead) + CellHpx + Theme.S(GroupPad) * 2;
            int addBandValue4 = addBandValue3;
            foreach (ulong group4 in groups)
            {
                int countSetBitsResult = CpuTopology.CountSetBits(group4);
                int addBandValue5 = countSetBitsResult * CellWpx + Theme.S(GroupPad) * 2;
                if (addBandValue2 > 0 && addBandValue2 + addBandValue5 > width)
                {
                    addBandValue2 = 0;
                    y += addBandValue4 + Theme.S(RowGap);
                }
                Group group = new Group();
                group.Index = LowestIndex(group4);
                group.Mask = group4;
                group.Rect = new Rectangle(addBandValue2, y, addBandValue5, addBandValue3);
                Group group2 = group;
                int addBandValue2Offset = addBandValue2 + Theme.S(GroupPad);
                bool firstSibling = true;
                for (int i = 0; i < 64; i++)
                {
                    if ((group4 & (ulong)(1L << i)) != 0)
                    {
                        group2.Cells.Add(new Cell
                        {
                            Cpu = i,
                            Rect = new Rectangle(addBandValue2Offset, y + Theme.S(GroupHead) + Theme.S(GroupPad), CellWpx, CellHpx),
                            Sibling = !firstSibling
                        });
                        addBandValue2Offset += CellWpx;
                        firstSibling = false;
                    }
                }
                band2.Groups.Add(group2);
                addBandValue2 += addBandValue5 + Theme.S(GroupGap);
            }
            bands.Add(band2);
            return y + addBandValue4;
        }

        private static int LowestIndex(ulong mask)
        {
            for (int i = 0; i < 64; i++)
            {
                if ((mask & (ulong)(1L << i)) != 0)
                {
                    return i;
                }
            }
            return 0;
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (base.Width > 0 && base.Width != laidOutFor)
            {
                LayoutFor(base.Width);
                Invalidate();
            }
        }

        internal static HeadTag HeadTagFor(bool exclusive, bool anyOn, bool cache, bool multiThread)
        {
            if (exclusive)
            {
                return HeadTag.Exclusive;
            }
            if (anyOn)
            {
                return HeadTag.Primary;
            }
            if (cache)
            {
                return HeadTag.Cache;
            }
            if (!multiThread)
            {
                return HeadTag.None;
            }
            return HeadTag.Smt;
        }

        internal static bool HeadTagFits(int headWidth, int indexWidth, int tagWidth, int gap)
        {
            if (tagWidth > 0)
            {
                return indexWidth + gap + tagWidth <= headWidth;
            }
            return false;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics graphics = e.Graphics;
            if (Backdrop.AppliesTo(this))
            {
                Backdrop.PaintOnCard(graphics, this, base.ClientRectangle);
            }
            else
            {
                using (SolidBrush brush = new SolidBrush(BackColor))
                {
                    graphics.FillRectangle(brush, base.ClientRectangle);
                }
            }
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            foreach (Band band in bands)
            {
                Rectangle bounds = new Rectangle(0, band.TitleY, base.Width, Theme.S(BandHead));
                TextRenderer.DrawText(graphics, band.Title, Theme.UI(8.4f, true), bounds, Theme.Fg, TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                TextRenderer.DrawText(graphics, band.Meta, Theme.MonoFor(band.Meta, 7.4f), bounds, Theme.Faint, TextFormatFlags.Right | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                int top = band.TitleY + Theme.S(BandHead) - Theme.S(4);
                using (Pen pen = new Pen(Theme.Stroke))
                {
                    graphics.DrawLine(pen, 0, top, base.Width - 1, top);
                }
                foreach (Group group in band.Groups)
                {
                    DrawGroup(graphics, group);
                }
            }
            DrawInputFocus(graphics);
        }

        private void DrawGroup(Graphics g, Group grp)
        {
            int processedCount = 0;
            foreach (Cell cell in grp.Cells)
            {
                if ((selected & (ulong)(1L << cell.Cpu)) != 0)
                {
                    processedCount++;
                }
            }
            bool hasSelectedThreads = processedCount > 0;
            bool exclusiveSibling = MarkExclusive && grp.Cells.Count > 1 && processedCount == 1;
            float measuredValue = 0f;
            foreach (Cell cell2 in grp.Cells)
            {
                if (cellOn[cell2.Cpu].Value > measuredValue)
                {
                    measuredValue = cellOn[cell2.Cpu].Value;
                }
            }
            Rectangle rect = grp.Rect;
            rect.Width--;
            rect.Height--;
            using (GraphicsPath path = Theme.TechPath(rect, Theme.S(5)))
            {
                using (SolidBrush brush = new SolidBrush(Col.Lerp(Theme.Bg, Theme.Card, measuredValue)))
                {
                    g.FillPath(brush, path);
                }
                bool placementOverlap = (grp.Mask & placementOverlapMask) != 0;
                Color color = placementOverlap ? Theme.Warning : exclusiveSibling ? Col.Alpha(Theme.Accent, 200)
                    : hasSelectedThreads ? Theme.StrokeHi : Theme.Stroke;
                float lowerBound = (exclusiveSibling || placementOverlap) ? Math.Max(1f, Theme.S(2) * 0.75f) : 1f;
                using (Pen pen = new Pen(color, lowerBound))
                {
                    g.DrawPath(pen, path);
                }
            }
            Rectangle bounds = new Rectangle(rect.Left + Theme.S(GroupPad), rect.Top + Theme.S(1), rect.Width - Theme.S(GroupPad) * 2, Theme.S(GroupHead));
            bool cacheHeavyGroup = cacheHeavy != 0 && (grp.Mask & cacheHeavy) != 0;
            TextRenderer.DrawText(g, (TopologyCountsConfirmed ? "C" : "L") + grp.Index.ToString("00"), Theme.Mono(6.9f), bounds, (!cacheHeavyGroup) ? (hasSelectedThreads ? Theme.Dim : Theme.Faint) : (hasSelectedThreads ? Theme.Accent2 : Col.Alpha(Theme.Accent2, 170)), TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            bool multiThread = grp.Cells.Count > 1;
            string coreTagExclusiveText;
            switch (HeadTagFor(exclusiveSibling, hasSelectedThreads, cacheHeavyGroup, multiThread))
            {
            case HeadTag.Exclusive:
                coreTagExclusiveText = Lang.T("core.tag.exclusive");
                break;
            case HeadTag.Primary:
                coreTagExclusiveText = PrimaryTag;
                break;
            case HeadTag.Cache:
                coreTagExclusiveText = Lang.T("core.tag.cache");
                break;
            case HeadTag.Smt:
                coreTagExclusiveText = "SMT";
                break;
            default:
                coreTagExclusiveText = null;
                break;
            }
            if (coreTagExclusiveText != null)
            {
                Font font = Theme.MonoFor(coreTagExclusiveText, 6.4f);
                int indexWidth = TextRenderer.MeasureText(g, (TopologyCountsConfirmed ? "C" : "L") + grp.Index.ToString("00"), Theme.Mono(6.9f), bounds.Size, TextFormatFlags.NoPadding).Width;
                int tagWidth = TextRenderer.MeasureText(g, coreTagExclusiveText, font, bounds.Size, TextFormatFlags.NoPadding).Width;
                if (!HeadTagFits(bounds.Width, indexWidth, tagWidth, Theme.S(3)))
                {
                    coreTagExclusiveText = null;
                }
            }
            if (coreTagExclusiveText != null)
            {
                TextRenderer.DrawText(g, coreTagExclusiveText, Theme.MonoFor(coreTagExclusiveText, 6.4f), bounds, exclusiveSibling ? Theme.Accent : (hasSelectedThreads ? Col.Alpha(Theme.Accent, 220) : (cacheHeavyGroup ? Col.Alpha(Theme.Accent2, 170) : Col.Alpha(Theme.Faint, 150))), TextFormatFlags.Right | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            }
            foreach (Cell cell3 in grp.Cells)
            {
                DrawCell(g, cell3);
            }
        }

        private void DrawCell(Graphics g, Cell c)
        {
            float value = cellOn[c.Cpu].Value;
            Rectangle rect = c.Rect;
            rect.Inflate(-Theme.S(2), -Theme.S(2));
            ulong cpuBit = 1UL << c.Cpu;
            bool ace = (acePlacementMask & cpuBit) != 0, render = (renderPlacementMask & cpuBit) != 0;
            bool marked = ace || render;
            int stripeHeight = Theme.S(11);
            Rectangle stripe = new Rectangle(rect.Left, rect.Bottom - stripeHeight, rect.Width, stripeHeight);
            Rectangle number = marked
                ? Rectangle.FromLTRB(rect.Left, rect.Top, rect.Right, stripe.Top - Theme.S(1))
                : rect;
            string numberText = c.Cpu.ToString();
            Font numberFont = Theme.Mono(7.6f);
            Color color = ((SchedulingOverlay && !SelectionColor.IsEmpty) ? SelectionColor : Theme.Accent);
            Color color2 = Col.Lerp(Theme.Bg, color, value);
            bool disabled = (DisabledMask & cpuBit) != 0 || !base.Enabled;
            if (disabled)
            {
                color2 = Theme.Card;
            }
            using (GraphicsPath path = Theme.TechPath(rect, Theme.S(4)))
            {
                using (SolidBrush brush = new SolidBrush(color2))
                {
                    g.FillPath(brush, path);
                }
                if (disabled && ShowDisabledPattern)
                {
                    // 编号区域保持纯色 避免禁用纹理遮挡文字
                    Size textSize = TextRenderer.MeasureText(g, numberText, numberFont, number.Size, TextFormatFlags.NoPadding);
                    var numberInk = new Rectangle(number.Left + (number.Width - textSize.Width) / 2 - Theme.S(1),
                        number.Top + (number.Height - textSize.Height) / 2 - Theme.S(1),
                        textSize.Width + Theme.S(2), textSize.Height + Theme.S(2));
                    using (var pattern = new Region(path))
                    using (var brush = new HatchBrush(HatchStyle.ForwardDiagonal, Col.Alpha(Theme.Faint, 65), Color.Transparent))
                    {
                        pattern.Exclude(numberInk);
                        g.FillRegion(brush, pattern);
                    }
                }
                if (marked)
                {
                    GraphicsState clip = g.Save();
                    g.SetClip(path, CombineMode.Intersect);
                    DrawPlacementBadges(g, stripe, ace, render);
                    g.Restore(clip);
                }
                Color color3 = Col.Lerp(Theme.Stroke, Col.Alpha(color, 235), value);
                using (Pen pen = new Pen(color3, 1f))
                {
                    g.DrawPath(pen, path);
                }
            }
            TextRenderer.DrawText(g, numberText, numberFont, number, disabled ? Theme.Faint : Col.Lerp(Theme.Dim, Theme.OnAccent, value), CellTextFlags);
            if (SchedulingOverlay)
            {
                if ((SchedulingGameMask & cpuBit) != 0) DrawSchedulingTick(g, number, GameColor, marked, false);
                if ((SchedulingIsolationMask & cpuBit) != 0) DrawSchedulingTick(g, number, IsolationColor, marked, true);
            }
        }

        private static void DrawSchedulingTick(Graphics g, Rectangle cell, Color color, bool besideNumber, bool right)
        {
            var bounds = besideNumber
                ? new Rectangle(right ? cell.Right - Theme.S(2) : cell.Left, cell.Top + (cell.Height - Theme.S(5)) / 2, Theme.S(2), Theme.S(5))
                : new Rectangle(cell.Left + Theme.S(3) + (right ? Theme.S(7) : 0), cell.Bottom - Theme.S(4), Theme.S(5), Theme.S(2));
            using (var brush = new SolidBrush(color)) g.FillRectangle(brush, bounds);
        }

        private const TextFormatFlags CellTextFlags = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter
            | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix;

        private static void DrawPlacementBadges(Graphics g, Rectangle stripe, bool ace, bool render)
        {
            Rectangle renderBounds = stripe;
            if (ace && render)
            {
                int gap = Theme.S(1);
                int split = stripe.Left + (stripe.Width - gap) / 2;
                renderBounds = Rectangle.FromLTRB(split + gap, stripe.Top, stripe.Right, stripe.Bottom);
                stripe.Width = split - stripe.Left;
            }
            if (ace) DrawPlacementBadge(g, stripe, Lang.T("core.marker.ace"), AceMarkerColor);
            if (render) DrawPlacementBadge(g, renderBounds, Lang.T("core.marker.render"), RenderMarkerColor);
        }

        private static void DrawPlacementBadge(Graphics g, Rectangle bounds, string label, Color color)
        {
            int inset = Math.Max(0, (bounds.Width - Theme.S(20)) / 2);
            bounds.Inflate(-inset, 0);
            bounds.Height -= Theme.S(1);
            Color fill = Col.Lerp(Theme.Bg, color, 0.12f);
            Color textColor = Col.Lerp(Theme.LightMode ? Theme.Fg : Theme.Dim, color, 0.45f);
            Font font = Theme.Mono(6.4f);
            using (var brush = new SolidBrush(fill)) g.FillRectangle(brush, bounds);
            if (TextRenderer.MeasureText(g, label, font, Size.Empty, CellTextFlags).Width + Theme.S(1) > bounds.Width)
                label = label.Substring(0, 1);
            TextRenderer.DrawText(g, label, font, bounds, textColor, CellTextFlags | TextFormatFlags.PreserveGraphicsClipping);
        }
    }
}
