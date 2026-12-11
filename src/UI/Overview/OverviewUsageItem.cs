using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace PaviseApp
{
    internal sealed class OverviewUsageItem : Control
    {
        private OverviewMemoryCleanupControl memoryAction;

        internal string Caption = "";

        internal string Value = "--";

        internal string Detail = "";

        private string displayDetail = "";

        internal double? Percent;

        internal Rectangle CaptionBounds;

        internal Rectangle ValueBounds;

        internal Rectangle DetailBounds;

        internal Rectangle GaugeBounds;

        private bool compact;

        private float valuePointSize = 15f;

        internal float ValuePointSize
        {
            get
            {
                return valuePointSize;
            }
        }

        internal bool Compact
        {
            get
            {
                return compact;
            }
            set
            {
                if (compact != value)
                {
                    compact = value;
                    Arrange();
                    Invalidate();
                }
            }
        }

        internal void AttachMemoryAction(OverviewMemoryCleanupControl action)
        {
            memoryAction = action;
            base.Controls.Add(action);
            action.GeometryChanged += delegate
            {
                Arrange();
            };
            Arrange();
        }

        internal OverviewUsageItem()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
            BackColor = Theme.Bg;
            base.TabStop = false;
            base.AccessibleRole = AccessibleRole.StaticText;
        }

        internal void SetReading(string caption, string value, string detail, double? percent, string supplementalDetail = null)
        {
            caption = caption ?? "";
            detail = detail ?? "";
            if (percent.HasValue && (double.IsNaN(percent.Value) || double.IsInfinity(percent.Value)))
            {
                percent = null;
            }
            if (percent.HasValue)
            {
                percent = Math.Max(0.0, Math.Min(100.0, percent.Value));
            }
            value = (percent.HasValue ? (value ?? "--") : "--");
            // 状态文字保持独立 额外读数只在显示时随状态排版
            string display = string.IsNullOrEmpty(supplementalDetail) ? detail
                : detail.Length == 0 ? supplementalDetail : detail + "\r\n" + supplementalDetail;
            SetContent(caption, value, detail, display, percent);
        }

        internal void SetStatus(string caption, string status)
        {
            SetContent(caption ?? "", status ?? "--", "", "", null);
        }

        private void SetContent(string caption, string value, string detail, string display, double? percent)
        {
            bool layoutChanged = Caption != caption || Value != value || displayDetail != display;
            if (layoutChanged || Detail != detail || Percent != percent)
            {
                Caption = caption;
                Value = value;
                Detail = detail;
                displayDetail = display;
                Percent = percent;
                base.AccessibleName = Caption;
                base.AccessibleDescription = Value + ((displayDetail.Length == 0) ? "" : ("\r\n" + displayDetail));
                if (layoutChanged)
                {
                    Arrange();
                }
                Invalidate();
            }
        }

        internal int MeasureHeight(int width)
        {
            Rectangle caption;
            Rectangle value;
            Rectangle detail;
            Rectangle gauge;
            float pointSize;
            return Geometry(width, out caption, out value, out detail, out gauge, out pointSize);
        }

        private int Geometry(int width, out Rectangle caption, out Rectangle value, out Rectangle detail, out Rectangle gauge, out float pointSize)
        {
            width = Math.Max(1, width);
            int scaledDimension = Theme.S(2);
            int lowerBound = Math.Max(1, width - scaledDimension * 2);
            Font font = Theme.UI(Compact ? 8.5f : 9f, false);
            Font font2 = Theme.UI(Compact ? 9f : 9.5f, false);
            int scaledDimension2 = Theme.S(4);
            // 补充读数放在标题同一行右侧 每块显卡一行 不折行 读数用满整行宽
            string[] detailLines = displayDetail.Length == 0 ? new string[0] : displayDetail.Replace("\r\n", "\n").Split('\n');
            int widest = 0;
            foreach (string line in detailLines)
                widest = Math.Max(widest, TextRenderer.MeasureText(line, font2, Size.Empty, TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding).Width);
            int captionWidth = Math.Max(1, TextRenderer.MeasureText(Caption, font, Size.Empty, TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding).Width);
            int upperBound = detailLines.Length == 0 ? 0 : Math.Max(1, Math.Min(lowerBound - captionWidth - Theme.S(12), widest + Theme.S(4)));
            int lowerBound2 = lowerBound;
            pointSize = (Compact ? 14f : 15f);
            while (pointSize > 13.5f && TextRenderer.MeasureText(Value, Theme.UI(pointSize, true), Size.Empty, TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding).Width > lowerBound2)
            {
                pointSize -= 0.5f;
            }
            Font font3 = Theme.UI(pointSize, true);
            int textHeightResult = OverviewHudDrawing.TextHeight(Caption, font, Math.Max(1, lowerBound - (upperBound == 0 ? 0 : upperBound + Theme.S(12))));
            int textHeightResult2 = OverviewHudDrawing.TextHeight(Value, font3, lowerBound2);
            int textHeightResult3 = detailLines.Length * TextRenderer.MeasureText("0", font2, Size.Empty, TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding).Height;
            int textHeightResult4 = OverviewHudDrawing.TextHeight("0", font3, lowerBound2);
            caption = new Rectangle(scaledDimension, scaledDimension2, Math.Max(1, lowerBound - (upperBound == 0 ? 0 : upperBound + Theme.S(12))), textHeightResult);
            detail = new Rectangle(width - scaledDimension - upperBound, caption.Top, upperBound, textHeightResult3);
            value = new Rectangle(scaledDimension, Math.Max(caption.Bottom, detail.Bottom) + Theme.S(Compact ? 4 : 6), lowerBound2, textHeightResult2);
            gauge = new Rectangle(scaledDimension, value.Bottom + Theme.S(Compact ? 10 : 13), lowerBound, Math.Max(1, Theme.S(3)));
            return Math.Max(Theme.S(Compact ? 88 : 96), gauge.Bottom + Theme.S(21) + ((memoryAction != null) ? (memoryAction.MeasureHeight(lowerBound) + Theme.S(4)) : 0));
        }

        private void Arrange()
        {
            Geometry(base.Width, out CaptionBounds, out ValueBounds, out DetailBounds, out GaugeBounds, out valuePointSize);
            if (memoryAction != null)
            {
                memoryAction.SetBounds(Theme.S(2), GaugeBounds.Bottom + Theme.S(21), Math.Max(1, base.Width - Theme.S(4)), memoryAction.MeasureHeight(Math.Max(1, base.Width - Theme.S(4))));
            }
        }

        protected override void OnSizeChanged(EventArgs e)
        {
            base.OnSizeChanged(e);
            Arrange();
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            WorkspaceCanvasSurface.Paint(e.Graphics, this, e.ClipRectangle);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Graphics graphics = e.Graphics;
            OverviewHudDrawing.Text(graphics, Caption, Theme.UI(Compact ? 8.5f : 9f, false), CaptionBounds, Theme.Dim);
            OverviewHudDrawing.Text(graphics, Value, Theme.UI(valuePointSize, true), ValueBounds, Theme.Fg);
            if (DetailBounds.Width > 0 && DetailBounds.Height > 0)
            {
                Font detailFont = Theme.UI(Compact ? 9f : 9.5f, false);
                string[] lines = displayDetail.Replace("\r\n", "\n").Split('\n');
                int lineHeight = lines.Length == 0 ? 0 : DetailBounds.Height / lines.Length;
                for (int i = 0; i < lines.Length; i++)
                    TextRenderer.DrawText(graphics, lines[i], detailFont, new Rectangle(DetailBounds.Left, DetailBounds.Top + i * lineHeight, DetailBounds.Width, lineHeight), Theme.Dim,
                        TextFormatFlags.NoPrefix | TextFormatFlags.Right | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
            }
            GraphicsState gstate = graphics.Save();
            try
            {
                graphics.SmoothingMode = SmoothingMode.AntiAlias;
                using (GraphicsPath path = Theme.Rounded(GaugeBounds, GaugeBounds.Height / 2))
                {
                    using (SolidBrush brush = new SolidBrush(Col.Lerp(Theme.Bg, Theme.TrackOff, Theme.LightMode ? 0.85f : 0.65f)))
                    {
                        graphics.FillPath(brush, path);
                    }
                }
                if (Percent.HasValue && Percent.Value > 0.0 && GaugeBounds.Width > 0)
                {
                    float leftOffset = (float)GaugeBounds.Left + (float)(GaugeBounds.Width - 1) * (float)(Percent.Value / 100.0);
                    Pen pen = new Pen(Theme.Accent, GaugeBounds.Height);
                    pen.StartCap = LineCap.Round;
                    pen.EndCap = LineCap.Round;
                    using (Pen pen2 = pen)
                    {
                        graphics.DrawLine(pen2, (float)GaugeBounds.Left + (float)GaugeBounds.Height / 2f, (float)GaugeBounds.Top + (float)GaugeBounds.Height / 2f, Math.Max((float)GaugeBounds.Left + (float)GaugeBounds.Height / 2f, leftOffset), (float)GaugeBounds.Top + (float)GaugeBounds.Height / 2f);
                    }
                    float width = Math.Max(2f, Theme.S(5));
                    using (SolidBrush brush2 = new SolidBrush(Theme.LightMode ? Theme.Accent : Theme.Fg))
                    {
                        graphics.FillEllipse(brush2, leftOffset - width / 2f, (float)GaugeBounds.Top + (float)GaugeBounds.Height / 2f - width / 2f, width, width);
                    }
                }
                using (Pen pen3 = new Pen(Col.Alpha(Theme.Faint, Theme.LightMode ? 110 : 75), Math.Max(1, Theme.S(1))))
                {
                    for (int i = 0; i <= 10; i++)
                    {
                        float left = (float)GaugeBounds.Left + (float)((GaugeBounds.Width - 1) * i) / 10f;
                        float top = GaugeBounds.Bottom + Theme.S(8);
                        graphics.DrawLine(pen3, left, top, left, top + (float)Theme.S((i % 5 == 0) ? 5 : 3));
                    }
                }
            }
            finally
            {
                graphics.Restore(gstate);
            }
        }
    }
}
