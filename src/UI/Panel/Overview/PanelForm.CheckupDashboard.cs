using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace PaviseApp
{
    internal partial class PanelForm
    {
        private RoundPanel auditSidebar, auditOverview;
        private DBPanel auditDial;
        private AuditReport.Rating auditRating;
        private bool auditStale;
        private bool auditScanActive;

        private static void AuditText(Graphics g, string text, Rectangle r, float size, bool bold,
            Color color, bool center = false, bool wrap = false)
        {
            if (r.Width <= 0 || r.Height <= 0) return;
            var flags = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.VerticalCenter
                | TextFormatFlags.EndEllipsis | (wrap ? TextFormatFlags.WordBreak : TextFormatFlags.SingleLine);
            if (center) flags |= TextFormatFlags.HorizontalCenter;
            TextRenderer.DrawText(g, text, Theme.UI(size, bold), r, color, flags);
        }

        private void BuildAuditDashboard()
        {
            auditSidebar = MakeConsolePanel(pageAudit,0,0,1,1,true);
            auditSidebar.Name = "CheckupSidebar";
            auditOverview = MakeConsolePanel(pageAudit,0,0,1,1,false);
            auditOverview.Name = "CheckupScope";
            auditDial = IrqDrawing(auditSidebar, PaintAuditDial);
            auditDial.Name = "CheckupScore";
            auditDial.AccessibleRole = AccessibleRole.StaticText;
            var scope = IrqDrawing(auditOverview, PaintAuditScope);
            scope.Dock = DockStyle.Fill;
            scope.AccessibleName = AuditScopeName();
            auditOverview.Padding = new Padding(Theme.S(10));
            auditSidebar.Controls.AddRange(new Control[] {btnAuditRun,btnAuditCancel,btnAuditFixAll,btnAuditStart,lblAuditStatus});
            lblAuditStatus.TextAlign = ContentAlignment.MiddleCenter;
            lblAuditStatus.BackColor = Theme.Card;
            btnAuditRun.Bg = btnAuditFixAll.Bg = btnAuditCancel.Bg = Theme.Card;
        }

        private string AuditScoreLabel()
        {
            if (auditScanActive) return PanelText("正在体检","Scanning","Verificando");
            if (auditStale) return PanelText("上次报告","Past results","Anterior");
            if (auditRating == null) return PanelText("等待体检","Ready","Pronto");
            if (!auditRating.Score.HasValue) return PanelText("暂不评分","Unscored","Sem nota");
            return PanelText("体检评分","Checkup score","Pontuação");
        }

        private void SyncAuditDashboard()
        {
            if (auditDial == null || auditDial.IsDisposed) return;
            bool results = !auditScanActive && auditRating != null;
            auditOverview.Visible = !results && !auditScanActive;
            auditScan.Visible = auditScanActive;
            auditScroll.Visible = results;
            lblAuditStatus.Visible = !string.IsNullOrEmpty(lblAuditStatus.Text);
            btnAuditRun.Visible = btnAuditFixAll.Visible = results;
            btnAuditStart.Visible = !results && !auditScanActive;
            btnAuditCancel.Visible = auditScanActive;
            var points = results && !auditStale ? auditRating.Score : null;
            auditDial.AccessibleName = AuditScoreLabel() + (points.HasValue ? " " + points + " / 100" : "");
            auditDial.AccessibleDescription = results ? AuditGradeDetail() : Lang.F("audit.idle.hint", SystemAudit.DefaultMeasureSeconds);
            auditDial.Invalidate();
        }

        private string AuditGradeDetail()
        {
            if (auditRating == null) return "";
            if (auditStale) return PanelText("当前为上次报告，请重新体检。","Previous results. Run a new checkup.","Resultado anterior. Verifique novamente.");
            if (!auditRating.Score.HasValue)
                return PanelText("采样或检查数据不完整，未验证项不计为通过。","Incomplete readings. Unverified checks do not count as passes.","Leituras incompletas. Itens sem verificação não contam como aprovados.");
            return string.Format(PanelText("本机实测与系统设置每项异常扣 {0} 分，同一问题只扣一次。",
                "Each distinct issue in measurements or settings costs {0} points. Verdicts do not count twice.",
                "Cada alerta em medições ou ajustes desconta {0} pontos. Conclusões não descontam novamente."),AuditReport.PointsPerWarning);
        }

        private void PaintAuditDial(Graphics g, Rectangle r)
        {
            if (r.Width < 2 || r.Height < 2) return;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            bool results = auditRating != null && !auditScanActive;
            int? score = results && !auditStale ? auditRating.Score : null;
            var accent = !score.HasValue || score >= 90 ? Theme.Accent : score >= 70 ? IrqArt.Amber : Theme.Danger;
            int pad = Theme.S(10), line = Theme.S(34);
            IrqArt.Draw(g,"pulse",new Rectangle(pad,Theme.S(7),Theme.S(21),Theme.S(21)),Theme.Accent);
            AuditText(g,Lang.T("nav.audit"),new Rectangle(pad+Theme.S(29),0,r.Width-2*pad-Theme.S(29),line),12.2f,true,Theme.Fg);
            if (r.Height < Theme.S(275))
            {
                AuditText(g,AuditScoreLabel() + (score.HasValue ? "   " + score.Value + " / 100" : ""),
                    new Rectangle(pad,line,r.Width-2*pad,line),10,true,accent);
                if (results) AuditText(g,AuditGradeDetail(),new Rectangle(pad,2*line,r.Width-2*pad,r.Height-2*line),8.7f,false,Theme.Dim,false,true);
                return;
            }
            int dialHeight = Math.Min(Theme.S(230),Math.Max(Theme.S(116),r.Height-Theme.S(213)));
            int radius = Math.Min(r.Width/2-Theme.S(16),dialHeight/2 - Theme.S(5));
            int cx = r.Width/2, cy = line + dialHeight/2;
            var state = g.Save();
            g.TranslateTransform(cx,cy);
            float unit = radius/100f;
            g.ScaleTransform(unit, unit);
            using(var path = new GraphicsPath())
            {
                path.AddEllipse(-101,-101,202,202);
                using(var glow = new PathGradientBrush(path) { CenterColor = Col.Alpha(accent,42), SurroundColors = new[]{Col.Alpha(accent,0)} })
                    g.FillPath(glow,path);
            }
            using(var rim = new Pen(Col.Lerp(Theme.Stroke,accent,.18f),1.2f))
            using(var meter = new Pen(Theme.Stroke,7f))
            {
                g.DrawArc(rim,-76,-76,152,152,128,284);
                g.DrawArc(meter,-85,-85,170,170,128,284);
                if (score.HasValue && score.Value > 0)
                {
                    meter.Color=accent;
                    g.DrawArc(meter,-85,-85,170,170,128,2.84f*score.Value);
                }
                for(int i=0;i<=60;i++)
                {
                    float a=(128f+284f*i/60f)*(float)Math.PI/180f;
                    float x=(float)Math.Cos(a), dy=(float)Math.Sin(a);
                    rim.Color=score.HasValue && i*100<=score.Value*60 ? accent : Theme.StrokeHi;
                    rim.Width=i%5==0 ? 2f : 1f;
                    int end = i%5==0 ? 100 : 96;
                    g.DrawLine(rim,92*x,92*dy,end*x,end*dy);
                }
            }
            g.Restore(state);
            if (score.HasValue)
            {
                AuditText(g, score.Value.ToString(), new Rectangle(0,cy-radius/2,r.Width,radius*3/4),
                    Math.Min(33f, Dpi.U(radius)*.34f),true,Theme.Fg,true);
                AuditText(g, "/ 100", new Rectangle(0,cy+radius/5,r.Width,radius/4),9.5f,true,Theme.Dim,true);
            }
            else
            {
                int size = radius*4/5;
                IrqArt.Draw(g,results ? "report" : "pulse",new Rectangle(cx-size/2,cy-size/2,size,size),accent);
            }
            int yLabel = cy+radius/2;
            if (TextRenderer.MeasureText(AuditScoreLabel(), Theme.UI(10.4f, true)).Width > radius)
                yLabel = cy + radius - Theme.S(22);
            AuditText(g,AuditScoreLabel(),new Rectangle(0,yLabel,r.Width,line),10.4f,true,score.HasValue ? accent : Theme.Fg,true);
            int y = Math.Max(cy+radius+Theme.S(4),yLabel+line+Theme.S(2));
            string first = results ? PanelText("已核验","Verified","Verificados") : PanelText("采样时长","Sample time","Amostragem");
            string second = results ? PanelText("需关注","Issues","Alertas") : PanelText("检查模式","Mode","Modo");
            string firstValue = results ? auditRating.Checked.ToString() : Lang.F("set.exitgrace.seconds",SystemAudit.DefaultMeasureSeconds);
            string secondValue = results ? auditRating.Deductions.Count.ToString() : PanelText("只读","Read only","Só leitura");
            int row = Theme.S(33);
            using(var stroke = new Pen(Theme.Stroke))
                for(int i=0;i<3;i++) g.DrawLine(stroke,pad,y+i*row,r.Width-pad,y+i*row);
            for (int i=0;i<2;i++)
            {
                var text = new Rectangle(pad,y+i*row,r.Width-2*pad,row);
                AuditText(g,i==0 ? first : second,text,9f,false,Theme.Dim);
                TextRenderer.DrawText(g,i==0 ? firstValue : secondValue,Theme.UI(10f,true),text,
                    i==1 && results && auditRating.Deductions.Count>0 ? IrqArt.Amber : Theme.Fg,
                    TextFormatFlags.Right|TextFormatFlags.NoPadding|TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine);
            }
            y+=row*2 + Theme.S(8);
            AuditText(g, results ? AuditGradeDetail() : Lang.F("audit.idle.hint",SystemAudit.DefaultMeasureSeconds),
                new Rectangle(pad,y,r.Width-2*pad,r.Height-y),8.7f,false,Theme.Dim,false,true);
        }

        private static string AuditScopeName()
        {
            return PanelText("检查范围","What gets checked","Escopo da verificação");
        }

        private static void PaintAuditScope(Graphics g, Rectangle r)
        {
            if (r.Width < Theme.S(110) || r.Height < Theme.S(100)) return;
            int pad=Theme.S(14), header=Theme.S(52), step=(r.Height-header)/4;
            var names = new[] {
                PanelText("系统能力","System capabilities","Recursos do sistema"),
                PanelText("本机实测","Local measurements","Medições locais"),
                PanelText("系统设置","System settings","Ajustes do sistema"),
                PanelText("结论与建议","Findings & recommendations","Resultados e sugestões") };
            var details = new[] {
                PanelText("确认当前设备和 Windows 支持哪些调优功能。","Check which tuning options Windows and your hardware support.","Confira quais ajustes o Windows e o hardware suportam."),
                PanelText("采样 CPU 负载，检查内存、刷新率、输入设备和网络连接。","Sample CPU load and check memory, display refresh, input devices and network.","Mede a carga da CPU e verifica memória, taxa de atualização, periféricos e rede."),
                PanelText("检查内存压缩、后台录制和图形相关设置。","Review memory compression, background recording and graphics settings.","Verifica compressão de memória, gravação em segundo plano e gráficos."),
                PanelText("查看影响评分的项目及依据，自行选择是否修复。","Review the evidence for each deduction and choose whether to apply a fix.","Veja as evidências de cada desconto e decida se deseja corrigir o problema.") };
            var icons = new[] {"chip","gauge","tuning","report"};
            AuditText(g,AuditScopeName(),new Rectangle(pad,0,r.Width-2*pad,header),12f,true,Theme.Fg);
            g.SmoothingMode=SmoothingMode.AntiAlias;
            for(int i=0;i<4;i++)
            {
                int y=header+i*step;
                using(var p = new Pen(Theme.Stroke))g.DrawLine(p,pad,y,r.Width-pad,y);
                int size=Math.Min(Theme.S(50),step-Theme.S(12));
                var icon=new Rectangle(pad,y+(step-size)/2,size,size);
                DsPaint.TechFrame(g,icon,Theme.S(9),Col.Lerp(Theme.Card,Theme.Accent,.08f),Col.Lerp(Theme.Stroke,Theme.Accent,.28f));
                IrqArt.Draw(g,icons[i],Rectangle.Inflate(icon,-size/5,-size/5),Theme.Accent);
                int x=icon.Right+Theme.S(18);
                int end=r.Width-pad;
                if (r.Width>Theme.S(600))
                {
                    var num=new Rectangle(end-Theme.S(50),y,Theme.S(50),step);
                    AuditText(g,"0"+(i+1),num,20f,true,Col.Lerp(Theme.StrokeHi,Theme.Dim,.35f),true);
                    end=num.Left-Theme.S(16);
                }
                int detailHeight = TextRenderer.MeasureText(details[i],Theme.UI(9.5f,false),new Size(end-x,int.MaxValue),
                    TextFormatFlags.NoPadding|TextFormatFlags.WordBreak|TextFormatFlags.NoPrefix).Height;
                int titleHeight=Theme.S(24);
                detailHeight=Math.Min(Math.Max(1,step-titleHeight-Theme.S(10)),detailHeight+Theme.S(4));
                int start=y+(step-titleHeight-detailHeight)/2;
                AuditText(g,names[i],new Rectangle(x,start,end-x,titleHeight),11f,true,Theme.Fg);
                AuditText(g,details[i],new Rectangle(x,start+titleHeight,end-x,detailHeight),9.5f,false,Theme.Dim,false,true);
            }
        }
    }
}
