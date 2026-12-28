using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace PaviseApp
{
    internal sealed class ReleaseNotesDialog : Form
    {
        private const TextFormatFlags Wrap = TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;

        private readonly Label title, date, site;
        private readonly LibraryDialogButton source, accept;
        private readonly ConfigurationPresetGuideDialog.GuideViewport viewport;
        private readonly NotesContent content;
        private readonly int delaySeconds;
        private readonly Stopwatch shown = new Stopwatch();
        private readonly Timer countdown;

        private static Color AccentInk { get { return Theme.LightMode ? Col.Lerp(Theme.Accent, Theme.Fg, 0.45f) : Theme.Accent; } }

        internal bool Locked { get { return delaySeconds > 0 && shown.Elapsed.TotalSeconds < delaySeconds; } }

        public static void Show(IWin32Window owner, ReleaseNote note, int delaySeconds, Action<string> open)
        {
            using (var dialog = new ReleaseNotesDialog(note, delaySeconds, open))
            {
                if (owner == null) dialog.ShowDialog();
                else dialog.ShowDialog(owner);
            }
        }

        internal ReleaseNotesDialog(ReleaseNote note, int delaySeconds, Action<string> open)
        {
            this.delaySeconds = delaySeconds;
            Name = "ReleaseNotesDialog";
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            AutoScaleMode = AutoScaleMode.None;
            ShowInTaskbar = false;
            DoubleBuffered = true;
            BackColor = Theme.Bg;
            KeyPreview = true;
            AccessibleName = Text = note.FormatTitle();
            title = MakeLabel("ReleaseNotesTitle", Lang.T("notes.open") + "  " + note.Tag, 16f, true, Theme.Fg);
            date = MakeLabel("ReleaseNotesDate", note.Date, 9f, false, Theme.Dim);
            date.TextAlign = ContentAlignment.MiddleRight;
            site = MakeLabel("ReleaseNotesSite", note.Introduction, 9f, false, AccentInk);
            site.Cursor = Cursors.Hand;
            site.Click += delegate { open(App.WebsiteUrl); };
            viewport = new ConfigurationPresetGuideDialog.GuideViewport { Name = "ReleaseNotesViewport" };
            content = new NotesContent(note);
            viewport.Content.Controls.Add(content);
            source = new LibraryDialogButton(Lang.T("notes.source"), false) { Name = "ReleaseNotesSource", TabIndex = 1 };
            source.Click += delegate { open(App.RepoUrl); };
            accept = new LibraryDialogButton(AcceptText(delaySeconds), true)
            { Name = "ReleaseNotesAccept", TabIndex = 2, Enabled = delaySeconds <= 0, DialogResult = DialogResult.OK };
            title.MouseDown += DragMove;
            date.MouseDown += DragMove;
            MouseDown += DragMove;
            Controls.AddRange(new Control[] { title, date, site, viewport, source, accept });
            CancelButton = accept;
            if (delaySeconds > 0)
            {
                countdown = new Timer { Interval = 100 };
                countdown.Tick += delegate { UpdateCountdown(); };
            }
        }

        private static string AcceptText(int seconds)
        {
            return seconds > 0 ? Lang.F("tuning.intro.countdown", seconds) : Lang.T("tuning.intro.accept");
        }

        private void UpdateCountdown()
        {
            accept.Text = accept.AccessibleName = AcceptText(Math.Max(0, (int)Math.Ceiling(delaySeconds - shown.Elapsed.TotalSeconds)));
            if (Locked) return;
            countdown.Stop();
            accept.Text = accept.AccessibleName = AcceptText(0);
            accept.Enabled = true;
            accept.Focus();
        }

        protected override void OnLoad(EventArgs e)
        {
            var parent = Owner;
            bool centered = parent != null && parent.Visible && parent.WindowState != FormWindowState.Minimized;
            Rectangle area = centered ? Screen.FromControl(parent).WorkingArea : Screen.FromPoint(Cursor.Position).WorkingArea;
            Rectangle anchor = centered ? parent.Bounds : area;
            Size = SizeForWorkingArea(area.Size);
            Location = UpdateDialog.CenteredLocation(anchor, Size, area);
            base.OnLoad(e);
            ActiveControl = accept.Enabled ? accept : null;
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            if (countdown == null) return;
            shown.Start();
            countdown.Start();
        }

        internal static Size SizeForWorkingArea(Size area)
        {
            return new Size(Math.Max(1, Math.Min(Theme.S(720), area.Width - Math.Min(Theme.S(28), area.Width / 12))),
                Math.Max(1, Math.Min(Theme.S(720), area.Height - Math.Min(Theme.S(28), area.Height / 12))));
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (Locked && (e.CloseReason == CloseReason.UserClosing || e.CloseReason == CloseReason.None)) e.Cancel = true;
            base.OnFormClosing(e);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && countdown != null) countdown.Dispose();
            base.Dispose(disposing);
        }

        protected override void OnClientSizeChanged(EventArgs e)
        {
            base.OnClientSizeChanged(e);
            Arrange();
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            int position = viewport.Offset;
            switch (keyData)
            {
            case Keys.PageUp: position -= viewport.Height; break;
            case Keys.PageDown: position += viewport.Height; break;
            case Keys.Up: position -= Theme.S(48); break;
            case Keys.Down: position += Theme.S(48); break;
            case Keys.Home: position = 0; break;
            case Keys.End: position = viewport.MaximumOffset; break;
            case Keys.Enter:
            case Keys.Space:
            case Keys.Escape:
                return Locked || base.ProcessCmdKey(ref msg, keyData);
            default: return base.ProcessCmdKey(ref msg, keyData);
            }
            viewport.ScrollTo(position);
            return true;
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            viewport.ScrollWheel(e);
        }

        private void DragMove(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            Native.ReleaseCapture();
            Native.SendMessage(Handle, 161, (IntPtr)2, IntPtr.Zero);
        }

        private void Arrange()
        {
            if (accept == null || ClientSize.Width < 2 || ClientSize.Height < 2) return;
            int width = ClientSize.Width, height = ClientSize.Height;
            int pad = Math.Min(Theme.S(24), Math.Max(Theme.S(8), width / 30));
            int inner = Math.Max(1, width - pad * 2);
            int dateWidth = Math.Min(inner / 3, Measure(date.Text, date.Font, inner).Width + Theme.S(8));
            int titleHeight = Measure(title.Text, title.Font, inner - dateWidth).Height;
            title.SetBounds(pad, pad, inner - dateWidth, titleHeight);
            date.SetBounds(width - pad - dateWidth, pad, dateWidth, titleHeight);
            Size siteSize = Measure(site.Text, site.Font, inner);
            site.SetBounds(pad, title.Bottom + Theme.S(6), Math.Min(inner, siteSize.Width + Theme.S(4)), siteSize.Height);

            int buttonHeight = Theme.S(36), gap = Theme.S(8);
            int buttonTop = height - pad - buttonHeight;
            int acceptWidth = Math.Min(inner / 2, Math.Max(Theme.S(132), Measure(AcceptText(Math.Max(1, delaySeconds)), accept.Font, inner).Width + Theme.S(32)));
            int sourceWidth = Math.Min(inner - acceptWidth - gap, Math.Max(Theme.S(108), Measure(source.Text, source.Font, inner).Width + Theme.S(32)));
            accept.SetBounds(width - pad - acceptWidth, buttonTop, acceptWidth, buttonHeight);
            source.SetBounds(pad, buttonTop, sourceWidth, buttonHeight);
            int bodyTop = site.Bottom + Theme.S(16);
            viewport.SetBounds(pad, bodyTop, inner, Math.Max(1, buttonTop - bodyTop - Theme.S(22)));
            int contentWidth = viewport.ContentWidth;
            int contentHeight = content.ArrangeFor(contentWidth);
            content.SetBounds(0, 0, contentWidth, contentHeight);
            viewport.SetContentHeight(contentHeight, viewport.Offset);
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if (Width < 2 || Height < 2) return;
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (GraphicsPath path = Theme.TechPath(new Rectangle(0, 0, Width - 1, Height - 1), Theme.S(12)))
            using (var border = new Pen(Theme.StrokeHi))
                g.DrawPath(border, path);
            int ruleY = viewport.Bottom + Theme.S(10);
            using (var rule = new Pen(Theme.Stroke))
                g.DrawLine(rule, viewport.Left, ruleY, Width - viewport.Left, ruleY);
            using (var accent = new Pen(Theme.Accent, Math.Max(1, Theme.S(1))))
                g.DrawLine(accent, Theme.S(12), Theme.S(1), Theme.S(84), Theme.S(1));
        }

        private static Label MakeLabel(string name, string text, float size, bool bold, Color color)
        {
            return new Label { Name = name, Text = text, Font = Theme.UI(size, bold), ForeColor = color,
                BackColor = Color.Transparent, UseMnemonic = false };
        }

        private static Size Measure(string text, Font font, int width)
        {
            return TextRenderer.MeasureText(text, font, new Size(Math.Max(1, width), int.MaxValue), Wrap);
        }

        internal sealed class NotesContent : DBPanel
        {
            private struct Piece
            {
                internal string Text;
                internal Font Font;
                internal Color Color;
                internal Rectangle Bounds;
            }

            private readonly ReleaseNote note;
            private readonly List<Piece> pieces = new List<Piece>();
            private readonly List<KeyValuePair<Rectangle, Color>> marks = new List<KeyValuePair<Rectangle, Color>>();
            private Rectangle notice;

            internal int NoticeBottom { get { return notice.Bottom; } }
            internal int PieceCount { get { return pieces.Count; } }

            internal NotesContent(ReleaseNote note)
            {
                this.note = note;
                Name = "ReleaseNotesContent";
                BackColor = Theme.Bg;
                AccessibleRole = AccessibleRole.StaticText;
                AccessibleName = note.FormatBody();
            }

            internal int ArrangeFor(int width)
            {
                pieces.Clear();
                marks.Clear();
                Font body = Theme.UI(9.5f, false), strong = Theme.UI(9.5f, true), heading = Theme.UI(11f, true);
                int y = 0;
                notice = Rectangle.Empty;
                if (note.NoticeCount > 0)
                {
                    int inset = Theme.S(18), inner = width - inset - Theme.S(14);
                    y = Add(Lang.T("notes.notice"), heading, Theme.Warning, inset, Theme.S(14), inner);
                    for (int i = 0; i < note.NoticeCount; i++)
                    {
                        string[] parts = ReleaseNote.Split(note.Notice(i));
                        y = Add(parts[0], strong, Theme.Fg, inset, y + Theme.S(10), inner);
                        y = Add(parts[1], body, Theme.Dim, inset, y + Theme.S(3), inner);
                    }
                    notice = new Rectangle(0, 0, width, y + Theme.S(14));
                    y = notice.Bottom;
                }
                string group = null;
                int dot = Theme.S(4), indent = Theme.S(16);
                for (int i = 0; i < note.Count; i++)
                {
                    string[] parts = ReleaseNote.Split(note.Item(i));
                    if (parts[0] != group)
                    {
                        group = parts[0];
                        y = Add(group, heading, AccentInk, 0, y + Theme.S(i == 0 && note.NoticeCount == 0 ? 0 : 20), width) + Theme.S(2);
                    }
                    int top = y + Theme.S(7);
                    int line = Measure("Ag", body, width).Height;
                    marks.Add(new KeyValuePair<Rectangle, Color>(new Rectangle(Theme.S(3), top + (line - dot) / 2, dot, dot), AccentInk));
                    y = Add(parts[1], body, Theme.Fg, indent, top, width - indent);
                }
                Invalidate();
                return y + Theme.S(8);
            }

            private int Add(string text, Font font, Color color, int x, int y, int width)
            {
                int height = Measure(text, font, width).Height;
                pieces.Add(new Piece { Text = text, Font = font, Color = color, Bounds = new Rectangle(x, y, Math.Max(1, width), height) });
                return y + height;
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                base.OnPaint(e);
                Graphics g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                if (notice.Height > 0)
                {
                    using (GraphicsPath path = Theme.TechPath(new Rectangle(0, 0, notice.Width - 1, notice.Height - 1), Theme.S(8)))
                    using (var fill = new SolidBrush(NoticeFill))
                    using (var border = new Pen(Col.Lerp(Theme.Bg, Theme.Warning, 0.5f)))
                    {
                        g.FillPath(fill, path);
                        g.DrawPath(border, path);
                    }
                    using (var edge = new SolidBrush(Theme.Warning))
                        g.FillRectangle(edge, 0, Theme.S(14), Theme.S(3), notice.Height - Theme.S(28));
                }
                foreach (KeyValuePair<Rectangle, Color> mark in marks)
                    using (var brush = new SolidBrush(mark.Value))
                        g.FillEllipse(brush, mark.Key);
                foreach (Piece piece in pieces)
                    if (piece.Bounds.IntersectsWith(e.ClipRectangle))
                        TextRenderer.DrawText(g, piece.Text, piece.Font, piece.Bounds, piece.Color,
                            notice.Contains(piece.Bounds) ? NoticeFill : Theme.Bg, Wrap);
            }

            private static Color NoticeFill { get { return Col.Lerp(Theme.Bg, Theme.Warning, Theme.LightMode ? 0.08f : 0.1f); } }
        }
    }
}
