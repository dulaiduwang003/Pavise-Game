using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace PaviseApp
{
    internal sealed class ConfigurationPresetGuideDialog : Form
    {
        private const TextFormatFlags Wrap = TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix;
        private const int WmSetRedraw = 0x000B;
        private const uint RedrawChildren = 0x0001 | 0x0080;
        private static Color AccentInk { get { return Theme.LightMode ? Col.Lerp(Theme.Accent, Theme.Fg, 0.45f) : Theme.Accent; } }

        private readonly Func<ConfigurationPresetPreview[]> readPreviews;
        private readonly Func<ConfigurationPresetPreview, Action<ConfigurationPresetResult>, bool> applyPreview;
        private readonly Label title, intro, sectionTitle, summary;
        private readonly LibraryDialogButton close, apply;
        private readonly GuideViewport viewport;
        private readonly PresetChoice recommended, extreme;
        private readonly Dictionary<ConfigurationPresetEntry, GuideCard> cards = new Dictionary<ConfigurationPresetEntry, GuideCard>();
        private readonly Dictionary<ConfigurationPresetKind, List<GuideCard>> presetCards
            = new Dictionary<ConfigurationPresetKind, List<GuideCard>>();
        private IList<GuideCard> activeCards = new GuideCard[0];
        private ConfigurationPresetKind selectedPreset = ConfigurationPresetKind.Recommended;
        private ConfigurationPresetPreview[] previews;
        private ConfigurationPresetPreview preview;
        private bool readFinished, busy, showingResult;

        internal ConfigurationPresetGuideDialog(Func<ConfigurationPresetPreview[]> readPreviews,
            Func<ConfigurationPresetPreview, Action<ConfigurationPresetResult>, bool> applyPreview)
            : this()
        {
            this.readPreviews = readPreviews;
            this.applyPreview = applyPreview;
            sectionTitle.Text = Lang.T("config.preset.guide.settings");
            foreach (ConfigurationPresetKind kind in ConfigurationPresetCatalog.Presets)
                SetPresetCards(kind, ConfigurationPresetCatalog.Shown(kind).Select(entry =>
                    new ConfigurationPresetItem(entry, null, null, null, entry.Value(kind), ConfigurationPresetItemStatus.Change, null, -1)));
            UpdateContent(UpdatePreview, false);
        }

        internal ConfigurationPresetGuideDialog(ConfigurationPresetResult result, bool undo)
            : this()
        {
            ShowResult(result, undo);
        }

        private ConfigurationPresetGuideDialog()
        {
            Name = "ConfigurationPresetGuide";
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            AutoScaleMode = AutoScaleMode.None;
            ShowInTaskbar = false;
            DoubleBuffered = true;
            BackColor = Theme.Bg;
            KeyPreview = true;
            title = MakeLabel("PresetGuideTitle", Lang.T("config.preset.title"), 15f, true, Theme.Fg);
            intro = MakeLabel("PresetGuideIntro", Lang.T("config.preset.guide.intro"), 9f, false, Theme.Dim);
            sectionTitle = MakeLabel("PresetGuideSection", "", 11f, true, Theme.Fg);
            summary = MakeLabel("PresetGuideSummary", "", 9f, false, Theme.Dim);
            viewport = new GuideViewport { Name = "PresetGuideViewport", TabIndex = 0 };
            recommended = new PresetChoice(ConfigurationPresetKind.Recommended, "PresetGuideRecommended") { TabIndex = 0 };
            extreme = new PresetChoice(ConfigurationPresetKind.Extreme, "PresetGuideExtreme") { TabIndex = 1 };
            close = new LibraryDialogButton(Lang.T("dlg.cancel"), false)
            { Name = "PresetGuideClose", DialogResult = DialogResult.Cancel, TabIndex = 1 };
            apply = new LibraryDialogButton(Lang.T("config.preset.apply"), true)
            { Name = "PresetGuideApply", TabIndex = 2 };

            recommended.Click += delegate { SelectPreset(ConfigurationPresetKind.Recommended); };
            extreme.Click += delegate { SelectPreset(ConfigurationPresetKind.Extreme); };
            apply.Click += delegate { ApplySelected(); };
            title.MouseDown += DragMove;
            intro.MouseDown += DragMove;
            MouseDown += DragMove;
            viewport.Content.Controls.AddRange(new Control[] { recommended, extreme, sectionTitle });
            Controls.AddRange(new Control[] { title, intro, viewport, summary, close, apply });
            CancelButton = close;
            UpdateTitle();
        }

        private void UpdateTitle()
        {
            AccessibleName = Text = title.Text;
            AccessibleDescription = intro.Text;
        }

        protected override void OnLoad(EventArgs e)
        {
            Rectangle area = Owner == null ? Screen.FromPoint(Cursor.Position).WorkingArea : Screen.FromControl(Owner).WorkingArea;
            Rectangle anchor = Owner == null ? area : Owner.Bounds;
            Size = SizeForWorkingArea(area.Size);
            int x = anchor.Left + (anchor.Width - Width) / 2, y = anchor.Top + (anchor.Height - Height) / 2;
            Location = new Point(Math.Max(area.Left, Math.Min(x, area.Right - Width)),
                Math.Max(area.Top, Math.Min(y, area.Bottom - Height)));
            base.OnLoad(e);
            // 入口上的回车不能继续触发应用
            ActiveControl = close;
            if (readPreviews != null) PrepareCards();
        }

        protected override async void OnShown(EventArgs e)
        {
            base.OnShown(e);
            var read = readPreviews;
            if (read == null) return;
            int language = Lang.Effective;
            ConfigurationPresetPreview[] loaded = null;
            try
            {
                loaded = await Task.Run(() =>
                {
                    using (Lang.Override(language)) return read();
                });
            }
            catch (Exception)
            {
                // 保留目标值并显示读取失败
            }
            if (IsDisposed || Disposing) return;
            using (Lang.Override(language))
            {
                UpdateContent(() =>
                {
                    readFinished = true;
                    previews = loaded;
                    if (loaded != null)
                        foreach (ConfigurationPresetPreview item in loaded) SetPresetCards(item.Preset, item.Items);
                    PrepareCards();
                    UpdatePreview();
                }, false);
            }
        }

        internal static Size SizeForWorkingArea(Size area)
        {
            return new Size(Math.Max(1, Math.Min(Theme.S(858), area.Width - Math.Min(Theme.S(28), area.Width / 12))),
                Math.Max(1, Math.Min(Theme.S(746), area.Height - Math.Min(Theme.S(28), area.Height / 12))));
        }

        private void SelectPreset(ConfigurationPresetKind kind)
        {
            if (busy || showingResult || selectedPreset == kind) return;
            selectedPreset = kind;
            UpdateContent(UpdatePreview, true);
        }

        private void UpdatePreview()
        {
            preview = previews == null ? null : Array.Find(previews, item => item.Preset == selectedPreset);
            recommended.SelectCard(selectedPreset == ConfigurationPresetKind.Recommended);
            extreme.SelectCard(selectedPreset == ConfigurationPresetKind.Extreme);

            int changes = preview == null ? 0 : preview.Items.Count(item => item.Status == ConfigurationPresetItemStatus.Change);
            int skipped = preview == null ? 0 : preview.Items.Count(item => item.Status == ConfigurationPresetItemStatus.Skipped);
            summary.Text = preview == null ? (readFinished ? ConfigurationPresetText.ReadFailed : Lang.T("config.preset.guide.reading"))
                : changes != 0 || skipped != 0 ? Lang.F("config.preset.guide.previewCount",
                    ConfigurationPresetCatalog.Name(selectedPreset), changes, skipped)
                : Lang.T("config.preset.noChanges");
            apply.Enabled = changes != 0;

            List<GuideCard> next = presetCards[selectedPreset];
            foreach (GuideCard card in activeCards)
                if (!next.Contains(card)) card.Visible = false;
            activeCards = next;
            foreach (GuideCard card in activeCards)
                card.ShowPreview(selectedPreset, !readFinished);
        }

        private void PrepareCards()
        {
            foreach (GuideCard card in cards.Values)
            {
                card.ShowPreview(selectedPreset, !readFinished);
                card.ArrangeFor(viewport.ContentWidth);
                if (!presetCards[selectedPreset].Contains(card)) CreateHandles(card);
            }
        }

        private static void CreateHandles(Control control)
        {
            // 提前创建隐藏项的句柄，避免首次切换集中创建
            if (control.Handle == IntPtr.Zero) return;
            foreach (Control child in control.Controls) CreateHandles(child);
        }

        private void ApplySelected()
        {
            if (busy || showingResult || preview == null || !apply.Enabled) return;
            busy = true;
            apply.Enabled = close.Enabled = recommended.Enabled = extreme.Enabled = false;
            summary.Text = Lang.T("config.preset.working");
            Arrange();
            if (applyPreview(preview, result => ShowResult(result, false))) return;
            busy = false;
            apply.Enabled = close.Enabled = recommended.Enabled = extreme.Enabled = true;
            summary.Text = Lang.T("config.preset.guide.busy");
            Arrange();
        }

        private void ShowResult(ConfigurationPresetResult result, bool undo)
        {
            if (IsDisposed || Disposing) return;
            UpdateContent(() =>
            {
                busy = false;
                showingResult = true;
                TitleResult(result, undo);
                recommended.Visible = extreme.Visible = apply.Visible = false;
                close.Text = close.AccessibleName = Lang.T("config.preset.guide.close");
                close.Enabled = true;
                var next = new List<GuideCard>();
                foreach (var group in result.Items.GroupBy(item => item.Entry))
                {
                    GuideCard card = CardFor(group.Key);
                    card.ShowResult(group.ToArray(), undo);
                    next.Add(card);
                }
                foreach (GuideCard card in activeCards)
                    if (!next.Contains(card)) card.Visible = false;
                activeCards = next;
            }, true);
            if (Visible) close.Focus();
        }

        private void TitleResult(ConfigurationPresetResult result, bool undo)
        {
            Name = "ConfigurationPresetResult";
            title.Text = Lang.T(undo ? "config.preset.undoResult" : "config.preset.result");
            string preset = ConfigurationPresetCatalog.Name(result.Preset);
            int completed = result.Items.Count(item => item.Status == ConfigurationPresetItemStatus.Applied);
            int skipped = result.Items.Count(item => item.Status == ConfigurationPresetItemStatus.Skipped);
            int failed = result.Items.Count(item => item.Status == ConfigurationPresetItemStatus.Failed);
            intro.Text = Lang.F("config.preset.guide.resultCount", preset, completed, skipped, failed);
            sectionTitle.Text = Lang.T("config.preset.guide.processed");
            summary.Text = !undo && completed != 0 ? Lang.T("config.preset.guide.resume") : "";
            UpdateTitle();
        }

        private GuideCard CardFor(ConfigurationPresetEntry entry)
        {
            GuideCard card;
            if (!cards.TryGetValue(entry, out card))
            {
                card = new GuideCard(entry) { Visible = false };
                cards.Add(entry, card);
                viewport.Content.Controls.Add(card);
            }
            return card;
        }

        private void SetPresetCards(ConfigurationPresetKind kind, IEnumerable<ConfigurationPresetItem> items)
        {
            var next = new List<GuideCard>();
            foreach (var group in items.GroupBy(item => item.Entry))
            {
                GuideCard card = CardFor(group.Key);
                card.SetPreview(kind, group.ToArray());
                next.Add(card);
            }
            presetCards[kind] = next;
        }

        private void UpdateContent(Action update, bool resetScroll)
        {
            IntPtr redraw = viewport.Visible && viewport.IsHandleCreated ? viewport.Handle : IntPtr.Zero;
            if (redraw != IntPtr.Zero) Native.SendMessage(redraw, WmSetRedraw, IntPtr.Zero, IntPtr.Zero);
            SuspendLayout();
            viewport.SuspendLayout();
            viewport.Content.SuspendLayout();
            try
            {
                update();
                Arrange(resetScroll);
                foreach (GuideCard card in activeCards) card.Visible = true;
            }
            finally
            {
                viewport.Content.ResumeLayout(false);
                viewport.ResumeLayout(false);
                ResumeLayout(false);
                if (redraw != IntPtr.Zero)
                {
                    Native.SendMessage(redraw, WmSetRedraw, new IntPtr(1), IntPtr.Zero);
                    Native.RedrawWindow(redraw, IntPtr.Zero, IntPtr.Zero, RedrawChildren);
                }
            }
        }

        protected override void OnClientSizeChanged(EventArgs e)
        {
            base.OnClientSizeChanged(e);
            Arrange();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (busy && e.CloseReason == CloseReason.UserClosing) e.Cancel = true;
            base.OnFormClosing(e);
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

        private void Arrange(bool resetScroll = false)
        {
            if (apply == null || ClientSize.Width < 2 || ClientSize.Height < 2) return;
            int width = ClientSize.Width, height = ClientSize.Height;
            int pad = Math.Min(Theme.S(22), Math.Max(Theme.S(8), width / 30));
            int gap = Theme.S(8), inner = Math.Max(1, width - pad * 2);
            int textLeft = pad + Theme.S(42), headerWidth = Math.Max(1, width - textLeft - pad);
            Place(title, textLeft, pad, headerWidth);
            Place(intro, textLeft, title.Bottom + Theme.S(2), headerWidth);

            int buttonHeight = Theme.S(36);
            int closeWidth = Math.Min(inner / (showingResult ? 1 : 2) - gap, ButtonWidth(close));
            int applyWidth = Math.Min(inner - closeWidth - gap, ButtonWidth(apply));
            int buttonTop = height - pad - buttonHeight;
            int closeRight = width - pad;
            if (!showingResult)
            {
                apply.SetBounds(closeRight - applyWidth, buttonTop, applyWidth, buttonHeight);
                closeRight = apply.Left - gap;
            }
            close.SetBounds(closeRight - closeWidth, buttonTop, closeWidth, buttonHeight);
            int summaryWidth = Math.Max(1, close.Left - pad - gap);
            int summaryHeight = Measure(summary, summaryWidth);
            int footerTop = buttonTop;
            if (summaryHeight <= buttonHeight && summaryWidth >= Theme.S(100))
                summary.SetBounds(pad, buttonTop + (buttonHeight - summaryHeight) / 2, summaryWidth, summaryHeight);
            else
            {
                footerTop = buttonTop - Measure(summary, inner) - gap;
                Place(summary, pad, footerTop, inner);
            }
            int bodyTop = intro.Bottom + Theme.S(18);
            viewport.SetBounds(pad, bodyTop, inner, Math.Max(1, footerTop - bodyTop - Theme.S(14)));
            ArrangeBody(viewport.ContentWidth, resetScroll ? 0 : viewport.Offset);
            Invalidate();
        }

        private void ArrangeBody(int width, int offset)
        {
            int y = 0, gap = Theme.S(10);
            if (!showingResult)
            {
                bool inRow = width >= Theme.S(540);
                int leftWidth = inRow ? (width - gap) / 2 : width;
                int rightWidth = inRow ? width - leftWidth - gap : width;
                int leftHeight = recommended.HeightFor(leftWidth), rightHeight = extreme.HeightFor(rightWidth);
                if (inRow) leftHeight = rightHeight = Math.Max(leftHeight, rightHeight);
                recommended.SetBounds(0, y, leftWidth, leftHeight);
                extreme.SetBounds(inRow ? leftWidth + gap : 0, inRow ? y : recommended.Bottom + gap, rightWidth, rightHeight);
                y = extreme.Bottom + Theme.S(20);
            }
            Place(sectionTitle, Theme.S(2), y, Math.Max(1, width - Theme.S(4)));
            y = sectionTitle.Bottom + gap;
            foreach (GuideCard card in activeCards)
            {
                card.SetBounds(0, y, width, card.ArrangeFor(width));
                y = card.Bottom + gap;
            }
            viewport.SetContentHeight(y, offset);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if (Width < 2 || Height < 2) return;
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle frame = new Rectangle(0, 0, Width - 1, Height - 1);
            using (GraphicsPath path = Theme.TechPath(frame, Theme.S(12)))
            using (var border = new Pen(Theme.StrokeHi))
                g.DrawPath(border, path);
            using (var rule = new Pen(Theme.Stroke))
                g.DrawLine(rule, viewport.Left, viewport.Bottom + Theme.S(6), Width - viewport.Left, viewport.Bottom + Theme.S(6));
            using (var accent = new Pen(Theme.Accent, Math.Max(1, Theme.S(1))))
                g.DrawLine(accent, Theme.S(12), Theme.S(1), Theme.S(84), Theme.S(1));
            PerformanceFeatureIcons.Draw(g, new Rectangle(viewport.Left, title.Top + Theme.S(3), Theme.S(31), Theme.S(31)),
                "PerformancePreset", AccentInk);
        }

        private static Label MakeLabel(string name, string text, float size, bool bold, Color color)
        {
            return new Label { Name = name, Text = text, Font = Theme.UI(size, bold), ForeColor = color,
                BackColor = Color.Transparent, UseMnemonic = false };
        }

        private static int Measure(Label label, int width)
        {
            return string.IsNullOrEmpty(label.Text) ? 0 : Measure(label.Text, label.Font, width);
        }

        private static int Measure(string text, Font font, int width)
        {
            return TextRenderer.MeasureText(text, font, new Size(Math.Max(1, width), int.MaxValue), Wrap).Height;
        }

        private static void Place(Label label, int x, int y, int width)
        {
            label.SetBounds(x, y, width, Measure(label, width));
        }

        private static int ButtonWidth(Button button)
        {
            return Math.Max(Theme.S(92), TextRenderer.MeasureText(button.Text, button.Font).Width + Theme.S(28));
        }

        private sealed class PresetChoice : Button
        {
            private readonly string detail, icon;
            private readonly Font detailFont = Theme.UI(9f, false);
            private readonly Color color;
            private bool selected;

            internal PresetChoice(ConfigurationPresetKind kind, string name)
            {
                bool fast = kind == ConfigurationPresetKind.Extreme;
                Name = name;
                AccessibleName = Text = ConfigurationPresetCatalog.Name(kind);
                AccessibleDescription = detail = Lang.T(fast ? "config.preset.guide.extreme" : "config.preset.guide.recommended");
                icon = fast ? "GmBoost" : "PerformancePreset";
                color = fast ? Theme.Warning : AccentInk;
                Font = Theme.UI(11f, true);
                FlatStyle = FlatStyle.Flat;
                FlatAppearance.BorderSize = 0;
                Cursor = Cursors.Hand;
                SetStyle(ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.OptimizedDoubleBuffer, true);
            }

            internal void SelectCard(bool value)
            {
                if (selected == value) return;
                selected = value;
                Invalidate();
            }

            internal int HeightFor(int width)
            {
                int textWidth = width - Theme.S(73);
                return Math.Max(Theme.S(78), Measure(Text, Font, textWidth) + Measure(detail, detailFont, textWidth) + Theme.S(30));
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                Graphics g = e.Graphics;
                g.Clear(Theme.Bg);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                Color fill = selected ? Col.Lerp(Theme.Card, color, Theme.LightMode ? 0.09f : 0.13f) : Theme.Card;
                DsPaint.TechFrame(g, new Rectangle(0, 0, Width - 1, Height - 1), Theme.S(7), fill, selected ? color : Theme.Stroke);
                PerformanceFeatureIcons.Draw(g, new Rectangle(Theme.S(14), Theme.S(16), Theme.S(26), Theme.S(26)), icon, color);
                int x = Theme.S(48), y = Theme.S(11), available = Math.Max(1, Width - Theme.S(73));
                int heading = Measure(Text, Font, available);
                TextRenderer.DrawText(g, Text, Font, new Rectangle(x, y, available, heading), Theme.Fg, Wrap);
                TextRenderer.DrawText(g, detail, detailFont, new Rectangle(x, y + heading + Theme.S(3), available, Height - y - heading),
                    Theme.Dim, Wrap);
                Rectangle marker = new Rectangle(Width - Theme.S(22), Theme.S(15), Theme.S(10), Theme.S(10));
                using (var pen = new Pen(selected ? color : Theme.StrokeHi))
                    g.DrawEllipse(pen, marker);
                if (selected)
                {
                    using (var brush = new SolidBrush(color)) g.FillEllipse(brush, Rectangle.Inflate(marker, -Theme.S(2), -Theme.S(2)));
                }
                if (Focused && ShowFocusCues && Width > Theme.S(8) && Height > Theme.S(8))
                    ControlPaint.DrawFocusRectangle(g, Rectangle.Inflate(ClientRectangle, -Theme.S(4), -Theme.S(4)), color, fill);
            }
        }

        private sealed class GuideCard : RoundPanel
        {
            private readonly Label heading, restart, what, benefit, cost;
            private readonly List<ValueRow> rows = new List<ValueRow>();
            private readonly Dictionary<ConfigurationPresetKind, IList<ConfigurationPresetItem>> presets
                = new Dictionary<ConfigurationPresetKind, IList<ConfigurationPresetItem>>();
            private readonly ConfigurationPresetEntry entry;
            private readonly string icon;
            private IList<ConfigurationPresetItem> shownItems;
            private bool reading, result;
            private int activeRows, arrangedWidth = -1, arrangedHeight;

            internal GuideCard(ConfigurationPresetEntry entry)
            {
                this.entry = entry;
                Name = "PresetGuideItem_" + entry.Key;
                AccessibleName = entry.Title;
                AccessibleRole = AccessibleRole.Grouping;
                UseBackdrop = false;
                Border = Theme.Stroke;
                icon = entry.Key == ConfigurationPresetCatalog.Power ? "PowerPlanOn"
                    : entry.Key.StartsWith("env.enhance.", StringComparison.Ordinal) ? "EnvPerformanceBundleV1" : entry.Key;
                heading = MakeLabel("PresetGuideItemTitle", entry.Title, 10f, true, Theme.Fg);
                string restartKey = entry.RestartScope == PerformanceRestartScope.SystemRestart ? "system"
                    : entry.RestartScope == PerformanceRestartScope.ProcessRestart ? "process" : "none";
                restart = MakeLabel("PresetGuideRestart", Lang.T("config.preset.restart." + restartKey), 9f,
                    entry.RestartRequired, entry.RestartRequired ? Theme.Warning : Theme.Dim);
                restart.TextAlign = ContentAlignment.TopRight;
                string key = "config.preset.info." + entry.Key;
                what = MakeLabel("PresetGuideWhat", Lang.T(key + ".what"), 9f, false, Theme.Dim);
                benefit = MakeLabel("PresetGuideBenefit", Lang.F("config.preset.guide.benefit", Lang.T(key + ".benefit")), 9f, false, Theme.Fg);
                cost = MakeLabel("PresetGuideCost", Lang.F("config.preset.guide.cost", Lang.T(key + ".cost")), 9f, false, Theme.Fg);
                Controls.AddRange(new Control[] { heading, restart, what, benefit, cost });
            }

            internal void SetPreview(ConfigurationPresetKind kind, IList<ConfigurationPresetItem> items)
            {
                presets[kind] = items;
            }

            internal void ShowPreview(ConfigurationPresetKind kind, bool reading)
            {
                IList<ConfigurationPresetItem> items;
                if (!presets.TryGetValue(kind, out items)) items = presets.Values.First();
                if (items == shownItems && this.reading == reading) return;
                shownItems = items;
                this.reading = reading;
                UpdateRows(items, reading, false);
            }

            internal void ShowResult(IList<ConfigurationPresetItem> items, bool undo)
            {
                result = true;
                what.Visible = benefit.Visible = cost.Visible = false;
                restart.ForeColor = entry.RestartRequired && items.Any(item => item.Status == ConfigurationPresetItemStatus.Applied)
                    ? Theme.Warning : Theme.Dim;
                arrangedWidth = -1;
                UpdateRows(items, false, undo);
            }

            private void UpdateRows(IList<ConfigurationPresetItem> items, bool reading, bool undo)
            {
                while (rows.Count < items.Count)
                {
                    var row = new ValueRow();
                    rows.Add(row);
                    Controls.Add(row);
                }
                for (int i = 0; i < items.Count; i++)
                {
                    if (rows[i].SetItem(items[i], reading, result, undo)) arrangedWidth = -1;
                    rows[i].Visible = true;
                }
                for (int i = items.Count; i < activeRows; i++) rows[i].Visible = false;
                if (activeRows != items.Count) arrangedWidth = -1;
                activeRows = items.Count;
            }

            internal int ArrangeFor(int width)
            {
                if (arrangedWidth == width) return arrangedHeight;
                int pad = Theme.S(12), gap = Theme.S(10), inner = Math.Max(1, width - pad * 2);
                int textStart = pad + Theme.S(26), fullTitleWidth = Math.Max(1, width - pad - textStart);
                int restartWidth = Math.Min(fullTitleWidth, TextRenderer.MeasureText(restart.Text, restart.Font).Width);
                bool inline = fullTitleWidth - restartWidth - gap >= Theme.S(175);
                Place(heading, textStart, pad, inline ? fullTitleWidth - restartWidth - gap : fullTitleWidth);
                restart.TextAlign = inline ? ContentAlignment.TopRight : ContentAlignment.TopLeft;
                Place(restart, inline ? width - pad - restartWidth : textStart, inline ? pad : heading.Bottom + Theme.S(3), restartWidth);
                int y = Math.Max(heading.Bottom, restart.Bottom);
                if (!result)
                {
                    Place(what, pad, y + Theme.S(4), inner);
                    bool columns = inner >= Theme.S(590);
                    int half = columns ? (inner - gap) / 2 : inner;
                    Place(benefit, pad, what.Bottom + Theme.S(5), half);
                    Place(cost, columns ? benefit.Right + gap : pad,
                        columns ? benefit.Top : benefit.Bottom + Theme.S(3), columns ? inner - half - gap : inner);
                    y = Math.Max(benefit.Bottom, cost.Bottom);
                }
                for (int i = 0; i < activeRows; i++)
                {
                    ValueRow row = rows[i];
                    row.SetBounds(pad, y + Theme.S(7), inner, row.ArrangeFor(inner));
                    y = row.Bottom;
                }
                arrangedWidth = width;
                return arrangedHeight = y + pad;
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                base.OnPaint(e);
                PerformanceFeatureIcons.Draw(e.Graphics, new Rectangle(Theme.S(12), heading.Top, Theme.S(20), Theme.S(20)), icon, AccentInk);
            }
        }

        private sealed class ValueRow : DBPanel
        {
            private readonly Label name, oldValue, newValue, status;
            private ConfigurationPresetItem item;
            private bool reading, result, undo;

            internal ValueRow()
            {
                Name = "PresetGuideValues";
                BackColor = Col.Lerp(Theme.Card, Theme.Inset, 0.6f);
                name = MakeLabel("PresetGuideGame", "", 9f, true, Theme.Fg);
                oldValue = MakeLabel("PresetGuideCurrent", "", 9f, false, Theme.Dim);
                newValue = MakeLabel("PresetGuideTarget", "", 9f, true, AccentInk);
                status = MakeLabel("PresetGuideItemStatus", "", 9f, false, Theme.Dim);
                Controls.AddRange(new Control[] { name, oldValue, newValue, status });
            }

            internal bool SetItem(ConfigurationPresetItem item, bool reading, bool result, bool undo)
            {
                if (this.item == item && this.reading == reading && this.result == result && this.undo == undo) return false;
                this.item = item;
                this.reading = reading;
                this.result = result;
                this.undo = undo;
                string oldKey = result ? "before" : "current";
                string newKey = result ? "target" : "new";
                name.Text = item.GameName ?? "";
                string value = reading ? Lang.T("config.preset.guide.reading")
                    : item.CurrentValueLabel ?? PanelForm.ConfigurationPresetValueLabel(item.Entry, item.CurrentValue);
                oldValue.Text = Lang.F("config.preset.guide." + oldKey, value);
                newValue.Text = Lang.F("config.preset.guide." + newKey, PanelForm.ConfigurationPresetValueLabel(item.Entry, item.TargetValue));
                string statusKey = StatusKey(item.Status, undo);
                string text = statusKey == null ? null : Lang.T("config.preset.status." + statusKey);
                status.Text = string.IsNullOrEmpty(item.Detail) ? text ?? "" : text == null ? item.Detail : text + " · " + item.Detail;
                status.ForeColor = item.Status == ConfigurationPresetItemStatus.Skipped || item.Status == ConfigurationPresetItemStatus.Failed
                    ? Theme.Warning : Theme.Dim;
                return true;
            }

            private static string StatusKey(ConfigurationPresetItemStatus state, bool undo)
            {
                switch (state)
                {
                case ConfigurationPresetItemStatus.Applied: return undo ? "restored" : "applied";
                case ConfigurationPresetItemStatus.Failed: return "failed";
                case ConfigurationPresetItemStatus.Skipped: return "skipped";
                case ConfigurationPresetItemStatus.Unchanged: return "unchanged";
                default: return null;
                }
            }

            internal int ArrangeFor(int width)
            {
                int pad = Theme.S(8), gap = Theme.S(10), inner = Math.Max(1, width - pad * 2);
                int half = Math.Max(1, (inner - gap) / 2);
                Place(name, pad, Theme.S(5), inner);
                int y = name.Bottom + (name.Height == 0 ? 0 : Theme.S(3));
                Place(oldValue, pad, y, half);
                Place(newValue, oldValue.Right + gap, y, Math.Max(1, inner - half - gap));
                Place(status, pad, Math.Max(oldValue.Bottom, newValue.Bottom) + (status.Text.Length == 0 ? 0 : Theme.S(3)), inner);
                return status.Bottom + Theme.S(5);
            }
        }

        internal sealed class GuideViewport : DBPanel
        {
            internal readonly DBPanel Content;
            private readonly TechListScrollHost.ScrollRail rail;
            private int contentHeight;

            internal int Offset { get { return -Content.Top; } }
            internal int MaximumOffset { get { return Math.Max(0, contentHeight - Height); } }
            internal int ContentWidth { get { return Math.Max(1, Width - TechListScrollHost.RailWidth); } }

            internal GuideViewport()
            {
                BackColor = Theme.Bg;
                Content = new DBPanel { Name = "PresetGuideContent", BackColor = Theme.Bg };
                rail = new TechListScrollHost.ScrollRail(() => Height, () => MaximumOffset, () => Offset, ScrollTo, ScrollWheel)
                { Name = "PresetGuideScrollRail", BackColor = Theme.Bg };
                Controls.AddRange(new Control[] { Content, rail });
                rail.BringToFront();
            }

            internal void SetContentHeight(int height, int offset)
            {
                contentHeight = height;
                rail.SetBounds(ContentWidth, 0, TechListScrollHost.RailWidth, Height);
                Content.Size = new Size(ContentWidth, height);
                rail.Visible = MaximumOffset > 0;
                ScrollTo(offset);
            }

            internal void ScrollTo(int offset)
            {
                Content.Top = -Math.Max(0, Math.Min(MaximumOffset, offset));
                rail.Invalidate();
            }

            internal void ScrollWheel(MouseEventArgs e)
            {
                int lines = SystemInformation.MouseWheelScrollLines;
                int distance = lines < 0 ? Height : lines * Theme.S(17);
                if (distance != 0) ScrollTo(Offset - e.Delta * distance / 120);
                HandledMouseEventArgs handled = e as HandledMouseEventArgs;
                if (handled != null) handled.Handled = true;
            }
        }
    }
}
