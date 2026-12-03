using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace PaviseApp
{
    internal sealed class FrameGenerationOptionsDialog : Form
    {
        private static readonly int[] Factors = { 1, 2, 3, 4, 6 };
        private readonly string profileId;
        private readonly int savedFactor;
        private readonly Func<int, bool> save;
        private readonly DBPanel body;
        private readonly Label title, game, levels, description, hint, status, retry, rates, error;
        private readonly TierPicker picker;
        private readonly LibraryDialogButton close, cancel, apply;
        private readonly Timer refresh;
        private Rectangle workArea;
        private int footerTop;
        private bool saving;

        internal static DialogResult Show(IWin32Window owner, GameProfile profile, Func<int, bool> save)
        {
            using (var dialog = new FrameGenerationOptionsDialog(profile, save))
            {
                if (owner != null)
                {
                    dialog.workArea = Screen.FromHandle(owner.Handle).WorkingArea;
                    dialog.Arrange();
                }
                return dialog.ShowDialog(owner);
            }
        }

        internal FrameGenerationOptionsDialog(GameProfile profile, Func<int, bool> save)
        {
            if (profile == null) throw new ArgumentNullException("profile");
            if (save == null) throw new ArgumentNullException("save");
            this.save = save;
            profileId = profile.Id;
            savedFactor = FrameGenerationService.IsEnabled(profile) ? FrameGenerationService.MultiplierFor(profile) : 1;
            Name = "FrameGenerationOptionsDialog";
            Text = AccessibleName = Lang.T("lib.framegen");
            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.CenterParent;
            ShowInTaskbar = false;
            MinimizeBox = MaximizeBox = false;
            DoubleBuffered = true;
            BackColor = Theme.Bg;
            ForeColor = Theme.Fg;
            Font = Theme.UI(9f, false);

            title = Caption("Title", Text, 17, true, Theme.Fg);
            game = Caption("Game", profile.Name, 9, true, Theme.Dim);
            game.AutoEllipsis = true;
            close = new LibraryDialogButton("×", false) { Name = "FrameGenerationClose", AccessibleName = Lang.T("dlg.cancel"), DialogResult = DialogResult.Cancel, TabIndex = 3 };
            cancel = new LibraryDialogButton(Lang.T("dlg.cancel"), false) { Name = "FrameGenerationCancel", DialogResult = DialogResult.Cancel, TabIndex = 1 };
            apply = new LibraryDialogButton(Lang.T("dlg.confirm"), true) { Name = "FrameGenerationApply", TabIndex = 2 };
            apply.Click += ApplyChoice;
            AcceptButton = apply;
            CancelButton = cancel;

            body = new DBPanel { Name = "FrameGenerationBody", BackColor = Theme.Bg, AutoScroll = true, TabIndex = 0 };
            Native.Dark(body);
            levels = Caption("Levels", Lang.T("lib.framegen.multiplier"), 11, true, Theme.Fg);
            picker = new TierPicker {
                Name = "FrameGenerationFactor", BackColor = Theme.Bg, AccessibleName = levels.Text,
                Labels = new[] { Lang.T("lib.framegen.options.level.off"), Lang.T("lib.framegen.options.level.default"), "3×", "4×", "6×" },
                StrongSelection = true, WrapChoices = true, TabIndex = 0
            };
            picker.Index = Array.IndexOf(Factors, savedFactor);
            description = Caption("Description", "", 10, true, Theme.Fg);
            hint = Caption("Hint", Lang.T("lib.framegen.options.hint"), 9, false, Theme.Dim);
            status = Caption("Status", "", 10, true, Theme.Fg);
            retry = Caption("Retry", "", 9, false, Theme.Warning);
            rates = Caption("Rates", "", 9, false, Theme.Dim);
            error = Caption("Error", "", 9, true, Theme.Warning);
            picker.IndexChanged = delegate { UpdateChoice(); Arrange(); };
            body.Controls.AddRange(new Control[] { levels, picker, description, hint, status, retry, rates, error });
            Controls.AddRange(new Control[] { title, game, close, body, cancel, apply });

            refresh = new Timer { Interval = 1000 };
            refresh.Tick += delegate { if (ReadRuntime()) Arrange(); };
            workArea = Screen.PrimaryScreen.WorkingArea;
            UpdateChoice();
            ReadRuntime();
            Arrange();
        }

        private static Label Caption(string name, string text, float size, bool bold, Color color)
        {
            return new Label { Name = "FrameGeneration" + name, Text = text, Font = Theme.UI(size, bold),
                ForeColor = color, BackColor = Theme.Bg, UseMnemonic = false, TextAlign = ContentAlignment.MiddleLeft };
        }

        private void UpdateChoice()
        {
            int factor = Factors[picker.Index];
            description.Text = factor == 1 ? Lang.T("lib.framegen.options.off")
                : factor == 2 ? Lang.T("lib.framegen.options.one") : Lang.F("lib.framegen.options.frames", factor - 1);
            picker.AccessibleDescription = description.Text;
            error.Text = "";
        }

        private bool ReadRuntime()
        {
            string key;
            int runtime = FrameGenerationService.StatusFor(profileId);
            switch (runtime)
            {
                case 1: key = "lib.framegen.started"; break;
                case 2: key = "lib.framegen.failed"; break;
                case 3: key = "lib.framegen.paused"; break;
                case FrameGenerationService.Passthrough: key = "lib.framegen.passthrough"; break;
                case FrameGenerationService.PausedAfterPassthrough: key = "lib.framegen.passthrough.paused"; break;
                default: key = savedFactor > 1 ? "lib.framegen.waiting" : "lib.framegen.options.disabled"; break;
            }
            string current = Lang.F("lib.framegen.options.runtime", Lang.T(key));
            if (savedFactor > 1) current += " · " + savedFactor + "×";
            int captured, original, generated;
            string sample = FrameGenerationService.TryGetRates(profileId, out captured, out original, out generated)
                ? Lang.F("lib.framegen.rates", captured, original, generated) : "";
            if (status.Text == current && rates.Text == sample) return false;
            status.Text = current;
            retry.Text = runtime == FrameGenerationService.Passthrough || runtime == FrameGenerationService.PausedAfterPassthrough
                ? Lang.T(savedFactor > 2 ? "lib.framegen.passthrough.lower" : "lib.framegen.passthrough.retry")
                : key == "lib.framegen.failed" ? Lang.T("lib.framegen.retry") : "";
            rates.Text = sample;
            return true;
        }

        private void ApplyChoice(object sender, EventArgs e)
        {
            if (saving) return;
            saving = true;
            try
            {
                if (save(Factors[picker.Index]))
                {
                    DialogResult = DialogResult.OK;
                    Close();
                    return;
                }
            }
            catch (Exception ex) { Logger.Error("FRAMEGEN " + ex.Message); }
            finally { saving = false; }
            error.Text = Lang.T("lib.framegen.save.failed");
            Arrange();
            body.ScrollControlIntoView(error);
        }

        private static int HeightOf(Label label, int width)
        {
            return TextRenderer.MeasureText(label.Text, label.Font, new Size(Math.Max(1, width), int.MaxValue),
                TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix).Height + Theme.S(2);
        }

        private static int Place(Label label, int top, int width)
        {
            label.Visible = label.Text.Length != 0;
            if (label.Text.Length == 0) { label.SetBounds(0, top, width, 0); return top; }
            int height = HeightOf(label, width);
            label.SetBounds(0, top, width, height);
            return top + height;
        }

        private int ArrangeBody(int width)
        {
            int y = Place(levels, 0, width) + Theme.S(8);
            picker.SetBounds(0, y, width, picker.WrappedHeightFor(width));
            y = Place(description, picker.Bottom + Theme.S(10), width);
            y = Place(hint, y + Theme.S(5), width);
            y = Place(status, y + Theme.S(17), width);
            if (retry.Text.Length > 0) y += Theme.S(4);
            y = Place(retry, y, width);
            if (rates.Text.Length > 0) y += Theme.S(4);
            y = Place(rates, y, width);
            if (error.Text.Length > 0) y += Theme.S(10);
            return Place(error, y, width);
        }

        private void Arrange()
        {
            int margin = Theme.S(22);
            int width = Math.Min(Theme.S(550), Math.Max(Theme.S(160), workArea.Width - Theme.S(16)));
            int inner = Math.Max(1, width - 2 * margin);
            int maxHeight = Math.Max(Theme.S(150), workArea.Height - Theme.S(16));
            int closeSize = Theme.S(30);
            int titleWidth = Math.Max(1, inner - closeSize - Theme.S(12));
            title.SetBounds(margin, Theme.S(13), titleWidth, HeightOf(title, titleWidth));
            close.SetBounds(width - margin - closeSize, title.Top, closeSize, closeSize);
            game.SetBounds(margin, title.Bottom + Theme.S(1), inner, Math.Max(game.Font.Height + Theme.S(3), Theme.S(18)));
            int bodyTop = game.Bottom + Theme.S(16);
            int footerHeight = Theme.S(60);
            int maxBody = Math.Max(1, maxHeight - bodyTop - Theme.S(13) - footerHeight);

            Point scroll = body.AutoScrollPosition;
            SuspendLayout();
            body.SuspendLayout();
            try
            {
                body.AutoScrollPosition = Point.Empty;
                int contentHeight = ArrangeBody(inner);
                if (contentHeight > maxBody)
                    contentHeight = ArrangeBody(Math.Max(1, inner - SystemInformation.VerticalScrollBarWidth));
                int bodyHeight = Math.Min(maxBody, contentHeight);
                body.SetBounds(margin, bodyTop, inner, bodyHeight);
                body.AutoScrollMinSize = new Size(0, contentHeight);
                footerTop = body.Bottom + Theme.S(13);
                ClientSize = new Size(width, footerTop + footerHeight);
                int buttonWidth = Math.Min(Theme.S(98), (inner - Theme.S(8)) / 2);
                apply.SetBounds(width - margin - buttonWidth, footerTop + Theme.S(11), buttonWidth, Theme.S(36));
                cancel.SetBounds(apply.Left - Theme.S(8) - buttonWidth, apply.Top, buttonWidth, apply.Height);
            }
            finally { body.ResumeLayout(true); ResumeLayout(true); }
            if (scroll.Y != 0) body.AutoScrollPosition = new Point(0, -scroll.Y);
            if (Visible && Bottom > workArea.Bottom) Top = Math.Max(workArea.Top, workArea.Bottom - Height);
            Invalidate();
        }

        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            if (refresh == null) return;
            if (Visible && ReadRuntime()) Arrange();
            refresh.Enabled = Visible;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && refresh != null) refresh.Dispose();
            base.Dispose(disposing);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using (Pen line = new Pen(Theme.Stroke)) e.Graphics.DrawLine(line, Theme.S(22), footerTop, Width - Theme.S(22), footerTop);
            using (GraphicsPath path = Theme.TechPath(new Rectangle(0, 0, Width - 1, Height - 1), Theme.S(12)))
            using (Pen border = new Pen(Theme.StrokeHi)) e.Graphics.DrawPath(border, path);
        }
    }
}
