using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace PaviseApp
{
    // Icons have no role in device matching, attribution or write eligibility.
    internal static class IrqArt
    {
        internal static Color Amber { get { return Theme.LightMode ? Color.FromArgb(169, 83, 0) : Color.FromArgb(255, 186, 83); } }
        internal static Color Blue { get { return Theme.LightMode ? Color.FromArgb(14, 104, 177) : Color.FromArgb(100, 187, 255); } }

        internal static string Symbol(IrqEndpoint endpoint)
        {
            if (endpoint == null) return "chip";
            if (endpoint.Device.Kind == IrqDeviceKind.Video) return "video";
            string kind = (endpoint.Device.ClassGuid ?? "").TrimStart('{').ToLowerInvariant();
            string service = (endpoint.Device.Service ?? "").ToLowerInvariant();
            if (kind.StartsWith("4d36e968")) return "gpu";
            if (kind.StartsWith("4d36e972")) return "nic";
            if (kind.StartsWith("36fc9e60") || service.Contains("usb")) return "usb";
            if (kind.StartsWith("4d36e96c") || service.Contains("audio") || service.Contains("hdaud")) return "audio";
            if (kind.StartsWith("4d36e96a") || kind.StartsWith("4d36e97b") || service.Contains("stor")) return "disk";
            if (kind.StartsWith("4d36e978") || service == "serial") return "port";
            return "chip";
        }

        private static void Path(Graphics g, Pen p, params int[] xy)
        {
            var points = new Point[xy.Length / 2];
            for (int i = 0; i < points.Length; ++i) points[i] = new Point(xy[i*2], xy[i*2+1]);
            g.DrawLines(p, points);
        }

        internal static void Draw(Graphics g, string symbol, Rectangle r, Color ink)
        {
            if (r.Width < 1 || r.Height < 1) return;
            var state = g.Save();
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TranslateTransform(r.X, r.Y);
            g.ScaleTransform(r.Width/24f, r.Height/24f);
            using (var p = new Pen(ink, 1.65f) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round })
            using (var b = new SolidBrush(ink))
            {
                switch (symbol)
                {
                    case "tuning":
                        Path(g,p,2,6,6,6); Path(g,p,12,6,22,6);
                        Path(g,p,2,17,12,17); Path(g,p,18,17,22,17);
                        g.DrawEllipse(p,6,3,6,6); g.DrawEllipse(p,12,14,6,6); break;
                    case "protected":
                        Path(g,p,12,1,21,5,21,12,19,17,12,23,5,17,3,12,3,5,12,1);
                        Path(g,p,7,11,11,15,17,8); break;
                    case "usb":
                        g.DrawLine(p,12,4,12,19);
                        g.FillPolygon(b, new[] {new Point(8,6),new Point(12,0),new Point(16,6)});
                        Path(g,p,12,17,5,13,5,10); Path(g,p,12,13,19,10,19,7);
                        g.FillEllipse(b,2,6,6,6); g.FillRectangle(b,16,4,6,5); g.FillEllipse(b,9,18,6,6); break;
                    case "gpu":
                        g.DrawRectangle(p,2,5,20,13); g.DrawEllipse(p,5,8,7,7);
                        g.DrawLine(p,15,10,19,10); g.DrawLine(p,15,13,19,13); Path(g,p,6,18,6,21,14,21,14,18); break;
                    case "nic":
                        Path(g,p,2,4,22,4,22,18,16,18,16,21,8,21,8,18,2,18,2,4);
                        for (int x=6;x<=18;x+=4) g.DrawLine(p,x,5,x,10);
                        break;
                    case "audio":
                        Path(g,p,2,9,6,9,12,4,12,20,6,15,2,15,2,9);
                        g.DrawArc(p,8,6,10,12,-53,106); g.DrawArc(p,7,2,15,20,-55,110); break;
                    case "video":
                        g.DrawRectangle(p,2,5,13,14);
                        Path(g,p,15,10,22,6,22,18,15,14); g.FillEllipse(b,5,8,3,3); break;
                    case "disk":
                        Path(g,p,2,14,5,4,19,4,22,14,22,20,2,20,2,14,22,14); g.DrawLine(p,6,17,9,17); break;
                    case "port":
                        Path(g,p,1,5,23,5,20,19,4,19,1,5);
                        for(int x=6;x<=18;x+=4) { g.FillEllipse(b,x-1,9,2,2); if(x<18) g.FillEllipse(b,x+1,13,2,2); }
                        break;
                    case "search": g.DrawEllipse(p,3,3,13,13); g.DrawLine(p,14,14,21,21); break;
                    case "lock": g.DrawRectangle(p,5,10,14,11); g.DrawArc(p,8,2,8,12,180,180); g.DrawLine(p,12,14,12,17); break;
                    case "target":
                        g.DrawEllipse(p,3,3,18,18); g.DrawEllipse(p,10,10,4,4);
                        for(int i=0;i<4;i++) {g.DrawLine(p,12,0,12,5);g.TranslateTransform(24,0);g.RotateTransform(90);}
                        break;
                    case "pulse": Path(g,p,1,12,6,12,9,4,14,20,17,12,23,12); break;
                    case "bars":
                        for (int i=0;i<5;i++) g.DrawLine(p,2+i*5,i==1 ? 3 : i==2 ? 10 : 14,2+i*5,20);
                        break;
                    case "gauge": g.DrawArc(p,2,4,20,20,150,240); g.DrawLine(p,3,19,21,19); g.DrawLine(p,12,14,17,8); g.FillEllipse(b,10,12,4,4); break;
                    case "report": g.DrawRectangle(p,4,2,16,20); g.DrawLine(p,8,7,16,7); g.DrawLine(p,8,12,16,12); g.DrawLine(p,8,17,12,17); break;
                    case "refresh":
                        g.DrawArc(p,3,3,18,18,205,130); g.DrawArc(p,3,3,18,18,25,130);
                        Path(g,p,3,4,3,10,9,10); Path(g,p,21,20,21,14,15,14); break;
                    case "undo": g.DrawArc(p,3,3,18,18,215,288); Path(g,p,3,3,3,10,10,10); Path(g,p,12,8,12,13,15,15); break;
                    case "arrow": Path(g,p,3,12,21,12,14,5); g.DrawLine(p,21,12,14,19); break;
                    case "next": Path(g,p,9,5,16,12,9,19); break;
                    case "check": Path(g,p,3,11,10,18,21,6); break;
                    default:
                        g.DrawRectangle(p,4,4,16,16); Path(g,p,6,12,9,12,11,8,14,16,16,12,18,12);
                        for (int n=7;n<=17;n+=5)
                        {
                            g.DrawLine(p,n,1,n,4); g.DrawLine(p,n,20,n,23);
                            g.DrawLine(p,1,n,4,n); g.DrawLine(p,20,n,23,n);
                        }
                        break;
                }
            }
            g.Restore(state);
        }

        internal static void Board(Graphics g, Size area, string symbol)
        {
            var state = g.Save();
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.ScaleTransform(area.Width/176f, area.Height/98f);
            Color accent = Theme.Accent;
            using (var halo = new GraphicsPath())
            {
                halo.AddEllipse(-19,-28,206,160);
                using (var light = new PathGradientBrush(halo) {
                    CenterColor = Col.Alpha(accent, 88), SurroundColors = new[] { Col.Alpha(accent, 0) } })
                    g.FillPath(light,halo);
            }
            var flat = g.Save();
            g.TranslateTransform(85,54);
            g.ScaleTransform(1.414f,0.68f);
            g.RotateTransform(-45);
            using (var dim = new Pen(Col.Alpha(accent,80),.8f))
            using (var hi = new Pen(Col.Alpha(accent,162),1f))
            using (var dot = new SolidBrush(Col.Alpha(accent,184)))
            using (var lead = new Pen(Color.FromArgb(136,176,187),2f))
            {
                for(int side=0;side<4;side++)
                {
                    for(int i=-4;i<=4;i++)
                    {
                        int y=42+Math.Abs(i)*3, x=i*9;
                        Path(g, i%3 == 0 ? hi : dim, i*6,30,i*6,y,x,y+7,x,122);
                        g.FillEllipse(dot,x-1.5f,y+6,3,3);
                    }
                    g.DrawLine(hi,-34,34,34,34);
                    for(int j=-7;j<=7;j++) g.DrawLine(lead,4*j,30,4*j,36);
                    g.RotateTransform(90);
                }
            }
            g.Restore(flat);
            using (var wall = new SolidBrush(Color.FromArgb(16,39,46)))
                g.FillPolygon(wall,new[] {new Point(23,45),new Point(147,45),new Point(147,54),new Point(85,84),new Point(23,54)});
            using (var strip = new Pen(Col.Lerp(accent,Color.White,.17f),1.5f)) Path(g,strip,24,51,85,80,146,51);
            var face = g.Save();
            g.TranslateTransform(85,45);
            g.ScaleTransform(1.414f,.68f);
            g.RotateTransform(-45);
            using (var metal = new LinearGradientBrush(new Rectangle(-32,-32,64,64), Color.FromArgb(149,188,196),Color.FromArgb(30,59,75),40f))
            using (var chip = new LinearGradientBrush(new Rectangle(-28,-28,56,56),Color.FromArgb(32,58,67),Color.FromArgb(12,25,34),60f))
            using (var rim = new Pen(Color.FromArgb(154,188,205),.8f))
            using (var inner = new Pen(Color.FromArgb(66,113,121)))
            using (var mark = new Pen(Col.Lerp(accent,Color.White,.45f),1.2f))
            {
                g.FillRectangle(metal,-31,-31,62,62); g.DrawRectangle(rim,-31,-31,62,62);
                g.FillRectangle(chip,-28,-28,56,56); g.DrawRectangle(inner,-24,-24,48,48);
                Path(g,mark,-23,-11,-23,-23,-11,-23); Path(g,mark,23,11,23,23,11,23);
            }
            g.Restore(face);
            using(var skew = new Matrix(1,0,-.32f,1,14,0)) g.MultiplyTransform(skew);
            Draw(g,symbol,new Rectangle(66,33,38,25),Col.Lerp(accent,Color.White,.32f));
            g.Restore(state);
        }
    }

    internal sealed class IrqActionButton : PillButton
    {
        internal string Symbol;
        internal bool Flat;

        internal IrqActionButton(string text, BtnKind kind) : base(text, kind) { }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            FillBg(g);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var box = new Rectangle(0,0,Width-1,Height-1);
            if (!Flat)
            {
                int cut = Math.Max(Theme.S(5), Height/4);
                using (var path = Theme.TechPath(box,cut))
                    DsPaint.ButtonFace(g,path,box,cut,Size,Kind,State,EffBg);
            }
            bool primary = Kind == BtnKind.Primary;
            Color ink = Flat ? !Enabled ? Theme.Faint : Col.Lerp(Theme.Dim,Theme.Accent,State.HoverIfEnabled)
                : DsPaint.ButtonInk(Kind,State);
            int pad = Theme.S(5), icon = Theme.S(15);
            Font f = Theme.UI(Flat ? 8.5f : 9.3f,primary);
            var flags = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter;
            int tw = TextRenderer.MeasureText(g,Text,f,new Size(int.MaxValue,int.MaxValue),flags).Width;
            bool show = Symbol != null && tw + icon + pad*3 <= Width;
            if (tw + pad*2 > Width) f = Theme.UI(8f,primary);
            var area = ClientRectangle;
            if (show)
            {
                int x = (Width - tw - icon - pad)/2;
                bool after = Symbol == "arrow";
                IrqArt.Draw(g,Symbol,new Rectangle(after ? Width-x-icon : x,(Height-icon)/2,icon,icon),ink);
                area.Width -= icon + pad;
                if (!after) area.X += icon + pad;
            }
            TextRenderer.DrawText(g,Text,f,area,ink,flags | TextFormatFlags.HorizontalCenter | TextFormatFlags.EndEllipsis);
            if (WantsFocusCue) DsFocus.Draw(g,DsFocus.Inset(ClientRectangle,5),ink,EffBg);
        }
    }
}
