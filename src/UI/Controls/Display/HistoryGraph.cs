using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Windows.Forms;

namespace PaviseApp
{
    internal sealed class HistoryGraph : Control
    {
        private readonly double[] samples;
        private int count, head;

        internal bool Compact;
        internal string Caption = "";
        internal string Unit = "";
        internal double FixedMax;
        internal double MinimumScale = 1;
        internal Color Fill = Color.Empty;

        public HistoryGraph() : this(60) { }

        public HistoryGraph(int capacity)
        {
            samples = new double[Math.Max(2, capacity)];
            SetStyle(ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.SupportsTransparentBackColor, true);
            TabStop = false;
            AccessibleRole = AccessibleRole.Chart;
            BackColor = Color.Transparent;
        }

        internal int Capacity { get { return samples.Length; } }

        internal int Count { get { return count; } }

        internal double Latest
        {
            get { return count == 0 ? double.NaN : samples[(head - 1 + samples.Length) % samples.Length]; }
        }

        internal void Push(double value)
        {
            samples[head] = value < 0 || double.IsNaN(value) || double.IsInfinity(value) ? double.NaN : value;
            head = (head + 1) % samples.Length;
            if (count < samples.Length) count++;
            AccessibleDescription = Caption + " " + ValueText(Latest);
            Invalidate();
        }

        internal void Clear()
        {
            count = head = 0;
            Invalidate();
        }

        private double At(int index)
        {
            int start = (head - count + samples.Length) % samples.Length;
            return samples[(start + index) % samples.Length];
        }

        private string ValueText(double v)
        {
            if (double.IsNaN(v)) return "--";
            return v.ToString(v >= 100 || Unit == "%" ? "0" : "0.#", CultureInfo.InvariantCulture) + (Unit.Length > 0 ? " " + Unit : "");
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            if (BackColor.A == 255) DsPaint.FillBackground(e.Graphics, this, BackColor);
            else base.OnPaintBackground(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            if (Width < 8 || Height < 8) return;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            DsPaint.TechFrame(g, new Rectangle(0, 0, Width - 1, Height - 1), Theme.S(5), Col.Alpha(Theme.Inset, Theme.LightMode ? 150 : 120), Col.Alpha(Theme.Stroke, 200));
            g.SmoothingMode = SmoothingMode.Default;
            Font captionFont = DsType.Font(DsText.Label);
            Font valueFont = DsType.Font(DsText.Title, true);
            int pad = Theme.S(10);
            if (Compact)
            {
                int split = Math.Max(Theme.S(66), Width * 37 / 100);
                var flags = TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding;
                int topY = (Height - Theme.S(64)) / 2;
                TextRenderer.DrawText(g, Caption, captionFont, new Rectangle(pad, topY, Width - pad * 2, Theme.S(18)), Theme.Dim, flags);
                string number = double.IsNaN(Latest) ? "--" : Latest.ToString("0", CultureInfo.InvariantCulture);
                Font digits = DsType.Font(DsText.Heading, true);
                split = Math.Max(split, pad + TextRenderer.MeasureText(number, digits, Size.Empty, flags).Width + Theme.S(6));
                TextRenderer.DrawText(g, number, digits, new Rectangle(pad, topY + Theme.S(18), split - pad, Theme.S(29)), Theme.Fg, flags);
                TextRenderer.DrawText(g, Unit, captionFont, new Rectangle(pad, topY + Theme.S(47), split - pad, Theme.S(17)), Theme.Dim, flags);
                DrawHistory(g, new Rectangle(split, topY + Theme.S(19), Width - pad - split, Height - topY - Theme.S(29)));
                return;
            }
            int textH = Math.Max(TextRenderer.MeasureText("Ag", valueFont).Height, Theme.S(18));
            var header = new Rectangle(pad, Theme.S(6), Width - pad * 2, textH);
            string current = ValueText(Latest);
            int valueW = TextRenderer.MeasureText(current, valueFont, Size.Empty, TextFormatFlags.SingleLine | TextFormatFlags.NoPadding).Width;
            TextRenderer.DrawText(g, Caption, captionFont, new Rectangle(header.Left, header.Top, Math.Max(1, header.Width - valueW - Theme.S(8)), header.Height), Theme.Dim,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            TextRenderer.DrawText(g, current, valueFont, new Rectangle(header.Right - valueW - Theme.S(2), header.Top, valueW + Theme.S(2), header.Height), Theme.Fg,
                TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
            var plot = new Rectangle(pad, header.Bottom + Theme.S(6), Width - pad * 2, Height - header.Bottom - Theme.S(6) - pad);
            DrawHistory(g, plot);
        }

        private void DrawHistory(Graphics g, Rectangle plot)
        {
            if (plot.Width < 4 || plot.Height < 4) return;
            double top = FixedMax;
            if (top <= 0)
            {
                top = MinimumScale;
                for (int i = 0; i < count; i++) { double v = At(i); if (!double.IsNaN(v)) top = Math.Max(top, v * 1.15); }
            }
            if (!Compact)
            using (var grid = new Pen(Col.Alpha(Theme.Stroke, Theme.LightMode ? 200 : 160)) { DashStyle = DashStyle.Dot })
            {
                for (int i = 0; i <= 2; i++)
                {
                    int y = plot.Top + plot.Height * i / 2;
                    g.DrawLine(grid, plot.Left, y, plot.Right, y);
                }
            }
            if (!Compact)
            using (var baseline = new Pen(Theme.Stroke)) g.DrawLine(baseline, plot.Left, plot.Bottom, plot.Right, plot.Bottom);
            if (count < 1) return;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Color line = Fill.IsEmpty ? Theme.Accent : Fill;
            float stepX = plot.Width / (float)(samples.Length - 1);
            float x0 = plot.Right - (count - 1) * stepX;
            int segmentStart = -1;
            for (int i = 0; i <= count; i++)
            {
                bool gap = i == count || double.IsNaN(At(i));
                if (!gap && segmentStart < 0) segmentStart = i;
                if (gap && segmentStart >= 0)
                {
                    DrawSegment(g, plot, segmentStart, i - 1, x0, stepX, top, line);
                    segmentStart = -1;
                }
            }
        }

        private void DrawSegment(Graphics g, Rectangle plot, int from, int to, float x0, float stepX, double top, Color line)
        {
            int n = to - from + 1;
            var points = new PointF[n];
            for (int i = 0; i < n; i++)
            {
                double v = Math.Max(0, Math.Min(top, At(from + i)));
                points[i] = new PointF(x0 + (from + i) * stepX, (float)(plot.Bottom - plot.Height * (v / top)));
            }
            if (n == 1)
            {
                float r = Math.Max(1.5f, Theme.S(2));
                using (var brush = new SolidBrush(line)) g.FillEllipse(brush, points[0].X - r, points[0].Y - r, r * 2, r * 2);
                return;
            }
            var area = new PointF[n + 2];
            Array.Copy(points, area, n);
            area[n] = new PointF(points[n - 1].X, plot.Bottom);
            area[n + 1] = new PointF(points[0].X, plot.Bottom);
            using (var brush = new LinearGradientBrush(DsPaint.GradientRect(plot), Col.Alpha(line, Theme.LightMode ? 60 : 70), Col.Alpha(line, 4), LinearGradientMode.Vertical))
                g.FillPolygon(brush, area);
            using (var pen = new Pen(line, Math.Max(1.5f, Theme.S(2) * 0.8f)) { LineJoin = LineJoin.Round })
                g.DrawLines(pen, points);
        }
    }
}
