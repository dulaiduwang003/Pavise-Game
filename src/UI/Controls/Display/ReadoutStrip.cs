using System;
using System.Drawing;
using System.Windows.Forms;

namespace PaviseApp
{
    internal sealed class ReadoutStrip : Control
    {
        private string[] captions = new string[0];
        private string[] values = new string[0];

        internal int MinimumCellWidth = 118;

        public ReadoutStrip()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.SupportsTransparentBackColor, true);
            TabStop = false;
            AccessibleRole = AccessibleRole.StaticText;
            BackColor = Color.Transparent;
        }

        internal int Count { get { return captions.Length; } }

        internal void SetCaptions(string[] items)
        {
            captions = items ?? new string[0];
            values = new string[captions.Length];
            for (int i = 0; i < values.Length; i++) values[i] = "--";
            Describe();
            Invalidate();
        }

        internal void SetValue(int index, string value)
        {
            if (index < 0 || index >= values.Length) return;
            value = string.IsNullOrEmpty(value) ? "--" : value;
            if (values[index] == value) return;
            values[index] = value;
            Describe();
            Invalidate();
        }

        internal string ValueAt(int index)
        {
            return index >= 0 && index < values.Length ? values[index] : "";
        }

        private void Describe()
        {
            var parts = new string[captions.Length];
            for (int i = 0; i < captions.Length; i++) parts[i] = captions[i] + " " + values[i];
            AccessibleDescription = string.Join("\r\n", parts);
        }

        private int Columns(int width)
        {
            int n = Math.Max(1, captions.Length);
            int fit = Math.Max(1, width / Math.Max(1, Theme.S(MinimumCellWidth)));
            if (fit >= n) return n;
            int rows = (n + fit - 1) / fit;
            return (n + rows - 1) / rows;
        }

        private int CellHeight
        {
            get { return Theme.S(4) + DsType.LineHeight(DsText.Label) + Theme.S(2) + DsType.LineHeight(DsText.Heading) + Theme.S(4); }
        }

        internal int MeasureHeight(int width)
        {
            int columns = Columns(width);
            int rows = (Math.Max(1, captions.Length) + columns - 1) / columns;
            return rows * CellHeight + (rows - 1) * Theme.S(8);
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            if (BackColor.A == 255) DsPaint.FillBackground(e.Graphics, this, BackColor);
            else base.OnPaintBackground(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            if (captions.Length == 0 || Width < 8) return;
            int columns = Columns(Width);
            int cellW = Width / columns, cellH = CellHeight;
            Font captionFont = DsType.Font(DsText.Label), valueFont = DsType.Font(DsText.Heading, true);
            int captionH = DsType.LineHeight(DsText.Label);
            using (var pen = new Pen(Theme.Stroke))
            {
                for (int i = 0; i < captions.Length; i++)
                {
                    int col = i % columns, row = i / columns;
                    var cell = new Rectangle(col * cellW, row * (cellH + Theme.S(8)), cellW, cellH);
                    int inset = col == 0 ? 0 : Theme.S(14);
                    if (col > 0) g.DrawLine(pen, cell.Left, cell.Top + Theme.S(6), cell.Left, cell.Bottom - Theme.S(6));
                    var captionRect = new Rectangle(cell.Left + inset, cell.Top + Theme.S(4), cell.Width - inset - Theme.S(4), captionH);
                    TextRenderer.DrawText(g, captions[i], captionFont, captionRect, Theme.Dim,
                        TextFormatFlags.Left | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
                    var valueRect = new Rectangle(captionRect.Left, captionRect.Bottom + Theme.S(2), captionRect.Width, cell.Bottom - captionRect.Bottom - Theme.S(2));
                    TextRenderer.DrawText(g, values[i], valueFont, valueRect, values[i] == "--" ? Theme.Faint : Theme.Fg,
                        TextFormatFlags.Left | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
                }
            }
        }
    }
}
