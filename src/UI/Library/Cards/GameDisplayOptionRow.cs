using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace PaviseApp
{
    internal sealed class GameDisplayOptionRow : Control
    {
        public Color Surface = Theme.Card;
        public string IconKey = "display";
        public string Title = "";
        public readonly TechSelect Selector = new TechSelect();

        private bool activeHighlight;

        public bool ActiveHighlight
        {
            get { return activeHighlight; }
            set
            {
                if (activeHighlight != value)
                {
                    activeHighlight = value;
                    Invalidate();
                }
            }
        }

        public GameDisplayOptionRow()
        {
            SetStyle(
                ControlStyles.UserPaint
                | ControlStyles.AllPaintingInWmPaint
                | ControlStyles.OptimizedDoubleBuffer
                | ControlStyles.ResizeRedraw
                | ControlStyles.SupportsTransparentBackColor,
                true);
            Selector.MaxVisibleItems = 10;
            Controls.Add(Selector);
            LayoutSelector();
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            LayoutSelector();
        }

        protected override void OnEnabledChanged(EventArgs e)
        {
            base.OnEnabledChanged(e);
            Selector.Enabled = Enabled;
            Invalidate();
        }

        private void LayoutSelector()
        {
            int pad = Theme.S(4);
            int selW = Math.Min(Math.Max(Theme.S(136), Width / 3), Theme.S(210));
            int selH = Math.Max(1, Height - pad * 2);
            Selector.SetBounds(Math.Max(pad, Width - selW - pad), pad, selW, selH);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            using (SolidBrush bg = new SolidBrush(Surface))
            {
                g.FillRectangle(bg, ClientRectangle);
            }

            g.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle rect = new Rectangle(0, 0, Math.Max(1, Width - 1), Math.Max(1, Height - 1));
            Color fill = Col.Lerp(Theme.Inset, Theme.Accent, activeHighlight ? 0.065f : 0.015f);
            Color border = activeHighlight ? Col.Alpha(Theme.Accent, 118) : Theme.Stroke;

            using (GraphicsPath path = Theme.TechPath(rect, Theme.S(6)))
            {
                using (SolidBrush fillBrush = new SolidBrush(fill))
                {
                    g.FillPath(fillBrush, path);
                }
                using (Pen pen = new Pen(border))
                {
                    g.DrawPath(pen, path);
                }
            }

            Rectangle iconRect = new Rectangle(Theme.S(10), (Height - Theme.S(14)) / 2, Theme.S(14), Theme.S(14));
            if (!string.IsNullOrEmpty(IconKey))
            {
                GameTuningIcons.Draw(g, iconRect, IconKey, activeHighlight ? Theme.Accent : Theme.Dim);
            }

            int textLeft = Theme.S(32);
            int textWidth = Math.Max(1, Selector.Left - textLeft - Theme.S(8));
            TextRenderer.DrawText(
                g,
                Title ?? "",
                Theme.UI(8f, true),
                new Rectangle(textLeft, 0, textWidth, Height),
                Enabled ? Theme.Fg : Theme.Faint,
                TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }
    }
}
