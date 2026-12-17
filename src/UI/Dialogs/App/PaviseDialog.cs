using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Windows.Forms;

namespace PaviseApp
{
    internal sealed class PaviseDialog : Form
    {
        private const int DlgW = 468;

        private const int PadX = 26;

        private const int TagTop = 17;

        private const int TagHeight = 16;

        private const int TitleTop = 43;

        private const int BodyTop = 75;

        private const int BtnH = 34;

        private const int BtnGap = 10;

        private const int BottomPad = 22;

        private readonly string title;

        private readonly string body;

        private readonly DlgKind kind;

        private readonly bool cancellable;

        private PillButton secondaryActionButton;

        private Stopwatch closeDelay;

        private Timer closeDelayTimer;

        private int closeDelaySeconds = 3;

        // 倒计时只拦确认 带取消的确认框随时能取消 Esc 和关窗都算取消
        private bool cancelDuringDelay;

        private bool CloseDelayPending
        {
            get { return closeDelay != null && (!closeDelay.IsRunning || closeDelay.Elapsed.TotalSeconds < closeDelaySeconds); }
        }

        private float sweep;

        // 顶部流光只在对话框真正处于前台时走 后台进程弹出的对话框只在本线程内激活 收不到失活消息 所以按前台窗口判断
        private Timer sweepTimer;

        private const int SweepFrameMs = 33;

        private const int SweepIdleMs = 500;

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        private Rectangle titleRect;

        private const TextFormatFlags BodyTextFlags = TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl
            | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;

        private sealed class DialogBodyText : Control
        {
            internal DialogBodyText(string text)
            {
                Name = "DialogBodyText";
                Text = text;
                Font = DsType.Font(DsText.BodyLarge);
                ForeColor = Theme.Dim;
                BackColor = Theme.Bg;
                AccessibleRole = AccessibleRole.StaticText;
                AccessibleName = text;
                TabStop = false;
                DoubleBuffered = true;
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                e.Graphics.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
                TextRenderer.DrawText(e.Graphics, Text, Font, ClientRectangle, ForeColor, BackColor, BodyTextFlags);
            }

            protected override void OnMouseDown(MouseEventArgs e)
            {
                base.OnMouseDown(e);
                if (Parent != null) Parent.Focus();
            }

            protected override void OnMouseWheel(MouseEventArgs e)
            {
                DialogContentPanel viewport = Parent as DialogContentPanel;
                if (viewport != null) viewport.ScrollWheel(e);
                else base.OnMouseWheel(e);
            }
        }

        private sealed class DialogContentPanel : Panel
        {
            internal DialogContentPanel()
            {
                Name = "DialogContentViewport";
                AutoScroll = true;
                BackColor = Theme.Bg;
                DoubleBuffered = true;
                SetStyle(ControlStyles.Selectable, true);
                TabStop = true;
                AccessibleRole = AccessibleRole.Pane;
                Native.Dark(this);
            }

            private void ScrollTo(int y)
            {
                int maximum = Math.Max(0, AutoScrollMinSize.Height - ClientSize.Height);
                AutoScrollPosition = new Point(0, Math.Max(0, Math.Min(maximum, y)));
            }

            internal void ScrollWheel(MouseEventArgs e)
            {
                int lines = SystemInformation.MouseWheelScrollLines;
                int distance = lines < 0 ? ClientSize.Height : Math.Max(1, lines) * DsType.LineHeight(DsText.BodyLarge);
                if (lines != 0) ScrollTo(-AutoScrollPosition.Y - e.Delta * distance / 120);
                HandledMouseEventArgs handled = e as HandledMouseEventArgs;
                if (handled != null) handled.Handled = true;
            }

            protected override void OnMouseWheel(MouseEventArgs e)
            {
                ScrollWheel(e);
            }

            protected override void OnMouseDown(MouseEventArgs e)
            {
                base.OnMouseDown(e);
                Focus();
            }

            protected override bool IsInputKey(Keys keyData)
            {
                switch (keyData & Keys.KeyCode)
                {
                case Keys.Up: case Keys.Down: case Keys.PageUp: case Keys.PageDown: case Keys.Home: case Keys.End:
                    return true;
                default: return base.IsInputKey(keyData);
                }
            }

