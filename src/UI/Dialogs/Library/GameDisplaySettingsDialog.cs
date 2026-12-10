using System;
using System.Drawing;
using System.Globalization;
using System.Windows.Forms;

namespace PaviseApp
{
    internal sealed class GameDisplaySettingsDialog : Form
    {
        private readonly ComboBox resolution, refresh, hdr;
        private readonly Label status;
        private readonly GameDisplayPolicy original;
        private readonly GameDisplayCapabilities capabilities;
        private readonly Func<string, string, string, bool> save;
        private readonly string keep = Lang.T("lib.display.keep");

        internal GameDisplaySettingsDialog(GameDisplayPolicy original, GameDisplayCapabilities capabilities,
            Func<string, string, string, bool> save)
        {
            this.original = original;
            this.capabilities = capabilities;
            this.save = save;

            Name = "GameDisplaySettingsDialog";
            Text = Lang.T("lib.display.title");
            ShowInTaskbar = MinimizeBox = MaximizeBox = false;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            AutoScaleMode = AutoScaleMode.None;
            ClientSize = new Size(Theme.S(485), Theme.S(291));
            BackColor = Theme.Bg;
            ForeColor = Theme.Fg;
            Font = Theme.UI(9f, false);

            int margin = Theme.S(20);
            status = MakeLabel(StatusText());
            status.SetBounds(margin, Theme.S(16), ClientSize.Width - 2 * margin, Theme.S(60));
            Controls.Add(status);
            resolution = MakeRow("lib.display.resolution", "gameDisplayResolution", 86, true);
            refresh = MakeRow("lib.display.refresh", "gameDisplayRefresh", 126, true);
            hdr = MakeRow("lib.display.hdr", "gameDisplayHdr", 166, false);
            resolution.Items.Add(keep);
            foreach (string value in capabilities.Resolutions) resolution.Items.Add(value);
            resolution.Text = DisplayValue(original.Resolution);
            FillRefresh(DisplayValue(original.Refresh));
            resolution.TextChanged += delegate { FillRefresh(refresh.Text); };
            hdr.Items.AddRange(new[] { keep, Lang.T("lib.display.on"), Lang.T("lib.display.off") });
            hdr.SelectedIndex = original.Hdr == "on" ? 1 : original.Hdr == "off" ? 2 : 0;

            var cancel = new LibraryDialogButton(Lang.T("lib.display.cancel"), false) { DialogResult = DialogResult.Cancel };
            var accept = new LibraryDialogButton(Lang.T("lib.display.save"), true);
            cancel.SetBounds(ClientSize.Width - margin - Theme.S(105), Theme.S(231), Theme.S(105), Theme.S(36));
            accept.SetBounds(cancel.Left - Theme.S(112), cancel.Top, Theme.S(104), cancel.Height);
            accept.Click += delegate { Save(); };
            Controls.Add(accept);
            Controls.Add(cancel);
            AcceptButton = accept;
            CancelButton = cancel;
        }

        private Label MakeLabel(string text)
        {
            return new Label { Text = text, ForeColor = Theme.Fg, UseMnemonic = false };
        }

        private ComboBox MakeRow(string key, string name, int top, bool editable)
        {
            var label = MakeLabel(Lang.T(key));
            label.TextAlign = ContentAlignment.MiddleLeft;
            label.SetBounds(Theme.S(20), Theme.S(top), Theme.S(160), Theme.S(28));
            Controls.Add(label);
            var input = new ComboBox
            {
                Name = name, AccessibleName = label.Text, BackColor = Theme.Card, ForeColor = Theme.Fg,
                DropDownStyle = editable ? ComboBoxStyle.DropDown : ComboBoxStyle.DropDownList
            };
            input.SetBounds(label.Right + Theme.S(10), label.Top, ClientSize.Width - label.Right - Theme.S(30), label.Height);
            Controls.Add(input);
            return input;
        }

        private string StatusText()
        {
            if (capabilities.State != "available")
                return Lang.T(capabilities.State == "unavailable" ? "lib.display.ambiguous" : "lib.display.noWindow");
            string name = string.IsNullOrWhiteSpace(capabilities.Monitor) ? Lang.T("lib.display.unnamed") : capabilities.Monitor;
            string text = Lang.F("lib.display.target", name);
            if (capabilities.CurrentResolution != null)
                text += "\r\n" + capabilities.CurrentResolution + " · " + capabilities.CurrentRefresh + " Hz";
            if (capabilities.HdrSupported == false) text += "\r\n" + Lang.T("lib.display.hdrUnsupported");
            return text;
        }

        private void FillRefresh(string value)
        {
            refresh.BeginUpdate();
            refresh.Items.Clear();
            refresh.Items.Add(keep);
            string selected = GameDisplayPolicy.Canonical(GameDisplayPolicy.ResolutionKey, Value(resolution.Text));
            string size = string.IsNullOrEmpty(selected) || selected == GameDisplayPolicy.Unchanged ? capabilities.CurrentResolution : selected;
            System.Collections.Generic.SortedSet<int> rates;
            if (size != null && capabilities.RatesByResolution.TryGetValue(size, out rates))
                foreach (int rate in rates) refresh.Items.Add(rate.ToString(CultureInfo.InvariantCulture));
            refresh.Text = value;
            refresh.EndUpdate();
        }

        private string DisplayValue(string value) { return value == GameDisplayPolicy.Unchanged ? keep : value; }
        private string Value(string text) { return text == keep ? GameDisplayPolicy.Unchanged : text; }

        private void Save()
        {
            string size = GameDisplayPolicy.Canonical(GameDisplayPolicy.ResolutionKey, Value(resolution.Text));
            string hz = GameDisplayPolicy.Canonical(GameDisplayPolicy.RefreshKey, Value(refresh.Text));
            if (size == null || hz == null)
            {
                status.Text = Lang.T("lib.display.invalid");
                return;
            }
            string colorMode = hdr.SelectedIndex == 1 ? "on" : hdr.SelectedIndex == 2 ? "off" : GameDisplayPolicy.Unchanged;
            size = size == original.Resolution ? null : size;
            hz = hz == original.Refresh ? null : hz;
            colorMode = colorMode == original.Hdr ? null : colorMode;
            if ((hz != null || size != null || colorMode != null) && !save(hz, size, colorMode))
            {
                status.Text = Lang.T("lib.display.failed");
                return;
            }
            DialogResult = DialogResult.OK;
            Close();
        }
    }
}
