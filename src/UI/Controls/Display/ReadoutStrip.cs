using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Windows.Forms;

namespace PaviseApp
{
    // One bounded series per chart. Missing samples occupy their own time slot.
    internal sealed class ReadoutStrip : Control
    {
        internal bool Compact, Expanded;
        internal string[] Captions;
        internal string[] Details;
        private readonly double[,] history = new double[4, 60];
        private readonly bool[] delayed = new bool[60];
        private static readonly string[] units = { "%", "MHz", "°C", "W" };
        private int next, count;
        private GpuTelemetry sample = new GpuTelemetry();
        private long lastTick;

        public ReadoutStrip()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
            BackColor = Theme.Card;
            TabStop = false;
            AccessibleRole = AccessibleRole.StaticText;
        }

        internal int SampleCount { get { return count; } }

        internal ReadoutStrip DetailView()
        {
            var view = new ReadoutStrip { Expanded = true, Captions = Captions, Details = Details, Height = Theme.S(348),
                sample = sample, next = next, count = count, lastTick = lastTick,
                AccessibleName = AccessibleName, AccessibleDescription = AccessibleDescription };
            Array.Copy(history, view.history, history.Length);
            Array.Copy(delayed, view.delayed, delayed.Length);
            return view;
        }

        private void Push(double load, double core, double temp, double watts, bool skipped = false)
        {
            delayed[next] = skipped;
            history[0, next] = load;
            history[1, next] = core;
            history[2, next] = temp;
            history[3, next] = watts;
            next = (next + 1) % 60;
            count = Math.Min(60, count + 1);
        }

        internal int Present(GpuTelemetry value, bool gap)
        {
            return PresentAt(value, gap, System.Diagnostics.Stopwatch.GetTimestamp());
        }

        internal int PresentAt(GpuTelemetry value, bool gap, long now)
        {
            int lost = 0;
            if (count != 0)
            {
                double seconds = (double)(now - lastTick) / System.Diagnostics.Stopwatch.Frequency;
                lost = Math.Max(0, Math.Min(60, (int)Math.Round(seconds) - 1));
                if (gap) lost = Math.Max(1, lost);
                // 慢查询可能跳过一两次定时采样。保留时间位置，只在绘图时跨过这些空位。
                bool shortDelay = !gap && lost <= 2;
                for (int i = 0; i < lost; i++) Push(-1, -1, -1, -1, shortDelay);
            }
            lastTick = now;
            sample = value;
            Push(value.LoadPercent, value.CoreMHz, value.TempC, value.PowerW);
            if (Captions != null)
            {
                string[] labels = new string[4];
                for (int i = 0; i < 4; i++) labels[i] = Captions[i] + " " + Number(At(i, 59), units[i]);
                AccessibleDescription = string.Join(", ", labels);
            }
            Invalidate();
            return lost;
        }

        private double At(int series, int x)
        {
            return x < 60 - count ? -1 : history[series, (next + x) % 60];
        }

        internal double PeakCoreTemperature
        {
            get
            {
                double peak = -1;
                for (int x = 60 - count; x < 60; x++)
                {
                    double value = At(2, x);
                    if (Known(value)) peak = Math.Max(peak, value);
                }
                return peak;
            }
        }

        private static bool Known(double v) { return v >= 0 && !double.IsInfinity(v); }

        private static string Number(double v, string unit)
        {
            return Known(v) ? v.ToString("#,##0", CultureInfo.InvariantCulture) + (unit == "%" ? "" : " ") + unit : "—";
        }

        private static void Print(Graphics g, string s, Rectangle box, Font font, Color color, bool right)
        {
            if (box.Width < 1 || box.Height < 1) return;
            TextRenderer.DrawText(g, s, font, box, color, TextFormatFlags.NoPadding | TextFormatFlags.SingleLine |
                TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix |
                (right ? TextFormatFlags.Right : TextFormatFlags.Left));
        }

