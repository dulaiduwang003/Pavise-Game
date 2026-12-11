using System;
using System.Windows.Forms;

namespace PaviseApp
{
    internal sealed partial class GameConfigurationDialog
    {
        private LibraryDialogButton presetImport, presetExport;

        // 导入导出各一个按钮 和关闭按钮同一排同一样式 不用弹出菜单
        internal void SetPresetActions(Action import, Action export)
        {
            presetImport = PresetButton("LibraryConfigurationPresetImport", Lang.T("lib.portable.import"), 3, import);
            presetExport = PresetButton("LibraryConfigurationPresetExport", Lang.T("lib.portable.export"), 4, export);
            ArrangeDialog();
        }

        private LibraryDialogButton PresetButton(string name, string text, int tab, Action action)
        {
            var button = new LibraryDialogButton(text, false) { Name = name, AccessibleName = text, TabIndex = tab };
            button.Click += delegate { action(); };
            Controls.Add(button);
            return button;
        }

        private void ArrangePresetActions(int left)
        {
            if (presetImport == null || presetExport == null) return;
            int gap = Theme.S(8);
            int width = Math.Max(1, Math.Min(Theme.S(120), (close.Left - left - gap * 2) / 2));
            presetImport.SetBounds(left, close.Top, width, close.Height);
            presetExport.SetBounds(presetImport.Right + gap, close.Top, width, close.Height);
        }
    }
}
