using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Windows.Forms;

namespace PaviseApp
{
    // 和游戏库其他弹窗同一套无边框科技框 分辨率和刷新率都从屏幕支持的模式里选
    internal sealed class GameDisplaySettingsDialog : Form
    {
        private const int DialogWidth = 520, Margin = 26, LabelWidth = 150, RowHeight = 34, RowGap = 12;
        private readonly TechSelect resolutionPick, refreshPick, hdr;
        private readonly Label status;
        private readonly LibraryDialogButton accept, cancel;
        private readonly GameDisplayPolicy original;
        private readonly GameDisplayCapabilities capabilities;
        private readonly Func<string, string, string, bool> save;
        private readonly string keep = Lang.T("lib.display.keep");
        private string[] refreshValues = new string[0];

        internal GameDisplaySettingsDialog(GameDisplayPolicy original, GameDisplayCapabilities capabilities,
            Func<string, string, string, bool> save)
        {
            this.original = original;
            this.capabilities = capabilities;
            this.save = save;

            Name = "GameDisplaySettingsDialog";
            Text = Lang.T("lib.display.title");
            AccessibleName = Text;
            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.CenterParent;
            ShowInTaskbar = MinimizeBox = MaximizeBox = false;
            BackColor = Theme.Bg;
            ForeColor = Theme.Fg;
            Font = Theme.UI(9f, false);
            DoubleBuffered = true;

            int width = Theme.S(DialogWidth), left = Theme.S(Margin), inner = width - left * 2;
            Label kicker = MakeLabel("DISPLAY", Theme.Mono(7.3f), Theme.Accent);
            kicker.SetBounds(left, Theme.S(21), inner, Theme.S(19));
            Label title = MakeLabel(Text, Theme.UI(15f, true), Theme.Fg);
            title.SetBounds(left, Theme.S(46), inner, Theme.S(34));
            string statusText = StatusText();
            int statusHeight = TextRenderer.MeasureText(statusText, Theme.UI(9f, false), new Size(inner, int.MaxValue), TextFormatFlags.WordBreak).Height + Theme.S(6);
            status = MakeLabel(statusText, Theme.UI(9f, false), Theme.Dim);
            status.SetBounds(left, Theme.S(88), inner, statusHeight);
            Controls.AddRange(new Control[] { kicker, title, status });

            int top = status.Bottom + Theme.S(18);
            resolutionPick = AddSelect("lib.display.resolution", "gameDisplayResolution", top, 0);
                var sizes = new List<string> { keep };
                var modes = new List<string>(capabilities.Resolutions);
                modes.Sort((a, c) => Pixels(c).CompareTo(Pixels(a)));
                sizes.AddRange(modes);
                if (original.Resolution != GameDisplayPolicy.Unchanged && !sizes.Contains(original.Resolution)) sizes.Add(original.Resolution);
                resolutionPick.SetItems(sizes.ToArray());
                resolutionPick.SetSilently(Math.Max(0, sizes.IndexOf(DisplayValue(original.Resolution))));
                top += Theme.S(RowHeight + RowGap);
                refreshPick = AddSelect("lib.display.refresh", "gameDisplayRefresh", top, 1);
                FillRefresh(DisplayValue(original.Refresh));
            resolutionPick.SelectionChanged += delegate { FillRefresh(refreshPick.SelectedText); };
            top += Theme.S(RowHeight + RowGap);
            hdr = AddSelect("lib.display.hdr", "gameDisplayHdr", top, 2);
            hdr.SetItems(new[] { keep, Lang.T("lib.display.on"), Lang.T("lib.display.off") });
            hdr.SetSilently(original.Hdr == "on" ? 1 : original.Hdr == "off" ? 2 : 0);
            top += Theme.S(RowHeight) + Theme.S(32);

            int buttonHeight = Theme.S(40), buttonWidth = Theme.S(120), gap = Theme.S(12);
            cancel = new LibraryDialogButton(Lang.T("lib.display.cancel"), false) { DialogResult = DialogResult.Cancel, TabIndex = 4 };
            accept = new LibraryDialogButton(Lang.T("lib.display.save"), true) { TabIndex = 3 };
            cancel.SetBounds(width - left - buttonWidth, top, buttonWidth, buttonHeight);
            accept.SetBounds(cancel.Left - gap - buttonWidth, top, buttonWidth, buttonHeight);
            accept.Click += delegate { Save(); };
            Controls.Add(accept);
            Controls.Add(cancel);
            AcceptButton = accept;
            CancelButton = cancel;
            ClientSize = new Size(width, top + buttonHeight + Theme.S(24));
        }

        private static Label MakeLabel(string text, Font font, Color color)
        {
            return new Label { Text = text, Font = font, ForeColor = color, BackColor = Color.Transparent, UseMnemonic = false, UseCompatibleTextRendering = false };
        }

