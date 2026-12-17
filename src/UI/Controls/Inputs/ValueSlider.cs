using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Windows.Forms;

namespace PaviseApp
{
    internal sealed class ValueSlider : FxControl
    {
        private sealed class SliderAccessibleObject : FxAccessibleObject
        {
            private readonly ValueSlider owner;

            internal SliderAccessibleObject(ValueSlider slider) : base(slider) { owner = slider; }

            public override string Value
            {
                get { return owner.Display(owner.value); }
                set
                {
                    int parsed;
                    if (owner.CanInteract && TryParse(value, out parsed)) owner.Commit(parsed);
                }
            }

            public override AccessibleRole Role { get { return AccessibleRole.Slider; } }
        }

        private int min, max = 100, value, defaultValue;
        private bool dragging;
        private TextBox editor;
        private Motion valueHover;

        internal int Step = 1;
        internal int LargeStep = 10;
        internal Func<int, string> Format;
        internal int ValueBoxWidth = 104;
        internal bool WithSteps, NumberOnly, ShowScale, Modified;
        internal string ScaleDetail;
        private int pressedStep = int.MinValue;

        public event EventHandler ValueChanged;

        public ValueSlider()
        {
            SetStyle(ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
            Size = new Size(Theme.S(260), Theme.S(30));
            TabStop = true;
            AccessibleRole = AccessibleRole.Slider;
            valueHover.Speed = 0.3f;
        }

        internal int Minimum { get { return min; } }
        internal int Maximum { get { return max; } }
        internal int Default { get { return defaultValue; } }

        internal int Value
        {
            get { return value; }
            set { Commit(value); }
        }

        internal bool Editing { get { return editor != null; } }

        internal void SetRange(int minimum, int maximum, int fallback)
        {
            min = Math.Min(minimum, maximum);
            max = Math.Max(minimum, maximum);
            defaultValue = Clamp(fallback);
            value = Clamp(value);
            Invalidate();
        }

        internal void SetSilently(int next)
        {
            next = Clamp(next);
            if (next == value) return;
            value = next;
            Invalidate();
            Notify();
        }

        private int Clamp(int v)
        {
            return Math.Max(min, Math.Min(max, v));
        }

        private string Display(int v)
        {
            return Format != null ? Format(v) : v.ToString(CultureInfo.InvariantCulture);
        }

        private void Commit(int next)
        {
            next = Clamp(next);
            if (next == value) return;
            value = next;
            Invalidate();
            Notify();
            EventHandler handler = ValueChanged;
            if (handler != null) handler(this, EventArgs.Empty);
        }

        private void Notify()
        {
            if (IsHandleCreated) AccessibilityNotifyClients(AccessibleEvents.ValueChange, -1);
        }

        internal static bool TryParse(string text, out int parsed)
        {
            parsed = 0;
            if (string.IsNullOrEmpty(text)) return false;
            bool negative = false, digits = false;
            long number = 0;
            foreach (char ch in text.Trim())
            {
                if (ch >= '0' && ch <= '9')
                {
                    digits = true;
                    number = Math.Min(100000000L, number * 10 + (ch - '0'));
                }
                else if (!digits && (ch == '-' || ch == '−' || ch == '－')) negative = true;
                else if (!digits && (ch == '+' || ch == ' ')) continue;
                else if (digits) break;
            }
            if (!digits) return false;
            parsed = (int)(negative ? -number : number);
            return true;
        }

        private Rectangle ValueBox
        {
            get
            {
                int w = NumberOnly ? Width : Math.Min(Theme.S(ValueBoxWidth), Math.Max(Theme.S(48), Width / 2));
                int h = WithSteps ? Math.Min(Height, Theme.S(36)) : Height;
                return new Rectangle(Width - w, (Height - h) / 2, w - 1, h - 1);
            }
        }

        private int StepWidth { get { return WithSteps ? Math.Min(Theme.S(28), ValueBox.Width / 5) : 0; } }
        private int StepAt(Point p)
        {
            Rectangle b = ValueBox;
            if (!b.Contains(p) || !WithSteps) return 0;
            return p.X < b.Left + StepWidth ? -1 : p.X >= b.Right - StepWidth ? 1 : 0;
        }

        private Rectangle Track
        {
            get
            {
                int knob = Theme.S(7);
                int right = ValueBox.Left - Theme.S(14) - knob;
                int h = Theme.S(4);
                return new Rectangle(knob, (Height - h) / 2 - (ShowScale ? Theme.S(9) : 0), Math.Max(1, right - knob), h);
            }
        }

        private float Ratio(int v)
        {
            return max == min ? 0f : (v - min) / (float)(max - min);
        }

        private int XFor(int v)
        {
            Rectangle t = Track;
            return t.Left + (int)Math.Round(t.Width * Ratio(v));
        }

        private int ValueAt(int x)
        {
            Rectangle t = Track;
            double r = t.Width <= 0 ? 0 : Math.Max(0, Math.Min(1, (x - t.Left) / (double)t.Width));
            int raw = min + (int)Math.Round((max - min) * r);
            int step = Math.Max(1, Step);
            int snapped = defaultValue + (int)Math.Round((raw - defaultValue) / (double)step) * step;
            return Clamp(snapped);
        }

        protected override bool StepAll()
        {
            bool a = base.StepAll();
            bool b = valueHover.Step();
            return a || b;
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left || !CanInteract) return;
            if (!Focused) Focus();
            pressedStep = int.MinValue;
            if (ValueBox.Contains(e.Location))
            {
                pressedStep = StepAt(e.Location);
                return;
            }
            // The gaps around a compact stepper are not part of the track.
            if (NumberOnly || (WithSteps && e.X > Track.Right + Theme.S(7))) return;
            dragging = true;
            Capture = true;
            Commit(ValueAt(e.X));
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            bool overValue = ValueBox.Contains(e.Location);
            Cursor = overValue && StepAt(e.Location) == 0 ? Cursors.IBeam : Cursors.Hand;
            valueHover.To(overValue && !dragging ? 1f : 0f);
            UiClock.Wake();
            if (dragging && CanInteract) Commit(ValueAt(e.X));
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            bool wasDragging = dragging;
            dragging = false;
            Capture = false;
            base.OnMouseUp(e);
            if (!wasDragging && e.Button == MouseButtons.Left && ValueBox.Contains(e.Location) && CanInteract)
            {
                int step = StepAt(e.Location);
                if (step == pressedStep)
                {
                    if (step == 0) BeginEdit();
                    else Commit(value + step * Step);
                }
            }
            pressedStep = int.MinValue;
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            valueHover.To(0f);
        }

        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            base.OnMouseCaptureChanged(e);
            if (!Capture) dragging = false;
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
                case Keys.Return:
                    return true;
            }
            return base.IsInputKey(keyData);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.Handled || !CanInteract || e.Alt || e.Control) return;
            int step = Math.Max(1, Step), large = Math.Max(step, LargeStep);
            int next = value;
            switch (e.KeyCode)
            {
                case Keys.Left:
                case Keys.Down:
                    next = value - step; break;
                case Keys.Right:
                case Keys.Up:
                    next = value + step; break;
                case Keys.PageDown:
                    next = value - large; break;
                case Keys.PageUp:
                    next = value + large; break;
                case Keys.Home:
                    next = min; break;
                case Keys.End:
                    next = max; break;
                case Keys.Return:
                case Keys.F2:
                    e.Handled = e.SuppressKeyPress = true;
                    BeginEdit();
                    return;
                default:
                    return;
            }
            e.Handled = e.SuppressKeyPress = true;
            Commit(next);
        }

        internal void BeginEdit()
        {
            if (editor != null || !CanInteract) return;
            Rectangle box = ValueBox;
            var box2 = new TextBox
            {
                BorderStyle = BorderStyle.None,
                BackColor = Theme.Inset,
                ForeColor = Theme.Fg,
                Font = DsType.Font(DsText.BodyLarge, true),
                TextAlign = HorizontalAlignment.Center,
                Text = value.ToString(CultureInfo.InvariantCulture),
                AccessibleName = AccessibleName,
                ShortcutsEnabled = true
            };
            int h = box2.PreferredHeight;
            box2.SetBounds(box.Left + Theme.S(6), box.Top + Math.Max(0, (box.Height - h) / 2), Math.Max(Theme.S(20), box.Width - Theme.S(12)), h);
            editor = box2;
            box2.KeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Return) { e.Handled = e.SuppressKeyPress = true; EndEdit(true); }
                else if (e.KeyCode == Keys.Escape) { e.Handled = e.SuppressKeyPress = true; EndEdit(false); }
            };
            box2.LostFocus += delegate { EndEdit(true); };
            Controls.Add(box2);
            Invalidate();
            box2.Focus();
            box2.SelectAll();
        }

        internal void EndEdit(bool accept)
        {
            TextBox box = editor;
            if (box == null) return;
            editor = null;
            int parsed = 0;
            bool ok = accept && TryParse(box.Text, out parsed);
            bool hadFocus = box.Focused;
            Controls.Remove(box);
            box.Dispose();
            if (hadFocus && CanFocus) Focus();
            if (ok) Commit(parsed);
            Invalidate();
        }

        protected override void OnEnabledChanged(EventArgs e)
        {
            if (!Enabled) EndEdit(false);
            base.OnEnabledChanged(e);
            Invalidate();
        }

        protected override AccessibleObject CreateAccessibilityInstance()
        {
            return new SliderAccessibleObject(this);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            if (BackColor.A == 255) FillBg(g);
            if (Width < 4 || Height < 4) return;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle t = Track;
            bool on = Enabled;
            Rectangle knob = ValueBox;
            if (!NumberOnly && (!ShowScale || max > min))
            {
                using (GraphicsPath path = Theme.Rounded(t, t.Height / 2))
                using (var brush = new SolidBrush(Col.Lerp(Theme.Bg, Theme.TrackOff, Theme.LightMode ? 0.85f : 0.7f)))
                    g.FillPath(brush, path);
                int x0 = XFor(defaultValue), x1 = XFor(value);
                if (ShowScale)
                {
                    using (var ticks = new Pen(Col.Alpha(Theme.Dim, 110)))
                        for (int i = 0; i <= 20; i++)
                        {
                            int x = t.Left + i * t.Width / 20;
                            g.DrawLine(ticks, x, t.Bottom + Theme.S(5), x, t.Bottom + Theme.S(8));
                        }
                    var r = new Rectangle(t.Left, t.Bottom + Theme.S(9), t.Width, Theme.S(16));
                    Font small = Theme.UI(8f, false);
                    TextFormatFlags flags = TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding;
                    TextRenderer.DrawText(g, min.ToString(CultureInfo.InvariantCulture), small, r, Theme.Dim, flags);
                    TextRenderer.DrawText(g, (max > 0 && min < 0 ? "+" : "") + max.ToString(CultureInfo.InvariantCulture), small, r, Theme.Dim, flags | TextFormatFlags.Right);
                    if (!string.IsNullOrEmpty(ScaleDetail) && r.Width > Theme.S(137))
                        TextRenderer.DrawText(g, ScaleDetail, small, r, Theme.Accent, flags | TextFormatFlags.HorizontalCenter);
                    else if (min < 0 && x0 > t.Left + Theme.S(40) && x0 < t.Right - Theme.S(40))
                        TextRenderer.DrawText(g, "0", small, new Rectangle(x0-Theme.S(8), r.Top, Theme.S(16),r.Height), Theme.Dim, flags | TextFormatFlags.HorizontalCenter);
                }
                if (x0 != x1)
                {
                    Color fill = on ? Theme.Accent : Theme.Faint;
                    using (var pen = new Pen(fill, t.Height) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                        g.DrawLine(pen, Math.Min(x0, x1), t.Top + t.Height / 2f, Math.Max(x0, x1), t.Top + t.Height / 2f);
                }
                using (var pen = new Pen(Col.Alpha(Theme.Faint, Theme.LightMode ? 170 : 130), Math.Max(1, Theme.S(1))))
                    g.DrawLine(pen, x0, t.Top - Theme.S(6), x0, t.Bottom + Theme.S(6));
                int kw = Theme.S(12), kh = Theme.S(20);
                knob = new Rectangle(x1 - kw / 2, t.Top + (t.Height - kh) / 2, kw, kh);
                using (GraphicsPath path = Theme.TechPath(knob, Theme.S(3)))
                {
                    Color face = !on ? Theme.Faint : Col.Lerp(Theme.LightMode ? Theme.Card : Theme.Fg, Theme.Accent, 0.15f + 0.25f * Math.Max(hover.Value, press.Value));
                    using (var brush = new SolidBrush(face)) g.FillPath(brush, path);
                    using (var pen = new Pen(on ? Theme.Accent : Theme.Stroke, Math.Max(1, Theme.S(1)))) g.DrawPath(pen, path);
                }
            }
            Rectangle box = ValueBox;
            Color boxFill = Col.Lerp(Theme.Inset, Theme.CardHover, valueHover.Value * 0.8f);
            if (Modified) boxFill = Col.Lerp(boxFill, Theme.Accent, .07f);
            DsPaint.TechFrame(g, box, Theme.S(5), boxFill, editor != null ? Theme.Accent : Modified
                ? Col.Lerp(Theme.Stroke, Theme.Accent, .46f) : Col.Lerp(Theme.Stroke, Theme.StrokeHi, valueHover.Value));
            if (editor == null)
            {
                TextFormatFlags flags = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis;
                int side = StepWidth;
                if (side > 0 && max > min)
                {
                    TextRenderer.DrawText(g, "−", Theme.UI(12, false), new Rectangle(box.X, box.Y, side, box.Height), Theme.Dim, flags);
                    TextRenderer.DrawText(g, "+", Theme.UI(12, false), new Rectangle(box.Right-side, box.Y, side, box.Height), Theme.Dim, flags);
                }
                box.Inflate(-side, 0);
                string label = Display(value);
                Font font = DsType.Font(DsText.BodyLarge, true);
                if (TextRenderer.MeasureText(g, label, font, Size.Empty, flags).Width > box.Width) font = Theme.UI(8.5f, true);
                TextRenderer.DrawText(g, label, font, box, !on ? Theme.Faint : Modified ? Theme.Accent : Theme.Fg, flags);
            }
            if (!on) DsPaint.Veil(g, ClientRectangle, Col.Alpha(Theme.Card, 70));
            if (WantsFocusCue && editor == null)
                DsFocus.Draw(g, Rectangle.Inflate(knob, Theme.S(3), Theme.S(2)), Theme.Fg, EffBg);
        }
    }
}
