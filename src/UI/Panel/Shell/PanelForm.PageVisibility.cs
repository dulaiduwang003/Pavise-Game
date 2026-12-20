using System;
using System.Collections.Generic;

namespace PaviseApp
{
    internal partial class PanelForm
    {
        // 底栏和调优栏的完整排列 超频和设备中断按设置决定是否出现
        private static readonly int[] MainNavOrder = { 0, 1, 10, 2, 4, 11, 6, 8 };
        private static readonly int[] TuningNavOrder = { 2, 4, 5, 11 };
        // 分隔线画在这几项前面 隐藏页面后按实际位置重新计算 不留空位
        private static readonly int[] MainNavGroupStarts = { 2, 6 };

        private Toggle swShowOverclock, swShowInterrupts;

        internal static int[] VisibleNavOrder(int[] full)
        {
            var shown = new List<int>(full.Length);
            foreach (int page in full) if (PageVisibility.Shown(page)) shown.Add(page);
            return shown.ToArray();
        }

        internal static int[] NavDividers(int[] order)
        {
            var dividers = new List<int>();
            foreach (int start in MainNavGroupStarts)
            {
                int slot = Array.IndexOf(order, start);
                if (slot > 0) dividers.Add(slot);
            }
            return dividers.ToArray();
        }

        // 隐藏正在打开的页面时先离开到设置页 再换排列
        private void ApplyPageVisibility()
        {
            if (nav == null || nav.IsDisposed) return;
            if (!PageVisibility.Shown(nav.Selected) || (curPage != null && pages != null && !PageVisibility.Shown(Array.IndexOf(pages, curPage))))
                nav.Select((int)PageId.Settings);
            if (!PageVisibility.Shown(mainReturnPage)) mainReturnPage = (int)PageId.Settings;
            int[] main = VisibleNavOrder(MainNavOrder);
            nav.SetDisplayOrder(main, NavDividers(main));
            if (tuningNav != null && !tuningNav.IsDisposed) tuningNav.SetDisplayOrder(VisibleNavOrder(TuningNavOrder), null);
            LayoutWorkspaceViewport();
        }

        // 设置页开关和 MCP 共用 改完立即显示或隐藏入口 不需要重启
        internal bool SetPageShown(PageId page, bool shown)
        {
            bool saved = PageVisibility.Set(page, shown);
            if (swShowOverclock != null && !swShowOverclock.IsDisposed) swShowOverclock.SetSilently(PageVisibility.Overclock);
            if (swShowInterrupts != null && !swShowInterrupts.IsDisposed) swShowInterrupts.SetSilently(PageVisibility.Interrupts);
            ApplyPageVisibility();
            return saved;
        }

        private void BuildPageVisibilitySettings(System.Windows.Forms.Control scroll)
        {
            swShowOverclock = MakeSwitch(PageVisibility.Overclock, delegate
            {
                if (!SetPageShown(PageId.Graphics, swShowOverclock.Checked)) PaviseDialog.Warn(this, "PAVISE AUTO", Lang.T("env.performance.savefail"));
            });
            swShowOverclock.Name = "SettingsShowOverclockSwitch";
            AddSettingsTile(scroll, "SettingsShowOverclock", Lang.T("set.showoc"), Lang.T("set.showoc.n"), "monitoring", swShowOverclock).Summary = Lang.T("set.showoc.summary");
            swShowInterrupts = MakeSwitch(PageVisibility.Interrupts, delegate
            {
                if (!SetPageShown(PageId.Interrupt, swShowInterrupts.Checked)) PaviseDialog.Warn(this, "PAVISE AUTO", Lang.T("env.performance.savefail"));
            });
            swShowInterrupts.Name = "SettingsShowInterruptsSwitch";
            AddSettingsTile(scroll, "SettingsShowInterrupts", Lang.T("set.showirq"), Lang.T("set.showirq.n"), "monitoring", swShowInterrupts).Summary = Lang.T("set.showirq.summary");
        }
    }
}