            protected override void OnKeyDown(KeyEventArgs e)
            {
                int y = -AutoScrollPosition.Y;
                switch (e.KeyCode)
                {
                case Keys.Up: y -= DsType.LineHeight(DsText.BodyLarge); break;
                case Keys.Down: y += DsType.LineHeight(DsText.BodyLarge); break;
                case Keys.PageUp: y -= ClientSize.Height; break;
                case Keys.PageDown: y += ClientSize.Height; break;
                case Keys.Home: y = 0; break;
                case Keys.End: y = AutoScrollMinSize.Height; break;
                default: base.OnKeyDown(e); return;
                }
                ScrollTo(y);
                e.Handled = e.SuppressKeyPress = true;
            }
        }

        private static int GetHeightLimit(Rectangle workingArea)
        {
            return Math.Max(1, Math.Min(Theme.S(640), Math.Min((int)(workingArea.Height * 0.8), workingArea.Height - Theme.S(40))));
        }

        private static Rectangle GetWorkingArea(IWin32Window owner)
        {
            try
            {
                if (owner != null && owner.Handle != IntPtr.Zero) return Screen.FromHandle(owner.Handle).WorkingArea;
            }
            catch (InvalidOperationException) { }
            return Screen.FromPoint(Cursor.Position).WorkingArea;
        }

        private Color KindColor
        {
            get
            {
                switch (kind)
                {
                case DlgKind.Danger:
                    return DsPalette.Ink(DsTone.Danger);
                case DlgKind.Warn:
                    return DsPalette.Alert;
                case DlgKind.Success:
                    return DsPalette.Ink(DsTone.Success);
                default:
                    return DsPalette.Ink(DsTone.Accent);
                }
            }
        }

        private string KindTag
        {
            get
            {
                switch (kind)
                {
                case DlgKind.Danger:
                    return Lang.T("dlg.tag.danger");
                case DlgKind.Warn:
                    return Lang.T("dlg.tag.warn");
                case DlgKind.Success:
                    return Lang.T("dlg.tag.done");
                default:
                    return Lang.T("dlg.tag.info");
                }
            }
        }

        private PaviseDialog(string dlgTitle, string dlgBody, DlgKind dlgKind, string okText, string cancelText, Control extra, int width)
            : this(dlgTitle, dlgBody, dlgKind, okText, cancelText, extra, width, null)
        {
        }

