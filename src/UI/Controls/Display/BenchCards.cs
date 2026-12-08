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
            g.Clear(BackColor);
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

    // 测试记录页顶部的结果卡片 标题 一行概况 指标网格 底部注释
    internal sealed class BenchResultCard : BenchCardBase
    {
        internal string Eyebrow = "", Title = "", Detail = "", Note = "", Empty = "";
        internal readonly List<BenchMetric> Metrics = new List<BenchMetric>();

        private int Pad { get { return Theme.S(22); } }

        private int Columns(int width)
        {
            int inner = width - Pad * 2;
            int count = Math.Max(1, Metrics.Count);
            int columns = inner >= Theme.S(190) * count + Theme.S(10) * (count - 1) ? count : inner >= Theme.S(470) ? 3 : 2;
            return Math.Min(count, columns);
        }

        private int TileHeight { get { return Theme.S(132); } }

        internal int PreferredHeightFor(int width)
        {
            int inner = Math.Max(1, width - Pad * 2);
            int h = Pad + Theme.S(16) + Theme.S(4) + Theme.S(28) + Theme.S(4) + Math.Max(Theme.S(16), TextHeight(Detail, Theme.UI(8f, false), inner, BenchRog.Wrap));
            if (Metrics.Count == 0) h += Theme.S(12) + TextHeight(Empty, Theme.UI(8.6f, false), inner, BenchRog.Wrap);
            else
            {
                int rows = (Metrics.Count + Columns(width) - 1) / Columns(width);
                h += Theme.S(16) + rows * TileHeight + (rows - 1) * Theme.S(10);
            }
            if (!string.IsNullOrEmpty(Note) && Metrics.Count > 0) h += Theme.S(14) + TextHeight(Note, Theme.UI(7.6f, false), inner, BenchRog.Wrap);
            return h + Pad;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(BackColor);
            BenchRog.Paint(g, ClientRectangle, Theme.S(18), Metrics.Count > 0, false);
            int x = Pad, y = Pad, inner = Math.Max(1, Width - Pad * 2);
            TextRenderer.DrawText(g, Eyebrow, Theme.UI(7.6f, true), new Rectangle(x, y, inner, Theme.S(16)), Theme.Accent, BenchRog.Line);
            y += Theme.S(16) + Theme.S(4);
            TextRenderer.DrawText(g, Title, Theme.UI(13f, true), new Rectangle(x, y, inner, Theme.S(28)), Theme.Fg, BenchRog.Line | TextFormatFlags.VerticalCenter);
            y += Theme.S(28) + Theme.S(4);
            int detail = Math.Max(Theme.S(16), TextHeight(Detail, Theme.UI(8f, false), inner, BenchRog.Wrap));
            TextRenderer.DrawText(g, Detail, Theme.UI(8f, false), new Rectangle(x, y, inner, detail), Theme.Dim, BenchRog.Wrap);
            y += detail;
            if (Metrics.Count == 0)
            {
                y += Theme.S(12);
                TextRenderer.DrawText(g, Empty, Theme.UI(8.6f, false), new Rectangle(x, y, inner, TextHeight(Empty, Theme.UI(8.6f, false), inner, BenchRog.Wrap)), Theme.Dim, BenchRog.Wrap);
                return;
            }
            y += Theme.S(16);
            int columns = Columns(Width), gap = Theme.S(10);
            int tileWidth = (inner - gap * (columns - 1)) / columns;
            for (int i = 0; i < Metrics.Count; i++)
            {
                var tile = new Rectangle(x + (i % columns) * (tileWidth + gap), y + (i / columns) * (TileHeight + gap), tileWidth, TileHeight);
                PaintMetric(g, tile, Metrics[i]);
            }
            int rows = (Metrics.Count + columns - 1) / columns;
            y += rows * TileHeight + (rows - 1) * gap;
            if (!string.IsNullOrEmpty(Note))
            {
                y += Theme.S(14);
                TextRenderer.DrawText(g, Note, Theme.UI(7.6f, false), new Rectangle(x, y, inner, TextHeight(Note, Theme.UI(7.6f, false), inner, BenchRog.Wrap)), Theme.Faint, BenchRog.Wrap);
            }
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
