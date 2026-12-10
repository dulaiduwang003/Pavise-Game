using System;
using System.Drawing;
using System.Windows.Forms;

namespace PaviseApp
{
    internal sealed partial class GameConfigurationDialog
    {
        private LibraryDialogButton presetActions;

        internal void SetPresetActions(Action import, Action export)
        {
            presetActions = new LibraryDialogButton(Lang.T("lib.portable.title") + " ▾", false)
            {
                Name = "LibraryConfigurationPresets",
                AccessibleName = Lang.T("lib.portable.title"),
                TabIndex = 3
            };
            presetActions.Click += delegate
            {
                var menu = new ContextMenuStrip { Font = Theme.UI(9f, false) };
                menu.Items.Add(Lang.T("lib.portable.import"), null, delegate { import(); });
                menu.Items.Add(Lang.T("lib.portable.export"), null, delegate { export(); });
                menu.Closed += delegate { menu.Dispose(); };
                menu.Show(presetActions, new Point(0, presetActions.Height));
            };
            Controls.Add(presetActions);
            ArrangeDialog();
        }

        private void ArrangePresetActions(int left)
        {
            if (presetActions == null) return;
            int available = Math.Max(1, close.Left - left - Theme.S(8));
            presetActions.SetBounds(left, close.Top, Math.Min(Theme.S(172), available), close.Height);
        }
    }
}
