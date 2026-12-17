using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Windows.Forms;

namespace PaviseApp
{
    internal sealed class FanCurveEditor : FxControl
    {
        private sealed class CurveAccessibleObject : FxAccessibleObject
        {
            private readonly FanCurveEditor owner;

            internal CurveAccessibleObject(FanCurveEditor editor) : base(editor) { owner = editor; }

            public override string Value { get { return owner.Describe(); } }

            public override AccessibleRole Role { get { return AccessibleRole.Diagram; } }
        }

        internal const int TempLow = 20, TempHigh = 100;

        private readonly List<GpuFanPoint> points = new List<GpuFanPoint>();
        private int selected = -1, hoverPoint = -1;
        private bool dragging;
        private int percentMin, percentMax = 100;
        private int currentTemp = -1;

        internal int MaxPoints = GpuOcProfile.FanCurveMaxPoints;

        public event EventHandler CurveChanged;
        public event EventHandler SelectionChanged;

        public FanCurveEditor()
        {
            SetStyle(ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
            Size = new Size(Theme.S(360), Theme.S(220));
            TabStop = true;
            AccessibleRole = AccessibleRole.Diagram;
            Cursor = Cursors.Default;
        }

        internal int SelectedIndex { get { return selected; } }

        internal int PointCount { get { return points.Count; } }

        internal List<GpuFanPoint> Points { get { return new List<GpuFanPoint>(points); } }

        internal void SetLimits(int min, int max)
        {
            percentMin = Math.Max(0, Math.Min(100, min));
            percentMax = Math.Max(percentMin, Math.Min(100, max <= 0 ? 100 : max));
            Invalidate();
        }

        internal void SetPoints(IEnumerable<GpuFanPoint> curve)
        {
            points.Clear();
            foreach (GpuFanPoint p in GpuOcProfile.NormalizeCurve(curve, percentMin, percentMax))
                points.Add(new GpuFanPoint(Math.Max(TempLow, Math.Min(TempHigh, p.TempC)), p.Percent));
            if (selected >= points.Count) selected = points.Count - 1;
            Invalidate();
            Notify();
        }

        internal int CurrentTemp
        {
            get { return currentTemp; }
            set
            {
                if (currentTemp == value) return;
                currentTemp = value;
                Invalidate();
            }
        }

        internal string Describe()
        {
            var parts = new List<string>();
            for (int i = 0; i < points.Count; i++)
                parts.Add(points[i].TempC.ToString(CultureInfo.InvariantCulture) + "°C " + points[i].Percent.ToString(CultureInfo.InvariantCulture) + "%");
            string text = string.Join(", ", parts.ToArray());
            if (selected >= 0 && selected < points.Count)
                text = DsLabels.Pick("选中第 ", "Selected point ") + (selected + 1).ToString(CultureInfo.InvariantCulture) + " · " + text;
            return text;
        }

        private Rectangle Plot
        {
            get
            {
                int left = Theme.S(40), top = Theme.S(12), right = Theme.S(14), bottom = Theme.S(26);
                return new Rectangle(left, top, Math.Max(1, Width - left - right), Math.Max(1, Height - top - bottom));
            }
        }

        private PointF ToScreen(int temp, int percent)
        {
            Rectangle p = Plot;
            float x = p.Left + p.Width * (temp - TempLow) / (float)(TempHigh - TempLow);
            float y = p.Bottom - p.Height * percent / 100f;
            return new PointF(x, y);
        }

        private void FromScreen(Point location, out int temp, out int percent)
        {
            Rectangle p = Plot;
            temp = TempLow + (int)Math.Round((location.X - p.Left) * (TempHigh - TempLow) / (double)Math.Max(1, p.Width));
            percent = (int)Math.Round((p.Bottom - location.Y) * 100.0 / Math.Max(1, p.Height));
            temp = Math.Max(TempLow, Math.Min(TempHigh, temp));
            percent = Math.Max(percentMin, Math.Min(percentMax, percent));
        }

        private int HitPoint(Point location)
        {
            int radius = Theme.S(9);
            int best = -1;
            double bestDistance = double.MaxValue;
            for (int i = 0; i < points.Count; i++)
            {
                PointF s = ToScreen(points[i].TempC, points[i].Percent);
                double d = Math.Sqrt((s.X - location.X) * (s.X - location.X) + (s.Y - location.Y) * (s.Y - location.Y));
                if (d <= radius && d < bestDistance) { best = i; bestDistance = d; }
            }
            return best;
        }

        internal void EditSelected(int temp, int percent)
        {
            if (Enabled) MovePoint(selected, temp, percent);
        }

        private void MovePoint(int index, int temp, int percent)
        {
            if (index < 0 || index >= points.Count) return;
            int lowT = index == 0 ? TempLow : points[index - 1].TempC + 1;
            int highT = index == points.Count - 1 ? TempHigh : points[index + 1].TempC - 1;
            temp = Math.Max(lowT, Math.Min(highT, temp));
            percent = Math.Max(percentMin, Math.Min(percentMax, percent));
            GpuFanPoint before = points[index];
            if (before.TempC == temp && before.Percent == percent) return;
            points[index] = new GpuFanPoint(temp, percent);
            for (int i = index + 1; i < points.Count; i++)
                if (points[i].Percent < percent) points[i] = new GpuFanPoint(points[i].TempC, percent);
            for (int i = index - 1; i >= 0; i--)
                if (points[i].Percent > percent) points[i] = new GpuFanPoint(points[i].TempC, percent);
            Changed();
        }

        internal bool AddPoint(int temp, int percent)
        {
            if (points.Count >= MaxPoints) return false;
            temp = Math.Max(TempLow, Math.Min(TempHigh, temp));
            foreach (GpuFanPoint p in points) if (p.TempC == temp) return false;
            int index = 0;
            while (index < points.Count && points[index].TempC < temp) index++;
            int low = index > 0 ? points[index - 1].Percent : percentMin;
            int high = index < points.Count ? points[index].Percent : percentMax;
            percent = Math.Max(low, Math.Min(high, Math.Max(percentMin, Math.Min(percentMax, percent))));
            points.Insert(index, new GpuFanPoint(temp, percent));
            selected = index;
            Changed();
            return true;
        }

        internal bool AddPointNearSelection()
        {
            if (points.Count >= MaxPoints) return false;
            int i = selected >= 0 && selected < points.Count ? selected : points.Count - 1;
            if (points.Count == 0) return AddPoint(60, Math.Max(percentMin, 50));
            if (i < points.Count - 1 && points[i + 1].TempC - points[i].TempC >= 2)
                return AddPoint((points[i].TempC + points[i + 1].TempC) / 2, (points[i].Percent + points[i + 1].Percent) / 2);
            if (points[points.Count - 1].TempC <= TempHigh - 5)
                return AddPoint(Math.Min(TempHigh, points[points.Count - 1].TempC + 10), points[points.Count - 1].Percent);
            for (int k = points.Count - 1; k > 0; k--)
                if (points[k].TempC - points[k - 1].TempC >= 2)
                    return AddPoint((points[k].TempC + points[k - 1].TempC) / 2, (points[k].Percent + points[k - 1].Percent) / 2);
            return false;
        }

        internal bool RemovePoint(int index)
        {
            if (index < 0 || index >= points.Count || points.Count <= 2) return false;
            points.RemoveAt(index);
            selected = Math.Min(index, points.Count - 1);
            Changed();
            return true;
        }

        internal bool RemoveSelected()
        {
            return RemovePoint(selected);
        }

        private void Changed()
        {
            Invalidate();
            Notify();
            EventHandler handler = CurveChanged;
            if (handler != null) handler(this, EventArgs.Empty);
        }

        private void Notify()
        {
            if (IsHandleCreated) AccessibilityNotifyClients(AccessibleEvents.ValueChange, -1);
        }

        private void SelectPoint(int index)
        {
            if (index == selected) return;
            selected = index;
            Invalidate();
            Notify();
            if (SelectionChanged != null) SelectionChanged(this, EventArgs.Empty);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (!CanInteract) return;
            if (!Focused) Focus();
            int hit = HitPoint(e.Location);
            if (e.Button == MouseButtons.Right)
            {
                if (hit >= 0) RemovePoint(hit);
                return;
            }
            if (e.Button != MouseButtons.Left) return;
            SelectPoint(hit);
            if (hit >= 0) { dragging = true; Capture = true; }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (dragging && selected >= 0 && CanInteract)
            {
                int t, p;
                FromScreen(e.Location, out t, out p);
                MovePoint(selected, t, p);
                return;
            }
            int hit = HitPoint(e.Location);
            Cursor = hit >= 0 ? Cursors.SizeAll : Plot.Contains(e.Location) ? Cursors.Cross : Cursors.Default;
            if (hit != hoverPoint) { hoverPoint = hit; Invalidate(); }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            dragging = false;
            Capture = false;
            base.OnMouseUp(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (hoverPoint != -1) { hoverPoint = -1; Invalidate(); }
        }

        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            base.OnMouseCaptureChanged(e);
            if (!Capture) dragging = false;
        }

        protected override void OnMouseDoubleClick(MouseEventArgs e)
        {
            base.OnMouseDoubleClick(e);
            if (e.Button != MouseButtons.Left || !CanInteract) return;
            int hit = HitPoint(e.Location);
            if (hit >= 0) { RemovePoint(hit); return; }
            if (!Plot.Contains(e.Location)) return;
            int t, p;
            FromScreen(e.Location, out t, out p);
            AddPoint(t, p);
        }

        protected override bool IsInputKey(Keys keyData)
        {
            switch (keyData & Keys.KeyCode)
            {
                case Keys.Left:
                case Keys.Right:
                case Keys.Up:
                case Keys.Down:
                case Keys.PageUp:
                case Keys.PageDown:
                case Keys.Insert:
                case Keys.Delete:
                case Keys.Home:
                case Keys.End:
                    return true;
            }
            return base.IsInputKey(keyData);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.Handled || !CanInteract || e.Alt || e.Control || points.Count == 0) return;
            int i = selected;
            bool handled = true;
            switch (e.KeyCode)
            {
                case Keys.Left:
                    if (e.Shift && i >= 0) MovePoint(i, points[i].TempC - 1, points[i].Percent);
                    else SelectPoint(i <= 0 ? 0 : i - 1);
                    break;
                case Keys.Right:
                    if (e.Shift && i >= 0) MovePoint(i, points[i].TempC + 1, points[i].Percent);
                    else SelectPoint(i < 0 ? 0 : Math.Min(points.Count - 1, i + 1));
                    break;
                case Keys.Home:
                    SelectPoint(0); break;
                case Keys.End:
                    SelectPoint(points.Count - 1); break;
                case Keys.Up:
                    if (i < 0) SelectPoint(0); else MovePoint(i, points[i].TempC, points[i].Percent + 1);
                    break;
                case Keys.Down:
                    if (i < 0) SelectPoint(0); else MovePoint(i, points[i].TempC, points[i].Percent - 1);
                    break;
                case Keys.PageUp:
                    if (i >= 0) MovePoint(i, points[i].TempC, points[i].Percent + 5);
                    break;
                case Keys.PageDown:
                    if (i >= 0) MovePoint(i, points[i].TempC, points[i].Percent - 5);
                    break;
                case Keys.Insert:
                    AddPointNearSelection(); break;
                case Keys.Delete:
                    RemoveSelected(); break;
                default:
                    handled = false; break;
            }
            if (handled) e.Handled = e.SuppressKeyPress = true;
        }

