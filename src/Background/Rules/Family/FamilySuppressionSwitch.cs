using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace PaviseApp
{
    internal sealed class FamilySuppressionSwitch : CheckBox
    {
        public Color Surface = Theme.Card;

        public bool Gated;

        public string IconKey;

        public int DetailsWidth = 26;

        public string Summary = "";

        internal string Failure;

        public Color SummaryColor = Color.Empty;

        // 非零时统一摘要起点 零值表示紧跟标题
        public int SummaryLeft;

        // 调整按钮与开关同级 单独同步底色 避免把原生 CheckBox 当作按钮容器
        internal FxControl DetailsOverlay;

        internal Color RowSurfaceColor
        {
            get
            {
                if (!base.Enabled)
                {
                    return Theme.Inset;
                }
                return Col.Lerp(Theme.Inset, Theme.Accent, (base.Checked ? 0.065f : 0.015f) + hoverMotion.Value * 0.05f);
            }
        }

        private readonly bool corePolicy;

        private Motion switchMotion;

        private Motion hoverMotion;
        private UiClock.VisibleFrame frames;

        private bool Locked
        {
            get
            {
                if (Gated)
                {
                    return !base.Checked;
                }
                return false;
            }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            switchMotion.Set(base.Checked ? 1f : 0f);
            frames = new UiClock.VisibleFrame(this, Animate);
        }

        protected override void OnHandleDestroyed(EventArgs e)
        {
            if (frames != null) { frames.Dispose(); frames = null; }
            base.OnHandleDestroyed(e);
        }

        protected override void OnCheckedChanged(EventArgs e)
        {
            base.OnCheckedChanged(e);
            if (frames != null && frames.Active && !UiClock.Suspended && !UiClock.Frozen)
            {
                switchMotion.To(base.Checked ? 1f : 0f);
                UiClock.Wake();
            }
            else
            {
                switchMotion.Set(base.Checked ? 1f : 0f);
            }
            Invalidate();
        }

        private void Animate(object sender, EventArgs e)
        {
            if (switchMotion.Value != switchMotion.Target || hoverMotion.Value != hoverMotion.Target)
            {
                bool stepSucceeded = switchMotion.Step();
                bool stepSucceeded2 = hoverMotion.Step();
                if (stepSucceeded || stepSucceeded2)
                {
                    Invalidate();
                }
            }
        }

        public FamilySuppressionSwitch()
            : this(false)
        {
        }

        public FamilySuppressionSwitch(bool isCorePolicy)
        {
            corePolicy = isCorePolicy;
            switchMotion.Speed = 0.28f;
            hoverMotion.Speed = 0.24f;
            base.AutoCheck = false;
            AutoSize = false;
            base.TabStop = true;
            Text = Lang.T(corePolicy ? "nav.corescheduling" : "lib.family.compact");
            Cursor = Cursors.Hand;
            base.AccessibleRole = AccessibleRole.CheckButton;
            SetStyle(ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
        }

        internal static int PreferredWidth(string text, bool isCorePolicy)
        {
            int width = TextRenderer.MeasureText(text, Theme.UI(8f, true), Size.Empty, TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding).Width;
            return width + Theme.S(32) + Theme.S(8) + Theme.S(44) + (isCorePolicy ? Theme.S(26) : 0);
        }

        public override Size GetPreferredSize(Size proposedSize)
        {
            return new Size(PreferredWidth(Text, corePolicy) + (corePolicy ? Theme.S(DetailsWidth - 26) : 0), Theme.S(32));
        }

        protected override bool IsInputKey(Keys keyData)
        {
            Keys keys = keyData & Keys.KeyCode;
            if (keys == Keys.Up || keys == Keys.Down || keys == Keys.Home || keys == Keys.End || keys == Keys.Prior || keys == Keys.Next)
            {
                return true;
            }
            return base.IsInputKey(keyData);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Return)
            {
                e.Handled = true;
                e.SuppressKeyPress = true;
                OnClick(EventArgs.Empty);
            }
            base.OnKeyDown(e);
        }

        protected override void OnEnter(EventArgs e)
        {
            base.OnEnter(e);
            Invalidate();
        }

        protected override void OnLeave(EventArgs e)
        {
            base.OnLeave(e);
            Invalidate();
        }

        protected override void OnEnabledChanged(EventArgs e)
        {
            base.OnEnabledChanged(e);
            Cursor = base.Enabled ? Cursors.Hand : Cursors.Default;
            if (!base.Enabled)
            {
                hoverMotion.Set(0f);
            }
            Invalidate();
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            base.OnMouseEnter(e);
            if (!base.Enabled) return;
            hoverMotion.To(1f);
            UiClock.Wake();
            Invalidate();
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            hoverMotion.To(0f);
            UiClock.Wake();
            Invalidate();
        }

        // 宽度不足时隐藏摘要 优先保留标题
        internal Rectangle SummaryBounds(int switchLeft)
        {
            if (string.IsNullOrEmpty(Failure) && string.IsNullOrEmpty(Summary))
            {
                return Rectangle.Empty;
            }
            int left = SummaryLeft > 0 ? SummaryLeft : NaturalSummaryLeft();
            int room = switchLeft - Theme.S(10) - left;
            return room < Theme.S(48) ? Rectangle.Empty : new Rectangle(left, 0, room, base.Height);
        }

        internal int NaturalSummaryLeft()
        {
            int titleWidth = TextRenderer.MeasureText(Text, Theme.UI(8f, true), Size.Empty, TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding).Width;
            return Theme.S(32) + titleWidth + Theme.S(12);
        }

        internal Rectangle SummaryBounds()
        {
            return SummaryBounds(base.Width - (corePolicy ? Theme.S(DetailsWidth) : 0) - Theme.S(44));
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            using (SolidBrush brush = new SolidBrush(Surface))
            {
                e.Graphics.FillRectangle(brush, base.ClientRectangle);
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (base.Width < 2 || base.Height < 2)
            {
                return;
            }
            Graphics graphics = e.Graphics;
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            float value = switchMotion.Value;
            Rectangle rectangle = new Rectangle(0, 0, base.Width - 1, base.Height - 1);
            Color color = RowSurfaceColor;
            if (DetailsOverlay != null && DetailsOverlay.Bg != color)
            {
                DetailsOverlay.Bg = color;
                DetailsOverlay.Invalidate();
            }
            using (GraphicsPath path = Theme.TechPath(rectangle, Theme.S(6)))
            {
                using (SolidBrush brush = new SolidBrush(color))
                {
                    graphics.FillPath(brush, path);
                }
                using (Pen pen = new Pen(!base.Enabled ? Theme.Stroke : (base.Checked ? Col.Alpha(Theme.Accent, 118) : Col.Lerp(Theme.Stroke, Theme.StrokeHi, hoverMotion.Value))))
                {
                    graphics.DrawPath(pen, path);
                }
            }
            int scaledDimension = (corePolicy ? Theme.S(DetailsWidth) : 0);
            Rectangle r = new Rectangle(base.Width - scaledDimension - Theme.S(44), (base.Height - Theme.S(16)) / 2, Theme.S(32), Theme.S(16));
            Rectangle rectangle2 = new Rectangle(Theme.S(10), (base.Height - Theme.S(14)) / 2, Theme.S(14), Theme.S(14));
            Color iconColor = !base.Enabled ? Theme.Faint : (base.Checked ? Theme.Accent : Theme.Dim);
            if (!string.IsNullOrEmpty(IconKey))
            {
                GameTuningIcons.Draw(graphics, rectangle2, IconKey, iconColor);
            }
            else
            {
                Glyphs.Draw(graphics, corePolicy ? "chip" : "tiles", rectangle2, iconColor);
            }
            int scaledDimension2 = Theme.S(32);
            int lowerBound = Math.Max(1, r.Left - scaledDimension2 - Theme.S(8));
            bool locked = Locked;
            TextRenderer.DrawText(graphics, Text, Theme.UI(8f, true), new Rectangle(scaledDimension2, 0, lowerBound, base.Height), base.Enabled ? Theme.Fg : Theme.Faint, TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            Rectangle summaryBounds = SummaryBounds(r.Left);
            if (!summaryBounds.IsEmpty)
            {
                Color colorText = !base.Enabled ? Theme.Faint : (SummaryColor.IsEmpty ? Theme.Dim : SummaryColor);
                TextRenderer.DrawText(graphics, Failure ?? Summary, Theme.UI(8f, false), summaryBounds, Failure == null ? colorText : Theme.Warning, TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            }
            using (GraphicsPath path2 = Theme.TechPath(r, Theme.S(4)))
            {
                Color trackFill = !base.Enabled ? Theme.TrackOff : Col.Lerp(Theme.TrackOff, Col.Lerp(Surface, Theme.Accent, 0.24f), value);
                using (SolidBrush brush2 = new SolidBrush(trackFill))
                {
                    graphics.FillPath(brush2, path2);
                }
                Color trackBorder = !base.Enabled ? Theme.Stroke : (base.Checked ? Theme.Accent : (locked ? Theme.Stroke : Theme.StrokeHi));
                using (Pen pen2 = new Pen(trackBorder))
                {
                    graphics.DrawPath(pen2, path2);
                }
            }
            int scaledDimension3 = Theme.S(10);
            int scaledDimension4 = Theme.S(3);
            Rectangle r2 = new Rectangle(r.Left + scaledDimension4 + (int)((float)(r.Width - scaledDimension4 * 2 - scaledDimension3) * value), r.Top + scaledDimension4, scaledDimension3, scaledDimension3);
            using (GraphicsPath path3 = Theme.TechPath(r2, Theme.S(3)))
            {
                Color knobColor = !base.Enabled ? Theme.Faint : Col.Lerp(Theme.Dim, Theme.Accent, value);
                using (SolidBrush brush3 = new SolidBrush(knobColor))
                {
                    graphics.FillPath(brush3, path3);
                }
            }
            if (Focused && ShowFocusCues)
            {
                ControlPaint.DrawFocusRectangle(graphics, Rectangle.Inflate(rectangle, -Theme.S(4), -Theme.S(4)), Theme.Accent, color);
            }
        }
    }
}