        private PaviseDialog(string dlgTitle, string dlgBody, DlgKind dlgKind, string okText, string cancelText, Control extra, int width, IWin32Window owner)
        {
            PaviseDialog paviseDialog = this;
            title = dlgTitle ?? "";
            body = dlgBody ?? "";
            kind = dlgKind;
            cancellable = cancelText != null;
            base.FormBorderStyle = FormBorderStyle.None;
            base.StartPosition = FormStartPosition.CenterParent;
            base.MaximizeBox = false;
            base.MinimizeBox = false;
            base.ShowInTaskbar = false;
            base.AutoScaleMode = AutoScaleMode.None;
            Text = title;
            AccessibleName = title;
            BackColor = Theme.Bg;
            ForeColor = Theme.Fg;
            Font = DsType.Font(DsText.BodyLarge);
            DoubleBuffered = true;
            SetStyle(ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
            base.KeyPreview = true;
            Rectangle workingArea = GetWorkingArea(owner);
            int maxLimit = Math.Min(Theme.S(width), Math.Max(1, workingArea.Width - Theme.S(40)));
            int widthValue = Math.Max(1, maxLimit - Theme.S(26) * 2);
            Font headingFont = DsType.Font(DsText.Heading, true);
            int titleHeight = TextRenderer.MeasureText(title, headingFont, new Size(widthValue, int.MaxValue), BodyTextFlags).Height;
            int headingLine = TextRenderer.MeasureText("Ag", headingFont, Size.Empty, TextFormatFlags.NoPadding).Height;
            titleRect = new Rectangle(Theme.S(26), Theme.S(TitleTop), widthValue, Math.Max(Theme.S(22), Math.Min(titleHeight, headingLine * 2)));
            int contentTop = Math.Max(Theme.S(BodyTop), titleRect.Bottom + Theme.S(8));
            int height = MeasureBody(widthValue);
            int sOffset = Theme.S(BtnH) + Theme.S(22) + Theme.S(16);
            int available = Math.Max(1, GetHeightLimit(workingArea) - contentTop - sOffset);
            int extraGap = extra != null && height > 0 ? Theme.S(12) : 0;
            if (extra != null) extra.Width = widthValue;
            int fullContentHeight = height + extraGap + (extra == null ? 0 : extra.Height);
            int innerWidth = widthValue;
            if (fullContentHeight > available)
            {
                innerWidth = Math.Max(1, widthValue - SystemInformation.VerticalScrollBarWidth);
                height = MeasureBody(innerWidth);
                if (extra != null) extra.Width = innerWidth;
                fullContentHeight = height + extraGap + (extra == null ? 0 : extra.Height);
            }
            int viewportHeight = Math.Min(available, Math.Max(1, fullContentHeight));
            int buttonTop = contentTop + viewportHeight + sOffset;
            base.ClientSize = new Size(maxLimit, buttonTop);
            DialogContentPanel viewport = new DialogContentPanel();
            viewport.SetBounds(Theme.S(26), contentTop, widthValue, viewportHeight);
            DialogBodyText bodyText = new DialogBodyText(body);
            bodyText.SetBounds(0, 0, innerWidth, height);
            viewport.Controls.Add(bodyText);
            if (extra != null)
            {
                extra.Location = new Point(0, height + extraGap);
                viewport.Controls.Add(extra);
            }
            viewport.AutoScrollMinSize = new Size(0, fullContentHeight);
            base.Controls.Add(viewport);
            PillButton ok = new PillButton(okText ?? Lang.T("dlg.ok"), (kind != DlgKind.Danger) ? BtnKind.Primary : BtnKind.Danger);
            ok.Size = new Size(Theme.S(108), Theme.S(BtnH));
            ok.Name = "dialogAccept";
            ok.Click += delegate
            {
                if (paviseDialog.CloseDelayPending) return;
                paviseDialog.DialogResult = DialogResult.OK;
                paviseDialog.Close();
            };
            base.Controls.Add(ok);
            PillButton pillButton = null;
            if (cancellable)
            {
                pillButton = new PillButton(cancelText, BtnKind.Normal);
                pillButton.Bg = Theme.Card;
                pillButton.Size = new Size(Theme.S(96), Theme.S(BtnH));
                pillButton.Name = "dialogCancel";
                pillButton.Click += delegate
                {
                    base.DialogResult = DialogResult.Cancel;
                    Close();
                };
                base.Controls.Add(pillButton);
                int spareWidth = Math.Max(0, widthValue - Theme.S(BtnGap) - ok.Width - pillButton.Width);
                Font acceptFont = ok.Kind == BtnKind.Primary ? DsType.Font(DsText.Body, true) : ok.Font;
                int acceptWidth = TextRenderer.MeasureText(ok.Text, acceptFont).Width + Theme.S(12);
                int cancelWidth = TextRenderer.MeasureText(pillButton.Text, pillButton.Font).Width + Theme.S(12);
                int growAccept = Math.Min(spareWidth, Math.Max(0, acceptWidth - ok.Width));
                ok.Width += growAccept;
                pillButton.Width += Math.Min(spareWidth - growAccept, Math.Max(0, cancelWidth - pillButton.Width));
            }
            int remainingS = buttonTop - Theme.S(22) - Theme.S(BtnH);
            int remainingWidth = maxLimit - Theme.S(26) - ok.Width;
            ok.Location = new Point(remainingWidth, remainingS);
            if (pillButton != null)
            {
                pillButton.Location = new Point(remainingWidth - Theme.S(BtnGap) - pillButton.Width, remainingS);
            }
            base.AcceptButton = null;
            base.KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (paviseDialog.CloseDelayPending && (e.KeyCode == Keys.Return || (e.KeyCode == Keys.Escape && !paviseDialog.cancelDuringDelay)))
                {
                    e.SuppressKeyPress = e.Handled = true;
                    return;
                }
                if (e.KeyCode == Keys.Escape)
                {
                    paviseDialog.DialogResult = ((!paviseDialog.cancellable) ? DialogResult.OK : DialogResult.Cancel);
                    paviseDialog.Close();
                }
                else if (e.KeyCode == Keys.Return)
                {
                    if (paviseDialog.secondaryActionButton != null && paviseDialog.secondaryActionButton.ContainsFocus)
                    {
                        e.SuppressKeyPress = e.Handled = true;
                        paviseDialog.secondaryActionButton.PerformClick();
                    }
                    else
                    {
                        paviseDialog.DialogResult = DialogResult.OK;
                        paviseDialog.Close();
                    }
                }
            };
            Timer timer = new Timer();
            timer.Interval = SweepFrameMs;
            timer.Tick += delegate
            {
                int interval = SweepInterval(IsHandleCreated && GetForegroundWindow() == Handle);
                if (timer.Interval != interval) timer.Interval = interval;
                if (interval != SweepFrameMs) return;
                sweep += 0.012f;
                if (sweep > 1f)
                {
                    sweep -= 1f;
                }
                Invalidate(new Rectangle(0, 0, base.Width, Theme.S(4)));
            };
            sweepTimer = timer;
            base.Disposed += delegate
            {
                timer.Stop();
                timer.Dispose();
            };
        }

