using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace PaviseApp
{
    // 性能台架的卡片外形 右上和左下切角 斜纹网格 右侧斜向装甲条 和鸣谢页代码贡献者卡片同一套
    internal static class BenchRog
    {
        internal static Color Face(bool strong, bool hover)
        {
            return Col.Lerp(Theme.Bg, Theme.Accent, strong ? (hover ? 0.10f : 0.06f) : (hover ? 0.05f : 0.02f));
        }

        internal static void Paint(Graphics g, Rectangle box, int cut, bool strong, bool hover)
        {
            if (box.Width < 4 || box.Height < 4) return;
            box = new Rectangle(box.X, box.Y, box.Width - 1, box.Height - 1);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (GraphicsPath shape = Theme.TechPath(box, cut))
            {
                using (var fill = new SolidBrush(Face(strong, hover))) g.FillPath(fill, shape);
                GraphicsState state = g.Save();
                g.SetClip(shape, CombineMode.Intersect);
                int step = Math.Max(4, Theme.S(strong ? 8 : 10));
                using (var mesh = new Pen(Col.Alpha(strong ? Theme.Accent : Theme.StrokeHi, strong ? 15 : 12)))
                    for (int x = box.Left - box.Height; x < box.Right; x += step)
                        g.DrawLine(mesh, x, box.Bottom, x + box.Height, box.Top);
                if (strong)
                {
                    int band = Theme.S(34), start = box.Right - box.Width * 30 / 100;
                    var points = new[]
                    {
                        new Point(start + box.Height, box.Top), new Point(start + box.Height + band, box.Top),
                        new Point(start + band, box.Bottom), new Point(start, box.Bottom)
                    };
                    var span = new Rectangle(start, box.Top, Math.Max(1, box.Right - start), box.Height);
                    using (var brush = new LinearGradientBrush(span, Col.Alpha(Theme.Accent, 8), Col.Alpha(Theme.Accent, hover ? 80 : 56), LinearGradientMode.Horizontal))
                        g.FillPolygon(brush, points);
                    using (var edge = new Pen(Col.Alpha(Theme.Accent, 120)))
                        g.DrawLine(edge, points[0], points[3]);
                }
                g.Restore(state);
                using (var border = new Pen(strong ? Col.Alpha(Theme.Accent, hover ? 255 : 160) : hover ? Theme.Accent : Theme.Stroke))
                    g.DrawPath(border, shape);
                if (strong)
                    using (var corner = new Pen(Theme.Accent, Math.Max(2, Theme.S(3))))
                    {
                        g.DrawLine(corner, box.Right - cut, box.Top, box.Right, box.Top + cut);
                        g.DrawLine(corner, box.Left, box.Bottom - cut, box.Left + cut, box.Bottom);
                    }
            }
        }

        // 斜切的分段进度条 已完成的段用强调色
        internal static void PaintProgress(Graphics g, Rectangle bar, double progress)
        {
            int segments = Math.Max(8, bar.Width / Math.Max(1, Theme.S(14)));
            int gap = Theme.S(3), slant = Math.Max(2, bar.Height / 2);
            float each = (bar.Width - gap * (segments - 1)) / (float)segments;
            int lit = (int)Math.Round(Math.Max(0, Math.Min(1, progress)) * segments);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            for (int i = 0; i < segments; i++)
            {
                float x = bar.Left + i * (each + gap);
                var points = new[]
                {
                    new PointF(x + slant, bar.Top), new PointF(x + each, bar.Top),
                    new PointF(x + each - slant, bar.Bottom), new PointF(x, bar.Bottom)
                };
                using (var brush = new SolidBrush(i < lit ? Theme.Accent : Col.Alpha(Theme.StrokeHi, 60))) g.FillPolygon(brush, points);
            }
        }

        internal const TextFormatFlags Line = TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis;
        internal const TextFormatFlags Wrap = TextFormatFlags.NoPrefix | TextFormatFlags.WordBreak | TextFormatFlags.NoPadding | TextFormatFlags.TextBoxControl;
    }

    internal abstract class BenchCardBase : Control
    {
        protected BenchCardBase()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.Bg;
        }

        // 切角和标签之间露出的地方要和所在面板一样 开了自定义背景时画同一张背景 不能用纯色盖住
        protected void PaintBackdrop(Graphics g)
        {
            g.Clear(BackColor);
            if (Backdrop.AppliesTo(this)) Backdrop.Paint(g, this, ClientRectangle);
        }

        protected static int TextHeight(string text, Font font, int width, TextFormatFlags flags)
        {
            if (string.IsNullOrEmpty(text) || width <= 0) return 0;
            return TextRenderer.MeasureText(text, font, new Size(width, int.MaxValue), flags).Height;
        }
    }

    // 开始测试页顶部的大卡片 左边标题和说明 右边放开始按钮 运行时底部是分段进度条
    internal sealed class BenchHeroCard : BenchCardBase
    {
        internal string Eyebrow = "PAVISE BENCH", Title = "", Status = "", Desc = "";
        internal double Progress = -1;
        internal bool Warning;
        private Control action;

        internal void Host(Control control)
        {
            action = control;
            Controls.Add(control);
            PerformLayout();
        }

        private int Pad { get { return Theme.S(22); } }
        private int ActionWidth { get { return action == null ? 0 : action.Width + Theme.S(24); } }

        internal int PreferredHeightFor(int width)
        {
            int text = Math.Max(1, width - Pad * 2 - ActionWidth);
            int h = Pad + Theme.S(16) + Theme.S(6) + Theme.S(34) + Theme.S(8);
            h += Math.Max(Theme.S(18), TextHeight(Status, Theme.UI(9f, true), text, BenchRog.Wrap)) + Theme.S(8);
            h += TextHeight(Desc, Theme.UI(8.4f, false), text, BenchRog.Wrap);
            h += Progress >= 0 ? Theme.S(30) : 0;
            return h + Pad;
        }

        protected override void OnLayout(LayoutEventArgs levent)
        {
            base.OnLayout(levent);
            if (action == null) return;
            int top = Pad + Theme.S(16) + Theme.S(6);
            action.Location = new Point(Width - Pad - action.Width, top + Math.Max(0, (Theme.S(34) - action.Height) / 2));
            action.BackColor = BenchRog.Face(true, false);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            PaintBackdrop(g);
            BenchRog.Paint(g, ClientRectangle, Theme.S(18), true, false);
            int x = Pad, y = Pad, text = Math.Max(1, Width - Pad * 2 - ActionWidth);
            TextRenderer.DrawText(g, Eyebrow, Theme.UI(7.6f, true), new Rectangle(x, y, text, Theme.S(16)), Theme.Accent, BenchRog.Line);
            y += Theme.S(16) + Theme.S(6);
            TextRenderer.DrawText(g, Title, Theme.UI(17f, true), new Rectangle(x, y, text, Theme.S(34)), Theme.Fg, BenchRog.Line | TextFormatFlags.VerticalCenter);
            y += Theme.S(34) + Theme.S(8);
            int status = Math.Max(Theme.S(18), TextHeight(Status, Theme.UI(9f, true), text, BenchRog.Wrap));
            TextRenderer.DrawText(g, Status, Theme.UI(9f, true), new Rectangle(x, y, text, status), Warning ? Theme.Warning : Theme.Accent, BenchRog.Wrap);
            y += status + Theme.S(8);
            int desc = TextHeight(Desc, Theme.UI(8.4f, false), text, BenchRog.Wrap);
            TextRenderer.DrawText(g, Desc, Theme.UI(8.4f, false), new Rectangle(x, y, text, desc), Theme.Dim, BenchRog.Wrap);
            y += desc;
            if (Progress >= 0)
                BenchRog.PaintProgress(g, new Rectangle(x, y + Theme.S(14), Math.Max(1, Width - Pad * 2), Theme.S(10)), Progress);
        }
    }

    // 一项指标 不接管和接管两个值 涨跌按是否越低越好判定颜色
    internal sealed class BenchMetric
    {
        internal string Label, Unit, Off, On;
        internal double OffValue = -1, OnValue = -1;
        internal double? Gain;
        internal bool LowerIsBetter;
        internal double NoticeablePercent = 3;
    }

    // 测试设置卡片 每行左边标题和说明 右边放选择器
    internal sealed class BenchOptionsCard : BenchCardBase
    {
        private sealed class Row { internal string Title, Summary; internal Control Host; internal int Top, Height; }
        private readonly List<Row> rows = new List<Row>();

        private int Pad { get { return Theme.S(20); } }
        private int HostWidth(Row row) { return row.Host == null ? 0 : row.Host.Width; }

        internal int Add(string title, Control host)
        {
            rows.Add(new Row { Title = title, Summary = "", Host = host });
            if (host != null) { Controls.Add(host); host.AccessibleName = host.AccessibleName ?? title; }
            return rows.Count - 1;
        }

        internal void SetSummary(int index, string summary)
        {
            if (index < 0 || index >= rows.Count || rows[index].Summary == summary) return;
            rows[index].Summary = summary ?? "";
            Invalidate();
        }

        internal string SummaryAt(int index) { return index >= 0 && index < rows.Count ? rows[index].Summary : null; }

        private int TextWidth(int width, Row row) { return Math.Max(Theme.S(80), width - Pad * 2 - Theme.S(14) - HostWidth(row) - Theme.S(20)); }

        private int RowHeight(int width, Row row)
        {
            int text = Theme.S(20) + Theme.S(4) + TextHeight(row.Summary, Theme.UI(8f, false), TextWidth(width, row), BenchRog.Wrap);
            int host = row.Host == null ? 0 : row.Host.Height;
            return Math.Max(text, host) + Theme.S(16) * 2;
        }

        internal int PreferredHeightFor(int width)
        {
            int h = Pad + Theme.S(16) + Theme.S(4);
            foreach (Row row in rows) h += RowHeight(width, row);
            return h + Pad - Theme.S(12);
        }

        protected override void OnLayout(LayoutEventArgs levent)
        {
            base.OnLayout(levent);
            int y = Pad + Theme.S(16) + Theme.S(4);
            foreach (Row row in rows)
            {
                row.Top = y; row.Height = RowHeight(Width, row);
                if (row.Host != null)
                {
                    row.Host.Location = new Point(Width - Pad - row.Host.Width, y + (row.Height - row.Host.Height) / 2);
                    row.Host.BackColor = BenchRog.Face(false, false);
                }
                y += row.Height;
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            PaintBackdrop(g);
            PerformLayout();
            BenchRog.Paint(g, ClientRectangle, Theme.S(14), false, false);
            int x = Pad, inner = Math.Max(1, Width - Pad * 2);
            TextRenderer.DrawText(g, Lang.Text("测试设置", "SETTINGS"), Theme.UI(7.6f, true), new Rectangle(x, Pad, inner, Theme.S(16)), Theme.Accent, BenchRog.Line);
            for (int i = 0; i < rows.Count; i++)
            {
                Row row = rows[i];
                int text = TextWidth(Width, row);
                int body = Theme.S(20) + Theme.S(4) + TextHeight(row.Summary, Theme.UI(8f, false), text, BenchRog.Wrap);
                int ty = row.Top + (row.Height - body) / 2;
                var tick = new[] { new Point(x + Theme.S(4), ty + Theme.S(3)), new Point(x + Theme.S(8), ty + Theme.S(3)), new Point(x + Theme.S(4), ty + Theme.S(17)), new Point(x, ty + Theme.S(17)) };
                using (var accent = new SolidBrush(Theme.Accent)) g.FillPolygon(accent, tick);
                int tx = x + Theme.S(14);
                TextRenderer.DrawText(g, row.Title, Theme.UI(9.6f, true), new Rectangle(tx, ty, text, Theme.S(20)), Theme.Fg, BenchRog.Line | TextFormatFlags.VerticalCenter);
                TextRenderer.DrawText(g, row.Summary, Theme.UI(8f, false), new Rectangle(tx, ty + Theme.S(24), text, body - Theme.S(24)), Theme.Dim, BenchRog.Wrap);
                if (i < rows.Count - 1)
                    using (var line = new Pen(Col.Alpha(Theme.StrokeHi, 70)) { DashPattern = new float[] { 4f, 3f } })
                        g.DrawLine(line, x, row.Top + row.Height - 1, Width - Pad, row.Top + row.Height - 1);
            }
        }
    }

    // 台架页子标签 可以带数量角标
    internal sealed class BenchTabStrip : BenchCardBase
    {
        internal string[] Labels = new string[0];
        internal string[] Badges = new string[0];
        internal Action<int> IndexChanged;
        private int index, hover = -1;

        internal BenchTabStrip()
        {
            TabStop = true;
            AccessibleRole = AccessibleRole.PageTabList;
        }

        internal int Index
        {
            get { return index; }
            set
            {
                if (value < 0 || value >= Labels.Length || value == index) return;
                index = value;
                AccessibleDescription = Labels[index];
                Invalidate();
            }
        }

        internal int PreferredHeight { get { return Theme.S(42); } }
        private int Slant { get { return Theme.S(14); } }
        private int TabWidth { get { return Theme.S(150); } }

        private Point[] Shape(int i)
        {
            int x = i * (TabWidth - Slant + Theme.S(6)), h = Height - 1;
            return new[] { new Point(x + Slant, 0), new Point(x + TabWidth, 0), new Point(x + TabWidth - Slant, h), new Point(x, h) };
        }

        private int HitTest(Point p)
        {
            for (int i = 0; i < Labels.Length; i++)
                using (var path = new GraphicsPath()) { path.AddPolygon(Shape(i)); if (path.IsVisible(p)) return i; }
            return -1;
        }

        private void Select(int i)
        {
            if (i < 0 || i >= Labels.Length || i == index) return;
            Index = i;
            if (IndexChanged != null) IndexChanged(i);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int hit = HitTest(e.Location);
            Cursor = hit >= 0 && hit != index ? Cursors.Hand : Cursors.Default;
            if (hit != hover) { hover = hit; Invalidate(); }
        }

        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); if (hover != -1) { hover = -1; Invalidate(); } }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button == MouseButtons.Left) { Focus(); Select(HitTest(e.Location)); }
        }

        protected override bool IsInputKey(Keys keyData) { return keyData == Keys.Left || keyData == Keys.Right || base.IsInputKey(keyData); }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Left) { Select(index - 1); e.Handled = true; }
            else if (e.KeyCode == Keys.Right) { Select(index + 1); e.Handled = true; }
        }

        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            PaintBackdrop(g);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            for (int i = 0; i < Labels.Length; i++)
            {
                Point[] shape = Shape(i);
                bool selected = i == index, over = i == hover;
                var span = new Rectangle(shape[3].X, 0, TabWidth, Height);
                if (selected)
                {
                    using (var fill = new LinearGradientBrush(span, Col.Lerp(Theme.Accent, Theme.Bg, 0.10f), Col.Lerp(Theme.Accent, Theme.Bg, 0.38f), LinearGradientMode.Horizontal))
                        g.FillPolygon(fill, shape);
                    GraphicsState state = g.Save();
                    using (var clip = new GraphicsPath()) { clip.AddPolygon(shape); g.SetClip(clip, CombineMode.Intersect); }
                    int band = Theme.S(16), start = shape[1].X - Theme.S(44);
                    var armor = new[] { new Point(start + Height, 0), new Point(start + Height + band, 0), new Point(start + band, Height), new Point(start, Height) };
                    using (var brush = new SolidBrush(Col.Alpha(Color.White, 34))) g.FillPolygon(brush, armor);
                    g.Restore(state);
                }
                else
                {
                    using (var fill = new SolidBrush(BenchRog.Face(false, over))) g.FillPolygon(fill, shape);
                    GraphicsState state = g.Save();
                    using (var clip = new GraphicsPath()) { clip.AddPolygon(shape); g.SetClip(clip, CombineMode.Intersect); }
                    using (var mesh = new Pen(Col.Alpha(Theme.StrokeHi, 14)))
                        for (int x = span.Left - Height; x < span.Right; x += Math.Max(4, Theme.S(8))) g.DrawLine(mesh, x, Height, x + Height, 0);
                    g.Restore(state);
                    using (var border = new Pen(over ? Theme.Accent : Theme.Stroke)) g.DrawPolygon(border, shape);
                }
                if (selected && Focused)
                    using (var focus = new Pen(Theme.Fg, Math.Max(1, Theme.S(1))) { DashPattern = new float[] { 2f, 2f } }) g.DrawPolygon(focus, shape);
                string badge = Badges != null && i < Badges.Length ? Badges[i] : null;
                Font font = Theme.UI(10f, true), small = Theme.UI(7.6f, true);
                const TextFormatFlags one = TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter;
                Size ls = TextRenderer.MeasureText(Labels[i], font, Size.Empty, one);
                Size bs = string.IsNullOrEmpty(badge) ? Size.Empty : TextRenderer.MeasureText(badge, small, Size.Empty, one);
                int total = ls.Width + (bs.Width > 0 ? bs.Width + Theme.S(12) : 0);
                int tx = span.Left + (TabWidth - total) / 2;
                Color text = selected ? Theme.OnAccent : over ? Theme.Fg : Theme.Dim;
                TextRenderer.DrawText(g, Labels[i], font, new Rectangle(tx, 0, ls.Width, Height), text, one);
                if (bs.Width > 0)
                {
                    var pill = new Rectangle(tx + ls.Width + Theme.S(6), (Height - Theme.S(18)) / 2, bs.Width + Theme.S(6), Theme.S(18));
                    using (GraphicsPath p = Theme.TechPath(pill, Theme.S(4)))
                    using (var fill = new SolidBrush(selected ? Col.Alpha(Theme.Bg, 120) : Col.Alpha(Theme.Accent, 44)))
                        g.FillPath(fill, p);
                    TextRenderer.DrawText(g, badge, small, pill, selected ? Theme.Fg : Theme.Accent, one | TextFormatFlags.HorizontalCenter);
                }
            }
            Point[] active = Shape(index);
            using (var fade = new LinearGradientBrush(new Rectangle(active[2].X, Height - 2, Math.Max(2, Width - active[2].X), 2), Col.Alpha(Theme.Accent, 180), Col.Alpha(Theme.Accent, 0), LinearGradientMode.Horizontal))
                g.FillRectangle(fade, active[2].X, Height - Math.Max(1, Theme.S(2)), Math.Max(1, Width - active[2].X), Math.Max(1, Theme.S(2)));
        }
    }

    // 一条测试记录 收起时显示关键指标 点开显示完整指标
    internal sealed class BenchRecordRow : BenchCardBase
    {
        internal string Eyebrow = "", Title = "", Detail = "", Note = "", Empty = "", Key = "";
        internal readonly List<BenchMetric> Metrics = new List<BenchMetric>();
        internal bool Expanded, Warning;
        internal Action<BenchRecordRow> Toggled;
        // 有删除回调时标题栏右侧显示删除按钮 Delete 键同样触发
        internal Action<BenchRecordRow> DeleteRequested;
        private bool hover, deleteHover;

        internal bool Expandable { get { return Metrics.Count > 0; } }
        private bool BodyVisible { get { return Expanded || !Expandable; } }
        private int Pad { get { return Theme.S(18); } }
        private int HeaderHeight { get { return Theme.S(78); } }
        private int TileHeight { get { return Theme.S(132); } }

        internal BenchRecordRow()
        {
            AccessibleRole = AccessibleRole.OutlineButton;
            TabStop = true;
        }

        private int Columns(int width)
        {
            int inner = width - Pad * 2;
            int count = Math.Max(1, Metrics.Count);
            int columns = inner >= Theme.S(190) * count + Theme.S(10) * (count - 1) ? count : inner >= Theme.S(470) ? 3 : 2;
            return Math.Min(count, columns);
        }

        private int BodyHeight(int width)
        {
            int inner = Math.Max(1, width - Pad * 2);
            int h = Math.Max(Theme.S(16), TextHeight(Detail, Theme.UI(8f, false), inner, BenchRog.Wrap));
            if (Metrics.Count == 0) h += Theme.S(10) + TextHeight(Empty, Theme.UI(8.6f, false), inner, BenchRog.Wrap);
            else
            {
                int columns = Columns(width), rows = (Metrics.Count + columns - 1) / columns;
                h += Theme.S(14) + rows * TileHeight + (rows - 1) * Theme.S(10);
            }
            if (!string.IsNullOrEmpty(Note) && Metrics.Count > 0) h += Theme.S(12) + TextHeight(Note, Theme.UI(7.6f, false), inner, BenchRog.Wrap);
            return h + Pad;
        }

        internal int PreferredHeightFor(int width) { return HeaderHeight + (BodyVisible ? BodyHeight(width) : 0); }

        internal bool Deletable { get { return DeleteRequested != null && !string.IsNullOrEmpty(Key); } }

        internal Rectangle DeleteBounds
        {
            get
            {
                if (!Deletable) return Rectangle.Empty;
                int size = Theme.S(30);
                return new Rectangle(Width - Pad - size, (HeaderHeight - size) / 2, size, size);
            }
        }

        private void RequestDelete()
        {
            if (Deletable) DeleteRequested(this);
        }

        private void Toggle()
        {
            if (!Expandable) return;
            Expanded = !Expanded;
            AccessibleDescription = Expanded ? Lang.Text("已展开", "Expanded") : Lang.Text("已收起", "Collapsed");
            if (Toggled != null) Toggled(this);
            Invalidate();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            bool overDelete = DeleteBounds.Contains(e.Location);
            bool over = Expandable && e.Y < HeaderHeight && !overDelete;
            Cursor = over || overDelete ? Cursors.Hand : Cursors.Default;
            if (over != hover || overDelete != deleteHover) { hover = over; deleteHover = overDelete; Invalidate(); }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (hover || deleteHover) { hover = false; deleteHover = false; Invalidate(); }
        }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            base.OnMouseClick(e);
            if (e.Button != MouseButtons.Left || e.Y >= HeaderHeight) return;
            if (DeleteBounds.Contains(e.Location)) { RequestDelete(); return; }
            Focus(); Toggle();
        }

        protected override bool IsInputKey(Keys keyData) { return keyData == Keys.Enter || keyData == Keys.Space || keyData == Keys.Delete || base.IsInputKey(keyData); }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Enter || e.KeyCode == Keys.Space) { Toggle(); e.Handled = true; }
            else if (e.KeyCode == Keys.Delete && Deletable) { RequestDelete(); e.Handled = true; }
        }

        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

        // 卡顿次数只在展开后看
        private List<BenchMetric> Headline()
        {
            var list = new List<BenchMetric>();
            foreach (BenchMetric metric in Metrics) if (metric.Unit == "FPS" || metric.Unit == "ms") list.Add(metric);
            return list;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            PaintBackdrop(g);
            BenchRog.Paint(g, ClientRectangle, Theme.S(14), Expanded, hover || Focused);
            int x = Pad, right = Width - Pad;
            Rectangle delete = DeleteBounds;
            if (!delete.IsEmpty) { PaintDelete(g, delete); right = delete.Left - Theme.S(8); }
            if (Expandable)
            {
                int cx = x + Theme.S(6), cy = HeaderHeight / 2, a = Theme.S(5);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                using (var pen = new Pen(Expanded || hover ? Theme.Accent : Theme.Dim, Math.Max(1.5f, Theme.S(2))))
                    if (Expanded) g.DrawLines(pen, new[] { new Point(cx - a, cy - a / 2), new Point(cx, cy + a / 2), new Point(cx + a, cy - a / 2) });
                    else g.DrawLines(pen, new[] { new Point(cx - a / 2, cy - a), new Point(cx + a / 2, cy), new Point(cx - a / 2, cy + a) });
                x += Theme.S(24);
            }
            // 右侧关键指标 宽度不够时从后往前少显示几项
            List<BenchMetric> headline = Headline();
            int statWidth = Theme.S(104), minLeft = Theme.S(220);
            int fit = Math.Max(0, Math.Min(headline.Count, (right - x - minLeft) / statWidth));
            int statsLeft = right - fit * statWidth;
            for (int i = 0; i < fit; i++) PaintStat(g, new Rectangle(statsLeft + i * statWidth, 0, statWidth, HeaderHeight), headline[i], i > 0);
            int textRight = (fit > 0 ? statsLeft - Theme.S(12) : right);
            int text = Math.Max(1, textRight - x);
            TextRenderer.DrawText(g, Eyebrow, Theme.UI(7.6f, true), new Rectangle(x, Theme.S(16), text, Theme.S(16)), Theme.Accent, BenchRog.Line);
            TextRenderer.DrawText(g, Title, Theme.UI(11f, true), new Rectangle(x, Theme.S(34), text, Theme.S(26)), Warning ? Theme.Warning : Theme.Fg, BenchRog.Line | TextFormatFlags.VerticalCenter);
            if (!BodyVisible) return;
            int inner = Math.Max(1, Width - Pad * 2), y = HeaderHeight;
            using (var line = new Pen(Col.Alpha(Theme.Accent, 70))) g.DrawLine(line, Pad, y - 1, Width - Pad, y - 1);
            y += Theme.S(4);
            int detail = Math.Max(Theme.S(16), TextHeight(Detail, Theme.UI(8f, false), inner, BenchRog.Wrap));
            TextRenderer.DrawText(g, Detail, Theme.UI(8f, false), new Rectangle(Pad, y, inner, detail), Theme.Dim, BenchRog.Wrap);
            y += detail;
            if (Metrics.Count == 0)
            {
                y += Theme.S(10);
                TextRenderer.DrawText(g, Empty, Theme.UI(8.6f, false), new Rectangle(Pad, y, inner, TextHeight(Empty, Theme.UI(8.6f, false), inner, BenchRog.Wrap)), Theme.Dim, BenchRog.Wrap);
                return;
            }
            y += Theme.S(14);
            int columns = Columns(Width), gap = Theme.S(10);
            int tileWidth = (inner - gap * (columns - 1)) / columns;
            for (int i = 0; i < Metrics.Count; i++)
                PaintMetric(g, new Rectangle(Pad + (i % columns) * (tileWidth + gap), y + (i / columns) * (TileHeight + gap), tileWidth, TileHeight), Metrics[i]);
            int rowsCount = (Metrics.Count + columns - 1) / columns;
            y += rowsCount * TileHeight + (rowsCount - 1) * gap;
            if (!string.IsNullOrEmpty(Note))
            {
                y += Theme.S(12);
                TextRenderer.DrawText(g, Note, Theme.UI(7.6f, false), new Rectangle(Pad, y, inner, TextHeight(Note, Theme.UI(7.6f, false), inner, BenchRog.Wrap)), Theme.Faint, BenchRog.Wrap);
            }
        }

        // 切角小按钮里画垃圾桶 悬停时变成危险色
        private void PaintDelete(Graphics g, Rectangle box)
        {
            Color tone = deleteHover ? Theme.Danger : Theme.Dim;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var frame = new Rectangle(box.X, box.Y, box.Width - 1, box.Height - 1);
            using (GraphicsPath shape = Theme.TechPath(frame, Theme.S(6)))
            {
                if (deleteHover) using (var fill = new SolidBrush(Col.Alpha(Theme.Danger, 40))) g.FillPath(fill, shape);
                using (var border = new Pen(deleteHover ? Col.Alpha(Theme.Danger, 200) : Col.Alpha(Theme.StrokeHi, 90))) g.DrawPath(border, shape);
            }
            int cx = box.X + box.Width / 2, top = box.Y + Theme.S(8), w = Theme.S(10), h = Theme.S(11);
            using (var pen = new Pen(tone, Math.Max(1.4f, Theme.S(3) / 2f)))
            {
                g.DrawLine(pen, cx - w / 2 - Theme.S(2), top + Theme.S(2), cx + w / 2 + Theme.S(2), top + Theme.S(2));
                g.DrawLine(pen, cx - Theme.S(2), top, cx + Theme.S(2), top);
                g.DrawLines(pen, new[] { new Point(cx - w / 2, top + Theme.S(4)), new Point(cx - w / 2 + Theme.S(1), top + Theme.S(4) + h), new Point(cx + w / 2 - Theme.S(1), top + Theme.S(4) + h), new Point(cx + w / 2, top + Theme.S(4)) });
                g.DrawLine(pen, cx, top + Theme.S(7), cx, top + Theme.S(1) + h);
            }
        }

        // 收起时的一项指标 显示接管后的数值和涨跌
        private static void PaintStat(Graphics g, Rectangle cell, BenchMetric metric, bool divider)
        {
            if (divider)
                using (var pen = new Pen(Col.Alpha(Theme.StrokeHi, 60)))
                    g.DrawLine(pen, cell.Left, cell.Top + Theme.S(18), cell.Left - Theme.S(4), cell.Bottom - Theme.S(18));
            Color tone; string badge;
            Verdict(metric, out tone, out badge);
            int x = cell.Left + Theme.S(12), w = Math.Max(1, cell.Width - Theme.S(14));
            TextRenderer.DrawText(g, metric.Label, Theme.UI(7.4f, true), new Rectangle(x, Theme.S(14), w, Theme.S(16)), Theme.Dim, BenchRog.Line);
            string value = (metric.On ?? metric.Off ?? "-") + (string.IsNullOrEmpty(metric.Unit) ? "" : " " + metric.Unit);
            TextRenderer.DrawText(g, value, Theme.UI(12f, true), new Rectangle(x, Theme.S(30), w, Theme.S(24)), Theme.Fg, BenchRog.Line | TextFormatFlags.VerticalCenter);
            if (badge != null && metric.Off != null && metric.On != null)
                TextRenderer.DrawText(g, badge, Theme.UI(7.8f, true), new Rectangle(x, Theme.S(54), w, Theme.S(16)), tone, BenchRog.Line);
        }

        // Gain 已统一成正数表示变好 越低越好的指标标签按实际方向显示 例如延迟下降显示负数
        // 差异不明显用中性色 主题强调色可能是红色 容易被看成变差
        internal static Color Neutral { get { return Col.Lerp(Theme.Dim, Theme.Fg, 0.45f); } }

        // Gain 已统一成正数表示变好 没有 Gain 但两边都有值时按数值自己算 越低越好的指标标签按实际方向显示
        internal static void Verdict(BenchMetric metric, out Color tone, out string badge)
        {
            tone = Neutral; badge = null;
            double gain;
            if (metric.Gain.HasValue) gain = metric.Gain.Value;
            else if (metric.Off != null && metric.On != null && metric.OffValue >= 0 && metric.OnValue >= 0)
            {
                if (metric.OffValue <= 0) { if (metric.OnValue <= 0) badge = Lang.Text("无变化", "No change"); return; }
                gain = (metric.LowerIsBetter ? metric.OffValue - metric.OnValue : metric.OnValue - metric.OffValue) / metric.OffValue * 100.0;
            }
            else return;
            if (Math.Abs(gain) < metric.NoticeablePercent) { badge = Lang.Text("差异不明显", "No clear change"); return; }
            tone = gain > 0 ? Theme.Green : Theme.Danger;
            double shown = metric.LowerIsBetter ? -gain : gain;
            badge = (shown > 0 ? "+" : "") + shown.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + "%";
        }

        // 一项指标一块 对比时上下两行 不接管灰条 接管强调色条 条长按两个值的比例 只测一次时只显示大号数值
        private static void PaintMetric(Graphics g, Rectangle tile, BenchMetric metric)
        {
            int cut = Theme.S(10);
            var box = new Rectangle(tile.X, tile.Y, tile.Width - 1, tile.Height - 1);
            using (GraphicsPath shape = Theme.TechPath(box, cut))
            {
                using (var fill = new SolidBrush(Col.Lerp(Theme.Bg, Theme.Inset, 0.7f))) g.FillPath(fill, shape);
                using (var border = new Pen(Theme.Stroke)) g.DrawPath(border, shape);
            }
            Color tone; string badge;
            Verdict(metric, out tone, out badge);
            using (var strip = new SolidBrush(tone))
                g.FillRectangle(strip, box.Left + 1, box.Top + cut, Math.Max(2, Theme.S(3)), Math.Max(1, box.Height - cut * 2));
            int px = box.Left + Theme.S(14), right = box.Right - Theme.S(12), width = Math.Max(1, right - px);
            string label = metric.Label + (string.IsNullOrEmpty(metric.Unit) ? "" : " (" + metric.Unit + ")");
            int labelRight = right;
            if (badge != null)
            {
                Font small = Theme.UI(7.6f, true);
                Size size = TextRenderer.MeasureText(badge, small, Size.Empty, TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
                var pill = new Rectangle(right - size.Width - Theme.S(8), box.Top + Theme.S(9), size.Width + Theme.S(8), Theme.S(20));
                using (GraphicsPath shape = Theme.TechPath(pill, Theme.S(5)))
                using (var fill = new SolidBrush(Col.Alpha(tone, 44)))
                    g.FillPath(fill, shape);
                TextRenderer.DrawText(g, badge, small, pill, tone, TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                labelRight = pill.Left - Theme.S(6);
            }
            TextRenderer.DrawText(g, label, Theme.UI(8f, true), new Rectangle(px, box.Top + Theme.S(10), Math.Max(1, labelRight - px), Theme.S(18)), Theme.Dim, BenchRog.Line);
            if (metric.Off == null || metric.On == null)
            {
                string value = metric.On ?? metric.Off ?? "-";
                TextRenderer.DrawText(g, value, Theme.UI(20f, true), new Rectangle(px, box.Top + Theme.S(44), width, Theme.S(44)), Theme.Fg, TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter);
                TextRenderer.DrawText(g, Lang.Text("单次测试", "Single run"), Theme.UI(7.6f, false), new Rectangle(px, box.Bottom - Theme.S(26), width, Theme.S(18)), Theme.Faint, BenchRog.Line);
                return;
            }
            double max = Math.Max(Math.Max(metric.OffValue, metric.OnValue), 0.0001);
            PaintCompareRow(g, px, box.Top + Theme.S(40), width, Lang.Text("不接管", "Off"), metric.Off, metric.OffValue / max, Col.Alpha(Theme.Dim, 150), Theme.Dim, false);
            PaintCompareRow(g, px, box.Top + Theme.S(84), width, Lang.Text("Pavise 接管", "Pavise on"), metric.On, metric.OnValue / max, tone, Theme.Fg, true);
        }

        private static void PaintCompareRow(Graphics g, int x, int y, int width, string name, string value, double ratio, Color bar, Color text, bool strong)
        {
            Font valueFont = Theme.UI(strong ? 13f : 11f, true);
            const TextFormatFlags whole = TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter;
            Size valueSize = TextRenderer.MeasureText(value, valueFont, Size.Empty, whole);
            TextRenderer.DrawText(g, value, valueFont, new Rectangle(x, y - Theme.S(4), width, Theme.S(24)), text, whole | TextFormatFlags.Right);
            TextRenderer.DrawText(g, name, Theme.UI(7.4f, strong), new Rectangle(x, y, Math.Max(1, width - valueSize.Width - Theme.S(4)), Theme.S(18)), strong ? Theme.Fg : Theme.Dim, BenchRog.Line | TextFormatFlags.VerticalCenter);
            var track = new Rectangle(x, y + Theme.S(22), width, Theme.S(7));
            using (var back = new SolidBrush(Col.Alpha(Theme.StrokeHi, 40))) g.FillRectangle(back, track);
            int filled = (int)Math.Round(track.Width * Math.Max(0, Math.Min(1, ratio)));
            if (filled > 0)
                using (var front = new SolidBrush(bar)) g.FillRectangle(front, track.X, track.Y, filled, track.Height);
        }
    }
}
