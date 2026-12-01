using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;

namespace PaviseApp
{
    // GitHub 标志 取自 octicons mark-github 16 像素路径 按 SVG 路径语法解析成矢量 任意缩放都清晰
    internal static class GithubMark
    {
        private const string Data = "M8 0c4.42 0 8 3.58 8 8a8.013 8.013 0 0 1-5.45 7.59c-.4.08-.55-.17-.55-.38 0-.27.01-1.13.01-2.2 0-.75-.25-1.23-.54-1.48 1.78-.2 3.65-.88 3.65-3.95 0-.88-.31-1.59-.82-2.15.08-.2.36-1.02-.08-2.12 0 0-.67-.22-2.2.82-.64-.18-1.32-.27-2-.27-.68 0-1.36.09-2 .27-1.53-1.03-2.2-.82-2.2-.82-.44 1.1-.16 1.92-.08 2.12-.51.56-.82 1.28-.82 2.15 0 3.06 1.86 3.75 3.64 3.95-.23.2-.44.55-.51 1.07-.46.21-1.61.55-2.33-.66-.15-.24-.6-.83-1.23-.82-.67.01-.27.38.01.53.34.19.73.9.82 1.13.16.45.68 1.31 2.69.94 0 .67.01 1.3.01 1.49 0 .21-.15.45-.55.38A7.995 7.995 0 0 1 0 8c0-4.42 3.58-8 8-8Z";

        private static PointF[][] cached;

        // 画在 bounds 里 保持正方形居中
        internal static void Fill(Graphics g, RectangleF bounds, Color color)
        {
            float size = Math.Min(bounds.Width, bounds.Height), scale = size / 16f;
            float x = bounds.X + (bounds.Width - size) / 2f, y = bounds.Y + (bounds.Height - size) / 2f;
            using (var path = new GraphicsPath(FillMode.Alternate))
            using (var brush = new SolidBrush(color))
            {
                foreach (PointF[] bezier in Figures())
                {
                    var points = new PointF[bezier.Length];
                    for (int i = 0; i < bezier.Length; i++) points[i] = new PointF(x + bezier[i].X * scale, y + bezier[i].Y * scale);
                    path.StartFigure();
                    path.AddBeziers(points);
                    path.CloseFigure();
                }
                g.FillPath(brush, path);
            }
        }

        // 每个子路径转成一串三次贝塞尔点 起点加每段三个点
        internal static PointF[][] Figures()
        {
            if (cached != null) return cached;
            var figures = new List<PointF[]>();
            var current = new List<PointF>();
            float cx = 0, cy = 0, sx = 0, sy = 0;
            int index = 0;
            char command = ' ';
            while (true)
            {
                SkipSeparators(ref index);
                if (index >= Data.Length) break;
                if (char.IsLetter(Data[index])) command = Data[index++];
                bool relative = char.IsLower(command);
                switch (char.ToUpperInvariant(command))
                {
                    case 'M':
                    {
                        float x = Number(ref index), y = Number(ref index);
                        if (relative) { x += cx; y += cy; }
                        if (current.Count > 1) figures.Add(current.ToArray());
                        current = new List<PointF> { new PointF(x, y) };
                        cx = sx = x; cy = sy = y;
                        command = relative ? 'l' : 'L';
                        break;
                    }
                    case 'L':
                    {
                        float x = Number(ref index), y = Number(ref index);
                        if (relative) { x += cx; y += cy; }
                        Line(current, cx, cy, x, y); cx = x; cy = y;
                        break;
                    }
                    case 'C':
                    {
                        float x1 = Number(ref index), y1 = Number(ref index), x2 = Number(ref index), y2 = Number(ref index), x = Number(ref index), y = Number(ref index);
                        if (relative) { x1 += cx; y1 += cy; x2 += cx; y2 += cy; x += cx; y += cy; }
                        current.Add(new PointF(x1, y1)); current.Add(new PointF(x2, y2)); current.Add(new PointF(x, y));
                        cx = x; cy = y;
                        break;
                    }
                    case 'A':
                    {
                        float rx = Number(ref index), ry = Number(ref index), rotation = Number(ref index);
                        bool large = Flag(ref index), sweep = Flag(ref index);
                        float x = Number(ref index), y = Number(ref index);
                        if (relative) { x += cx; y += cy; }
                        Arc(current, cx, cy, rx, ry, rotation, large, sweep, x, y); cx = x; cy = y;
                        break;
                    }
                    case 'Z':
                        if (cx != sx || cy != sy) Line(current, cx, cy, sx, sy);
                        cx = sx; cy = sy;
                        figures.Add(current.ToArray());
                        current = new List<PointF> { new PointF(sx, sy) };
                        break;
                    default:
                        throw new FormatException("Unsupported path command " + command);
                }
            }
            if (current.Count > 1) figures.Add(current.ToArray());
            return cached = figures.ToArray();
        }