        internal static int SweepInterval(bool foreground)
        {
            return foreground ? SweepFrameMs : SweepIdleMs;
        }

        internal static bool SweepWanted(bool visible, FormWindowState state)
        {
            return visible && state != FormWindowState.Minimized;
        }

        private void SyncSweep()
        {
            if (sweepTimer == null) return;
            sweepTimer.Enabled = SweepWanted(base.Visible, base.WindowState);
        }

        protected override void OnActivated(EventArgs e)
        {
            base.OnActivated(e);
            // 用户切回来时立刻恢复流光 不等下一次慢速检查
            if (sweepTimer != null && sweepTimer.Enabled) sweepTimer.Interval = SweepFrameMs;
        }

        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            SyncSweep();
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            SyncSweep();
        }

        protected override void OnShown(EventArgs e)
        {
            if (closeDelay != null)
            {
                closeDelay.Start();
                closeDelayTimer.Start();
            }
            base.OnShown(e);
            Fx.EnterForm(this);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            base.OnFormClosing(e);
            if (CloseDelayPending && (!cancelDuringDelay || base.DialogResult == DialogResult.OK)
                && e.CloseReason != CloseReason.WindowsShutDown && e.CloseReason != CloseReason.TaskManagerClosing)
            {
                e.Cancel = true;
                base.DialogResult = DialogResult.None;
            }
        }

        internal static PaviseDialog CreateTuningIntro(IWin32Window owner)
        {
            var dialog = new PaviseDialog(Lang.T("tuning.intro.title"), Lang.T("tuning.intro.body"),
                DlgKind.Info, Lang.T("tuning.intro.accept"), null, null, 600, owner);
            var accept = (PillButton)dialog.Controls["dialogAccept"];
            dialog.closeDelay = new Stopwatch();
            dialog.closeDelayTimer = new Timer { Interval = 100 };
            accept.Enabled = false;
            accept.Text = Lang.F("tuning.intro.countdown", 3);
            int buttonWidth = Math.Max(accept.Width, TextRenderer.MeasureText(accept.Text, accept.Font).Width + Theme.S(32));
            accept.Width = Math.Min(buttonWidth, Math.Max(1, dialog.ClientSize.Width - Theme.S(52)));
            accept.Left = dialog.ClientSize.Width - Theme.S(26) - accept.Width;
            dialog.closeDelayTimer.Tick += delegate
            {
                // 按实际展示后的单调时间解锁 界面卡顿不能缩短阅读时间
                int remaining = Math.Max(0, (int)Math.Ceiling(3 - dialog.closeDelay.Elapsed.TotalSeconds));
                accept.Text = remaining > 0 ? Lang.F("tuning.intro.countdown", remaining) : Lang.T("tuning.intro.accept");
                if (remaining > 0) return;
                dialog.closeDelayTimer.Stop();
                accept.Enabled = true;
            };
            dialog.FormClosing += delegate(object sender, FormClosingEventArgs e)
            {
                if (!dialog.CloseDelayPending && e.CloseReason == CloseReason.UserClosing)
                    dialog.DialogResult = DialogResult.OK;
            };
            dialog.Disposed += delegate { dialog.closeDelayTimer.Dispose(); };
            return dialog;
        }

