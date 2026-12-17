using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace PaviseApp
{
    // A decorative, vendor-neutral board, separate from the live fan gauge.
    internal sealed class GpuBoardArt : Control
    {
        private Bitmap cache;
        private Color cachedAccent;
        private bool light;

        internal GpuBoardArt()
        {
            DoubleBuffered = true;
            ResizeRedraw = true;
            TabStop = false;
            AccessibleRole = AccessibleRole.Graphic;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && cache != null) cache.Dispose();
            base.Dispose(disposing);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (Width < 2 || Height < 2) return;
            if (cache == null || cache.Size != ClientSize || cachedAccent != Theme.Accent || light != Theme.LightMode)
            {
                if (cache != null) cache.Dispose();
                cache = new Bitmap(Width, Height);
                cachedAccent = Theme.Accent;
                light = Theme.LightMode;
                using (Graphics g = Graphics.FromImage(cache))
                using (var bg = new LinearGradientBrush(ClientRectangle, Theme.Card, Col.Lerp(Theme.Card, Theme.Accent, .22f), 30f))
                {
                    g.FillRectangle(bg, ClientRectangle);
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.ScaleTransform(Width / 260f, Height / 132f);
                    using (var p = new Pen(Col.Alpha(Theme.Accent, 22), .65f))
                        for (int i = 55; i < 385; i += 6) g.DrawLine(p, i, 0, i - 98, 132);
                    g.TranslateTransform(10, 62);
                    using (var tilt = new Matrix(.632f, -.113f, .19f, .597f, 0f, 0f)) g.MultiplyTransform(tilt);
                    Board(g);
                }
            }
            e.Graphics.DrawImageUnscaled(cache, 0, 0);
        }

        private static void Board(Graphics g)
        {
            using (var edge = new Pen(Color.FromArgb(136, 152, 166), 1.5f))
            using (var dark = new SolidBrush(Color.FromArgb(15, 22, 30)))
            using (var blade = new LinearGradientBrush(new PointF(-18,-44), new PointF(12,-12), Color.FromArgb(140,162,182), Color.FromArgb(26,36,48)))
            using (var face = new LinearGradientBrush(new Rectangle(-8,-32,390,180), Color.FromArgb(99,117,134), Color.FromArgb(17,29,39), 73f))
            using (var metal = new Pen(Color.FromArgb(64,83,94), 5f))
            using (var accent = new Pen(Theme.Accent, 3f))
            using (var ink = new SolidBrush(Col.Lerp(Theme.Accent, Color.White, .5f)))
            using (var vane = new GraphicsPath())
            {
                Point[] top = { new Point(-5,-30), new Point(339,-30), new Point(379,-2), new Point(0,5) };
                g.FillPolygon(dark, top);
                g.DrawPolygon(edge, top);
                g.DrawLine(metal, -2,-22,343,-22);
                for (int j = 7; j < 333; j += 4) g.DrawLine(edge, j,-27,j+8,-16);
                g.DrawLine(accent, 29,-7,368,-7);
                g.FillRectangle(dark,124,-29,106,21);
                using (var word = PaviseWordmark.Create(new Rectangle(132,-26,92,15))) g.FillPath(ink,word);
                g.FillRectangle(face,-12,-26,15,165);
                for (int j = 0; j < 4; j++) g.FillRectangle(dark,-10,2+j*29,7,23);
                Point[] shape = {new Point(0,4),new Point(13,-3),new Point(369,-3),new Point(384,12),new Point(384,114),
                    new Point(366,130),new Point(12,130),new Point(0,117)};
                g.FillPolygon(face,shape);
                g.DrawPolygon(edge,shape);
                g.FillRectangle(dark, 10,8,363,111);
                for (int j = 12; j < 371; j+=5) g.DrawLine(metal,j,14,j,111);
                g.DrawLine(accent, 18,125,110,125);
                g.DrawLine(accent, 270,125,353,125);
                g.FillRectangle(Brushes.DarkGoldenrod,73,132,132,7);
                vane.AddBezier(-6,-12,-4,-31,-17,-34,-22,-42);
                vane.AddLine(-22,-42,-3,-48);
                vane.AddBezier(-3,-48,10,-41,12,-25,6,-12);
                vane.CloseFigure();
                for (int i = 0; i < 3; i++)
                {
                    GraphicsState s = g.Save();
                    g.TranslateTransform(64 + 126*i,63);
                    if (i == 1) g.ScaleTransform(1.055f,1.055f);
                    g.FillEllipse(dark,-55,-55,110,110);
                    g.DrawEllipse(metal,-55,-55,110,110);
                    g.DrawEllipse(edge,-53,-53,106,106);
                    edge.Width = .6f;
                    for (int k=0; k<11; k++)
                    {
                        g.FillPath(blade,vane);
                        g.DrawPath(edge,vane);
                        g.RotateTransform(360f/11);
                    }
                    edge.Width = 1.3f;
                    g.FillEllipse(dark,-16,-16,32,32);
                    g.DrawEllipse(edge,-16,-16,32,32);
                    g.FillPolygon(ink,new[]{new Point(4,-10),new Point(-6,1),new Point(-1,1),new Point(-4,10),new Point(6,-2),new Point(1,-2)});
                    g.Restore(s);
                }
            }
        }
    }
}
