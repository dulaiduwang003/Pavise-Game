using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace PaviseApp
{
    internal class NavRail : FxControl
    {
        private sealed class NavigationAccessibility : FxAccessibleObject
        {
            private readonly NavRail rail;

            internal NavigationAccessibility(NavRail owner)
                : base(owner)
            {
                rail = owner;
            }

            public override int GetChildCount()
            {
                return rail.order.Length;
            }

            public override AccessibleObject GetChild(int index)
            {
                if (index < 0 || index >= rail.order.Length)
                {
                    return null;
                }
                return new NavigationItem(this, rail, index);
            }
        }

        private sealed class NavigationItem : AccessibleObject
        {
            private readonly AccessibleObject parent;

            private readonly NavRail rail;

            private readonly int slot;

            public override string Name
            {
                get
                {
                    return rail.labels[rail.order[slot]];
                }
                set
                {
                }
            }

            public override AccessibleRole Role
            {
                get
                {
                    return AccessibleRole.PageTab;
                }
            }

            public override AccessibleObject Parent
            {
                get
                {
                    return parent;
                }
            }

            public override string DefaultAction
            {
                get
                {
                    return PerformancePolicy.Text("打开", "Open");
                }
            }

            public override Rectangle Bounds
            {
                get
                {
                    Rectangle r = rail.FloatingDock ? rail.DockHitBounds(slot) : rail.ItemBounds(slot);
                    if (rail.FloatingDock)
                    {
                        r.Intersect(rail.ClientRectangle);
                    }
                    else
                    {
                        int flowBottom = ((slot < rail.order.Length - rail.anchorCount) ? rail.FlowBottom : (rail.Height - rail.BottomPad));
                        r.Intersect(new Rectangle(0, rail.TopPad, rail.Width, Math.Max(0, flowBottom - rail.TopPad)));
                    }
                    if (!rail.IsHandleCreated || r.Width <= 0 || r.Height <= 0)
                    {
                        return Rectangle.Empty;
                    }
                    return rail.RectangleToScreen(r);
                }
            }

            public override AccessibleStates State
            {
                get
                {
                    AccessibleStates accessibleStates = AccessibleStates.Focusable | AccessibleStates.Selectable;
                    if (!rail.CanInteract)
                    {
                        accessibleStates |= AccessibleStates.Unavailable;
                    }
                    if (rail.sel == rail.order[slot])
                    {
                        accessibleStates |= AccessibleStates.Selected;
                    }
                    if (rail.Focused && rail.order[slot] == ((rail.hoverIdx >= 0) ? rail.hoverIdx : rail.sel))
                    {
                        accessibleStates |= AccessibleStates.Focused;
                    }
                    if (!rail.Visible || Bounds.IsEmpty)
                    {
                        accessibleStates |= AccessibleStates.Offscreen;
                    }
                    return accessibleStates;
                }
            }

            internal NavigationItem(AccessibleObject parent, NavRail rail, int slot)
            {
                this.parent = parent;
                this.rail = rail;
                this.slot = slot;
            }

            public override void DoDefaultAction()
            {
                rail.KeepItemVisible(rail.order[slot]);
                rail.Focus();
                rail.InvokeItem(rail.order[slot]);
            }
        }

        private const float NormalDockPointSize = 9.5f;

        private const float CompactDockPointSize = 9.5f;

        private readonly string[] labels;

        private readonly string[] glyphs;

        private int[] order;

        private readonly int[] groupSlots;

        private readonly string[] groupTexts;

        private int anchorCount;

        private int sel;

        private int hoverIdx = -1;

        private Motion indicator;

        private Motion indicatorCross;

        private Motion[] dockLift;

        // Visual separators do not change the measured width or the tab hit regions.
        internal int[] DockDividers;

        private float measuredDockScale = -1f;

        private int preferredDockWidth;

        private int minimumDockWidth;

        private int[] normalDockCells;

        private int[] compactDockCells;

        private Font normalDockFont;

        private Font compactDockFont;

        private float dockTypographyScale = -1f;

        private Image logo;

        private readonly ToolTip itemTip = new ToolTip();

        private int scrollOffset;

        private bool showBranding = true;

        private PerformancePreset mode;

        private bool modeEnabled = true;

        public Action<int> SelectionChanged;

        public Action<int> ItemInvoked;

        public string SectionTitle;

        public bool ShowBranding
        {
            get
            {
                return showBranding;
            }
            set
            {
                if (showBranding != value)
                {
                    showBranding = value;
                    RefreshLogo();
                }
            }
        }

        public int Selected
        {
            get
            {
                return sel;
            }
        }

        internal int ItemCount
        {
            get
            {
                return labels.Length;
            }
        }

        private bool FloatingDock
        {
            get
            {
                if (base.Width > base.Height)
                {
                    return base.Height > 0;
                }
                return false;
            }
        }

        private int DockColumns
        {
            get
            {
                return DockColumnCount(base.Width);
            }
        }

        private int DockRows
        {
            get
            {
                return Math.Max(1, (order.Length + DockColumns - 1) / DockColumns);
            }
        }

        private float DockFontSize
        {
            get
            {
                EnsureDockMeasurements();
                if (base.Width < preferredDockWidth)
                {
                    return CompactDockPointSize;
                }
                return NormalDockPointSize;
            }
        }

        private Rectangle DockBounds
        {
            get
            {
                int maxLimit = Math.Min(Dpi.S(5), Math.Max(0, base.Width / 8));
                int preferredDockHeight = Dpi.S(DockRows * 64 + (DockRows - 1) * 4);
                int maxLimit2 = Math.Min(preferredDockHeight, Math.Max(1, base.Height - Dpi.S(12)));
                return new Rectangle(maxLimit, Dpi.S(9), Math.Max(1, base.Width - maxLimit * 2 - 1), maxLimit2);
            }
        }

        private bool CompactRail
        {
            get
            {
                if (base.Width > 0)
                {
                    return base.Width < Dpi.S(210);
                }
                return false;
            }
        }

        private bool IconOnly
        {
            get
            {
                if (base.Width > 0)
                {
                    return base.Width < Dpi.S(160);
                }
                return false;
            }
        }

        private bool TightHeight
        {
            get
            {
                if (base.Height > 0)
                {
                    return base.Height < Dpi.S(470);
                }
                return false;
            }
        }

        private bool CompactHeight
        {
            get
            {
                if (base.Height <= 0 || order == null || order.Length == 0)
                {
                    return false;
                }
                int sResult = Dpi.S(137 + order.Length * 47 + Math.Max(0, order.Length - 1) * 13 + GroupsAbove(order.Length - 1) * 42 + 48);
                return base.Height < sResult;
            }
        }

        private int TopPad
        {
            get
            {
                return Dpi.S((!TightHeight) ? ((!CompactHeight) ? 137 : (showBranding ? 80 : 104)) : (showBranding ? 8 : 104));
            }
        }

        private int ItemH
        {
            get
            {
                if (!FloatingDock)
                {
                    return Dpi.S(CompactHeight ? 44 : 47);
                }
                return Math.Max(1, (DockBounds.Height - Dpi.S(8 * DockRows + (DockRows - 1) * 4)) / DockRows);
            }
        }

        private int Gap
        {
            get
            {
                return Dpi.S((!TightHeight) ? (CompactHeight ? 4 : 13) : 0);
            }
        }

        private int Pad
        {
            get
            {
                return Dpi.S(CompactRail ? 10 : 14);
            }
        }

        private int Pitch
        {
            get
            {
                return ItemH + Gap;
            }
        }

        private int GroupH
        {
            get
            {
                return Dpi.S((!TightHeight) ? (CompactHeight ? 12 : 42) : 0);
            }
        }

        private int BottomPad
        {
            get
            {
                return Dpi.S(TightHeight ? 8 : (CompactHeight ? 46 : 24));
            }
        }

        private int FlowBottom
        {
            get
            {
                return base.Height - BottomPad - anchorCount * Pitch;
            }
        }

        private int ScrollMaximum
        {
            get
            {
                if (FloatingDock)
                {
                    return 0;
                }
                int remainingLength = ((order != null) ? (order.Length - anchorCount) : 0);
                if (remainingLength <= 0)
                {
                    return 0;
                }
                return Math.Max(0, TopPad + remainingLength * ItemH + (remainingLength - 1) * Gap + GroupsAbove(remainingLength - 1) * GroupH - FlowBottom);
            }
        }

        internal float DockLabelPointSize
        {
            get
            {
                return DockFontSize;
            }
        }

        internal Font DockLabelFont
        {
            get
            {
                EnsureDockMeasurements();
                if (base.Width < preferredDockWidth)
                {
                    return compactDockFont;
                }
                return normalDockFont;
            }
        }

        private bool CanAnimateIndicator
        {
            get
            {
                if (base.IsHandleCreated && base.Visible && !UiClock.Frozen)
                {
                    return !UiClock.Suspended;
                }
                return false;
            }
        }

        internal int ItemAtSlot(int slot)
        {
            if (slot < 0 || slot >= order.Length)
            {
                return -1;
            }
            return order[slot];
        }

        internal Size MeasureFloatingDock(int availableWidth)
        {
            EnsureDockMeasurements();
            int minLimit = Math.Max(1, Math.Min(availableWidth, preferredDockWidth));
            int columns = DockColumnCount(minLimit);
            int rows = Math.Max(1, (order.Length + columns - 1) / columns);
            return new Size(minLimit, Dpi.S(rows * 64 + (rows - 1) * 4 + 12));
        }

        private void EnsureDockMeasurements()
        {
            if (measuredDockScale != Dpi.Scale || preferredDockWidth <= 0)
            {
                EnsureDockTypography();
                measuredDockScale = Dpi.Scale;
                normalDockCells = new int[order.Length];
                compactDockCells = new int[order.Length];
                int normalWidth = 0;
                int compactWidth = 0;
                for (int i = 0; i < order.Length; i++)
                {
                    string message = labels[order[i]] ?? "";
                    normalDockCells[i] = Math.Max(Dpi.S(88), TextRenderer.MeasureText(message, normalDockFont, Size.Empty, TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding).Width + Dpi.S(20));
                    compactDockCells[i] = Math.Max(Dpi.S(82), TextRenderer.MeasureText(message, compactDockFont, Size.Empty, TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding).Width + Dpi.S(20));
                    normalWidth += normalDockCells[i];
                    compactWidth += compactDockCells[i];
                }
                int groupSeparators = GroupsAbove(Math.Max(0, order.Length - 1));
                int spacingWidth = Dpi.S(22 + Math.Max(0, order.Length - 1) * 4 + groupSeparators * 18);
                preferredDockWidth = Math.Max(Dpi.S(240), normalWidth + spacingWidth);
                minimumDockWidth = Math.Max(Dpi.S(240), compactWidth + spacingWidth);
            }
        }

        private void EnsureDockTypography()
        {
            if (dockTypographyScale == Dpi.Scale && normalDockFont != null && compactDockFont != null)
            {
                return;
            }
            DropDockTypography();
            bool useCjkFont = false;
            string[] labelsSnapshot = labels;
            foreach (string entryText in labelsSnapshot)
            {
                if (entryText == null)
                {
                    continue;
                }
                string message = entryText;
                foreach (char c in message)
                {
                    if (c >= '㐀' && c <= '\u9fff')
                    {
                        useCjkFont = true;
                        break;
                    }
                }
                if (useCjkFont)
                {
                    break;
                }
            }
            string[] textEntries = (useCjkFont ? new string[3] { "DengXian", "Microsoft YaHei UI", "Segoe UI" } : new string[3] { "Bahnschrift SemiBold", "Segoe UI Semibold", "Segoe UI" });
            string[] textEntries2 = textEntries;
            foreach (string name in textEntries2)
            {
                try
                {
                    using (FontFamily fontFamily = new FontFamily(name))
                    {
                        FontStyle style = ((useCjkFont && fontFamily.IsStyleAvailable(FontStyle.Bold)) ? FontStyle.Bold : FontStyle.Regular);
                        float ratio = Math.Max(0.01f, Dpi.Scale) * 96f / 72f;
                        normalDockFont = new Font(fontFamily, NormalDockPointSize * ratio, style, GraphicsUnit.Pixel);
                        compactDockFont = new Font(fontFamily, CompactDockPointSize * ratio, style, GraphicsUnit.Pixel);
                    }
                }
                catch (ArgumentException)
                {
                    DropDockTypography();
                    continue;
                }
                break;
            }
            if (normalDockFont == null)
            {
                float ratio2 = Math.Max(0.01f, Dpi.Scale) * 96f / 72f;
                normalDockFont = new Font(FontFamily.GenericSansSerif, 9.5f * ratio2, FontStyle.Bold, GraphicsUnit.Pixel);
                compactDockFont = new Font(FontFamily.GenericSansSerif, 9.5f * ratio2, FontStyle.Bold, GraphicsUnit.Pixel);
            }
            dockTypographyScale = Dpi.Scale;
        }

        private void DropDockTypography()
        {
            if (normalDockFont != null)
            {
                normalDockFont.Dispose();
                normalDockFont = null;
            }
            if (compactDockFont != null)
            {
                compactDockFont.Dispose();
                compactDockFont = null;
            }
            dockTypographyScale = -1f;
        }

        private int DockColumnCount(int width)
        {
            EnsureDockMeasurements();
            int lowerBound = Math.Max(1, (order == null) ? 1 : order.Length);
            if (width < minimumDockWidth && lowerBound > 4)
            {
                return (lowerBound + 1) / 2;
            }
            return lowerBound;
        }

        public NavRail(string[] names, string[] icons)
            : this(names, icons, null, null, null, 0)
        {
        }

        public NavRail(string[] names, string[] icons, int[] displayOrder, int[] groupBeforeSlots, string[] groupTitles, int bottomAnchored)
        {
            labels = names;
            glyphs = icons;
            if (displayOrder != null && displayOrder.Length > 0 && displayOrder.Length <= names.Length)
            {
                order = displayOrder;
            }
            else
            {
                order = new int[names.Length];
                for (int i = 0; i < names.Length; i++)
                {
                    order[i] = i;
                }
            }
            if (groupTitles != null && groupBeforeSlots != null && groupTitles.Length == groupBeforeSlots.Length)
            {
                groupSlots = groupBeforeSlots;
                groupTexts = groupTitles;
            }
            else
            {
                groupSlots = new int[0];
                groupTexts = new string[0];
            }
            anchorCount = ((bottomAnchored >= 0) ? ((bottomAnchored > order.Length) ? order.Length : bottomAnchored) : 0);
            Cursor = Cursors.Default;
            base.TabStop = true;
            base.AccessibleRole = AccessibleRole.PageTabList;
            base.AccessibleName = PerformancePolicy.Text("导航", "Navigation");
            dockLift = new Motion[order.Length];
            for (int slot = 0; slot < dockLift.Length; slot++)
            {
                dockLift[slot].Speed = 0.34f;
                dockLift[slot].Set(order[slot] == sel ? 1f : 0f);
            }
            indicator.Speed = 0.4f;
            indicatorCross.Speed = 0.4f;
            indicator.Set(SlotY(SlotOfItem(sel)));
            logo = IconArt.Render(Dpi.S(46), mode, modeEnabled);
        }

        internal static int GroupsAbove(int slot, int[] groupBeforeSlots)
        {
            if (groupBeforeSlots == null)
            {
                return 0;
            }
            int processedCount = 0;
            for (int i = 0; i < groupBeforeSlots.Length; i++)
            {
                if (slot >= groupBeforeSlots[i])
                {
                    processedCount++;
                }
            }
            return processedCount;
        }

        private int GroupsAbove(int slot)
        {
            return GroupsAbove(slot, groupSlots);
        }

        internal int SlotOfItem(int item)
        {
            for (int i = 0; i < order.Length; i++)
            {
                if (order[i] == item)
                {
                    return i;
                }
            }
            return -1;
        }

        private int SlotY(int slot)
        {
            if (FloatingDock)
            {
                // Interpolate the centre so that localized labels may have different widths.
                Rectangle cell = ItemBounds(Math.Max(0, slot));
                return cell.Left + cell.Width / 2;
            }
            if (slot < 0)
            {
                return TopPad;
            }
            int remainingLength = order.Length - anchorCount;
            if (slot >= remainingLength && base.Height > 0)
            {
                return base.Height - BottomPad - ItemH - (order.Length - 1 - slot) * Pitch;
            }
            return TopPad + slot * Pitch + GroupsAbove(slot) * GroupH - scrollOffset;
        }

        private Rectangle ItemBounds(int slot)
        {
            if (!FloatingDock)
            {
                return new Rectangle(Pad, SlotY(slot), Math.Max(1, base.Width - Pad * 2), ItemH);
            }
            Rectangle dockBounds = DockBounds;
            int orderCount = ((order != null) ? order.Length : 0);
            if (orderCount == 0 || slot < 0 || slot >= orderCount)
            {
                return Rectangle.Empty;
            }
            int dockColumns = DockColumns;
            int slotRatio = slot / dockColumns;
            int slotOffset = slot % dockColumns;
            int scaledSlotRatio = slotRatio * dockColumns;
            int dockColumnsLimit = Math.Min(dockColumns, orderCount - scaledSlotRatio);
            int sResult = Dpi.S(6);
            int sResult2 = Dpi.S(4);
            int sResult3 = Dpi.S(18);
            int groupsAboveResult = GroupsAbove(scaledSlotRatio);
            int remainingGroupsAbove = GroupsAbove(scaledSlotRatio + dockColumnsLimit - 1) - groupsAboveResult;
            int remainingGroupsAbove2 = GroupsAbove(slot) - groupsAboveResult;
            int availableDockWidth = Math.Max(dockColumnsLimit, dockBounds.Width - sResult * 2 - sResult2 * (dockColumnsLimit - 1) - remainingGroupsAbove * sResult3);
            int[] normalDockCellsSnapshot = ((base.Width >= preferredDockWidth) ? normalDockCells : compactDockCells);
            int itemBoundsValue = 0;
            int itemBoundsValue2 = 0;
            for (int i = 0; i < dockColumnsLimit; i++)
            {
                int itemBoundsValue3 = normalDockCellsSnapshot[scaledSlotRatio + i];
                itemBoundsValue += itemBoundsValue3;
                if (i < slotOffset)
                {
                    itemBoundsValue2 += itemBoundsValue3;
                }
            }
            int itemBoundsValue4 = dockBounds.Left + sResult + (int)Math.Round((double)availableDockWidth * (double)itemBoundsValue2 / (double)Math.Max(1, itemBoundsValue)) + sResult2 * slotOffset + remainingGroupsAbove2 * sResult3;
            int itemBoundsValue5 = dockBounds.Left + sResult + (int)Math.Round((double)availableDockWidth * (double)(itemBoundsValue2 + normalDockCellsSnapshot[slot]) / (double)Math.Max(1, itemBoundsValue)) + sResult2 * slotOffset + remainingGroupsAbove2 * sResult3;
            return new Rectangle(itemBoundsValue4, dockBounds.Top + Dpi.S(4) + slotRatio * (ItemH + Dpi.S(12)), Math.Max(1, itemBoundsValue5 - itemBoundsValue4), ItemH);
        }

        private Rectangle DockHitBounds(int slot)
        {
            Rectangle cell = ItemBounds(slot);
            if (cell.IsEmpty) return cell;
            int top = cell.Top - Dpi.S(4);
            if (slot < DockColumns && dockLift[slot].Value > 0f)
            {
                // The raised part of the badge is still part of this tab.
                top = Math.Min(top, DockIconCentreY(cell, dockLift[slot].Value) - Dpi.S(21));
            }
            return Rectangle.FromLTRB(cell.Left, Math.Max(0, top), cell.Right, cell.Bottom + Dpi.S(4));
        }

        private int DockIconCentreY(Rectangle cell, float amount)
        {
            int lift = DockRows == 1 ? 9 : 7;
            return cell.Top + Dpi.S(18) - (int)Math.Round(Dpi.S(lift) * amount);
        }

        internal Rectangle DockIconBounds(int slot)
        {
            if (slot < 0 || slot >= order.Length) return Rectangle.Empty;
            return DockIconBounds(slot, dockLift[slot].Value);
        }

        private Rectangle DockIconBounds(int slot, float amount)
        {
            Rectangle cell = ItemBounds(slot);
            if (cell.IsEmpty) return cell;
            int size = Dpi.S(18) + (int)Math.Round(Dpi.S(1) * amount);
            return new Rectangle(cell.Left + cell.Width / 2 - size / 2, DockIconCentreY(cell, amount) - size / 2, size, size);
        }

        internal Rectangle DockLabelBounds(int slot)
        {
            Rectangle cell = ItemBounds(slot);
            return new Rectangle(cell.Left + Dpi.S(5), cell.Top + Dpi.S(31),
                Math.Max(1, cell.Width - Dpi.S(10)), Math.Max(1, cell.Height - Dpi.S(33)));
        }

        private void KeepItemVisible(int item)
        {
            if (FloatingDock)
            {
                scrollOffset = 0;
                return;
            }
            int slotOfItemResult = SlotOfItem(item);
            if (slotOfItemResult >= 0 && slotOfItemResult < order.Length - anchorCount)
            {
                int slotYResult = SlotY(slotOfItemResult);
                if (slotYResult < TopPad)
                {
                    scrollOffset += slotYResult - TopPad;
                }
                else if (slotYResult + ItemH > FlowBottom)
                {
                    scrollOffset += slotYResult + ItemH - FlowBottom;
                }
            }
            scrollOffset = Math.Max(0, Math.Min(scrollOffset, ScrollMaximum));
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            SnapToSelection();
        }

        protected override void OnHandleDestroyed(EventArgs e)
        {
            SnapToSelection();
            DropDockFrame();
            if (logo != null)
            {
                try
                {
                    logo.Dispose();
                }
                catch
                {
                }
                logo = null;
            }
            base.OnHandleDestroyed(e);
        }

        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            SnapToSelection();
        }

        protected override void OnSizeChanged(EventArgs e)
        {
            base.OnSizeChanged(e);
            if (order != null)
            {
                KeepItemVisible(sel);
            }
            SnapToSelection();
            UpdateDockRegion();
        }

        private void UpdateDockRegion()
        {
            if (order == null)
            {
                return;
            }
            Region region = base.Region;
            if (FloatingDock)
            {
                Rectangle dockBounds = DockBounds;
                // Reserve space once for every possible badge, including transitions.
                // No region or window-size changes are needed while switching tabs.
                dockBounds = Rectangle.FromLTRB(dockBounds.Left - Dpi.S(4), 0,
                    dockBounds.Right + Dpi.S(4), Height);
                using (GraphicsPath path = DockPath(dockBounds, Dpi.S(16)))
                {
                    base.Region = new Region(path);
                }
            }
            else
            {
                base.Region = null;
            }
            if (region != null)
            {
                region.Dispose();
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                DropDockFrame();
                itemTip.Dispose();
                DropDockTypography();
            }
            base.Dispose(disposing);
        }

        public void Select(int i)
        {
            if (i >= 0 && i < labels.Length)
            {
                SelectSilently(i);
                if (SelectionChanged != null)
                {
                    SelectionChanged(i);
                }
            }
        }

        internal void SelectSilently(int i)
        {
            if (i < 0 || i >= labels.Length)
            {
                return;
            }
            bool selectionChanged = sel != i;
            sel = i;
            KeepItemVisible(i);
            int slotOfItemResult = SlotOfItem(i);
            int slotYResult = SlotY(slotOfItemResult);
            int top = ((FloatingDock && slotOfItemResult >= 0) ? ItemBounds(slotOfItemResult).Y : 0);
            if (selectionChanged) SetDockLift(slotOfItemResult, FloatingDock && CanAnimateIndicator);
            if (selectionChanged && slotOfItemResult >= 0 && CanAnimateIndicator)
            {
                indicator.To(slotYResult);
                indicatorCross.To(top);
                UiClock.Wake();
            }
            else
            {
                if (!CanAnimateIndicator || indicator.Target != (float)slotYResult)
                {
                    indicator.Set(slotYResult);
                }
                if (!CanAnimateIndicator || indicatorCross.Target != (float)top)
                {
                    indicatorCross.Set(top);
                }
            }
            Invalidate();
        }

        internal void InvokeItem(int i)
        {
            if (base.CanInteract && SlotOfItem(i) >= 0)
            {
                if (ItemInvoked != null)
                {
                    ItemInvoked(i);
                }
                else
                {
                    Select(i);
                }
            }
        }

        private void SetDockLift(int selectedSlot, bool animate)
        {
            for (int slot = 0; slot < dockLift.Length; slot++)
            {
                float target = slot == selectedSlot ? 1f : 0f;
                if (animate) dockLift[slot].To(target);
                else dockLift[slot].Set(target);
            }
        }

        // 隐藏或恢复部分页面入口 只换排列 页面编号不变 不在新排列里的页面没有入口
        internal void SetDisplayOrder(int[] displayOrder, int[] dividers)
        {
            if (displayOrder == null || displayOrder.Length == 0) return;
            order = (int[])displayOrder.Clone();
            DockDividers = dividers;
            anchorCount = Math.Min(anchorCount, order.Length);
            dockLift = new Motion[order.Length];
            for (int slot = 0; slot < dockLift.Length; slot++)
            {
                dockLift[slot].Speed = 0.34f;
                dockLift[slot].Set(order[slot] == sel ? 1f : 0f);
            }
            measuredDockScale = -1f;
            preferredDockWidth = 0;
            scrollOffset = 0;
            hoverIdx = -1;
            int slotOfItemResult = SlotOfItem(sel);
            indicator.Set(SlotY(slotOfItemResult));
            indicatorCross.Set((FloatingDock && slotOfItemResult >= 0) ? ItemBounds(slotOfItemResult).Y : 0);
            AccessibilityNotifyClients(AccessibleEvents.Reorder, -1);
            Invalidate();
        }

        internal int[] DisplayOrder { get { return (int[])order.Clone(); } }

        public void SnapToSelection()
        {
            if (order != null)
            {
                int slotOfItemResult = SlotOfItem(sel);
                SetDockLift(slotOfItemResult, false);
                indicator.Set(SlotY(slotOfItemResult));
                indicatorCross.Set((FloatingDock && slotOfItemResult >= 0) ? ItemBounds(slotOfItemResult).Y : 0);
                Invalidate();
            }
        }

        public void SetMode(PerformancePreset value, bool enabled)
        {
            if (mode != value || modeEnabled != enabled)
            {
                mode = value;
                modeEnabled = enabled;
                RefreshLogo();
            }
        }

        public void RefreshLogo()
        {
            Image image = logo;
            logo = (showBranding ? IconArt.Render(Dpi.S(46), mode, modeEnabled) : null);
            if (image != null)
            {
                image.Dispose();
            }
            Invalidate();
        }

        protected override bool StepAll()
        {
            bool stepAllSucceeded = base.StepAll();
            int slotOfItemResult = SlotOfItem(sel);
            int slotYResult = SlotY(slotOfItemResult);
            int top = ((FloatingDock && slotOfItemResult >= 0) ? ItemBounds(slotOfItemResult).Y : 0);
            if (!CanAnimateIndicator || indicator.Target != (float)slotYResult)
            {
                bool indicatorMoving = indicator.Value != (float)slotYResult || indicator.Target != (float)slotYResult;
                indicator.Set(slotYResult);
                stepAllSucceeded = stepAllSucceeded || indicatorMoving;
            }
            if (!CanAnimateIndicator || indicatorCross.Target != (float)top)
            {
                stepAllSucceeded |= indicatorCross.Value != (float)top || indicatorCross.Target != (float)top;
                indicatorCross.Set(top);
            }
            if (indicator.Value != indicator.Target)
            {
                stepAllSucceeded |= indicator.Step();
                if (Math.Abs(indicator.Value - indicator.Target) < 0.75f)
                {
                    indicator.Set(indicator.Target);
                }
            }
            if (indicatorCross.Value != indicatorCross.Target)
            {
                stepAllSucceeded |= indicatorCross.Step();
                if (Math.Abs(indicatorCross.Value - indicatorCross.Target) < 0.75f)
                {
                    indicatorCross.Set(indicatorCross.Target);
                }
            }
            if (FloatingDock)
            {
                for (int slot = 0; slot < dockLift.Length; slot++)
                {
                    if (dockLift[slot].Target == dockLift[slot].Value) continue;
                    if (CanAnimateIndicator) dockLift[slot].Step();
                    if (!CanAnimateIndicator || Math.Abs(dockLift[slot].Value - dockLift[slot].Target) < 0.015f)
                        dockLift[slot].Set(dockLift[slot].Target);
                    stepAllSucceeded = true;
                }
            }
            return stepAllSucceeded;
        }

        private int HitTest(int y)
        {
            for (int i = 0; i < order.Length; i++)
            {
                if (i >= order.Length - anchorCount || (y >= TopPad && y < FlowBottom))
                {
                    int slotYResult = SlotY(i);
                    if (y >= slotYResult && y < slotYResult + ItemH)
                    {
                        return order[i];
                    }
                }
            }
            return -1;
        }

        private int HitTestPoint(Point point)
        {
            if (!FloatingDock)
            {
                return HitTest(point.Y);
            }
            for (int i = 0; i < order.Length; i++)
            {
                if (DockHitBounds(i).Contains(point))
                {
                    return order[i];
                }
            }
            return -1;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int hitTestPointResult = HitTestPoint(e.Location);
            Cursor = ((hitTestPointResult >= 0) ? Cursors.Hand : Cursors.Default);
            if (hitTestPointResult != hoverIdx)
            {
                hoverIdx = hitTestPointResult;
                itemTip.SetToolTip(this, (hitTestPointResult >= 0) ? labels[hitTestPointResult] : null);
                Invalidate();
            }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (hoverIdx != -1)
            {
                hoverIdx = -1;
                Invalidate();
            }
        }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            base.OnMouseClick(e);
            if (e.Button == MouseButtons.Left)
            {
                int hitTestPointResult = HitTestPoint(e.Location);
                if (hitTestPointResult >= 0)
                {
                    Focus();
                    InvokeItem(hitTestPointResult);
                }
            }
        }

        protected override bool IsInputKey(Keys keyData)
        {
            Keys keys = keyData & Keys.KeyCode;
            if (keys != Keys.Left && keys != Keys.Right && keys != Keys.Up && keys != Keys.Down && keys != Keys.Home && keys != Keys.End)
            {
                return base.IsInputKey(keyData);
            }
            return true;
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.Handled || e.Modifiers != 0 || !base.CanInteract)
            {
                return;
            }
            int slotOfItemResult = SlotOfItem((hoverIdx >= 0) ? hoverIdx : sel);
            if (slotOfItemResult < 0)
            {
                slotOfItemResult = 0;
            }
            int dockColumnsSnapshot = ((!FloatingDock || DockRows <= 1) ? 1 : DockColumns);
            if (e.KeyCode == Keys.Up)
            {
                slotOfItemResult = Math.Max(0, slotOfItemResult - dockColumnsSnapshot);
            }
            else if (e.KeyCode == Keys.Down)
            {
                slotOfItemResult = Math.Min(order.Length - 1, slotOfItemResult + dockColumnsSnapshot);
            }
            else if (e.KeyCode == Keys.Left)
            {
                slotOfItemResult = Math.Max(0, slotOfItemResult - 1);
            }
            else if (e.KeyCode == Keys.Right)
            {
                slotOfItemResult = Math.Min(order.Length - 1, slotOfItemResult + 1);
            }
            else if (e.KeyCode == Keys.Home)
            {
                slotOfItemResult = 0;
            }
            else if (e.KeyCode == Keys.End)
            {
                slotOfItemResult = order.Length - 1;
            }
            else
            {
                if (e.KeyCode != Keys.Return && e.KeyCode != Keys.Space)
                {
                    return;
                }
                InvokeItem(order[slotOfItemResult]);
            }
            hoverIdx = order[slotOfItemResult];
            KeepItemVisible(hoverIdx);
            Invalidate();
            e.Handled = true;
            e.SuppressKeyPress = true;
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            if (ScrollMaximum > 0 && e.Delta != 0)
            {
                scrollOffset = Math.Max(0, Math.Min(ScrollMaximum, scrollOffset - Math.Sign(e.Delta) * Pitch));
                hoverIdx = -1;
                itemTip.SetToolTip(this, null);
                SnapToSelection();
                HandledMouseEventArgs handledMouseEventArgs = e as HandledMouseEventArgs;
                if (handledMouseEventArgs != null)
                {
                    handledMouseEventArgs.Handled = true;
                }
            }
        }

        protected override AccessibleObject CreateAccessibilityInstance()
        {
            return new NavigationAccessibility(this);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics graphics = e.Graphics;
            if (FloatingDock)
            {
                PaintDock(graphics);
                return;
            }
            if (Backdrop.AppliesTo(this))
            {
                Backdrop.Paint(graphics, this, base.ClientRectangle);
                using (SolidBrush brush = new SolidBrush(Backdrop.NavFill(this, Theme.Nav)))
                {
                    graphics.FillRectangle(brush, base.ClientRectangle);
                }
            }
            else if (Theme.LightMode)
            {
                using (LinearGradientBrush brush2 = new LinearGradientBrush(base.ClientRectangle, Theme.Nav, Col.Lerp(Theme.Nav, Theme.Bg, 0.58f), LinearGradientMode.Horizontal))
                {
                    graphics.FillRectangle(brush2, base.ClientRectangle);
                }
            }
            else
            {
                using (SolidBrush brush3 = new SolidBrush(Theme.Nav))
                {
                    graphics.FillRectangle(brush3, base.ClientRectangle);
                }
            }
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            DrawTechTexture(graphics);
            using (Pen pen = new Pen(Theme.Accent, Math.Max(1f, Dpi.S(1))))
            {
                graphics.DrawLine(pen, 0, 0, base.Width, 0);
            }
            if (showBranding && !TightHeight)
            {
                if (logo != null)
                {
                    graphics.DrawImage(logo, IconOnly ? ((base.Width - Dpi.S(46)) / 2) : (CompactRail ? Dpi.S(12) : Dpi.S(20)), Dpi.S(26), Dpi.S(46), Dpi.S(46));
                }
                if (!CompactRail)
                {
                    TextRenderer.DrawText(graphics, "PAVISE", Theme.UI(16.5f, true), new Rectangle(Dpi.S(78), Dpi.S(24), base.Width - Dpi.S(84), Dpi.S(30)), Theme.Fg, TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                }
                if (!CompactRail)
                {
                    TextRenderer.DrawText(graphics, "AUTO GUARD " + App.Version, Theme.Mono(7.5f), new Rectangle(Dpi.S(79), Dpi.S(57), base.Width - Dpi.S(84), Dpi.S(18)), Theme.Faint, TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                }
            }
            if (!string.IsNullOrEmpty(SectionTitle) && !TightHeight && !IconOnly)
            {
                TextRenderer.DrawText(graphics, SectionTitle, Theme.UI(10f, true), new Rectangle(Pad + Dpi.S(12), TopPad - Dpi.S(34), Math.Max(1, base.Width - Pad * 2 - Dpi.S(24)), Dpi.S(24)), Theme.Dim, TextFormatFlags.EndEllipsis | TextFormatFlags.VerticalCenter);
            }
            using (Pen pen2 = new Pen(Theme.Stroke))
            {
                graphics.DrawLine(pen2, base.Width - 1, 0, base.Width - 1, base.Height);
            }
            GraphicsState gstate = graphics.Save();
            graphics.SetClip(new Rectangle(0, TopPad, base.Width, Math.Max(0, base.Height - TopPad - BottomPad)));
            int slotOfItemResult = SlotOfItem(sel);
            int slotYResult = SlotY(slotOfItemResult);
            if (!CanAnimateIndicator || indicator.Target != (float)slotYResult)
            {
                indicator.Set(slotYResult);
            }
            if (slotOfItemResult >= 0)
            {
                int roundedValue = (int)Math.Round(indicator.Value);
                Rectangle r = new Rectangle(Pad, roundedValue, base.Width - Pad * 2, ItemH);
                using (GraphicsPath path = Theme.TechPath(r, Dpi.S(8)))
                {
                    using (SolidBrush brush4 = new SolidBrush(Col.Alpha(Theme.Accent, Theme.LightMode ? 38 : 22)))
                    {
                        graphics.FillPath(brush4, path);
                    }
                    using (Pen pen3 = new Pen(Col.Alpha(Theme.Accent, Theme.LightMode ? 124 : 76)))
                    {
                        graphics.DrawPath(pen3, path);
                    }
                }
                Rectangle r2 = new Rectangle(Pad, roundedValue + Dpi.S(12), Dpi.S(4), ItemH - Dpi.S(24));
                using (GraphicsPath path2 = Theme.Rounded(r2, Dpi.S(1)))
                {
                    using (SolidBrush brush5 = new SolidBrush(Theme.Accent))
                    {
                        graphics.FillPath(brush5, path2);
                    }
                }
            }
            for (int i = 0; i < groupSlots.Length; i++)
            {
                if (GroupH == 0)
                {
                    break;
                }
                int onPaintValue = groupSlots[i];
                if (onPaintValue < 0 || onPaintValue >= order.Length)
                {
                    continue;
                }
                string message = groupTexts[i] ?? "";
                int remainingSlotY = SlotY(onPaintValue) - GroupH;
                Font font = Theme.MonoFor(message, 6.5f);
                int width = TextRenderer.MeasureText(graphics, message, font).Width;
                int top = remainingSlotY + GroupH / 2;
                using (Pen pen4 = new Pen(Theme.Stroke))
                {
                    if (message.Length > 0)
                    {
                        TextRenderer.DrawText(graphics, message, font, new Rectangle(Pad + Dpi.S(13), remainingSlotY, base.Width - Pad * 2 - Dpi.S(13), GroupH), Theme.Faint, TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                        graphics.DrawLine(pen4, Pad + Dpi.S(17) + width + Dpi.S(8), top, base.Width - Pad - Dpi.S(2), top);
                    }
                    else
                    {
                        graphics.DrawLine(pen4, Pad + Dpi.S(6), top, base.Width - Pad - Dpi.S(6), top);
                    }
                }
            }
            for (int j = 0; j < order.Length; j++)
            {
                int onPaintValue2 = order[j];
                int slotYResult2 = SlotY(j);
                if (slotYResult2 + ItemH <= TopPad || slotYResult2 >= base.Height - BottomPad)
                {
                    continue;
                }
                bool isSelected = onPaintValue2 == sel;
                if (!isSelected && onPaintValue2 == hoverIdx)
                {
                    Rectangle r3 = new Rectangle(Pad, slotYResult2, base.Width - Pad * 2, ItemH);
                    using (SolidBrush brush6 = new SolidBrush(Col.Alpha(Theme.Fg, Theme.LightMode ? 16 : 9)))
                    {
                        using (GraphicsPath path3 = Theme.TechPath(r3, Dpi.S(8)))
                        {
                            graphics.FillPath(brush6, path3);
                        }
                    }
                }
                Color color = ((!isSelected) ? ((onPaintValue2 == hoverIdx) ? Theme.Fg : Theme.Dim) : (Theme.LightMode ? Theme.Accent : Color.White));
                Rectangle b = new Rectangle(IconOnly ? ((base.Width - Dpi.S(20)) / 2) : (Pad + Dpi.S(CompactRail ? 12 : 20)), slotYResult2 + (ItemH - Dpi.S(20)) / 2, Dpi.S(20), Dpi.S(20));
                Glyphs.Draw(graphics, glyphs[onPaintValue2], b, isSelected ? Theme.Accent : color);
                if (!IconOnly)
                {
                    int rightOffset = b.Right + Dpi.S(CompactRail ? 10 : 16);
                    Rectangle bounds = new Rectangle(rightOffset, slotYResult2, base.Width - Pad - Dpi.S(10) - rightOffset, ItemH);
                    Font font2 = Theme.UI(11f, isSelected);
                    TextRenderer.DrawText(graphics, labels[onPaintValue2], font2, bounds, color, TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter);
                }
            }
            graphics.Restore(gstate);
            if (ScrollMaximum <= 0)
            {
                return;
            }
            int lowerBound = Math.Max(1, FlowBottom - TopPad);
            int height = Math.Min(lowerBound, Math.Max(Dpi.S(18), lowerBound * lowerBound / (lowerBound + ScrollMaximum)));
            int top2 = TopPad + (lowerBound - height) * scrollOffset / Math.Max(1, ScrollMaximum);
            using (SolidBrush brush7 = new SolidBrush(Theme.Faint))
            {
                graphics.FillRectangle(brush7, base.Width - Dpi.S(4), top2, Math.Max(1, Dpi.S(2)), height);
            }
        }

        private void DrawTechTexture(Graphics g)
        {
            RogSurface.Draw(g, base.ClientRectangle, true);
        }

        private static GraphicsPath DockPath(Rectangle bounds, int cut)
        {
            int minLimit = Math.Max(0, Math.Min(cut, Math.Min(bounds.Width, bounds.Height) / 2));
            GraphicsPath graphicsPath = new GraphicsPath();
            graphicsPath.AddPolygon(new Point[8]
            {
                new Point(bounds.Left + minLimit, bounds.Top),
                new Point(bounds.Right - minLimit, bounds.Top),
                new Point(bounds.Right, bounds.Top + minLimit),
                new Point(bounds.Right, bounds.Bottom - minLimit),
                new Point(bounds.Right - minLimit, bounds.Bottom),
                new Point(bounds.Left + minLimit, bounds.Bottom),
                new Point(bounds.Left, bounds.Bottom - minLimit),
                new Point(bounds.Left, bounds.Top + minLimit)
            });
            graphicsPath.CloseFigure();
            return graphicsPath;
        }

        private static void DockGlow(Graphics g, float cx, float cy, float rx, float ry, Color color, int alpha)
        {
            if (alpha <= 0 || rx < 1 || ry < 1) return;
            using (var path = new GraphicsPath())
            {
                path.AddEllipse(cx - rx, cy - ry, rx * 2, ry * 2);
                using (var glow = new PathGradientBrush(path))
                {
                    glow.CenterColor = Col.Alpha(color, alpha);
                    glow.SurroundColors = new[] { Col.Alpha(color, 0) };
                    g.FillPath(glow, path);
                }
            }
        }

        private static LinearGradientBrush DockFill(Rectangle body)
        {
            Color top = Theme.LightMode ? Color.FromArgb(253, 254, 255) : Color.FromArgb(28, 34, 42);
            Color bottom = Theme.LightMode ? Color.FromArgb(231, 237, 244) : Color.FromArgb(16, 21, 27);
            return new LinearGradientBrush(body, top, bottom, LinearGradientMode.Vertical);
        }

        private static void PaintDockShell(Graphics g, Rectangle body, Color accent)
        {
            int bevel = Dpi.S(11);
            var shadow = body;
            shadow.Offset(0, Dpi.S(2));
            using (var edge = DockPath(shadow, bevel))
            using (var shade = new SolidBrush(Color.FromArgb(Theme.LightMode ? 18 : 74, Color.Black)))
                g.FillPath(shade, edge);

            Color rim = Theme.LightMode ? Color.FromArgb(173, 185, 201) : Color.FromArgb(52, 62, 75);
            using (var path = DockPath(body, bevel))
            using (var fill = DockFill(body))
            using (var outline = new Pen(rim))
            {
                g.FillPath(fill, path);
                g.DrawPath(outline, path);
            }

            // Opposite corners echo the bevel of the selected tab.
            float weight = Math.Max(1f, Dpi.Scale);
            using (var line = new Pen(Col.Alpha(accent, 221), weight))
            using (var inset = new Pen(Col.Alpha(accent, 64), weight))
            {
                for (int side = 0; side < 2; side++)
                {
                    int dir = side == 0 ? 1 : -1;
                    int x = side == 0 ? body.Left : body.Right;
                    int y = side == 0 ? body.Top : body.Bottom;
                    int dx = dir * bevel, s = dir * Dpi.S(3);
                    g.DrawLines(line, new[] { new Point(x, y + dir * Dpi.S(23)), new Point(x, y + dx),
                        new Point(x + dx, y), new Point(x + dir * Dpi.S(43), y) });
                    g.DrawLines(inset, new[] { new Point(x + s, y + dir * Dpi.S(23)), new Point(x + s, y + dx + dir),
                        new Point(x + dx + dir, y + s), new Point(x + dir * Dpi.S(29), y + s) });
                    g.DrawLine(line, x + dir * Dpi.S(46), y, x + dir * Dpi.S(49), y);
                    g.DrawLine(line, x + dir * Dpi.S(52), y, x + dir * Dpi.S(54), y);
                }
            }
        }

        private void PaintDockDividers(Graphics g)
        {
            if (DockRows > 1) return;
            int[] divisions = DockDividers ?? groupSlots;
            using (var pen = new Pen(Theme.LightMode ? Color.FromArgb(189, 199, 211) : Color.FromArgb(53, 63, 75)))
            {
                foreach (int slot in divisions)
                {
                    if (slot < 1 || slot >= order.Length) continue;
                    Rectangle one = ItemBounds(slot - 1), two = ItemBounds(slot);
                    if (one.Top != two.Top) continue;
                    int x = (one.Right + two.Left) / 2;
                    int y = two.Top + two.Height / 2;
                    g.DrawLine(pen, x, y - Dpi.S(11), x, y + Dpi.S(11));
                }
            }
        }

        private static void PaintDockLight(Graphics g, Rectangle row, int x, int slotWidth, Color accent, float opacity)
        {
            int half = Math.Min(Dpi.S(26), slotWidth / 3);
            if (half < Dpi.S(8) || opacity <= 0.01f) return;
            int y = row.Bottom;
            int length = Math.Min(slotWidth / 2, Dpi.S(50));
            var clip = g.Save();
            g.SetClip(row, CombineMode.Intersect);
            DockGlow(g, x, y, length + Dpi.S(8), row.Height * 1.25f, accent,
                (int)((Theme.LightMode ? 45 : 66) * opacity));
            // Fade the diagonal texture out towards the sides of the light.
            int span = Dpi.S(34), pitch = Math.Max(3, Dpi.S(5));
            using (var stripe = new Pen(Col.Alpha(accent, 14)))
            {
                for (int delta = -length; delta < length; delta += pitch)
                {
                    float falloff = 1f - Math.Abs(delta) / (float)length;
                    stripe.Color = Col.Alpha(accent, (int)(24 * opacity * falloff));
                    g.DrawLine(stripe, x + delta, y, x + delta + span / 2, y - span * 3 / 4);
                }
            }
            g.Restore(clip);

            // Fall to zero inside the three pixels of clearance below the rail.
            DockGlow(g, x, y - Dpi.S(1), half + Dpi.S(16), Dpi.S(4), accent,
                (int)(opacity * (Theme.LightMode ? 80 : 155)));
            float thick = Math.Max(1.5f, Dpi.Scale * 2);
            using (var beam = new SolidBrush(Col.Alpha(Col.Lerp(accent, Color.White, Theme.LightMode ? 0f : .18f), (int)(opacity * 255))))
            {
                float d = thick / 2;
                g.FillPolygon(beam, new[] { new PointF(x-half+d,y-d), new PointF(x+half+d,y-d),
                    new PointF(x+half-d,y+d), new PointF(x-half-d,y+d) });
                for (int side = -1; side <= 1; side += 2)
                {
                    float p = x + side * (half + Dpi.S(5));
                    g.FillPolygon(beam, new[] { new PointF(p-d,y-d),new PointF(p+3*d,y-d),
                        new PointF(p+d,y+d),new PointF(p-3*d,y+d) });
                }
            }
        }

        private void PaintDockBadge(Graphics g, int cx, int cy, float amount, Color accent)
        {
            if (amount <= .01f) return;
            float scale = (DockRows == 1 ? .66f : .54f) * Dpi.Scale * (.68f + .32f * amount);
            int alpha = (int)(amount * 255);
            bool light = Theme.LightMode;
            Color rim = light ? Color.FromArgb(159, 175, 195) : Color.FromArgb(66, 72, 84);
            Color body = light ? Color.White : Color.FromArgb(11, 14, 20);
            Color inner = Col.Lerp(light ? Color.White : Color.FromArgb(21, 25, 33), accent, light ? .09f : .14f);
            var saved = g.Save();
            g.TranslateTransform(cx, cy);
            g.ScaleTransform(scale, scale);
            DockGlow(g, 0, -5, 76, 27, accent, (int)(amount * (light ? 43 : 76)));
            using (var outer = new GraphicsPath())
            using (var inset = new GraphicsPath())
            using (var pen = new Pen(Col.Alpha(rim, alpha), 1.25f) { LineJoin = LineJoin.Round })
            using (var fill = new SolidBrush(Col.Alpha(body, alpha)))
            {
                outer.AddPolygon(new[] { new Point(-29,-31), new Point(29,-31), new Point(35,-25), new Point(35,11),
                    new Point(18,27), new Point(-18,27), new Point(-35,11), new Point(-35,-25) });
                inset.AddPolygon(new[] { new Point(-27,-27), new Point(27,-27), new Point(31,-23), new Point(31,9),
                    new Point(16,23), new Point(-16,23), new Point(-31,9), new Point(-31,-23) });
                g.FillPath(fill, outer);
                g.DrawPath(pen, outer);
                fill.Color = Col.Alpha(inner, alpha);
                g.FillPath(fill, inset);
                pen.Color = Col.Alpha(accent, alpha);
                pen.Width = 1.5f;
                g.DrawPath(pen, inset);
                g.DrawLines(pen, new[] { new Point(-27,4), new Point(-27,8), new Point(-16,18) });
                g.DrawLines(pen, new[] { new Point(27,4), new Point(27,8), new Point(16,18) });
                pen.Width = 2.5f;
                pen.Color = Col.Alpha(Col.Lerp(accent, Color.White, light ? 0f : .22f), alpha);
                g.DrawLine(pen, -15,-30,15,-30);
                g.DrawLine(pen, -6,26,6,26);
                DockGlow(g, 0, 0, 24, 23, accent, (int)(amount * (light ? 28 : 58)));
            }
            g.Restore(saved);
        }

        private const TextFormatFlags DockTextFlags = TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPrefix |
            TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis;

        private static void PaintDockMarks(Graphics g, string text, Font font, Rectangle label, Color accent)
        {
            int width = TextRenderer.MeasureText(g, text, font, new Size(int.MaxValue, int.MaxValue),
                TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding).Width;
            if (width + Dpi.S(18) > label.Width) return;
            int inset = width / 2 + Dpi.S(7);
            int cy = label.Top + label.Height / 2 + Dpi.S(1);
            using (var pen = new Pen(accent, Math.Max(1.4f, Dpi.Scale * 2)))
            {
                for (int side = -1; side <= 1; side += 2)
                {
                    int x = label.Left + label.Width / 2 + side * inset;
                    g.DrawLine(pen, x - Dpi.S(1), cy + Dpi.S(2), x + Dpi.S(1), cy - Dpi.S(2));
                }
            }
        }

        // Cache only the idle frame. The selected, hovered and settling tabs are
        // cleared back to the shell gradient before drawing the moving light.
        private BufferedGraphicsContext dockContext;
        private BufferedGraphics dockIdle;
        private Size dockSize;
        private Rectangle dockCanvas;
        private Color dockAccent;
        private float dockScale;
        private bool dockLight;

        private void DropDockFrame()
        {
            if (dockIdle != null) { dockIdle.Dispose(); dockIdle = null; }
            if (dockContext != null) { dockContext.Dispose(); dockContext = null; }
        }

        private bool DynamicDockSlot(int slot)
        {
            return order[slot] == sel || order[slot] == hoverIdx || dockLift[slot].Value > 0f;
        }

        private bool PaintDockBase(Graphics g, Rectangle body, Color accent, Color idle, Font font)
        {
            // A custom backdrop can change without a resize. Keep it live.
            if (Backdrop.AppliesTo(this) || Theme.ThemeAnimating)
            {
                DropDockFrame();
                WorkspaceCanvasSurface.Paint(g, this, ClientRectangle);
                PaintDockShell(g, body, accent);
                PaintDockDividers(g);
                return false;
            }

            // WorkspaceCanvasSurface draws in window coordinates.
            var canvas = new Rectangle(Point.Empty, ClientSize);
            for (Control parent = this; parent != null; parent = parent.Parent)
            {
                if (parent is Form) { canvas.Size = parent.ClientSize; break; }
                canvas.Offset(parent.Left, parent.Top);
            }
            if (dockIdle == null || dockSize != ClientSize || dockCanvas != canvas ||
                dockAccent != accent || dockLight != Theme.LightMode || dockScale != Dpi.Scale)
            {
                DropDockFrame();
                // A native surface lets GDI blend glyph edges against the actual gradient.
                // Keep this buffer independent of the application's shared paint buffer.
                dockContext = new BufferedGraphicsContext { MaximumBuffer = new Size(Width + 1, Height + 1) };
                dockIdle = dockContext.Allocate(g, ClientRectangle);
                Graphics layer = dockIdle.Graphics;
                WorkspaceCanvasSurface.Paint(layer, this, ClientRectangle);
                layer.SmoothingMode = SmoothingMode.AntiAlias;
                PaintDockShell(layer, body, accent);
                PaintDockDividers(layer);
                for (int slot = 0; slot < order.Length; slot++)
                {
                    int item = order[slot];
                    Glyphs.DrawDock(layer, glyphs[item], DockIconBounds(slot, 0f), idle);
                    TextRenderer.DrawText(layer, labels[item], font, DockLabelBounds(slot), idle, DockTextFlags);
                }
                dockSize = ClientSize;
                dockCanvas = canvas;
                dockAccent = accent;
                dockLight = Theme.LightMode;
                dockScale = Dpi.Scale;
            }
            dockIdle.Render(g);
            using (var fill = DockFill(body))
            {
                for (int slot = 0; slot < order.Length; slot++)
                {
                    if (!DynamicDockSlot(slot)) continue;
                    g.FillRectangle(fill, Rectangle.Inflate(ItemBounds(slot), -Dpi.S(3), 0));
                }
            }
            return true;
        }

        private void PaintDock(Graphics g)
        {
            Rectangle body = DockBounds;
            if (body.Width < 2 || body.Height < 2) return;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Color accent = Theme.Accent;

            int selectedSlot = SlotOfItem(sel);
            if (!CanAnimateIndicator || UiClock.SnapToTargets)
            {
                SetDockLift(selectedSlot, false);
                if (selectedSlot >= 0)
                {
                    indicator.Set(SlotY(selectedSlot));
                    indicatorCross.Set(ItemBounds(selectedSlot).Top);
                }
            }
            Font font = DockLabelFont;
            Color idle = Theme.LightMode ? Theme.Dim : Color.FromArgb(171, 181, 195);
            bool cached = PaintDockBase(g, body, accent, idle, font);
            if (selectedSlot >= 0)
            {
                Rectangle target = ItemBounds(selectedSlot);
                int cx = (int)Math.Round(indicator.Value);
                // A wrapped dock cross-fades between rows instead of dragging
                // a bright horizontal line over text in the neighbouring row.
                for (int first = 0; first < order.Length; first += DockColumns)
                {
                    var row = ItemBounds(first);
                    float opacity = 1f - Math.Abs(row.Top - indicatorCross.Value) / (row.Height + Dpi.S(12));
                    int top = row.Top - Dpi.S(4);
                    int bottom = first + DockColumns >= order.Length ? body.Bottom : row.Bottom + Dpi.S(4);
                    PaintDockLight(g, Rectangle.FromLTRB(body.Left, top, body.Right, bottom), cx, target.Width, accent, opacity);
                }
            }

            Color lit = Theme.LightMode ? accent : Col.Lerp(accent, Color.White, .22f);
            for (int slot = 0; slot < order.Length; slot++)
            {
                if (cached && !DynamicDockSlot(slot)) continue;
                int item = order[slot];
                bool selected = item == sel;
                bool over = !selected && item == hoverIdx;
                Rectangle cell = ItemBounds(slot);
                Rectangle icon = DockIconBounds(slot);
                Rectangle label = DockLabelBounds(slot);
                int cx = cell.Left + cell.Width / 2;
                float lift = dockLift[slot].Value;
                if (over)
                {
                    DockGlow(g, cx, cell.Top + cell.Height / 2, cell.Width / 2, cell.Height / 2, accent, 24);
                    icon.Offset(0, -Dpi.S(1));
                }
                PaintDockBadge(g, cx, DockIconCentreY(cell, lift), lift, accent);
                Glyphs.DrawDock(g, glyphs[item], icon, over ? lit : Col.Lerp(idle, lit, lift));
                TextRenderer.DrawText(g, labels[item], font, label, selected || over ? Theme.Fg : idle, DockTextFlags);
                if (selected) PaintDockMarks(g, labels[item], font, label, accent);
                if (WantsFocusCue && item == (hoverIdx >= 0 ? hoverIdx : sel))
                {
                    using (var path = DockPath(Rectangle.Inflate(cell, -Dpi.S(1), 0), Dpi.S(6)))
                    using (var pen = new Pen(Col.Alpha(accent, 195)) { DashStyle = DashStyle.Dot })
                        g.DrawPath(pen, path);
                }
            }
        }
    }
}