        // 带倒计时的确认框 倒计时结束前确认和回车都不生效 取消 Esc 和关闭窗口随时可用
        internal static PaviseDialog CreateDelayedConfirm(IWin32Window owner, string title, string body, DlgKind kind, int seconds)
        {
            var dialog = new PaviseDialog(title, body, kind, Lang.T("dlg.confirm"), Lang.T("dlg.cancel"), null, DlgW, owner);
            var accept = (PillButton)dialog.Controls["dialogAccept"];
            var cancel = (PillButton)dialog.Controls["dialogCancel"];
            dialog.closeDelaySeconds = Math.Max(1, seconds);
            dialog.closeDelay = new Stopwatch();
            dialog.closeDelayTimer = new Timer { Interval = 100 };
            dialog.cancelDuringDelay = true;
            accept.Enabled = false;
            accept.Text = Lang.F("dlg.confirm.countdown", dialog.closeDelaySeconds);
            int buttonWidth = Math.Max(accept.Width, TextRenderer.MeasureText(accept.Text, accept.Font).Width + Theme.S(32));
            int shift = Math.Min(buttonWidth, Math.Max(1, dialog.ClientSize.Width - Theme.S(52))) - accept.Width;
            accept.Width += shift;
            accept.Left -= shift;
            if (cancel != null) cancel.Left -= shift;
            dialog.closeDelayTimer.Tick += delegate
            {
                // 按实际展示后的单调时间解锁 界面卡顿不能缩短阅读时间
                int remaining = Math.Max(0, (int)Math.Ceiling(dialog.closeDelaySeconds - dialog.closeDelay.Elapsed.TotalSeconds));
                accept.Text = remaining > 0 ? Lang.F("dlg.confirm.countdown", remaining) : Lang.T("dlg.confirm");
                if (remaining > 0) return;
                dialog.closeDelayTimer.Stop();
                accept.Enabled = true;
            };
            dialog.Disposed += delegate { dialog.closeDelayTimer.Dispose(); };
            Form form = owner as Form;
            if (form == null || !form.Visible) dialog.StartPosition = FormStartPosition.CenterScreen;
            return dialog;
        }

        public static bool ConfirmAfterDelay(IWin32Window owner, string title, string body, DlgKind kind, int seconds)
        {
            using (PaviseDialog dialog = CreateDelayedConfirm(owner, title, body, kind, seconds))
            {
                return ((owner != null) ? dialog.ShowDialog(owner) : dialog.ShowDialog()) == DialogResult.OK;
            }
        }