        protected override AccessibleObject CreateAccessibilityInstance()
        {
            return new CurveAccessibleObject(this);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            if (BackColor.A == 255) FillBg(g);
            if (Width < 40 || Height < 40) return;
            Rectangle plot = Plot;
            bool on = Enabled;
            DsPaint.TechFrame(g, new Rectangle(plot.Left, plot.Top, plot.Width, plot.Height), Theme.S(4), Col.Lerp(EffBg, Theme.Inset, 0.6f), Theme.Stroke);
            Font axis = DsType.Font(DsText.Hint);
            using (var grid = new Pen(Col.Alpha(Theme.Stroke, Theme.LightMode ? 220 : 170)) { DashStyle = DashStyle.Dot })
            {
                for (int t = TempLow; t <= TempHigh; t += 10)
                {
                    float x = ToScreen(t, 0).X;
                    if (t > TempLow && t < TempHigh) g.DrawLine(grid, x, plot.Top, x, plot.Bottom);
                    if ((t - TempLow) % 20 == 0)
                        TextRenderer.DrawText(g, t.ToString(CultureInfo.InvariantCulture) + "°", axis, new Rectangle((int)x - Theme.S(20), plot.Bottom + Theme.S(4), Theme.S(40), Theme.S(16)), Theme.Faint,
                            TextFormatFlags.HorizontalCenter | TextFormatFlags.Top | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
                }
                for (int p = 0; p <= 100; p += 25)
                {
                    float y = ToScreen(TempLow, p).Y;
                    if (p > 0 && p < 100) g.DrawLine(grid, plot.Left, y, plot.Right, y);
                    TextRenderer.DrawText(g, p.ToString(CultureInfo.InvariantCulture) + "%", axis, new Rectangle(0, (int)y - Theme.S(8), plot.Left - Theme.S(6), Theme.S(16)), Theme.Faint,
                        TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
                }
            }
            if (percentMin > 0)
            {
                float y = ToScreen(TempLow, percentMin).Y;
                using (var brush = new SolidBrush(Col.Alpha(Theme.Faint, Theme.LightMode ? 26 : 20)))
                    g.FillRectangle(brush, plot.Left + 1, y, plot.Width - 1, plot.Bottom - y);
            }
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Color line = on ? Theme.Accent : Theme.Faint;
            if (points.Count > 0)
            {
                var path = new List<PointF>();
                path.Add(ToScreen(TempLow, points[0].Percent));
                foreach (GpuFanPoint p in points) path.Add(ToScreen(p.TempC, p.Percent));
                path.Add(ToScreen(TempHigh, points[points.Count - 1].Percent));
                var area = new List<PointF>(path);
                area.Add(new PointF(plot.Right, plot.Bottom));
                area.Add(new PointF(plot.Left, plot.Bottom));
                using (var brush = new LinearGradientBrush(DsPaint.GradientRect(plot), Col.Alpha(line, Theme.LightMode ? 50 : 60), Col.Alpha(line, 6), LinearGradientMode.Vertical))
                    g.FillPolygon(brush, area.ToArray());
                using (var pen = new Pen(line, Math.Max(1.5f, Theme.S(2))) { LineJoin = LineJoin.Round })
                    g.DrawLines(pen, path.ToArray());
            }
            if (currentTemp >= 0 && points.Count > 0)
            {
                int t = Math.Max(TempLow, Math.Min(TempHigh, currentTemp));
                int speed = GpuOcProfile.CurveSpeed(points, currentTemp);
                PointF at = ToScreen(t, speed);
                using (var pen = new Pen(Theme.Warning, Math.Max(1, Theme.S(1))) { DashStyle = DashStyle.Dash })
                    g.DrawLine(pen, at.X, plot.Top, at.X, plot.Bottom);
                float r = Theme.S(4);
                using (var brush = new SolidBrush(Theme.Warning)) g.FillEllipse(brush, at.X - r, at.Y - r, r * 2, r * 2);
                string label = currentTemp.ToString(CultureInfo.InvariantCulture) + DsLabels.Pick("°C · 目标 ", "°C · Target ") + speed.ToString(CultureInfo.InvariantCulture) + "%";
                Font font = DsType.Font(DsText.Hint, true);
                Size size = TextRenderer.MeasureText(label, font, Size.Empty, TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
                int lx = (int)at.X + Theme.S(6);
                if (lx + size.Width > plot.Right - Theme.S(4)) lx = (int)at.X - Theme.S(6) - size.Width;
                var box = new Rectangle(lx - Theme.S(3), plot.Top + Theme.S(4), size.Width + Theme.S(6), size.Height + Theme.S(2));
                using (var brush = new SolidBrush(Col.Alpha(EffBg, 220))) g.FillRectangle(brush, box);
                TextRenderer.DrawText(g, label, font, box, Theme.Warning, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
            }
            for (int i = 0; i < points.Count; i++)
            {
                PointF s = ToScreen(points[i].TempC, points[i].Percent);
                bool active = i == selected, hot = i == hoverPoint;
                float r = Theme.S(active || hot ? 6 : 5);
                using (var brush = new SolidBrush(active ? line : EffBg)) g.FillEllipse(brush, s.X - r, s.Y - r, r * 2, r * 2);
                using (var pen = new Pen(line, Math.Max(1.5f, Theme.S(2)))) g.DrawEllipse(pen, s.X - r, s.Y - r, r * 2, r * 2);
            }
            if (selected >= 0 && selected < points.Count)
            {
                GpuFanPoint p = points[selected];
                PointF s = ToScreen(p.TempC, p.Percent);
                string label = p.TempC.ToString(CultureInfo.InvariantCulture) + "°C · " + p.Percent.ToString(CultureInfo.InvariantCulture) + "%";
                Font font = DsType.Font(DsText.Hint, true);
                Size size = TextRenderer.MeasureText(label, font, Size.Empty, TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
                int lx = Math.Max(plot.Left + Theme.S(2), Math.Min(plot.Right - size.Width - Theme.S(8), (int)s.X - size.Width / 2));
                int ly = (int)s.Y - Theme.S(12) - size.Height;
                if (ly < plot.Top + Theme.S(2)) ly = (int)s.Y + Theme.S(12);
                var box = new Rectangle(lx - Theme.S(3), ly, size.Width + Theme.S(6), size.Height + Theme.S(2));
                using (var brush = new SolidBrush(Col.Alpha(Theme.Fg, 230))) g.FillRectangle(brush, box);
                TextRenderer.DrawText(g, label, font, box, Theme.Card, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
            }
            if (!on) DsPaint.Veil(g, ClientRectangle, Col.Alpha(Theme.Card, 80));
            if (WantsFocusCue) DsFocus.Draw(g, DsFocus.Inset(ClientRectangle, 2), Theme.Fg, EffBg);
        }
    }
}
