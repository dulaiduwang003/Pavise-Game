using System;
using System.Drawing;
using System.Windows.Forms;

namespace PaviseApp
{
    internal partial class PanelForm
    {
        private ConfigurationPresetCard configurationPresetCard;

        private void BuildConfigurationPresetCard(Control parent)
        {
            configurationPresetCard = new ConfigurationPresetCard(OpenConfigurationPreset, UndoConfigurationPreset);
            parent.Controls.Add(configurationPresetCard);
            automationSync.Add(SyncConfigurationPresetCard);
        }

        private bool ConfigurationPresetActionsAllowed
        {
            get { return !IsDisposed && !Disposing && !runtimeShutdownBusy && wipeBusy == 0; }
        }

        private void SyncConfigurationPresetCard()
        {
            if (configurationPresetCard == null || configurationPresetCard.IsDisposed) return;
            configurationPresetCard.SetState(ConfigurationPresetActionsAllowed, ConfigurationPresets.IsBusy, ConfigurationPresets.CanUndo);
        }

        private void OpenConfigurationPreset()
        {
            if (!ConfigurationPresetActionsAllowed || ConfigurationPresets.IsBusy) return;
            using (var guide = new ConfigurationPresetGuideDialog(ConfigurationPresets.PreviewGuide, ApplyConfigurationPreset))
                guide.ShowDialog(this);
        }

        private bool ApplyConfigurationPreset(ConfigurationPresetPreview preview, Action<ConfigurationPresetResult> completed)
        {
            if (!ConfigurationPresetActionsAllowed) return false;
            bool started = ConfigurationPresets.Apply(preview, result =>
            {
                RefreshConfigurationPresetSettings(result);
                completed(result);
            });
            SyncConfigurationPresetCard();
            return started;
        }

        private void UndoConfigurationPreset()
        {
            if (!ConfigurationPresetActionsAllowed || !ConfigurationPresets.CanUndo) return;
            ConfigurationPresets.Undo(result =>
            {
                if (!ConfigurationPresetActionsAllowed) return;
                RefreshConfigurationPresetSettings(result);
                using (var guide = new ConfigurationPresetGuideDialog(result, true)) guide.ShowDialog(this);
            });
            SyncConfigurationPresetCard();
        }

        private void RefreshConfigurationPresetSettings(ConfigurationPresetResult result)
        {
            if (IsDisposed || Disposing) return;
            SyncConfigurationPresetCard();
            RefreshEnvironmentStateAsync();
            RefreshPerformanceEnvironmentObservation();
            foreach (ConfigurationPresetItem item in result.Items)
            {
                if (item.GameId == null || (item.Status != ConfigurationPresetItemStatus.Applied
                    && item.Status != ConfigurationPresetItemStatus.Failed)) continue;
                RefreshGames();
                break;
            }
        }

        private sealed class ConfigurationPresetCard : RoundPanel
        {
            private readonly Label title, description;
            private readonly PerformanceActionButton open, undo;
            private readonly PerformanceActionButton[] buttons;

            internal ConfigurationPresetCard(Action select, Action undoLast)
            {
                Name = "ConfigurationPresetCard";
                AccessibleName = Lang.T("config.preset.title");
                AccessibleRole = AccessibleRole.Grouping;
                AccentEdge = true;
                Border = Theme.Stroke;
                title = new Label { Text = AccessibleName, Font = Theme.UI(12.5f, true), ForeColor = Theme.Fg, BackColor = Color.Transparent };
                description = new Label { Text = Lang.T("config.preset.intro"), Font = Theme.UI(9f, false), ForeColor = Theme.Dim, BackColor = Color.Transparent };
                open = new PerformanceActionButton(Lang.T("config.preset.guide.open"))
                { Name = "OpenConfigurationPresetGuide", Kind = BtnKind.Primary, TabIndex = 0 };
                undo = new PerformanceActionButton(Lang.T("config.preset.undo"))
                { Name = "ConfigurationPresetUndo", TabIndex = 1, Enabled = false };
                open.Click += delegate { select(); };
                undo.Click += delegate { undoLast(); };
                buttons = new[] { open, undo };
                Controls.AddRange(new Control[] { title, description, open, undo });
                LayoutCard();
            }

            internal void SetState(bool allowed, bool busy, bool canUndo)
            {
                open.Enabled = allowed && !busy;
                undo.Enabled = allowed && !busy && canUndo;
                string text = Lang.T(busy ? "config.preset.working" : "config.preset.intro");
                if (description.Text == text) return;
                description.Text = text;
                LayoutCard();
            }

            protected override void OnSizeChanged(EventArgs e)
            {
                base.OnSizeChanged(e);
                if (buttons != null) LayoutCard();
            }

            private int artwork;

            protected override void OnPaint(PaintEventArgs e)
            {
                base.OnPaint(e);
                if (artwork <= 0) return;
                var g = e.Graphics;
                var state = g.Save();
                g.TranslateTransform(Theme.S(2), (Height - Theme.S(78)) / 2);
                var rect = new Rectangle(0, 0, artwork, Theme.S(78));
                g.SetClip(rect, System.Drawing.Drawing2D.CombineMode.Intersect);
                IrqArt.Board(g, rect.Size, "tuning");
                g.Restore(state);
            }

            private void LayoutCard()
            {
                int pad = Theme.S(16), gap = Theme.S(8), buttonHeight = Theme.S(36);
                int width = Math.Max(1, ClientSize.Width - pad * 2);
                int buttonsWidth = -gap;
                foreach (var button in buttons)
                {
                    button.Width = Math.Max(Theme.S(102), TextRenderer.MeasureText(button.Text, Theme.UI(9f, true)).Width + Theme.S(28));
                    buttonsWidth += button.Width + gap;
                }
                int room = width - buttonsWidth - Theme.S(265);
                artwork = room >= Theme.S(140) ? Theme.S(134) : 0;
                bool inline = room >= 0;
                int x = inline ? pad + width - buttonsWidth : pad;
                int textX = pad + artwork;
                int textWidth = Math.Max(1, inline ? x - gap * 2 - textX : width);
                int detailHeight = TextRenderer.MeasureText(description.Text, description.Font, new Size(textWidth, int.MaxValue),
                    TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix).Height;
                int caption = Theme.S(25) + detailHeight;
                int header = Math.Max(Theme.S(82), caption + pad * 2);
                title.SetBounds(textX, (header - caption) / 2, textWidth, Theme.S(24));
                description.SetBounds(textX, title.Bottom + Theme.S(1), textWidth, detailHeight);
                int y = inline ? (header - buttonHeight) / 2 : header - gap;
                foreach (var button in buttons)
                {
                    if (!inline && x != pad && x + button.Width > pad + width) { x = pad; y += buttonHeight + gap; }
                    button.SetBounds(x, y, Math.Min(button.Width, width), buttonHeight);
                    x = button.Right + gap;
                }
                Height = inline ? header : y + buttonHeight + pad;
            }
        }
    }
}
