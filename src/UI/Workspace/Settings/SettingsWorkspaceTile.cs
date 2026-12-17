using System.Drawing;
using System.Windows.Forms;

namespace PaviseApp
{
    internal sealed class SettingsWorkspaceTile : PerformanceFeatureCard
    {
        internal bool BottomSeparator;
        internal string GroupTitle;

        protected override int CompactHeadingHeight
        {
            get { return string.IsNullOrEmpty(GroupTitle) ? 0 : Theme.S(34); }
        }

        internal Font TitleFont
        {
            get { return Theme.UI(CompactRow ? 9f : 11f, true); }
        }

        protected override string ShownSummary
        {
            get
            {
                string value = Value.Trim();
                return value.Length > 0 ? value : Summary;
            }
        }

        internal override string EffectText
        {
            get { return Value.Trim(); }
        }

        internal SettingsWorkspaceTile()
        {
            CompactRow = true;
            InformationButton.Name = "settingsInformation";
        }

        internal int MeasureHeight(int width)
        {
            return PresentationHeight(width);
        }

        internal void ArrangeContent()
        {
            ArrangePresentation();
        }

        protected override void DrawFeatureIcon(Graphics graphics)
        {
            SettingsWorkspaceIcons.Draw(graphics, IconBounds, IconKey, Enabled ? Theme.Accent : Theme.Dim);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if (CompactHeadingHeight > 0)
            {
                int h = CompactHeadingHeight, x = Theme.S(12);
                using (var band = new System.Drawing.Drawing2D.LinearGradientBrush(
                    new Rectangle(0, 0, Width, h), Col.Lerp(Theme.Card, Theme.Accent, .095f), Theme.Card, 0f))
                    e.Graphics.FillRectangle(band, 0, 0, Width, h);
                using (var line = new SolidBrush(Theme.Accent))
                    e.Graphics.FillRectangle(line, x, Theme.S(10), Theme.S(3), h - Theme.S(20));
                TextRenderer.DrawText(e.Graphics, GroupTitle, Theme.UI(9.5f, true),
                    new Rectangle(x + Theme.S(10), 0, Width - Theme.S(36), h), Theme.Fg,
                    TextFormatFlags.NoPadding | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
            }
            if (BottomSeparator)
            {
                using (Pen pen = new Pen(Col.Lerp(Theme.Card, Theme.Stroke, 0.62f)))
                {
                    e.Graphics.DrawLine(pen, 0, Height - 1, Width - 1, Height - 1);
                }
            }
        }
    }
}