        private static int S(int value) { return Theme.S(value); }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (Width < S(120) || Height < S(40) || Captions == null) return;
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            int spacing = S(10);
            int split = Compact ? 4 : 2;
            int width = (Width - spacing * (split - 1)) / split;
            int h = (Height - (Expanded || Compact ? 0 : S(123)) - (split == 2 ? spacing : 0)) / (4 / split);
            if (h < S(40)) return;
            for (int i = 0; i < 4; i++)
            {
                var bounds = new Rectangle((i % split) * (width + spacing), (i / split) * (h + spacing), width - 1, h - 1);
                DrawMetric(g, bounds, i);
            }
            if (!Expanded && !Compact) DrawDetails(g, 2 * h + spacing + S(7));
        }

        private void DrawMetric(Graphics g, Rectangle r, int i)
        {
            Color line = i == 1 ? (Theme.LightMode ? Color.FromArgb(27, 108, 177) : Color.FromArgb(100, 196, 255))
                : i == 2 ? Theme.Warning : Theme.Accent;
            DsPaint.TechFrame(g, r, S(6), Col.Lerp(Theme.Card, Theme.Inset, .56f), Theme.Stroke);
            double current = At(i, 59);
            int left = r.Left + S(11), top = r.Top + S(6), w = r.Width - S(22);
            GpuGlyph.Draw(g, i, new Rectangle(left, top + S(2), S(15), S(15)), line);
            Print(g, Captions[i], new Rectangle(left + S(21), top, w - S(21), S(19)), Theme.UI(9f, false), Theme.Dim, false);
            string text = Known(current) ? current.ToString("#,##0", CultureInfo.InvariantCulture) : "—";
            Font font = Theme.UI(Compact ? 12 : 17, true);
            int tw = TextRenderer.MeasureText(g, text, font, Size.Empty, TextFormatFlags.NoPadding).Width;
            Print(g, text, new Rectangle(left, top + S(19), w, S(29)), font, Theme.Fg, false);
            if (Known(current))
                Print(g, units[i], new Rectangle(left + tw + S(5), top + S(23), w - tw - S(5), S(25)), Theme.UI(9.5f, true), Theme.Dim, false);
            if (Compact) return;

            double min = double.MaxValue, max = 0, total = 0;
            int samples = 0;
            for (int x = 0; x < 60; x++)
            {
                double v = At(i, x);
                if (!Known(v)) continue;
                min = Math.Min(min, v);
                max = Math.Max(max, v);
                total += v;
                samples++;
            }
            if (samples == 0) return;
            var plot = new Rectangle(r.Left + S(4), top + S(51), r.Width - S(8), r.Height - S(62) - (Expanded ? S(26) : 0));
            if (plot.Height < S(7)) return;
            using (var grid = new Pen(Col.Alpha(Theme.Dim, 50)) { DashStyle = DashStyle.Dot })
                for (int j = 1; j < 3; j++)
                    g.DrawLine(grid, plot.Left, plot.Top + plot.Height * j / 3, plot.Right, plot.Top + plot.Height * j / 3);
            double padding = Math.Max(1, max * 0.025);
            double lo = Math.Max(0, min - padding), hi = max + padding;
            using (var pen = new Pen(line, Math.Max(1.4f, S(2) * 0.8f)) { LineJoin = LineJoin.Round })
            using (var shade = new LinearGradientBrush(plot, Col.Alpha(line, 72), Col.Alpha(line, 2), 90f))
            using (var ink = new SolidBrush(line))
            {
                int start = 0;
                var pts = new PointF[62];
                for (int x = 0; x <= 60; x++)
                {
                    if (x < 60 && delayed[(next + x) % 60]) continue;
                    double v = x == 60 ? -1 : At(i, x);
                    if (Known(v))
                    {
                        pts[start++] = new PointF(plot.Left + plot.Width * x / 59f, plot.Bottom - (float)((v-lo) / (hi-lo)) * plot.Height);
                        continue;
                    }
                    if (start == 0) continue;
                    var last = pts[start - 1];
                    if (start > 1)
                    {
                        using (var path = new GraphicsPath())
                        {
                            for (int k = 1; k < start; k++) path.AddLine(pts[k - 1], pts[k]);
                            g.DrawPath(pen, path);
                            path.AddLine(last, new PointF(last.X, plot.Bottom));
                            path.AddLine(last.X, plot.Bottom, pts[0].X, plot.Bottom);
                            path.CloseFigure();
                            g.FillPath(shade, path);
                        }
                    }
                    if (start == 1 || x == 60) g.FillEllipse(ink, last.X - S(2), last.Y - S(2), S(4), S(4));
                    start = 0;
                }
            }
            if (Expanded)
            {
                string stats = Details[5] + " " + Number(min, units[i]) + "    " + Details[6] + " " + Number(total / samples, units[i])
                    + "    " + Details[7] + " " + Number(max, units[i]);
                Print(g, stats, new Rectangle(left, r.Bottom - S(26), w, S(21)), Theme.UI(8.3f, false), Theme.Dim, false);
            }
        }

        private void Pair(Graphics g, int x, int y, int width, string caption, string value)
        {
            Font f = Theme.UI(10f, true);
            int used = TextRenderer.MeasureText(g, value, f, Size.Empty, TextFormatFlags.NoPadding).Width;
            Print(g, caption, new Rectangle(x, y, width - used - S(4), S(24)), Theme.UI(8.8f, false), Theme.Dim, false);
            Print(g, value, new Rectangle(x, y, width, S(24)), f, Theme.Fg, true);
        }

        private void DrawDetails(Graphics g, int y)
        {
            int gap = S(26), half = (Width - gap) / 2;
            Pair(g, 0, y, half, Details[0], Number(sample.MemMHz, "MHz"));
            Pair(g, half + gap, y, half, Details[1], sample.VoltageMv > 0
                ? (sample.VoltageMv * .001).ToString("0.000", CultureInfo.InvariantCulture) + " V" : "—");
            Pair(g, 0, y + S(29), half, Details[2], Number(PeakCoreTemperature, "°C"));
            Pair(g, half + gap, y + S(29), half, Details[3], Number(sample.MemoryC, "°C"));
            string vram = sample.VramUsedMb < 0 ? "—" : (sample.VramUsedMb / 1024.0).ToString("0.0", CultureInfo.InvariantCulture)
                + (sample.VramTotalMb > 0 ? " / " + (sample.VramTotalMb / 1024.0).ToString("0.#", CultureInfo.InvariantCulture) : "") + " GB";
            Pair(g, 0, y + S(62), Width, Details[4], vram);
            double ratio = sample.VramUsedMb >= 0 && sample.VramTotalMb > 0 ? Math.Min(1.0, (double)sample.VramUsedMb / sample.VramTotalMb) : 0;
            using (var p = new Pen(Theme.Stroke))
            using (var fill = new SolidBrush(Theme.Accent))
            using (var track = new SolidBrush(Theme.TrackOff))
            {
                g.DrawLine(p, Width / 2, y + S(4), Width / 2, y + S(49));
                g.DrawLine(p, 0, Height - 1, Width, Height - 1);
                for (int x = 0; x < Width; x += S(10))
                {
                    int n = Math.Min(Width - x, S(8));
                    g.FillRectangle(track, x, y + S(92), n, S(5));
                    if (x < ratio * Width) g.FillRectangle(fill, x, y + S(92), Math.Min(n, (int)(ratio * Width) - x), S(5));
                }
            }
        }
    }
}