        private Label AddRowLabel(string key, int top)
        {
            Label label = MakeLabel(Lang.T(key), Theme.UI(9.2f, true), Theme.Fg);
            label.TextAlign = ContentAlignment.MiddleLeft;
            label.SetBounds(Theme.S(Margin), top, Theme.S(LabelWidth), Theme.S(RowHeight));
            Controls.Add(label);
            return label;
        }

        private TechSelect AddSelect(string key, string name, int top, int tab)
        {
            Label label = AddRowLabel(key, top);
            var select = new TechSelect { Name = name, AccessibleName = label.Text, TabIndex = tab, VisibleItemLimit = 8 };
            select.SetBounds(label.Right, top, Theme.S(DialogWidth - Margin) - label.Right, Theme.S(RowHeight));
            Controls.Add(select);
            return select;
        }

        private string StatusText()
        {
            if (capabilities.State != "available" && capabilities.State != "preview")
                return Lang.T(capabilities.State == "unavailable" ? "lib.display.ambiguous" : "lib.display.noWindow");
            string name = string.IsNullOrWhiteSpace(capabilities.Monitor) ? Lang.T("lib.display.unnamed") : capabilities.Monitor;
            string text = Lang.F(capabilities.State == "preview" ? "lib.display.preview" : "lib.display.target", name);
            if (capabilities.CurrentResolution != null)
                text += "\r\n" + capabilities.CurrentResolution + " · " + capabilities.CurrentRefresh + " Hz";
            if (capabilities.HdrSupported == false) text += "\r\n" + Lang.T("lib.display.hdrUnsupported");
            return text;
        }

        private void FillRefresh(string value)
        {
            var rates = new List<string> { keep };
            string selected = GameDisplayPolicy.Canonical(GameDisplayPolicy.ResolutionKey, Value(resolutionPick.SelectedText));
            string size = string.IsNullOrEmpty(selected) || selected == GameDisplayPolicy.Unchanged ? capabilities.CurrentResolution : selected;
            SortedSet<int> known;
            if (size != null && capabilities.RatesByResolution.TryGetValue(size, out known))
                foreach (int rate in known) rates.Add(rate.ToString(CultureInfo.InvariantCulture));
            if (value != null && value != keep && !rates.Contains(value)) rates.Add(value);
            refreshValues = rates.ToArray();
            refreshPick.SetItems(refreshValues);
            refreshPick.SetSilently(Math.Max(0, rates.IndexOf(value ?? keep)));
        }

        // 按像素数从大到小 文本排序会把 800x600 排到 1920x1080 后面
        private static long Pixels(string size)
        {
            string[] parts = (size ?? "").Split('x', 'X', '\u00d7');
            long w, h;
            return parts.Length == 2 && long.TryParse(parts[0].Trim(), out w) && long.TryParse(parts[1].Trim(), out h) ? w * h : 0;
        }

        private string DisplayValue(string value) { return value == GameDisplayPolicy.Unchanged ? keep : value; }
        private string Value(string text) { return string.IsNullOrWhiteSpace(text) || text == keep ? GameDisplayPolicy.Unchanged : text.Trim(); }

        private void Save()
        {
            string size = GameDisplayPolicy.Canonical(GameDisplayPolicy.ResolutionKey, Value(resolutionPick.SelectedText));
            string hz = GameDisplayPolicy.Canonical(GameDisplayPolicy.RefreshKey, Value(refreshPick.SelectedText));
            if (size == null || hz == null)
            {
                SetStatus(Lang.T("lib.display.invalid"), true);
                return;
            }
            string colorMode = hdr.SelectedIndex == 1 ? "on" : hdr.SelectedIndex == 2 ? "off" : GameDisplayPolicy.Unchanged;
            size = size == original.Resolution ? null : size;
            hz = hz == original.Refresh ? null : hz;
            colorMode = colorMode == original.Hdr ? null : colorMode;
            if ((hz != null || size != null || colorMode != null) && !save(hz, size, colorMode))
            {
                SetStatus(Lang.T("lib.display.failed"), true);
                return;
            }
            DialogResult = DialogResult.OK;
            Close();
        }

        private void SetStatus(string text, bool warning)
        {
            status.Text = text;
            status.ForeColor = warning ? Theme.Warning : Theme.Dim;
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            resolutionPick.Focus();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Graphics graphics = e.Graphics;
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle r = new Rectangle(0, 0, Width - 1, Height - 1);
            using (GraphicsPath path = Theme.TechPath(r, Theme.S(12)))
            using (Pen pen = new Pen(Theme.StrokeHi))
                graphics.DrawPath(pen, path);
            using (Pen accentPen = new Pen(Theme.Accent, Math.Max(1, Theme.S(2))))
            {
                graphics.DrawLine(accentPen, Theme.S(1), Theme.S(1), Theme.S(116), Theme.S(1));
                graphics.DrawLine(accentPen, Width - Theme.S(13), Theme.S(1), Width - Theme.S(1), Theme.S(13));
            }
            int line = accept.Top - Theme.S(14);
            using (Pen divider = new Pen(Theme.Stroke))
                graphics.DrawLine(divider, Theme.S(Margin), line, Width - Theme.S(Margin), line);
        }
    }
}
