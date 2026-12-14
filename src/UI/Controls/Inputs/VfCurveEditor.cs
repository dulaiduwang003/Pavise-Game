using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Windows.Forms;

namespace PaviseApp
{
    internal sealed class VfCurveEditor : FxControl
    {
        private sealed class VfAccessibleObject : FxAccessibleObject
        {
            private readonly VfCurveEditor owner;

            internal VfAccessibleObject(VfCurveEditor editor) : base(editor) { owner = editor; }

            public override string Value { get { return owner.Describe(); } }

            public override AccessibleRole Role { get { return AccessibleRole.Diagram; } }
        }

        internal const int StepMHz = 15;

        private GpuVfPoint[] stock = new GpuVfPoint[0];
        private int[] offsets = new int[0];
        private bool[] selected = new bool[0];
        private int focusIndex = -1, anchor = -1, hoverIndex = -1;
        private int offsetMin = -1000, offsetMax = 1000;
        private bool dragging, boxing;
        private Point dragStart, boxEnd;
        private int[] dragBase;
        private int liveVoltage = -1, liveClock = -1;
        private int yLow, yHigh;

        public event EventHandler CurveChanged;

        public VfCurveEditor()
        {
            SetStyle(ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
            Size = new Size(Theme.S(600), Theme.S(280));
            TabStop = true;
            AccessibleRole = AccessibleRole.Diagram;
            Cursor = Cursors.Default;
        }

        internal int PointCount { get { return stock.Length; } }

        internal int FocusIndex { get { return focusIndex; } }

        internal int[] Offsets { get { return (int[])offsets.Clone(); } }

        internal GpuVfPoint[] Stock { get { return stock; } }

        internal int SelectedCount
        {
            get { int n = 0; foreach (bool s in selected) if (s) n++; return n; }
        }

        internal bool IsSelected(int index) { return index >= 0 && index < selected.Length && selected[index]; }

        internal void SetCurve(GpuVfPoint[] curve, int minOffset, int maxOffset)
        {
            stock = curve ?? new GpuVfPoint[0];
            offsetMin = minOffset;
            offsetMax = Math.Max(minOffset, maxOffset);
            offsets = new int[stock.Length];
            selected = new bool[stock.Length];
            focusIndex = anchor = hoverIndex = -1;
            ComputeRange();
            Invalidate();
        }

        internal void SetOffsets(int[] values)
        {
            for (int i = 0; i < offsets.Length; i++)
                offsets[i] = values != null && i < values.Length ? Clamp(values[i]) : 0;
            ComputeRange();
            Invalidate();
            Notify();
        }

        internal void SetLive(int voltageMv, int clockMHz)
        {
            if (liveVoltage == voltageMv && liveClock == clockMHz) return;
            liveVoltage = voltageMv;
            liveClock = clockMHz;
            Invalidate();
        }

        internal static int Snap(int value)
        {
            return (int)Math.Round(value / (double)StepMHz, MidpointRounding.AwayFromZero) * StepMHz;
        }

        private int Clamp(int value)
        {
            return Math.Max(offsetMin, Math.Min(offsetMax, value));
        }

        private int SnapClamp(int value)
        {
            int v = Snap(Clamp(value));
            if (v > offsetMax) v -= StepMHz;
            if (v < offsetMin) v += StepMHz;
            return v;
        }

        internal string Describe()
        {
            if (stock.Length == 0) return "";
            int i = focusIndex >= 0 ? focusIndex : stock.Length - 1;
            return PointText(i) + (SelectedCount > 1 ? " · " + DsLabels.Pick("已选 ", "Selected ") + SelectedCount.ToString(CultureInfo.InvariantCulture) : "");
        }

        private string PointText(int i)
        {
            int off = offsets[i];
            return stock[i].VoltageMv.ToString(CultureInfo.InvariantCulture) + " mV · " + (stock[i].FreqMHz + off).ToString(CultureInfo.InvariantCulture) + " MHz ("
                + (off > 0 ? "+" : "") + off.ToString(CultureInfo.InvariantCulture) + ")";
        }

        private void ComputeRange()
        {
            if (stock.Length == 0) { yLow = 0; yHigh = 2000; return; }
            int low = int.MaxValue, high = int.MinValue;
            for (int i = 0; i < stock.Length; i++)
            {
                low = Math.Min(low, Math.Min(stock[i].FreqMHz, stock[i].FreqMHz + offsets[i]));
                high = Math.Max(high, Math.Max(stock[i].FreqMHz, stock[i].FreqMHz + offsets[i]));
            }
            yLow = Math.Max(0, (low - 100) / 250 * 250);
            yHigh = ((high + 150) / 250 + 1) * 250;
        }

        private Rectangle Plot
        {
            get
            {
                int left = Theme.S(52), top = Theme.S(12), right = Theme.S(14), bottom = Theme.S(26);
                return new Rectangle(left, top, Math.Max(1, Width - left - right), Math.Max(1, Height - top - bottom));
            }
        }

        private int VLow { get { return stock.Length == 0 ? 0 : stock[0].VoltageMv; } }

        private int VHigh { get { return stock.Length == 0 ? 1 : Math.Max(stock[0].VoltageMv + 1, stock[stock.Length - 1].VoltageMv); } }

        private float XOf(int voltage)
        {
            Rectangle p = Plot;
            return p.Left + p.Width * (voltage - VLow) / (float)(VHigh - VLow);
        }

        private float YOf(int freq)
        {
            Rectangle p = Plot;
            return p.Bottom - p.Height * (freq - yLow) / (float)Math.Max(1, yHigh - yLow);
        }

        private PointF At(int i)
        {
            return new PointF(XOf(stock[i].VoltageMv), YOf(stock[i].FreqMHz + offsets[i]));
        }

        private int Nearest(Point location, bool requireClose)
        {
            int best = -1;
            float bestDistance = float.MaxValue;
            for (int i = 0; i < stock.Length; i++)
            {
                PointF s = At(i);
                float dx = Math.Abs(s.X - location.X);
                if (dx < bestDistance) { best = i; bestDistance = dx; }
            }
            if (best < 0) return -1;
            if (requireClose)
            {
                PointF s = At(best);
                if (Math.Abs(s.X - location.X) > Theme.S(6) || Math.Abs(s.Y - location.Y) > Theme.S(12)) return -1;
            }
            return best;
        }

        private void SetOffset(int index, int value)
        {
            int v = SnapClamp(value);
            int voltage = stock[index].VoltageMv;
            for (int i = 0; i < stock.Length; i++) if (stock[i].VoltageMv == voltage) offsets[i] = v;
        }

        private void SelectOnly(int index)
        {
            for (int i = 0; i < selected.Length; i++) selected[i] = i == index;
            focusIndex = anchor = index;
            Invalidate();
            Notify();
        }

        internal void SelectRange(int from, int to)
        {
            if (stock.Length == 0) return;
            from = Math.Max(0, Math.Min(stock.Length - 1, from));
            to = Math.Max(0, Math.Min(stock.Length - 1, to));
            int lo = Math.Min(from, to), hi = Math.Max(from, to);
            for (int i = 0; i < selected.Length; i++) selected[i] = i >= lo && i <= hi;
            anchor = from;
            focusIndex = to;
            Invalidate();
            Notify();
        }

        internal void SelectPoint(int index)
        {
            if (index >= 0 && index < stock.Length) SelectOnly(index);
        }

        internal bool MoveSelected(int deltaMHz)
        {
            if (SelectedCount == 0 || deltaMHz == 0) return false;
            bool changed = false;
            for (int i = 0; i < stock.Length; i++)
            {
                if (!selected[i]) continue;
                int before = offsets[i];
                SetOffset(i, Snap(before) + deltaMHz);
                changed |= offsets[i] != before;
            }
            if (changed) Changed();
            return changed;
        }

        internal void ShiftAll(int deltaMHz)
        {
            if (deltaMHz == 0) return;
            for (int i = 0; i < stock.Length; i++) offsets[i] = SnapClamp(offsets[i] + deltaMHz);
            Changed();
        }

        private void Changed()
        {
            ComputeRange();
            Invalidate();
            Notify();
            EventHandler handler = CurveChanged;
            if (handler != null) handler(this, EventArgs.Empty);
        }

        private void Notify()
        {
            if (IsHandleCreated) AccessibilityNotifyClients(AccessibleEvents.ValueChange, -1);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (!CanInteract || e.Button != MouseButtons.Left || stock.Length == 0) return;
            if (!Focused) Focus();
            int hit = Nearest(e.Location, true);
            if (hit < 0)
            {
                boxing = true;
                dragStart = boxEnd = e.Location;
                Capture = true;
                return;
            }
            if ((ModifierKeys & Keys.Shift) != 0 && anchor >= 0) SelectRange(anchor, hit);
            else if ((ModifierKeys & Keys.Control) != 0) { selected[hit] = !selected[hit]; focusIndex = hit; Invalidate(); }
            else if (!selected[hit]) SelectOnly(hit);
            else focusIndex = hit;
            dragging = true;
            dragStart = e.Location;
            dragBase = (int[])offsets.Clone();
            Capture = true;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (boxing) { boxEnd = e.Location; Invalidate(); return; }
            if (dragging && CanInteract)
            {
                Rectangle p = Plot;
                double perPixel = (yHigh - yLow) / (double)Math.Max(1, p.Height);
                int delta = (int)Math.Round((dragStart.Y - e.Y) * perPixel);
                bool changed = false;
                for (int i = 0; i < stock.Length; i++)
                {
                    if (!selected[i]) continue;
                    int before = offsets[i];
                    SetOffset(i, dragBase[i] + delta);
                    changed |= offsets[i] != before;
                }
                if (changed)
                {
                    Invalidate();
                    Notify();
                    EventHandler handler = CurveChanged;
                    if (handler != null) handler(this, EventArgs.Empty);
                }
                return;
            }
            int hit = Nearest(e.Location, true);
            Cursor = hit >= 0 ? Cursors.SizeNS : Plot.Contains(e.Location) ? Cursors.Cross : Cursors.Default;
            if (hit != hoverIndex) { hoverIndex = hit; Invalidate(); }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (boxing)
            {
                boxing = false;
                Rectangle box = BoxRect();
                int first = -1, last = -1;
                for (int i = 0; i < stock.Length; i++)
                {
                    PointF s = At(i);
                    bool inside = s.X >= box.Left && s.X <= box.Right && s.Y >= box.Top - Theme.S(4) && s.Y <= box.Bottom + Theme.S(4);
                    selected[i] = inside;
                    if (inside) { if (first < 0) first = i; last = i; }
                }
                if (first >= 0) { anchor = first; focusIndex = last; }
                else if (box.Width < Theme.S(4)) { for (int i = 0; i < selected.Length; i++) selected[i] = false; focusIndex = anchor = -1; }
                Notify();
                Invalidate();
            }
            if (dragging) { dragging = false; ComputeRange(); Invalidate(); }
            Capture = false;
            base.OnMouseUp(e);
        }

        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            base.OnMouseCaptureChanged(e);
            if (!Capture && (dragging || boxing)) { dragging = boxing = false; ComputeRange(); Invalidate(); }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (hoverIndex != -1) { hoverIndex = -1; Invalidate(); }
        }