        private int MeasureBody(int width)
        {
            if (body.Length == 0) return 0;
            Font font = DsType.Font(DsText.BodyLarge);
            Size size = TextRenderer.MeasureText(body, font, new Size(Math.Max(1, width), int.MaxValue), BodyTextFlags);
            return Math.Max(Theme.S(28), size.Height + Theme.S(8));
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics graphics = e.Graphics;
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            graphics.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            Color kindColor = KindColor;
            Rectangle rect = new Rectangle(0, 0, base.Width, base.Height);
            int height = Theme.S(4);
            // 流光每帧只失效顶部色条 这里只重画色条和边框 不再重排全部文字
            bool stripOnly = e.ClipRectangle.Bottom <= height;
            if (!stripOnly)
            {
                using (SolidBrush brush = new SolidBrush(Theme.Bg))
                {
                    graphics.FillRectangle(brush, rect);
                }
            }
            using (SolidBrush brush2 = new SolidBrush(kindColor))
            {
                graphics.FillRectangle(brush2, 0, 0, base.Width, height);
            }
            using (LinearGradientBrush brush3 = new LinearGradientBrush(DsPaint.GradientRect(new Rectangle(0, 0, base.Width, height)), Color.FromArgb(0, 255, 255, 255), Color.FromArgb(150, 255, 255, 255), LinearGradientMode.Horizontal))
            {
                int scaledDimension = Theme.S(150);
                Rectangle rect2 = new Rectangle((int)(sweep * (float)(base.Width + scaledDimension)) - scaledDimension, 0, scaledDimension, height);
                using (Region clip = graphics.Clip)
                {
                    graphics.SetClip(new Rectangle(0, 0, base.Width, height), CombineMode.Replace);
                    graphics.FillRectangle(brush3, rect2);
                    graphics.Clip = clip;
                }
            }
            if (stripOnly)
            {
                using (Pen pen3 = new Pen(Theme.StrokeHi))
                {
                    graphics.DrawRectangle(pen3, 0, 0, base.Width - 1, base.Height - 1);
                }
                return;
            }
            int scaledDimension2 = Theme.S(9);
            int scaledDimension3 = Theme.S(74);
            Point[] points = new Point[4]
            {
                new Point(Theme.S(26) + scaledDimension2, Theme.S(TagTop)),
                new Point(Theme.S(26) + scaledDimension3 + scaledDimension2, Theme.S(TagTop)),
                new Point(Theme.S(26) + scaledDimension3 - scaledDimension2, Theme.S(33)),
                new Point(Theme.S(26) - scaledDimension2, Theme.S(33))
            };
            using (SolidBrush brush4 = new SolidBrush(Color.FromArgb(38, kindColor)))
            {
                graphics.FillPolygon(brush4, points);
            }
            using (Pen pen = new Pen(Color.FromArgb(120, kindColor), DsSpace.Line(1)))
            {
                graphics.DrawPolygon(pen, points);
            }
            Font font = DsType.Font(DsText.Tag, true);
            TextRenderer.DrawText(graphics, KindTag, font, new Rectangle(Theme.S(26), Theme.S(TagTop), scaledDimension3, Theme.S(TagHeight)), kindColor,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
            Font font2 = DsType.Font(DsText.Heading, true);
            TextRenderer.DrawText(graphics, title, font2, titleRect, Theme.Fg, Theme.Bg, BodyTextFlags | TextFormatFlags.EndEllipsis);
            int top = base.ClientSize.Height - Theme.S(22) - Theme.S(BtnH) - Theme.S(14);
            using (Pen pen2 = new Pen(Theme.Stroke))
            {
                graphics.DrawLine(pen2, Theme.S(26), top, base.Width - Theme.S(26), top);
            }
            using (Pen pen3 = new Pen(Theme.StrokeHi))
            {
                graphics.DrawRectangle(pen3, 0, 0, base.Width - 1, base.Height - 1);
            }
        }

        internal static DialogResult Run(IWin32Window owner, string title, string body, DlgKind kind, string okText, string cancelText)
        {
            using (PaviseDialog paviseDialog = new PaviseDialog(title, body, kind, okText, cancelText, null, DlgW, owner))
            {
                Form form = owner as Form;
                if (form == null || !form.Visible)
                {
                    paviseDialog.StartPosition = FormStartPosition.CenterScreen;
                }
                return (owner != null) ? paviseDialog.ShowDialog(owner) : paviseDialog.ShowDialog();
            }
        }

        public static void Info(IWin32Window owner, string title, string body)
        {
            Run(owner, title, body, DlgKind.Info, null, null);
        }

        public static void Warn(IWin32Window owner, string title, string body)
        {
            Run(owner, title, body, DlgKind.Warn, null, null);
        }

        public static void Error(IWin32Window owner, string title, string body)
        {
            Run(owner, title, body, DlgKind.Danger, null, null);
        }

        public static void Success(IWin32Window owner, string title, string body)
        {
            Run(owner, title, body, DlgKind.Success, null, null);
        }

        public static void Show(IWin32Window owner, string title, string body, Control content, int width)
        {
            using (PaviseDialog paviseDialog = new PaviseDialog(title, body, DlgKind.Info, null, null, content, width, owner))
            {
                Form form = owner as Form;
                if (form == null || !form.Visible)
                {
                    paviseDialog.StartPosition = FormStartPosition.CenterScreen;
                }
                if (owner != null)
                {
                    paviseDialog.ShowDialog(owner);
                }
                else
                {
                    paviseDialog.ShowDialog();
                }
            }
        }

        internal static PaviseDialog CreateNoticeWithSecondaryAction(IWin32Window owner, string title, string body,
            string secondaryText, string secondaryFailureText, Func<bool> secondaryAction, int width)
        {
            if (secondaryAction == null) throw new ArgumentNullException("secondaryAction");
            var dialog = new PaviseDialog(title, body, DlgKind.Info, null, null, null, width, owner);
            var ok = (PillButton)dialog.Controls["dialogAccept"];
            var secondary = new PillButton(secondaryText, BtnKind.Normal) { Name = "dialogSecondary", Bg = Theme.Card, TabIndex = 0 };
            int textWidth = Math.Max(TextRenderer.MeasureText(secondaryText, secondary.Font).Width,
                TextRenderer.MeasureText(secondaryFailureText, secondary.Font).Width);
            int buttonWidth = Math.Max(Theme.S(108), textWidth + Theme.S(32));
            secondary.SetBounds(ok.Left - Theme.S(BtnGap) - buttonWidth, ok.Top, buttonWidth, ok.Height);
            ok.TabIndex = 1;
            secondary.Click += delegate
            {
                if (!secondaryAction()) { secondary.Text = secondaryFailureText; return; }
                dialog.DialogResult = DialogResult.OK;
                dialog.Close();
            };
            dialog.Controls.Add(secondary);
            dialog.secondaryActionButton = secondary;
            return dialog;
        }

        public static void ShowWithSecondaryAction(IWin32Window owner, string title, string body,
            string secondaryText, string secondaryFailureText, Func<bool> secondaryAction, int width)
        {
            using (var dialog = CreateNoticeWithSecondaryAction(owner, title, body, secondaryText, secondaryFailureText, secondaryAction, width))
            {
                Form form = owner as Form;
                if (form == null || !form.Visible) dialog.StartPosition = FormStartPosition.CenterScreen;
                if (owner != null) dialog.ShowDialog(owner);
                else dialog.ShowDialog();
            }
        }

        public static bool Confirm(IWin32Window owner, string title, string body, DlgKind kind)
        {
            return Run(owner, title, body, kind, Lang.T("dlg.confirm"), Lang.T("dlg.cancel")) == DialogResult.OK;
        }

        public static bool Confirm(IWin32Window owner, string title, string body, DlgKind kind, string okText, string cancelText)
        {
            return Run(owner, title, body, kind, okText, cancelText) == DialogResult.OK;
        }

        public static bool Confirm(IWin32Window owner, string title, string body, DlgKind kind, Control content, int width)
        {
            using (PaviseDialog paviseDialog = new PaviseDialog(title, body, kind, Lang.T("dlg.confirm"), Lang.T("dlg.cancel"), content, width, owner))
            {
                Form form = owner as Form;
                if (form == null || !form.Visible)
                {
                    paviseDialog.StartPosition = FormStartPosition.CenterScreen;
                }
                return ((owner != null) ? paviseDialog.ShowDialog(owner) : paviseDialog.ShowDialog()) == DialogResult.OK;
            }
        }

        public static bool Confirm(IWin32Window owner, string title, string body, DlgKind kind, Control content, int width, string okText, string cancelText)
        {
            using (PaviseDialog paviseDialog = new PaviseDialog(title, body, kind, okText, cancelText, content, width, owner))
            {
                Form form = owner as Form;
                if (form == null || !form.Visible)
                {
                    paviseDialog.StartPosition = FormStartPosition.CenterScreen;
                }
                return ((owner != null) ? paviseDialog.ShowDialog(owner) : paviseDialog.ShowDialog()) == DialogResult.OK;
            }
        }

        public static string Prompt(IWin32Window owner, string title, string body, string initial)
        {
            TextBox box = Theme.MakeTextBox(0, 0, Theme.S(DlgW) - Theme.S(26) * 2);
            box.Text = initial ?? "";
            using (PaviseDialog paviseDialog = new PaviseDialog(title, body, DlgKind.Info, Lang.T("dlg.confirm"), Lang.T("dlg.cancel"), box, DlgW, owner))
            {
                Form form = owner as Form;
                if (form == null || !form.Visible)
                {
                    paviseDialog.StartPosition = FormStartPosition.CenterScreen;
                }
                paviseDialog.Shown += delegate
                {
                    box.Focus();
                    box.SelectAll();
                };
                DialogResult dialogResult = ((owner != null) ? paviseDialog.ShowDialog(owner) : paviseDialog.ShowDialog());
                return (dialogResult == DialogResult.OK) ? box.Text.Trim() : null;
            }
        }
    }
}
