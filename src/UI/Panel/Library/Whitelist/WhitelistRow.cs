using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace PaviseApp
{
    /// <summary>
    /// 右侧操作列的宽度。徽章和详情按钮是不同语言、不同字号，固定像素会在长翻译上截断，
    /// 所以按当前语言和 DPI 实测一次，所有行共用同一组槽宽。
    /// </summary>
    internal static class WhitelistRailMetrics
    {
        private const int BadgeMin = 92;
        private const int BadgeMax = 160;
        private const int DetailsMin = 54;
        private const int DetailsMax = 96;
        private const int StateMin = 100;
        private const int StateMax = 180;

        private static int cachedLanguage = int.MinValue;
        private static float cachedScale = -1f;
        private static int badgeSlotWidth;
        private static int detailsWidth;
        private static int stateSlotWidth;

        internal static int BadgeSlotWidth
        {
            get
            {
                Ensure();
                return badgeSlotWidth;
            }
        }

        internal static int DetailsWidth
        {
            get
            {
                Ensure();
                return detailsWidth;
            }
        }

        internal static int StateSlotWidth
        {
            get
            {
                Ensure();
                return stateSlotWidth;
            }
        }

        private static void Ensure()
        {
            float scale = Dpi.Scale;
            if (cachedLanguage == Lang.Cur && Math.Abs(cachedScale - scale) < 0.001f)
            {
                return;
            }
            cachedLanguage = Lang.Cur;
            cachedScale = scale;

            int widestBadge = 0;
            string[] badgeKeys = { "white.auto.badge", "white.platform.badge", "white.badge.family", "white.required.badge", "white.exempt.off" };
            Font badgeFont = Theme.UI(7.3f, false);
            for (int i = 0; i < badgeKeys.Length; i++)
            {
                string text = Lang.T(badgeKeys[i]);
                if (string.IsNullOrEmpty(text))
                {
                    continue;
                }
                widestBadge = Math.Max(widestBadge, Measure(text, badgeFont));
            }

            Font detailsFont = Theme.UI(7.6f, false);
            int detailsTextWidth = Measure(Lang.Text("详情", "Details"), detailsFont);

            Font stateFont = Theme.UI(7.6f, false);
            int widestState = Math.Max(
                Measure(Lang.F("white.state.running", 9999), stateFont),
                Math.Max(Measure(Lang.T("white.state.idle"), stateFont), Measure(Lang.T("white.matches.pending"), stateFont)));

            badgeSlotWidth = Clamp(widestBadge + Theme.S(16), Theme.S(BadgeMin), Theme.S(BadgeMax));
            detailsWidth = Clamp(detailsTextWidth + Theme.S(18), Theme.S(DetailsMin), Theme.S(DetailsMax));
            stateSlotWidth = Clamp(widestState + Theme.S(23), Theme.S(StateMin), Theme.S(StateMax));
        }

        private static int Measure(string text, Font font)
        {
            return TextRenderer.MeasureText(text, font, new Size(int.MaxValue, int.MaxValue), TextFormatFlags.NoPadding | TextFormatFlags.SingleLine).Width;
        }

        private static int Clamp(int value, int min, int max)
        {
            return Math.Max(min, Math.Min(max, value));
        }
    }

    /// <summary>
    /// 白名单列表的一行。行本身只负责选中；开关和详情按钮是真实子控件，各自处理点击。
    /// </summary>
    internal sealed class WhitelistRow : UserControl
    {
        private readonly Toggle toggle;
        private readonly PillButton details;
        private PanelForm.WhitelistItem item;
        private bool selected;
        private bool hovered;
        private bool editable;
        private bool enabled;
        private bool showToggle;
        private bool showDetails;
        private int toggleX;
        private int detailsX;
        private int lockX;
        private int badgeRight;

        internal PanelForm.WhitelistItem Item
        {
            get { return item; }
        }

        internal bool ToggleVisible
        {
            get { return showToggle; }
        }

        internal bool ToggleChecked
        {
            get { return toggle.Checked; }
        }

        internal event EventHandler SelectionRequested;
        internal event EventHandler DetailsRequested;
        internal event EventHandler ToggleRequested;

        internal WhitelistRow()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            BackColor = Theme.Card;
            ForeColor = Theme.Fg;
            Height = Theme.S(56);
            TabStop = false;
            AccessibleRole = AccessibleRole.ListItem;

            toggle = PanelForm.MakeSwitch(true, OnToggleChanged);
            toggle.Compact = false;
            toggle.PerformanceConsole = true;
            toggle.HideConsoleText = true;
            toggle.Visible = false;
            toggle.TabStop = true;
            toggle.Bg = Theme.Card;
            Controls.Add(toggle);

            details = new PillButton(Lang.Text("详情", "Details"), BtnKind.Normal);
            details.Height = Theme.S(24);
            details.Width = WhitelistRailMetrics.DetailsWidth;
            details.Font = Theme.UI(7.6f, false);
            details.Visible = false;
            details.TabStop = true;
            details.Click += OnDetailsClick;
            Controls.Add(details);
            toggle.MouseDown += OnChildMouseDown;
            details.MouseDown += OnChildMouseDown;
        }

        internal void Bind(PanelForm.WhitelistItem value)
        {
            item = value;
            editable = item != null && item.Automatic && !string.IsNullOrEmpty(item.GroupId) && BuiltinProtectionCatalog.IsGroupEditable(item.GroupId);
            enabled = !editable || BuiltinProtectionCatalog.IsGroupEnabled(item.GroupId);
            showToggle = editable;
            showDetails = item != null && (item.Automatic || item.DetailsAvailable);
            toggle.Visible = showToggle;
            toggle.SetSilently(enabled);
            toggle.AccessibleName = (enabled ? Lang.Text("停用 ", "Turn off ") : Lang.Text("恢复 ", "Restore ")) + ((item == null) ? "" : item.Title);
            details.Visible = showDetails;
            details.AccessibleName = Lang.Text("查看详情", "View details");
            AccessibleName = (item == null) ? "" : item.Title;
            ApplyRowBackground();
            PerformLayout();
            Invalidate();
        }

        private void ApplyRowBackground()
        {
            Color back = selected ? Theme.Sel : (hovered ? Theme.CardHover : Theme.Card);
            if (BackColor != back)
            {
                BackColor = back;
            }
            if (toggle.Bg != back)
            {
                toggle.Bg = back;
                toggle.Invalidate();
            }
        }

        internal void SetSelected(bool value)
        {
            if (selected == value)
            {
                return;
            }
            selected = value;
            ApplyRowBackground();
            Invalidate();
        }

        internal void SetToggleSilently(bool value)
        {
            enabled = value;
            toggle.SetSilently(value);
            toggle.AccessibleName = (enabled ? Lang.Text("停用 ", "Turn off ") : Lang.Text("恢复 ", "Restore ")) + ((item == null) ? "" : item.Title);
            Invalidate();
        }

        internal void RequestToggle()
        {
            if (!editable)
            {
                return;
            }
            RequestSelection();
            toggle.PerformClick();
        }

        internal void RequestDetails()
        {
            if (item == null || (!item.Automatic && !item.DetailsAvailable))
            {
                return;
            }
            RequestSelection();
            if (DetailsRequested != null)
            {
                DetailsRequested(this, EventArgs.Empty);
            }
        }

        private void RequestSelection()
        {
            if (SelectionRequested != null)
            {
                SelectionRequested(this, EventArgs.Empty);
            }
        }

        private void OnToggleChanged(object sender, EventArgs e)
        {
            if (!editable)
            {
                return;
            }
            RequestSelection();
            if (ToggleRequested != null)
            {
                ToggleRequested(this, EventArgs.Empty);
            }
        }

        private void OnDetailsClick(object sender, EventArgs e)
        {
            RequestDetails();
        }

        internal void EnableFileDrop(DragEventHandler enter, DragEventHandler drop)
        {
            AllowDrop = true;
            DragEnter += enter;
            DragDrop += drop;
            if (toggle != null)
            {
                toggle.AllowDrop = true;
                toggle.DragEnter += enter;
                toggle.DragDrop += drop;
            }
            if (details != null)
            {
                details.AllowDrop = true;
                details.DragEnter += enter;
                details.DragDrop += drop;
            }
        }

        internal void AttachContextMenu(ContextMenuStrip menu)
        {
            ContextMenuStrip = menu;
            if (toggle != null)
            {
                toggle.ContextMenuStrip = menu;
            }
            if (details != null)
            {
                details.ContextMenuStrip = menu;
            }
        }

        private void OnChildMouseDown(object sender, MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Right)
            {
                RequestSelection();
            }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button == MouseButtons.Right)
            {
                RequestSelection();
            }
            else if (e.Button == MouseButtons.Left)
            {
                RequestSelection();
            }
        }

        protected override void OnMouseDoubleClick(MouseEventArgs e)
        {
            base.OnMouseDoubleClick(e);
            if (e.Button == MouseButtons.Left && item != null && (item.Automatic || item.DetailsAvailable))
            {
                RequestDetails();
            }
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            base.OnMouseEnter(e);
            hovered = true;
            ApplyRowBackground();
            Invalidate();
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            hovered = false;
            ApplyRowBackground();
            Invalidate();
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            if (toggle == null || details == null)
            {
                return;
            }
            int right = ClientSize.Width - Theme.S(16);
            int railDetailsWidth = WhitelistRailMetrics.DetailsWidth;
            toggleX = right - Theme.S(44);
            detailsX = toggleX - Theme.S(8) - railDetailsWidth;
            lockX = detailsX - Theme.S(8) - Theme.S(16);
            badgeRight = lockX - Theme.S(8);
            toggle.SetBounds(toggleX, (Height - Theme.S(24)) / 2, Theme.S(44), Theme.S(24));
            details.SetBounds(detailsX, (Height - Theme.S(24)) / 2, railDetailsWidth, Theme.S(24));
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if (item == null)
            {
                return;
            }
            Graphics graphics = e.Graphics;
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle bounds = ClientRectangle;
            using (SolidBrush background = new SolidBrush(BackColor))
            {
                graphics.FillRectangle(background, bounds);
            }

            Rectangle row = new Rectangle(bounds.Left + Theme.S(2), bounds.Top + Theme.S(2), Math.Max(1, bounds.Width - Theme.S(4)), Math.Max(1, bounds.Height - Theme.S(4)));
            bool active = selected || hovered;
            using (GraphicsPath path = Theme.TechPath(row, Theme.S(6)))
            {
                if (active)
                {
                    using (SolidBrush fill = new SolidBrush(selected ? Theme.Sel : Theme.CardHover))
                    {
                        graphics.FillPath(fill, path);
                    }
                    using (Pen border = new Pen(selected ? Col.Alpha(Theme.Accent, 140) : Theme.StrokeHi))
                    {
                        graphics.DrawPath(border, path);
                    }
                }
            }
            if (selected)
            {
                using (Pen accent = new Pen(Theme.Accent, Math.Max(1f, Theme.S(2))))
                {
                    graphics.DrawLine(accent, row.Left, row.Top + Theme.S(8), row.Left, row.Bottom - Theme.S(8));
                }
            }

            int iconSize = Theme.S(28);
            Rectangle icon = new Rectangle(bounds.Left + Theme.S(13), bounds.Top + (bounds.Height - iconSize) / 2, iconSize, iconSize);
            DrawRowIcon(graphics, icon);

            int textLeft = icon.Right + Theme.S(12);
            bool locked = item.Automatic && !editable;
            if (locked)
            {
                int lockSize = Theme.S(14);
                DrawLock(graphics, new Rectangle(lockX, (bounds.Height - lockSize) / 2, lockSize, lockSize), Theme.Dim);
            }

            string badge = BadgeText();
            int badgeWidth = 0;
            Rectangle badgeBox = Rectangle.Empty;
            if (!string.IsNullOrEmpty(badge) && bounds.Width >= Theme.S(360))
            {
                badgeWidth = WhitelistRailMetrics.BadgeSlotWidth;
                badgeBox = new Rectangle(badgeRight - badgeWidth, (bounds.Height - Theme.S(23)) / 2, badgeWidth, Theme.S(23));
                DrawBadge(graphics, badgeBox, badge);
            }

            bool showState = !item.Automatic && item.Keyword == null && item.View != null
                && !item.View.Required && Dpi.U(ClientSize.Width) >= 640;
            Rectangle stateBox = Rectangle.Empty;
            if (showState)
            {
                int stateRight = ((badgeWidth > 0) ? badgeBox.Left : badgeRight) - Theme.S(8);
                int stateWidth = WhitelistRailMetrics.StateSlotWidth;
                stateBox = new Rectangle(stateRight - stateWidth, bounds.Top, stateWidth, bounds.Height);
            }

            int textLimit = showState
                ? (stateBox.Left - Theme.S(10))
                : ((badgeWidth > 0) ? (badgeRight - badgeWidth - Theme.S(10)) : (badgeRight - Theme.S(8)));
            int textWidth = Math.Max(Theme.S(40), textLimit - textLeft);
            Color titleColor = (editable && !enabled) ? Theme.Faint : ((item.View != null && item.View.Required) ? Theme.Dim : Theme.Fg);
            TextRenderer.DrawText(graphics, item.Title, Theme.UI(9.3f, true), new Rectangle(textLeft, bounds.Top + Theme.S(6), textWidth, Theme.S(22)), titleColor, TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            TextRenderer.DrawText(graphics, item.Subtitle, Theme.UI(7.7f, false), new Rectangle(textLeft, bounds.Top + Theme.S(29), textWidth, Theme.S(18)), Theme.Faint, TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            if (showState)
            {
                DrawStateText(graphics, stateBox);
            }

            if (!active)
            {
                using (Pen separator = new Pen(Col.Alpha(Theme.Stroke, 100)))
                {
                    graphics.DrawLine(separator, bounds.Left + Theme.S(13), bounds.Bottom - 1, bounds.Right - Theme.S(12), bounds.Bottom - 1);
                }
            }
        }

        private void DrawStateText(Graphics graphics, Rectangle box)
        {
            if (string.IsNullOrEmpty(item.StateText))
            {
                return;
            }
            bool hasMatches = item.View != null && item.View.CurrentMatches > 0;
            Color color = hasMatches ? Theme.Green : Theme.Faint;
            int dot = Theme.S(5);
            using (SolidBrush brush = new SolidBrush(color))
            {
                graphics.FillEllipse(brush, box.Left, box.Top + (box.Height - dot) / 2, dot, dot);
            }
            TextRenderer.DrawText(graphics, item.StateText, Theme.UI(7.6f, false),
                new Rectangle(box.Left + Theme.S(11), box.Top, box.Width - Theme.S(11), box.Height), color,
                TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }

        private string BadgeText()
        {
            if (editable && !enabled)
            {
                return Lang.T("white.exempt.off");
            }
            return item.Badge ?? "";
        }

        // 手动规则显示目标 EXE 的图标 由面板按路径缓存提供 取不到时退回字形
        internal static Func<PanelForm.WhitelistItem, Bitmap> RuleIcon;

        private void DrawRowIcon(Graphics graphics, Rectangle box)
        {
            if (!item.Automatic && item.Keyword == null && item.View != null && item.View.Rule != null && RuleIcon != null)
            {
                Bitmap ruleIcon = RuleIcon(item);
                if (ruleIcon != null)
                {
                    graphics.DrawImage(ruleIcon, box);
                    return;
                }
            }
            Rectangle iconBox = box;
            iconBox.Width--;
            iconBox.Height--;
            using (GraphicsPath path = Theme.TechPath(iconBox, Theme.S(5)))
            {
                using (SolidBrush fill = new SolidBrush(Col.Alpha(Theme.Accent, 18)))
                {
                    graphics.FillPath(fill, path);
                }
                using (Pen border = new Pen(Col.Alpha(Theme.Accent, 108)))
                {
                    graphics.DrawPath(border, path);
                }
            }
            string glyph = string.IsNullOrEmpty(item.Glyph) ? "shield" : item.Glyph;
            int size = Theme.S(19);
            Glyphs.Draw(graphics, glyph, new Rectangle(box.Left + (box.Width - size) / 2, box.Top + (box.Height - size) / 2, size, size), Col.Alpha(Theme.Accent, 210));
        }

        private void DrawBadge(Graphics graphics, Rectangle box, string text)
        {
            Color color = item.Automatic ? Theme.Dim : Theme.Accent;
            using (GraphicsPath path = Theme.TechPath(box, Theme.S(4)))
            {
                using (SolidBrush fill = new SolidBrush(Col.Alpha(color, 15)))
                {
                    graphics.FillPath(fill, path);
                }
                using (Pen border = new Pen(Col.Alpha(color, 80)))
                {
                    graphics.DrawPath(border, path);
                }
            }
            TextRenderer.DrawText(graphics, text, Theme.UI(7.3f, false), box, color, TextFormatFlags.EndEllipsis | TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }

        private static void DrawLock(Graphics graphics, Rectangle box, Color color)
        {
            using (Pen pen = new Pen(color, Math.Max(1f, Theme.S(1))))
            {
                int bodyHeight = Math.Max(4, box.Height / 2);
                Rectangle body = new Rectangle(box.Left + Theme.S(2), box.Top + box.Height - bodyHeight, box.Width - Theme.S(4), bodyHeight);
                graphics.DrawRectangle(pen, body);
                int archWidth = Math.Max(4, box.Width - Theme.S(6));
                graphics.DrawArc(pen, new Rectangle(box.Left + (box.Width - archWidth) / 2, box.Top + Theme.S(1), archWidth, bodyHeight + Theme.S(2)), 180, 180);
            }
        }
    }
}
