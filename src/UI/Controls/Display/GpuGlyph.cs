using System;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace PaviseApp
{
    internal static class GpuGlyph
    {
        internal static void Draw(Graphics g, int kind, Rectangle rect, Color ink)
        {
            GraphicsState state = g.Save();
            try
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TranslateTransform(rect.Left, rect.Top);
                g.ScaleTransform(rect.Width / 24f, rect.Height / 24f);
                using (var p = new Pen(ink, 1.7f) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round })
                {
                    switch (kind)
                    {
                        case 0:
                            g.DrawArc(p, 2, 4, 20, 20, 150, 240);
                            g.DrawLine(p, 3, 19, 21, 19); g.DrawLine(p, 12, 15, 17, 9);
                            break;
                        case 1: Line(g, p, 2,12,7,12,10,4,14,20,17,12,22,12); break;
                        case 2:
                            g.DrawArc(p, 7, 12, 10, 10, -52, 284); g.DrawArc(p, 9, 2, 6, 6, 180, 180);
                            g.DrawLine(p, 9,5,9,13); g.DrawLine(p, 15,5,15,13); g.DrawLine(p, 12,10,12,18); g.DrawLine(p, 19,6,21,6);
                            break;
                        case 3: Line(g, p, 14,2,4,13,11,13,10,22,20,10,13,10,14,2); break;
                        case 4:
                            g.DrawRectangle(p, 5,5,14,14); g.DrawRectangle(p, 9,9,6,6);
                            for (int i = 8; i <= 16; i+=4)
                            {
                                g.DrawLine(p, i,2,i,5); g.DrawLine(p, i,19,i,22); g.DrawLine(p, 2,i,5,i); g.DrawLine(p, 19,i,22,i);
                            }
                            break;
                        case 5:
                            g.DrawRectangle(p,2,5,20,12);
                            for (int i = 5; i < 20; i+=5) { g.DrawLine(p,i,8,i,13); g.DrawLine(p,i,17,i,20); }
                            break;
                        case 6:
                            g.DrawArc(p, 8,2,8,13,180,180);g.DrawRectangle(p,5,10,14,11);g.DrawLine(p,12,14,12,17);
                            break;
                        case 7:
                            for (int i = 0; i < 3; i++)
                            {
                                int x = new[] { 6, 15, 10 }[i], y = 6 + i * 6;
                                g.DrawLine(p,2,y,x-2,y);g.DrawLine(p,x+2,y,22,y);g.DrawEllipse(p,x-2,y-2,4,4);
                            }
                            break;
                        case 8:
                            g.TranslateTransform(12,12);
                            g.DrawEllipse(p,-2,-2,4,4);
                            for (int i = 0; i < 4; i++)
                            {
                                g.DrawBezier(p,-1,-2,-5,-10,0,-12,3,-10);g.DrawBezier(p,3,-10,6,-8,0,-7,1,-2);
                                g.RotateTransform(90);
                            }
                            break;
                        case 9:
                            Line(g,p,3,3,3,20,22,20);g.DrawBezier(p,5,16,12,16,11,6,20,6);
                            g.DrawRectangle(p,7,13,3,3);g.DrawRectangle(p,16,4,4,4); break;
                        case 10: Line(g,p,9,5,3,10,9,16);g.DrawBezier(p,3,10,12,10,21,8,21,19);break;
                        case 11: Line(g,p,2,8,12,3,22,8,12,13,2,8);Line(g,p,2,12,12,17,22,12);Line(g,p,2,16,12,21,22,16);break;
                    }
                }
            }
            finally { g.Restore(state); }
        }

        private static void Line(Graphics g, Pen pen, params int[] coords)
        {
            var points = new Point[coords.Length / 2];
            for (int i = 0; i < points.Length; i++) points[i] = new Point(coords[i * 2], coords[i * 2 + 1]);
            g.DrawLines(pen, points);
        }
    }
}