        private static void Line(List<PointF> points, float x0, float y0, float x1, float y1)
        {
            points.Add(new PointF(x0 + (x1 - x0) / 3f, y0 + (y1 - y0) / 3f));
            points.Add(new PointF(x0 + (x1 - x0) * 2f / 3f, y0 + (y1 - y0) * 2f / 3f));
            points.Add(new PointF(x1, y1));
        }

        // SVG 椭圆弧换成中心参数 再按不超过 90 度一段转三次贝塞尔
        private static void Arc(List<PointF> points, float x0, float y0, float rx, float ry, float rotation, bool large, bool sweep, float x1, float y1)
        {
            if (rx == 0 || ry == 0) { Line(points, x0, y0, x1, y1); return; }
            double phi = rotation * Math.PI / 180, cos = Math.Cos(phi), sin = Math.Sin(phi);
            double dx = (x0 - x1) / 2.0, dy = (y0 - y1) / 2.0;
            double px = cos * dx + sin * dy, py = -sin * dx + cos * dy;
            double arx = Math.Abs(rx), ary = Math.Abs(ry);
            double lambda = px * px / (arx * arx) + py * py / (ary * ary);
            if (lambda > 1) { arx *= Math.Sqrt(lambda); ary *= Math.Sqrt(lambda); }
            double numerator = arx * arx * ary * ary - arx * arx * py * py - ary * ary * px * px;
            double denominator = arx * arx * py * py + ary * ary * px * px;
            double factor = Math.Sqrt(Math.Max(0, numerator / denominator)) * (large == sweep ? -1 : 1);
            double cpx = factor * arx * py / ary, cpy = -factor * ary * px / arx;
            double centerX = cos * cpx - sin * cpy + (x0 + x1) / 2.0, centerY = sin * cpx + cos * cpy + (y0 + y1) / 2.0;
            double start = Math.Atan2((py - cpy) / ary, (px - cpx) / arx);
            double end = Math.Atan2((-py - cpy) / ary, (-px - cpx) / arx);
            double delta = end - start;
            if (sweep && delta < 0) delta += 2 * Math.PI;
            if (!sweep && delta > 0) delta -= 2 * Math.PI;
            int segments = Math.Max(1, (int)Math.Ceiling(Math.Abs(delta) / (Math.PI / 2) - 1e-9));
            double step = delta / segments, k = 4.0 / 3.0 * Math.Tan(step / 4);
            for (int i = 0; i < segments; i++)
            {
                double a1 = start + step * i, a2 = a1 + step;
                PointF p1 = Ellipse(centerX, centerY, arx, ary, cos, sin, Math.Cos(a1) - k * Math.Sin(a1), Math.Sin(a1) + k * Math.Cos(a1));
                PointF p2 = Ellipse(centerX, centerY, arx, ary, cos, sin, Math.Cos(a2) + k * Math.Sin(a2), Math.Sin(a2) - k * Math.Cos(a2));
                PointF p3 = Ellipse(centerX, centerY, arx, ary, cos, sin, Math.Cos(a2), Math.Sin(a2));
                points.Add(p1); points.Add(p2); points.Add(p3);
            }
        }

        private static PointF Ellipse(double cx, double cy, double rx, double ry, double cos, double sin, double ux, double uy)
        {
            double x = rx * ux, y = ry * uy;
            return new PointF((float)(cx + cos * x - sin * y), (float)(cy + sin * x + cos * y));
        }

        private static void SkipSeparators(ref int index)
        {
            while (index < Data.Length && (Data[index] == ' ' || Data[index] == ',')) index++;
        }

        // 弧线的两个标志位只占一个字符 可能和后面的数字连写
        private static bool Flag(ref int index)
        {
            SkipSeparators(ref index);
            char c = Data[index++];
            if (c != '0' && c != '1') throw new FormatException("Invalid arc flag");
            return c == '1';
        }

        private static float Number(ref int index)
        {
            SkipSeparators(ref index);
            int start = index;
            if (index < Data.Length && (Data[index] == '-' || Data[index] == '+')) index++;
            bool dot = false;
            while (index < Data.Length && (char.IsDigit(Data[index]) || Data[index] == '.' && !dot))
            {
                if (Data[index] == '.') dot = true;
                index++;
            }
            if (start == index) throw new FormatException("Number expected at " + start);
            return float.Parse(Data.Substring(start, index - start), NumberStyles.Float, CultureInfo.InvariantCulture);
        }
    }
}