        private Rectangle BoxRect()
        {
            return Rectangle.FromLTRB(Math.Min(dragStart.X, boxEnd.X), Math.Min(dragStart.Y, boxEnd.Y), Math.Max(dragStart.X, boxEnd.X), Math.Max(dragStart.Y, boxEnd.Y));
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
                case Keys.Home:
                case Keys.End:
                    return true;
            }
            return base.IsInputKey(keyData);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.Handled || !CanInteract || e.Alt || e.Control || stock.Length == 0) return;
            int i = focusIndex < 0 ? stock.Length - 1 : focusIndex;
            bool handled = true;
            switch (e.KeyCode)
            {
                case Keys.Left:
                case Keys.Right:
                    {
                        int next = Math.Max(0, Math.Min(stock.Length - 1, focusIndex < 0 ? i : i + (e.KeyCode == Keys.Left ? -1 : 1)));
                        if (e.Shift) SelectRange(anchor < 0 ? i : anchor, next);
                        else SelectOnly(next);
                        break;
                    }
                case Keys.Home:
                    if (e.Shift) SelectRange(anchor < 0 ? i : anchor, 0); else SelectOnly(0);
                    break;
                case Keys.End:
                    if (e.Shift) SelectRange(anchor < 0 ? i : anchor, stock.Length - 1); else SelectOnly(stock.Length - 1);
                    break;
                case Keys.Up:
                case Keys.Down:
                case Keys.PageUp:
                case Keys.PageDown:
                    {
                        if (SelectedCount == 0) SelectOnly(i);
                        int steps = e.KeyCode == Keys.PageUp || e.KeyCode == Keys.PageDown ? 5 : 1;
                        bool up = e.KeyCode == Keys.Up || e.KeyCode == Keys.PageUp;
                        MoveSelected((up ? 1 : -1) * steps * StepMHz);
                        break;
                    }
                default:
                    handled = false;
                    break;
            }
            if (handled) e.Handled = e.SuppressKeyPress = true;
        }

        protected override AccessibleObject CreateAccessibilityInstance()
        {
            return new VfAccessibleObject(this);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            if (BackColor.A == 255) FillBg(g);
            if (Width < 60 || Height < 60) return;
            Rectangle plot = Plot;
            bool on = Enabled;
            DsPaint.TechFrame(g, plot, Theme.S(4), Col.Lerp(EffBg, Theme.Inset, 0.6f), Theme.Stroke);
            if (stock.Length == 0) return;
            Font axis = DsType.Font(DsText.Hint);
            using (var grid = new Pen(Col.Alpha(Theme.Stroke, Theme.LightMode ? 220 : 170)) { DashStyle = DashStyle.Dot })
            {
                int vStep = 100;
                for (int v = (VLow + vStep - 1) / vStep * vStep; v <= VHigh; v += vStep)
                {
                    float x = XOf(v);
                    g.DrawLine(grid, x, plot.Top, x, plot.Bottom);
                    TextRenderer.DrawText(g, v.ToString(CultureInfo.InvariantCulture), axis, new Rectangle((int)x - Theme.S(24), plot.Bottom + Theme.S(4), Theme.S(48), Theme.S(16)), Theme.Faint,
                        TextFormatFlags.HorizontalCenter | TextFormatFlags.Top | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
                }
                int fStep = yHigh - yLow > 1500 ? 500 : 250;
                for (int f = (yLow + fStep - 1) / fStep * fStep; f <= yHigh; f += fStep)
                {
                    float y = YOf(f);
                    if (f > yLow && f < yHigh) g.DrawLine(grid, plot.Left, y, plot.Right, y);
                    TextRenderer.DrawText(g, f.ToString(CultureInfo.InvariantCulture), axis, new Rectangle(0, (int)y - Theme.S(8), plot.Left - Theme.S(6), Theme.S(16)), Theme.Faint,
                        TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
                }
            }
            TextRenderer.DrawText(g, "mV", axis, new Rectangle(plot.Right - Theme.S(30), plot.Bottom - Theme.S(16), Theme.S(28), Theme.S(14)), Theme.Faint,
                TextFormatFlags.Right | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
            TextRenderer.DrawText(g, "MHz", axis, new Rectangle(plot.Left + Theme.S(4), plot.Top + Theme.S(2), Theme.S(40), Theme.S(14)), Theme.Faint,
                TextFormatFlags.Left | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            GraphicsState clipState = g.Save();
            g.SetClip(plot);
            var stockLine = new PointF[stock.Length];
            var edited = new PointF[stock.Length];
            for (int i = 0; i < stock.Length; i++)
            {
                stockLine[i] = new PointF(XOf(stock[i].VoltageMv), YOf(stock[i].FreqMHz));
                edited[i] = At(i);
            }
            Color line = on ? Theme.Accent : Theme.Faint;
            if (stock.Length > 1)
            {
                using (var pen = new Pen(Col.Alpha(Theme.Dim, 170), Math.Max(1, Theme.S(1))) { DashStyle = DashStyle.Dash })
                    g.DrawLines(pen, stockLine);
                var area = new PointF[edited.Length + 2];
                Array.Copy(edited, area, edited.Length);
                area[edited.Length] = new PointF(edited[edited.Length - 1].X, plot.Bottom);
                area[edited.Length + 1] = new PointF(edited[0].X, plot.Bottom);
                using (var brush = new LinearGradientBrush(DsPaint.GradientRect(plot), Col.Alpha(line, Theme.LightMode ? 45 : 50), Col.Alpha(line, 4), LinearGradientMode.Vertical))
                    g.FillPolygon(brush, area);
                using (var pen = new Pen(line, Math.Max(1.5f, Theme.S(2))) { LineJoin = LineJoin.Round })
                    g.DrawLines(pen, edited);
            }
            float r = Math.Max(1.5f, Theme.S(2));
            float rs = Theme.S(4);
            using (var dot = new SolidBrush(line))
            using (var hole = new SolidBrush(EffBg))
            using (var ring = new Pen(line, Math.Max(1.5f, Theme.S(2))))
            {
                for (int i = 0; i < edited.Length; i++)
                {
                    PointF s = edited[i];
                    if (selected[i] || i == hoverIndex)
                    {
                        g.FillEllipse(selected[i] ? dot : hole, s.X - rs, s.Y - rs, rs * 2, rs * 2);
                        g.DrawEllipse(ring, s.X - rs, s.Y - rs, rs * 2, rs * 2);
                    }
                    else g.FillEllipse(dot, s.X - r, s.Y - r, r * 2, r * 2);
                }
            }
            if (liveVoltage > 0 && liveClock > 0)
            {
                float x = XOf(Math.Max(VLow, Math.Min(VHigh, liveVoltage))), y = YOf(liveClock);
                using (var pen = new Pen(Theme.Warning, Math.Max(1, Theme.S(1))) { DashStyle = DashStyle.Dash })
                {
                    g.DrawLine(pen, x, plot.Top, x, plot.Bottom);
                    g.DrawLine(pen, plot.Left, y, plot.Right, y);
                }
                float lr = Theme.S(5);
                using (var brush = new SolidBrush(Theme.Warning)) g.FillEllipse(brush, x - lr, y - lr, lr * 2, lr * 2);
            }
            g.Restore(clipState);
            if (liveVoltage > 0 && liveClock > 0)
            {
                string label = liveVoltage.ToString(CultureInfo.InvariantCulture) + " mV · " + liveClock.ToString(CultureInfo.InvariantCulture) + " MHz";
                DrawTag(g, label, XOf(Math.Max(VLow, Math.Min(VHigh, liveVoltage))), plot.Top + Theme.S(4), Theme.Warning, Col.Alpha(EffBg, 220), plot, false);
            }
            if (boxing)
            {
                Rectangle box = BoxRect();
                using (var brush = new SolidBrush(Col.Alpha(Theme.Accent, 30))) g.FillRectangle(brush, box);
                using (var pen = new Pen(Theme.Accent) { DashStyle = DashStyle.Dash }) g.DrawRectangle(pen, box);
            }
            int labelIndex = focusIndex >= 0 && focusIndex < stock.Length ? focusIndex : hoverIndex;
            if (labelIndex >= 0)
            {
                PointF s = edited[labelIndex];
                string label = PointText(labelIndex);
                if (SelectedCount > 1 && labelIndex == focusIndex) label += " · " + DsLabels.Pick("已选 ", "Selected ") + SelectedCount.ToString(CultureInfo.InvariantCulture);
                DrawTag(g, label, s.X, s.Y - Theme.S(30), Theme.Card, Col.Alpha(Theme.Fg, 230), plot, true);
            }
            if (!on) DsPaint.Veil(g, ClientRectangle, Col.Alpha(Theme.Card, 70));
            if (WantsFocusCue) DsFocus.Draw(g, DsFocus.Inset(ClientRectangle, 2), Theme.Fg, EffBg);
        }

        private static void DrawTag(Graphics g, string text, float centerX, float top, Color ink, Color fill, Rectangle plot, bool flipBelow)
        {
            Font font = DsType.Font(DsText.Hint, true);
            Size size = TextRenderer.MeasureText(text, font, Size.Empty, TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
            int w = size.Width + Theme.S(8), h = size.Height + Theme.S(4);
            int x = Math.Max(plot.Left + Theme.S(2), Math.Min(plot.Right - w - Theme.S(2), (int)centerX - w / 2));
            int y = (int)top;
            if (flipBelow && y < plot.Top + Theme.S(2)) y = (int)top + Theme.S(44);
            var box = new Rectangle(x, y, w, h);
            using (var brush = new SolidBrush(fill)) g.FillRectangle(brush, box);
            TextRenderer.DrawText(g, text, font, box, ink, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
        }
    }
}
