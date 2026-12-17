using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Windows.Forms;

namespace PaviseApp
{
    internal sealed class ProfileSlotBar : FxControl
    {
        private sealed class SlotAccessibleObject : FxAccessibleObject
        {
            private readonly ProfileSlotBar owner;

            internal SlotAccessibleObject(ProfileSlotBar bar) : base(bar) { owner = bar; }

            public override string Value { get { return owner.SlotText(owner.focusIndex); } }

            public override string DefaultAction { get { return owner.ModeVerb(); } }

            public override void DoDefaultAction() { owner.InvokeSlot(owner.focusIndex); }
        }

        private string[] summaries = new string[0];
        private int active = -1, focusIndex, hoverIndex = -1;
        internal string[] Names;
        internal int Selected = -1;
        private Motion[] glow = new Motion[0];

        public event Action<int> SlotInvoked;

        public ProfileSlotBar()
        {
            SetStyle(ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
            Size = new Size(Theme.S(420), Theme.S(56));
            TabStop = true;
            AccessibleRole = AccessibleRole.List;
        }

        internal int Count { get { return summaries.Length; } }

        internal int ActiveIndex { get { return active; } }

        internal int FocusIndex { get { return focusIndex; } }

        internal void SetSlots(string[] slotSummaries, int activeIndex)
        {
            summaries = slotSummaries ?? new string[0];
            active = activeIndex;
            if (glow.Length != summaries.Length)
            {
                glow = new Motion[summaries.Length];
                for (int i = 0; i < glow.Length; i++) glow[i].Speed = 0.26f;
            }
            focusIndex = Math.Max(0, Math.Min(Math.Max(0, summaries.Length - 1), focusIndex));
            Invalidate();
            if (IsHandleCreated) AccessibilityNotifyClients(AccessibleEvents.ValueChange, -1);
        }

        internal bool IsEmpty(int index)
        {
            return index < 0 || index >= summaries.Length || string.IsNullOrEmpty(summaries[index]);
        }

        private string ModeVerb()
        {
            return DsLabels.Pick("读取", "Load");
        }

        private string SlotText(int index)
        {
            if (index < 0 || index >= summaries.Length) return "";
            string text = (index + 1).ToString(CultureInfo.InvariantCulture) + " · " + (IsEmpty(index) ? DsLabels.Pick("空","Empty") :
                (Names == null ? "" : Names[index] + " · ") + summaries[index]);
            if (index == active) text += " · " + DsLabels.Pick("当前", "Current");
            return text;
        }

        private Rectangle Cell(int index)
        {
            int n = Math.Max(1, summaries.Length);
            int y = Height * index / n;
            return new Rectangle(0, y, Width - 1, Height * (index+1) / n - y - Theme.S(3));
        }

        private int Hit(Point p)
        {
            for (int i = 0; i < summaries.Length; i++) if (Cell(i).Contains(p)) return i;
            return -1;
        }

        internal void InvokeSlot(int index)
        {
            if (!CanInteract || index < 0 || index >= summaries.Length) return;
            focusIndex = index;
            Invalidate();
            Action<int> handler = SlotInvoked;
            if (handler != null) handler(index);
        }

        protected override bool StepAll()
        {
            bool busy = base.StepAll();
            for (int i = 0; i < glow.Length; i++) if (glow[i].Step()) busy = true;
            return busy;
        }

        private void SyncGlow()
        {
            for (int i = 0; i < glow.Length; i++) glow[i].To(i == hoverIndex ? 1f : 0f);
            UiClock.Wake();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int hit = Hit(e.Location);
            if (hit != hoverIndex) { hoverIndex = hit; SyncGlow(); Invalidate(); }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (hoverIndex != -1) { hoverIndex = -1; SyncGlow(); Invalidate(); }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Button == MouseButtons.Left) InvokeSlot(Hit(e.Location));
        }

        protected override bool IsInputKey(Keys keyData)
        {
            if (keyData == Keys.Up || keyData == Keys.Down || DsKeys.IsHorizontalNavigation(keyData & Keys.KeyCode) || DsKeys.IsActivationInput(keyData)) return true;
            return base.IsInputKey(keyData);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.Handled || e.Modifiers != Keys.None) return;
            if (DsKeys.IsActivation(e.KeyCode))
            {
                e.Handled = e.SuppressKeyPress = true;
                InvokeSlot(focusIndex);
                return;
            }
            int next = DsKeys.NavigateHorizontal(e.KeyCode == Keys.Down ? Keys.Right : e.KeyCode == Keys.Up ? Keys.Left : e.KeyCode, focusIndex, summaries.Length);
            if (next >= 0)
            {
                e.Handled = e.SuppressKeyPress = true;
                if (next != focusIndex)
                {
                    focusIndex = next;
                    Invalidate();
                    if (IsHandleCreated) AccessibilityNotifyClients(AccessibleEvents.ValueChange, -1);
                }
            }
        }

        protected override AccessibleObject CreateAccessibilityInstance()
        {
            return new SlotAccessibleObject(this);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            if (BackColor.A == 255) FillBg(g);
            if (Width < 8 || Height < 8) return;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            int cut = Theme.S(6);
            Font summaryFont = DsType.Font(DsText.Hint);
            for (int i = 0; i < summaries.Length; i++)
            {
                Rectangle r = Cell(i);
                float t = i < glow.Length ? glow[i].Value : 0f;
                bool empty = IsEmpty(i), current = i == active;
                Color fill = Col.Lerp(Theme.Card, Theme.CardHover, t);
                Color edge = Col.Lerp(Theme.Stroke, Theme.StrokeHi, t);
                if (current) { fill = Col.Lerp(fill, Theme.Accent, 0.16f); edge = Col.Alpha(Theme.Accent, 215); }
                if (i == Selected) edge = Theme.Accent;
                DsPaint.TechFrame(g, r, cut, fill, edge);
                Color ink = !Enabled ? Theme.Faint : current ? Theme.Accent : empty ? Theme.Faint : Theme.Fg;
                TextFormatFlags flags = TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;
                int x = Theme.S(12), start = Theme.S(43), end = Width * 43 / 100;
                TextRenderer.DrawText(g,(i+1).ToString("00",CultureInfo.InvariantCulture),DsType.Font(DsText.Body,true),new Rectangle(x,r.Y,start-x,r.Height),ink,flags);
                string label = empty ? DsLabels.Pick("空","Empty") : Names[i];
                TextRenderer.DrawText(g,label,DsType.Font(DsText.Body,true),new Rectangle(start,r.Y,end-start-6,r.Height),ink,flags);
                string desc = current ? "✓ " + DsLabels.Pick("当前","Current") : summaries[i];
                TextRenderer.DrawText(g,desc ?? "",summaryFont,new Rectangle(end,r.Y,Width-end-x,r.Height),current ? Theme.Accent : Theme.Dim,flags | TextFormatFlags.Right);
            }
            PaintBusy(g, ClientRectangle, null);
            if (!Enabled) DsPaint.Veil(g, ClientRectangle, Col.Alpha(Theme.Card, DsAlpha.VeilTier));
            if (WantsFocusCue && focusIndex < summaries.Length) DsFocus.Draw(g, DsFocus.Inset(Cell(focusIndex), 3), Theme.Fg, Theme.Card);
        }
    }
}
