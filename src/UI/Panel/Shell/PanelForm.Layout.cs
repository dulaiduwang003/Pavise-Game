using System;
using System.Collections.Generic;
using System.Drawing;
using System.Threading;
using System.Windows.Forms;

namespace PaviseApp
{
    internal partial class PanelForm : Form
    {
        private void LayoutAboutViewport()
        {
            if (aboutArranging || pageAbout == null || aboutHeroPanel == null || aboutIdentityPanel == null || aboutReleasePanel == null || aboutHeroPanel.IsDisposed || aboutViewport == pageAbout.ClientSize)
            {
                return;
            }
            aboutArranging = true;
            pageAbout.SuspendLayout();
            Point scroll = new Point(0, Math.Max(0, -pageAbout.AutoScrollPosition.Y));
            try
            {
                pageAbout.AutoScrollPosition = Point.Empty;
                pageAbout.AutoScrollMinSize = Size.Empty;
                pageAbout.AutoScroll = false;
                for (int pass = 0; pass < 2; pass++)
                {
                    int inset = Theme.S(12), gap = Theme.S(12), top = Theme.S(aboutContentTop);
                    int width = Math.Max(1, pageAbout.ClientSize.Width - inset * 2);
                    bool twoColumns = width >= Theme.S(700);
                    int identityWidth = twoColumns ? (width - gap) / 2 : width;
                    int releaseWidth = twoColumns ? width - gap - identityWidth : width;
                    int identityHeight = LayoutAboutIdentity(identityWidth);
                    int releaseHeight = LayoutAboutRelease(releaseWidth, 0);
                    int detailsHeight = twoColumns ? Math.Max(identityHeight, releaseHeight) : identityHeight + gap + releaseHeight;
                    int heroHeight = LayoutAboutHero(width);
                    int detailsTop = top + heroHeight + gap;
                    int requiredHeight = detailsTop + detailsHeight + Theme.S(8);
                    bool overflow = requiredHeight > pageAbout.ClientSize.Height;
                    int cardHeight = twoColumns ? Math.Max(detailsHeight, pageAbout.ClientSize.Height - detailsTop - Theme.S(8)) : 0;
                    aboutHeroPanel.SetBounds(inset, top, width, heroHeight);
                    aboutIdentityPanel.SetBounds(inset, detailsTop, identityWidth, twoColumns ? cardHeight : identityHeight);
                    aboutReleasePanel.SetBounds(twoColumns ? inset + identityWidth + gap : inset,
                        twoColumns ? detailsTop : detailsTop + identityHeight + gap, releaseWidth, twoColumns ? cardHeight : releaseHeight);
                    LayoutAboutIdentity(identityWidth);
                    LayoutAboutRelease(releaseWidth, aboutReleasePanel.Height);
                    int previousWidth = pageAbout.ClientSize.Width;
                    pageAbout.AutoScrollMargin = Size.Empty;
                    pageAbout.AutoScrollMinSize = overflow ? new Size(0, requiredHeight) : Size.Empty;
                    pageAbout.AutoScroll = overflow;
                    if (pageAbout.ClientSize.Width == previousWidth) break;
                }
                if (pageAbout.AutoScroll) pageAbout.AutoScrollPosition = scroll;
                aboutViewport = pageAbout.ClientSize;
            }
            finally
            {
                pageAbout.ResumeLayout(true);
                aboutArranging = false;
            }
        }
        private int LayoutAboutHero(int width)
        {
            bool inlineMetrics = width >= Theme.S(780);
            int textLeft = Theme.S(width < Theme.S(500) ? 100 : 132);
            int metricGap = Theme.S(10);
            int metricWidth = inlineMetrics ? Theme.S(112) : Math.Max(1, (width - Theme.S(40) - metricGap * 2) / 3);
            int metricLeft = inlineMetrics ? width - Theme.S(20) - metricWidth * 3 - metricGap * 2 : Theme.S(20);
            int textWidth = Math.Max(1, (inlineMetrics ? metricLeft - Theme.S(12) : width - Theme.S(20)) - textLeft);
            int iconSize = Theme.S(width < Theme.S(500) ? 64 : 84);
            aboutIcon.SetBounds(Theme.S(20), Theme.S(20), iconSize, iconSize);
            aboutHeroLabels[0].SetBounds(textLeft, Theme.S(10), textWidth, Theme.S(18));
            aboutHeroLabels[1].Font = Theme.UI(textWidth < Theme.S(280) ? 21f : 24f, true);
            aboutHeroLabels[1].SetBounds(textLeft, Theme.S(28), textWidth, Math.Max(Theme.S(38), AboutTextHeight(aboutHeroLabels[1], textWidth)));
            aboutHeroLabels[2].SetBounds(textLeft, aboutHeroLabels[1].Bottom + Theme.S(2), textWidth, Theme.S(20));
            int descriptionHeight = Math.Max(Theme.S(20), AboutTextHeight(aboutHeroLabels[3], textWidth));
            aboutHeroLabels[3].SetBounds(textLeft, aboutHeroLabels[2].Bottom + Theme.S(2), textWidth, descriptionHeight);
            int metricTop = inlineMetrics ? Theme.S(24) : Math.Max(Theme.S(126), aboutHeroLabels[3].Bottom + Theme.S(10));
            int bottom = aboutHeroLabels[3].Bottom;
            for (int index = 0; index < aboutMetricControls.Length; index++)
            {
                int x = metricLeft + index * (metricWidth + metricGap);
                Control[] metric = aboutMetricControls[index];
                metric[0].SetBounds(x, metricTop, metricWidth, Theme.S(18));
                metric[1].SetBounds(x, metricTop + Theme.S(22), metricWidth, Theme.S(27));
                metric[2].SetBounds(x, metricTop + Theme.S(52), Math.Max(1, metricWidth - Theme.S(10)), Math.Max(1, Theme.S(1)));
                bottom = Math.Max(bottom, metric[2].Bottom);
            }
            foreach (Label label in aboutHeroLabels) label.AutoEllipsis = false;
            return Math.Max(Theme.S(124), bottom + Theme.S(10));
        }
        private static int AboutTextHeight(Control control, int width)
        {
            return TextRenderer.MeasureText(control.Text, control.Font, new Size(Math.Max(1, width), int.MaxValue),
                TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding).Height;
        }
        private static int LayoutAboutText(Control parent, string name, int x, int y, int width, int minimumHeight)
        {
            Control control = parent.Controls[name];
            int height = Math.Max(minimumHeight, AboutTextHeight(control, width));
            control.SetBounds(x, y, Math.Max(1, width), height);
            Label label = control as Label;
            if (label != null) label.AutoEllipsis = false;
            return control.Bottom;
        }
        private int LayoutAboutIdentity(int width)
        {
            Control card = aboutIdentityPanel;
            int pad = Theme.S(20), inner = Math.Max(1, width - pad * 2);
            LayoutAboutText(card, "aboutIdentityHeading", pad, Theme.S(10), Math.Max(1, inner - Theme.S(76)), Theme.S(20));
            card.Controls["aboutIdentityNode"].SetBounds(width - pad - Theme.S(68), Theme.S(10), Theme.S(68), Theme.S(20));
            int top = Theme.S(42);
            bool stacked = width < Theme.S(340);
            int labelWidth = Theme.S(Lang.IsChineseUi(Lang.Cur) ? 100 : 112);
            for (int index = 0; index < 4; index++)
            {
                int labelBottom = LayoutAboutText(card, "aboutIdentityLabel" + index, pad, top,
                    stacked ? inner : labelWidth, Theme.S(20));
                int valueLeft = stacked ? pad : pad + labelWidth + Theme.S(8);
                int valueBottom = LayoutAboutText(card, "aboutIdentityValue" + index, valueLeft,
                    stacked ? labelBottom + Theme.S(2) : top - Theme.S(2), width - pad - valueLeft, Theme.S(24));
                int rowBottom = Math.Max(labelBottom, valueBottom) + Theme.S(8);
                card.Controls["aboutIdentityDivider" + index].SetBounds(pad, rowBottom, inner, Math.Max(1, Theme.S(1)));
                top = Math.Max(top + Theme.S(38), rowBottom + Theme.S(6));
            }
            top = LayoutAboutText(card, "aboutFree", pad, top + Theme.S(8), inner, Theme.S(22));
            top = LayoutAboutText(card, "aboutRefund", pad, top + Theme.S(6), inner, Theme.S(20));
            top = LayoutAboutText(card, "aboutContact", pad, top + Theme.S(8), inner, Theme.S(20));
            return top + Theme.S(14);
        }
        private int LayoutAboutRelease(int width, int height)
        {
            Control card = aboutReleasePanel;
            int pad = Theme.S(20), inner = Math.Max(1, width - pad * 2);
            LayoutAboutText(card, "aboutReleaseHeading", pad, Theme.S(10), Math.Max(1, inner - Theme.S(104)), Theme.S(20));
            card.Controls["aboutReleaseStateDot"].SetBounds(width - pad - Theme.S(102), Theme.S(9), Theme.S(22), Theme.S(22));
            card.Controls["aboutReleaseState"].SetBounds(width - pad - Theme.S(78), Theme.S(9), Theme.S(78), Theme.S(24));
            LayoutAboutText(card, "aboutReleaseVersion", pad, Theme.S(36), inner, Theme.S(40));
            int top = LayoutAboutText(card, "aboutReleaseIdentity", pad, Theme.S(78), inner, Theme.S(20));
            card.Controls["aboutReleaseDivider"].SetBounds(pad, top + Theme.S(6), inner, Math.Max(1, Theme.S(1)));
            top = LayoutAboutText(card, "aboutUpdateSource", pad, top + Theme.S(16), inner, Theme.S(18));
            Control website = card.Controls["aboutWebsite"];
            int websiteBottom = LayoutAboutText(website, "aboutWebsiteHeading", Theme.S(14), Theme.S(6), Math.Max(1, inner - Theme.S(28)), Theme.S(16));
            websiteBottom = LayoutAboutText(website, "aboutWebsiteAddress", Theme.S(14), websiteBottom + Theme.S(2), Math.Max(1, inner - Theme.S(28)), Theme.S(22));
            website.SetBounds(pad, top + Theme.S(6), inner, websiteBottom + Theme.S(6));
            Control privacy = card.Controls["aboutPrivacy"];
            privacy.Controls["aboutPrivacyDot"].SetBounds(Theme.S(12), Theme.S(15), Theme.S(22), Theme.S(22));
            int privacyBottom = LayoutAboutText(privacy, "aboutPrivacyHeading", Theme.S(44), Theme.S(6), Math.Max(1, inner - Theme.S(58)), Theme.S(18));
            privacyBottom = LayoutAboutText(privacy, "aboutPrivacyValue", Theme.S(44), privacyBottom + Theme.S(2), Math.Max(1, inner - Theme.S(58)), Theme.S(22));
            privacy.SetBounds(pad, website.Bottom + Theme.S(10), inner, privacyBottom + Theme.S(6));
            int statusHeight = Math.Max(Theme.S(18), AboutTextHeight(lblAboutUpdate, inner));
            int requiredHeight = privacy.Bottom + Theme.S(10) + statusHeight + Theme.S(8 + 36 + 12);
            int actionsTop = Math.Max(requiredHeight, height) - Theme.S(48);
            lblAboutUpdate.SetBounds(pad, actionsTop - Theme.S(8) - statusHeight, inner, statusHeight);
            LayoutAboutActions(card, "aboutReleaseNotes", "aboutWebsiteDownload", width, actionsTop);
            return requiredHeight;
        }
        private void LayoutAboutActions(Control card, string firstName, string secondName, int cardWidth, int top)
        {
            Control first = card.Controls[firstName], second = card.Controls[secondName];
            int available = Math.Max(1, cardWidth - Theme.S(52));
            int width = available / 2;
            first.SetBounds(Theme.S(20), top, width, Theme.S(36));
            second.SetBounds(Theme.S(32) + width, top, available - width, Theme.S(36));
        }
        private void LayoutAuditViewport()
        {
            if (auditArranging || pageAudit == null || auditSidebar == null || auditSidebar.IsDisposed ||
                auditScan == null || auditScan.IsDisposed || auditScroll == null || btnAuditStart == null) return;
            auditArranging = true;
            pageAudit.SuspendLayout();
            try
            {
                int scroll = Math.Max(0,-pageAudit.AutoScrollPosition.Y);
                pageAudit.AutoScrollPosition = Point.Empty;
                pageAudit.AutoScroll = false;
                pageAudit.AutoScrollMinSize = Size.Empty;
                int side = Theme.S(18), top = Theme.S(10), gap = Theme.S(12), pad = Theme.S(16);
                int height = pageAudit.ClientSize.Height - top - Theme.S(8);
                bool stacked = pageAudit.ClientSize.Width < Theme.S(770);
                int contentHeight = Math.Max(Theme.S(stacked ? 640 : 540),height);
                int width = Math.Max(Theme.S(260),pageAudit.ClientSize.Width - side * 2
                    - (height < contentHeight ? SystemInformation.VerticalScrollBarWidth : 0));
                int railWidth = stacked ? width : Math.Min(Theme.S(306),Math.Max(Theme.S(248),width/3));
                int railHeight = stacked ? Theme.S(218) : contentHeight;
                auditSidebar.SetBounds(side,top,railWidth,railHeight);
                int inner = railWidth-2*pad, button = Theme.S(38);
                bool results = auditRating != null && !auditScanActive;
                int actionY = railHeight - pad - button;
                int upperY = results && !stacked ? actionY - button - Theme.S(8) : actionY;
                int half = (inner-gap)/2;
                btnAuditRun.SetBounds(pad,upperY,stacked ? half : inner,button);
                btnAuditFixAll.SetBounds(stacked ? pad+half+gap : pad,actionY,stacked ? inner-gap-half : inner,button);
                btnAuditStart.SetBounds(pad,actionY,inner,button);
                btnAuditCancel.Bounds = btnAuditStart.Bounds;
                int statusH = string.IsNullOrWhiteSpace(lblAuditStatus.Text) ? 0 : Theme.S(36);
                lblAuditStatus.SetBounds(pad,upperY-statusH-Theme.S(4),inner,Math.Max(1,statusH));
                auditDial.SetBounds(Theme.S(8),Theme.S(9),railWidth-Theme.S(16),upperY-statusH-Theme.S(18));
                var body = stacked
                    ? new Rectangle(side,top+railHeight+gap,width,contentHeight-railHeight-gap)
                    : new Rectangle(side+railWidth+gap,top,width-railWidth-gap,contentHeight);
                auditScan.Bounds = auditOverview.Bounds = auditScroll.Bounds = body;
                SyncAuditDashboard();
                LayoutAuditRows();
                if (height < contentHeight)
                {
                    pageAudit.AutoScrollMinSize = new Size(0,top+contentHeight+Theme.S(8));
                    pageAudit.AutoScroll = true;
                    pageAudit.AutoScrollPosition = new Point(0,Math.Min(scroll,DockScrollLimit(pageAudit)));
                }
            }
            finally
            {
                pageAudit.ResumeLayout(true);
                auditArranging = false;
            }
        }
        private void LayoutAuditRows()
        {
            int savedScrollOffset = Math.Max(0, -auditScroll.AutoScrollPosition.Y);
            auditScroll.SuspendLayout();
            try
            {
                auditScroll.AutoScrollPosition = Point.Empty;
                Control[] controlItems = new Control[auditScroll.Controls.Count];
                auditScroll.Controls.CopyTo(controlItems, 0);
                Array.Sort(controlItems, (Control a, Control b) => a.Top.CompareTo(b.Top));
                int topValue = 0;
                int auditContentWidth = AuditContentWidth;
                Control[] controlItems2 = controlItems;
                foreach (Control control in controlItems2)
                {
                    control.Top += topValue;
                    AuditRowCard auditRowCard = control as AuditRowCard;
                    if (auditRowCard != null)
                    {
                        int height = auditRowCard.Height;
                        auditRowCard.SetLogicalWidth(auditContentWidth);
                        topValue += auditRowCard.Height - height;
                    }
                    else if (control is Label)
                    {
                        control.Width = Math.Max(1, Theme.S(auditContentWidth + 6) - control.Left);
                    }
                }
            }
            finally
            {
                auditScroll.ResumeLayout(true);
            }
            auditScroll.AutoScrollPosition = new Point(0, Math.Min(savedScrollOffset, DockScrollLimit(auditScroll)));
        }
        private void LayoutPerformanceViewport()
        {
            if (performanceGrid == null || performanceGrid.IsDisposed || performanceGrid.Parent != pagePolicy)
            {
                return;
            }
            int rootLeft = root != null && !root.IsDisposed ? root.Left : 0;
            int rootTop = root != null && !root.IsDisposed ? root.Top : 0;
            // 动画中收到异步状态更新时，视口仍按页面停靠位置计算。
            int left = pageReveal != null && pageReveal.Surface == pagePolicy ? pageBaseLeft : pagePolicy.Left;
            int width = Math.Min(pagePolicy.ClientSize.Width, ClientSize.Width - rootLeft - left);
            int height = Math.Min(pagePolicy.ClientSize.Height, ClientSize.Height - rootTop - pagePolicy.Top);
            int side = Theme.S(18);
            int top = Theme.S(10);
            performanceGrid.SetBounds(side, top, Math.Max(1, width - side * 2), Math.Max(1, height - top - Theme.S(8)));
        }
        private void LayoutCoreEditor()
        {
            LayoutCoreWorkspace();
        }
        private void LayoutCoreViewport()
        {
            LayoutCoreWorkspace();
        }
        private void LayoutCorePage()
        {
            LayoutCoreWorkspace();
        }
        private static int WrappedHeight(Label label)
        {
            return TextRenderer.MeasureText(label.Text, label.Font, new Size(Math.Max(1, label.Width), int.MaxValue), TextFormatFlags.TextBoxControl | TextFormatFlags.WordBreak).Height + Theme.S(2);
        }
        private void LayoutCoreShortcuts()
        {
            int layoutCoreShortcutsValue = 0;
            int layoutCoreShortcutsValue2 = 0;
            int scaledDimension = Theme.S(6);
            int scaledDimension2 = Theme.S(30);
            foreach (Control control in coreQuickPanel.Controls)
            {
                if (layoutCoreShortcutsValue > 0 && layoutCoreShortcutsValue + control.Width > coreQuickPanel.Width)
                {
                    layoutCoreShortcutsValue = 0;
                    layoutCoreShortcutsValue2 += scaledDimension2 + scaledDimension;
                }
                control.Location = new Point(layoutCoreShortcutsValue, layoutCoreShortcutsValue2);
                layoutCoreShortcutsValue += control.Width + scaledDimension;
            }
            coreQuickPanel.Top = Theme.S(coreWorkspaceCompact ? 38 : 64);
            coreQuickPanel.Height = layoutCoreShortcutsValue2 + scaledDimension2;
        }
        private void LayoutCriticalThreadEditor()
        {
            if (criticalThreadEditor != null && !criticalThreadEditor.IsDisposed && criticalThreadMode != null)
            {
                int width = Math.Max(1, criticalThreadEditor.Width);
                criticalThreadEnabled.SetBounds(0, 0, width, Theme.S(40));
                criticalThreadMode.SetBounds(Math.Max(0, width - Theme.S(65)), Theme.S(2), Theme.S(64), Theme.S(36));
                criticalThreadMode.BringToFront();
                criticalThreadResult.SetBounds(Theme.S(12), Theme.S(46), Math.Max(1, width - Theme.S(24)), Theme.S(30));
                if (criticalThreadIssue)
                {
                    criticalThreadResult.Height = WrappedHeight(criticalThreadResult);
                }
                criticalThreadEditor.Height = (criticalThreadIssue ? (criticalThreadResult.Bottom + Theme.S(8)) : Theme.S(40));
            }
        }
        private void LayoutCoreWorkspace()
        {
            if (coreWorkspaceArranging || coreWorkspaceSyncing || coreIdentity == null || coreIdentity.IsDisposed || coreMatrixViewport == null || coreRightRail == null || lblCoreState == null)
            {
                return;
            }
            string coreWorkspaceLayoutKeyResult = CoreWorkspaceLayoutKey();
            if (coreWorkspaceLayoutKeyResult == coreWorkspaceLayoutKey)
            {
                return;
            }
            coreWorkspaceArranging = true;
            CoreViewState coreViewState = CaptureCoreViewState();
            try
            {
                pageCoreScheduling.AutoScroll = false;
                pageCoreScheduling.AutoScrollMinSize = Size.Empty;
                coreWorkspaceCompact = pageCoreScheduling.ClientSize.Height < Theme.S(420);
                int left = Theme.S(24);
                int scaledDimension = Theme.S(coreWorkspaceCompact ? 6 : 16);
                int width = Math.Max(1, pageCoreScheduling.ClientSize.Width - left * 2);
                coreIdentity.SetBounds(left, Theme.S(coreWorkspaceCompact ? 6 : 20), width, Theme.S(coreWorkspaceCompact ? 56 : 88));
                int actionPad = Theme.S(coreWorkspaceCompact ? 12 : 18);
                int actionGap = Theme.S(12);
                int actionHeight = Theme.S(40);
                coreSaveButton.Text = Lang.T("schedule.manual.save");
                coreResetButton.Text = Lang.T("schedule.manual.reset");
                int saveWidth = Math.Max(Theme.S(112), TextRenderer.MeasureText(coreSaveButton.Text, coreSaveButton.Font).Width + Theme.S(40));
                int resetWidth = Math.Max(Theme.S(144), TextRenderer.MeasureText(coreResetButton.Text, coreResetButton.Font).Width + Theme.S(40));
                bool stackedActions = width < Theme.S(720);
                int resultWidth = Math.Max(1, width - actionPad * 2 - (stackedActions ? 0 : saveWidth + resetWidth + actionGap * 2));
                coreEditorResult.SetBounds(actionPad, actionPad, resultWidth, actionHeight);
                coreEditorResult.Height = Math.Max(actionHeight, WrappedHeight(coreEditorResult));
                int actionTop = stackedActions ? coreEditorResult.Bottom + Theme.S(10)
                    : actionPad + (coreEditorResult.Height - actionHeight) / 2;
                int footerHeight = (stackedActions ? actionTop + actionHeight : coreEditorResult.Bottom) + actionPad;
                coreActions.SetBounds(left, pageCoreScheduling.ClientSize.Height - Theme.S(8) - footerHeight, width, footerHeight);
                coreSaveButton.SetBounds(width - actionPad - saveWidth, actionTop, saveWidth, actionHeight);
                coreResetButton.SetBounds(coreSaveButton.Left - actionGap - resetWidth, actionTop, resetWidth, actionHeight);
                // 操作区独立于内容滚动 短窗口下仍可直接保存或恢复草案
                int workspaceTop = coreIdentity.Bottom + scaledDimension;
                coreScrollPanel.SetBounds(left, workspaceTop, width, Math.Max(1, coreActions.Top - scaledDimension - workspaceTop));
                coreScrollPanel.AutoScroll = false;
                int width2 = (int)Math.Round((double)(width - scaledDimension) * 0.59);
                coreEditor.SetBounds(0, 0, width2, coreScrollPanel.Height);
                ((CoreWorkspaceSurface)coreEditor).Divider1 = Theme.S(coreWorkspaceCompact ? 36 : 54);
                coreRightRail.SetBounds(width2 + scaledDimension, 0, Math.Max(1, width - width2 - scaledDimension), coreScrollPanel.Height);
                coreRightRail.AutoScrollPosition = Point.Empty;
                int left2 = Theme.S(22);
                int width3 = Math.Max(1, width2 - left2 * 2);
                coreEditorTitle.SetBounds(left2, Theme.S(coreWorkspaceCompact ? 6 : 20), Math.Max(1, width3 - Theme.S(120)), Theme.S(30));
                coreRangeInfo.SetBounds(left2 + Math.Min(Theme.S(140), coreEditorTitle.Width), Theme.S(coreWorkspaceCompact ? 5 : 19), Theme.S(30), Theme.S(32));
                coreSelectedCount.SetBounds(Math.Max(left2, width2 - left2 - Theme.S(115)), Theme.S(coreWorkspaceCompact ? 8 : 22), Theme.S(115), Theme.S(26));
                coreSelectedCount.Text = CpuTopology.MultiGroup ? PerformancePolicy.Text("范围未确认", "Range unconfirmed") : PerformancePolicy.Text("已选 ", "Selected ") + CpuTopology.CountSetBits(coreEditMatrix.Selected) + " / " + CpuTopology.CountSetBits(CpuTopology.AllMask);
                coreQuickPanel.SetBounds(left2, Theme.S(coreWorkspaceCompact ? 38 : 64), width3, coreQuickPanel.Height);
                LayoutCoreShortcuts();
                coreTopologyCount.Text = CpuTopology.MultiGroup ? PerformancePolicy.Text("全机核心范围未确认", "Total CPU range unconfirmed") : CoreMatrix.TopologyCountsConfirmed ? CpuTopology.PhysicalCoreCount + PerformancePolicy.Text(" 物理核 / ", " cores / ") + CpuTopology.CountSetBits(CpuTopology.AllMask) + PerformancePolicy.Text(" 逻辑核", " logical CPUs") : CpuTopology.CountSetBits(CpuTopology.AllMask) + PerformancePolicy.Text(" 逻辑核 · 物理核数未确认", " logical CPUs · physical core count unconfirmed");
                int layoutCoreWorkspaceValue = 0;
                foreach (Control control in coreQuickPanel.Controls)
                {
                    layoutCoreWorkspaceValue = Math.Max(layoutCoreWorkspaceValue, control.Right);
                }
                int width4 = TextRenderer.MeasureText(coreTopologyCount.Text, coreTopologyCount.Font).Width + Theme.S(6);
                coreTopologyCount.Visible = coreQuickPanel.Height <= Theme.S(30) && layoutCoreWorkspaceValue + Theme.S(14) + width4 <= width3;
                coreTopologyCount.TextAlign = ContentAlignment.MiddleRight;
                coreTopologyCount.SetBounds(width2 - left2 - width4, coreQuickPanel.Top + Theme.S(3), width4, Theme.S(24));
                coreMatrixViewport.SetBounds(left2 - Theme.S(2), coreQuickPanel.Bottom + Theme.S(coreWorkspaceCompact ? 10 : 18), width3 + Theme.S(6), Math.Max(1, coreEditor.Height - coreQuickPanel.Bottom - Theme.S(coreWorkspaceCompact ? 18 : 34)));
                Point autoScrollPosition = coreMatrixViewport.AutoScrollPosition;
                coreMatrixViewport.AutoScrollPosition = Point.Empty;
                int width5 = Math.Max(1, coreMatrixViewport.ClientSize.Width - SystemInformation.VerticalScrollBarWidth - Theme.S(4));
                if (coreMatrixLayoutWidth != width5)
                {
                    coreMatrixLayoutWidth = width5;
                    coreEditMatrix.SetBounds(Theme.S(2), 0, width5, coreEditMatrix.LayoutFor(width5));
                }
                coreMatrixViewport.AutoScrollMinSize = new Size(0, coreEditMatrix.Height);
                coreMatrixViewport.AutoScroll = true;
                coreMatrixViewport.AutoScrollPosition = new Point(0, Math.Max(0, -autoScrollPosition.Y));
                int lowerBound = Math.Max(1, coreRightRail.ClientSize.Width - SystemInformation.VerticalScrollBarWidth);
                int width6 = Math.Max(1, lowerBound - left2 * 2);
                coreIsolationGlyph.SetBounds(left2, Theme.S(27), Theme.S(28), Theme.S(28));
                coreEditorIsolation.Text = PerformancePolicy.Text("核心隔离", "Core isolation");
                bool compactEditor = width6 < Theme.S(280);
                int scaledDimension2 = ((!compactEditor) ? Theme.S(44) : 0);
                coreIsolationGlyph.Visible = !compactEditor;
                coreEditorIsolation.SetBounds(left2 + scaledDimension2, Theme.S(24), Math.Max(1, width6 - scaledDimension2 - Theme.S(compactEditor ? 32 : 88)), Theme.S(30));
                // 宽布局时标题按文字高度排 说明紧贴标题
                coreEditorIsolation.Height = compactEditor ? Math.Max(Theme.S(30), WrappedHeight(coreEditorIsolation)) : WrappedHeight(coreEditorIsolation);
                if (!compactEditor) coreEditorIsolation.Top = Theme.S(28);
                coreIsolationInfo.SetBounds(lowerBound - left2 - Theme.S(compactEditor ? 28 : 88), Theme.S(24), Theme.S(28), Theme.S(32));
                coreIsolationToggle.SetBounds(lowerBound - left2 - Theme.S(46), compactEditor ? (coreEditorIsolation.Bottom + Theme.S(8)) : Theme.S(25), Theme.S(46), Theme.S(30));
                coreIsolationHint.SetBounds(left2 + scaledDimension2, compactEditor ? Math.Max(coreEditorIsolation.Bottom, coreIsolationToggle.Bottom) + Theme.S(8) : coreEditorIsolation.Bottom + Theme.S(2), Math.Max(1, width6 - scaledDimension2), Theme.S(24));
                coreIsolationHint.Height = WrappedHeight(coreIsolationHint);
                int top = coreIsolationHint.Bottom;
                if (coreSharedRangeHint.Text.Length > 0)
                {
                    coreSharedRangeHint.SetBounds(left2 + scaledDimension2, Math.Max(top, coreIsolationGlyph.Visible ? coreIsolationGlyph.Bottom : 0) + Theme.S(10), Math.Max(1, width6 - scaledDimension2), Theme.S(24));
                    coreSharedRangeHint.Height = WrappedHeight(coreSharedRangeHint);
                    top = coreSharedRangeHint.Bottom;
                }
                top += Theme.S(20);
                ((CoreWorkspaceSurface)coreRightRail).Divider1 = top - Theme.S(10);
                ((CoreWorkspaceSurface)coreRightRail).Divider2 = 0;
                corePlanPreview.SetBounds(left2, top, width6, corePlanPreview.Height);
                top = corePlanPreview.Bottom + Theme.S(12);
                AutoCoreStatus status = AutoCores.Status;
                coreStatusPanel.Visible = coreDraftProfile == null || status.Pending || CoreIsolationClient.State == "schedule.isolation.pending" || (status.ProfileId == coreDraftProfile && status.Blocked != null);
                if (coreStatusPanel.Visible)
                {
                    coreStatusPanel.SetBounds(left2, top, width6, Theme.S(80));
                    lblCoreState.SetBounds(0, 0, width6, Theme.S(26));
                    lblCoreState.Height = WrappedHeight(lblCoreState);
                    lblCoreReason.SetBounds(0, lblCoreState.Bottom + Theme.S(4), width6, Theme.S(30));
                    lblCoreReason.Height = WrappedHeight(lblCoreReason);
                    coreStatusPanel.Height = lblCoreReason.Bottom + Theme.S(8);
                    top = coreStatusPanel.Bottom + Theme.S(8);
                }
                coreMapPanel.Visible = lblCoreReserved.Text.Length > 0;
                if (coreMapPanel.Visible)
                {
                    coreMapPanel.SetBounds(left2, top, width6, Theme.S(80));
                    lblCoreReserved.SetBounds(0, 0, width6, Theme.S(40));
                    lblCoreReserved.Height = WrappedHeight(lblCoreReserved);
                    coreMapPanel.Height = lblCoreReserved.Bottom + Theme.S(8);
                    top = coreMapPanel.Bottom + Theme.S(8);
                }
                coreRightRail.AutoScrollMinSize = new Size(0, top + Theme.S(18));
                coreRightRail.AutoScroll = true;
                GameProfile gameProfile = CorePageProfile();
                coreIdentity.SetIdentity((gameProfile == null) ? Lang.T("schedule.manual.pickgame") : gameProfile.Name, coreCpuLine, (gameProfile == null) ? null : GameIcon(gameProfile.ExecutablePath));
                coreLayoutScale = Dpi.Scale;
                RestoreCoreViewState(coreViewState);
                coreWorkspaceLayoutKey = CoreWorkspaceLayoutKey();
            }
            finally
            {
                coreWorkspaceArranging = false;
            }
        }
        private void PositionDataOperationProgress()
        {
            if (dataOperationPanel != null && !dataOperationPanel.IsDisposed)
            {
                dataOperationPanel.Location = new Point(Math.Max(0, (base.ClientSize.Width - dataOperationPanel.Width) / 2), Math.Max(0, (base.ClientSize.Height - dataOperationPanel.Height) / 2));
            }
        }
        private void LayoutLibraryViewport()
        {
            if (libraryArranging || pageLibrary == null || lstGames == null || libraryViewport == pageLibrary.ClientSize)
            {
                return;
            }
            libraryArranging = true;
            pageLibrary.SuspendLayout();
            try
            {
                int uLimit = Math.Max(280, Dpi.U(pageLibrary.ClientSize.Width));
                int uResult = Dpi.U(pageLibrary.ClientSize.Height);
                int layoutLibraryViewportValue = ((uLimit < 500) ? 16 : 24);
                int remainingULimit = uLimit - layoutLibraryViewportValue * 2;
                bool wideLayout = uLimit >= 1040;
                bool mediumLayout = uLimit >= 570;
                int filterWidth = (wideLayout ? 238 : (mediumLayout ? (remainingULimit - 132) : remainingULimit));
                SetOverviewBounds(librarySearchPanel, layoutLibraryViewportValue, 16, filterWidth, 36);
                librarySearch.SetBounds(Theme.S(42), Theme.S(9), Math.Max(1, librarySearchPanel.Width - Theme.S(54)), Theme.S(24));
                SetOverviewBounds(libraryAdd, uLimit - layoutLibraryViewportValue - 120, mediumLayout ? 16 : 62, 120, 36);
                int layoutLibraryViewportValue3 = (wideLayout ? 16 : (mediumLayout ? 62 : 108));
                int layoutLibraryViewportValue4 = (wideLayout ? (uLimit - layoutLibraryViewportValue - 120 - 12 - 196) : (mediumLayout ? (uLimit - layoutLibraryViewportValue - 196) : layoutLibraryViewportValue));
                SetOverviewBounds(swAutoAdd, layoutLibraryViewportValue4, layoutLibraryViewportValue3, 152, 36);
                SetOverviewBounds(libraryAutoSettings, layoutLibraryViewportValue4 + 160, layoutLibraryViewportValue3, 36, 36);
                int layoutLibraryViewportValueOffset = (wideLayout ? (layoutLibraryViewportValue + 250) : (mediumLayout ? layoutLibraryViewportValue : (uLimit - layoutLibraryViewportValue - 100)));
                SetOverviewBounds(lblLibraryCount, layoutLibraryViewportValueOffset, wideLayout ? 20 : (mediumLayout ? 66 : 112), wideLayout ? Math.Max(0, layoutLibraryViewportValue4 - layoutLibraryViewportValueOffset - 12) : (mediumLayout ? Math.Max(0, layoutLibraryViewportValue4 - layoutLibraryViewportValueOffset - 12) : 100), 28);
                int layoutLibraryViewportValue5 = (wideLayout ? 68 : (mediumLayout ? 114 : 160));
                SetOverviewBounds(lstGames, layoutLibraryViewportValue, layoutLibraryViewportValue5, remainingULimit, Math.Max(80, uResult - layoutLibraryViewportValue5 - 8));
                lstGames.CardGap = 12;
                AdjustLibraryCardDensity();
                pageLibrary.AutoScroll = false;
                pageLibrary.AutoScrollMinSize = Size.Empty;
                libraryViewport = pageLibrary.ClientSize;
            }
            finally
            {
                pageLibrary.ResumeLayout(true);
                libraryArranging = false;
            }
        }
        private static void SetOverviewBounds(Control control, int x, int y, int width, int height)
        {
            Rectangle rectangle = new Rectangle(Theme.S(x), Theme.S(y), Theme.S(Math.Max(1, width)), Theme.S(Math.Max(1, height)));
            if (control.Bounds != rectangle)
            {
                control.Bounds = rectangle;
            }
        }
        private void LayoutOverviewPage()
        {
            if (overviewArranging || pageOverview == null || pageOverview.IsDisposed || paviseCore == null || swGame == null || lblOverviewGuard == null || overviewViewport == pageOverview.ClientSize)
            {
                return;
            }
            overviewArranging = true;
            pageOverview.SuspendLayout();
            try
            {
                Point point = new Point(0, Math.Max(0, -pageOverview.AutoScrollPosition.Y));
                pageOverview.AutoScrollPosition = Point.Empty;
                pageOverview.AutoScrollMinSize = Size.Empty;
                pageOverview.AutoScroll = false;
                int uLimit = Math.Max(1, Dpi.U(pageOverview.ClientSize.Width));
                int uLimit2 = Math.Max(1, Dpi.U(pageOverview.ClientSize.Height));
                int layoutOverviewPageValue = 42;
                int statusY = Math.Max(8, Math.Min(uLimit2 - layoutOverviewPageValue - 8 - (overviewActivityShown ? 30 : 0), (int)Math.Round((float)uLimit2 * 0.87f) - layoutOverviewPageValue / 2));
                int maximumStatusWidth = Math.Max(1, Math.Min(450, statusY - 26));
                int minLimit = Math.Max(1, Math.Min(580, uLimit - 48));
                maximumStatusWidth = Math.Min(maximumStatusWidth, (int)Math.Round((float)minLimit * 450f / 580f));
                minLimit = Math.Min(minLimit, (int)Math.Round((float)maximumStatusWidth * 580f / 450f));
                int coreY = Math.Max(0, (statusY - maximumStatusWidth) / 2);
                int arrangeOverviewHudResult = ArrangeOverviewHud(uLimit, uLimit2, ref minLimit, ref maximumStatusWidth, ref coreY, ref statusY);
                SetOverviewBounds(paviseCore, (uLimit - minLimit) / 2, coreY, minLimit, maximumStatusWidth);
                int lowerBound = ((arrangeOverviewHudResult > uLimit2) ? Math.Max(1, uLimit - Dpi.U(SystemInformation.VerticalScrollBarWidth)) : uLimit);
                int roundedValue = (int)Math.Ceiling((float)TextRenderer.MeasureText(lblOverviewGuard.Text, lblOverviewGuard.Font, Size.Empty, TextFormatFlags.NoPadding).Width / Math.Max(0.1f, Dpi.Scale));
                int measuredStatusWidth = (int)Math.Ceiling((float)TextRenderer.MeasureText(lblStatus.Text, Theme.UI(14.5f, true), Size.Empty, TextFormatFlags.NoPadding).Width / Math.Max(0.1f, Dpi.Scale)) + 3;
                int layoutOverviewPageValue2 = 86 + roundedValue + 12 + 72;
                measuredStatusWidth = Math.Min(measuredStatusWidth, Math.Max(24, lowerBound - 32 - layoutOverviewPageValue2));
                int layoutOverviewPageValue2Offset = layoutOverviewPageValue2 + measuredStatusWidth;
                int lowerBound2 = Math.Max(8, (lowerBound - layoutOverviewPageValue2Offset) / 2);
                SetOverviewBounds(statusDot, lowerBound2, statusY + 9, 24, 24);
                SetOverviewBounds(overviewArmedInfo, lowerBound2, statusY + 9, 24, 24);
                lowerBound2 += 33;
                SetOverviewBounds(lblStatus, lowerBound2, statusY, measuredStatusWidth, layoutOverviewPageValue);
                FitLabelFont(lblStatus, true, 14.5f, 9.5f);
                lowerBound2 += measuredStatusWidth + 26;
                SetOverviewBounds(overviewStatusDivider, lowerBound2, statusY + 11, 1, 20);
                lowerBound2 += 27;
                SetOverviewBounds(lblOverviewGuard, lowerBound2, statusY, roundedValue, layoutOverviewPageValue);
                lowerBound2 += roundedValue + 12;
                SetOverviewBounds(swGame, lowerBound2, statusY + 5, 72, 32);
                if (overviewActivity != null)
                {
                    SetOverviewBounds(overviewActivity, 16, statusY + layoutOverviewPageValue + 2, Math.Max(1, lowerBound - 32), 26);
                    if (overviewActivityShown) arrangeOverviewHudResult = Math.Max(arrangeOverviewHudResult, statusY + layoutOverviewPageValue + 36);
                }
                pageOverview.AutoScrollMinSize = ((arrangeOverviewHudResult > uLimit2) ? new Size(0, Theme.S(arrangeOverviewHudResult)) : Size.Empty);
                pageOverview.AutoScroll = arrangeOverviewHudResult > uLimit2;
                if (pageOverview.AutoScroll)
                {
                    pageOverview.AutoScrollPosition = new Point(0, Math.Min(point.Y, DockScrollLimit(pageOverview)));
                }
                overviewViewport = pageOverview.ClientSize;
            }
            finally
            {
                try
                {
                    pageOverview.ResumeLayout(true);
                }
                finally
                {
                    overviewArranging = false;
                }
            }
        }
        private void LayoutCompactSettingsAppearance(DBPanel panel)
        {
            Point autoScrollPosition = new Point(0, -panel.AutoScrollPosition.Y);
            panel.AutoScrollPosition = Point.Empty;
            int width = SettingsContentWidth(panel);
            int nextTop = 0;
            SettingsWorkspaceTile scaleTile = SettingsTile(panel, "SettingsUiScale");
            if (scaleTile != null)
            {
                scaleTile.CompactRow = true;
                scaleTile.BottomSeparator = false;
                scaleTile.SetBounds(0, 0, width, scaleTile.MeasureHeight(width));
                scaleTile.ArrangeContent();
                nextTop = scaleTile.Bottom + Theme.S(12);
            }
            SettingsAppearanceEditorPanel settingsAppearanceEditorPanel = panel.Controls["SettingsAppearanceEditor"] as SettingsAppearanceEditorPanel;
            if (settingsAppearanceEditorPanel != null)
            {
                int left = Theme.S(16);
                int scaledDimension = Theme.S(24);
                int availableWidth = Math.Max(1, width - left * 2);
                bool sideBySide = width >= Theme.S(780);
                int sLimit = (sideBySide ? Math.Min(Theme.S(490), (width - scaledDimension) * 44 / 100) : width);
                int sLimitOffset = (sideBySide ? (sLimit + scaledDimension) : 0);
                int remainingWidth = (sideBySide ? (width - sLimitOffset) : width);
                int scaledDimension2 = Theme.S(22);
                int top = Theme.S(12);
                int top2 = Theme.S(48);
                settingsAppearanceEditorPanel.BackgroundIconBounds = new Rectangle(left, top, scaledDimension2, scaledDimension2);
                Control control = settingsAppearanceEditorPanel.Controls["SettingsBackdropTitle"];
                if (control != null)
                {
                    control.SetBounds(left + Theme.S(34), top, Math.Max(1, sLimit - left * 2 - Theme.S(34)), Theme.S(24));
                }
                backdropPreview.SetBounds(left, top2, Theme.S(120), Theme.S(80));
                int left2 = left + Theme.S(136);
                int width2 = Math.Max(1, sLimit - left2 - left);
                int height = Math.Max(Theme.S(24), Math.Max(CompactAppearanceTextHeight(Lang.T("backdrop.status.off"), lblBackdropState.Font, width2), CompactAppearanceTextHeight(Lang.F("backdrop.status.on", Lang.T("backdrop.dim.3")), lblBackdropState.Font, width2)));
                lblBackdropState.SetBounds(left2, top2, width2, height);
                int compactAppearanceButtonWidthLimit = Math.Max(CompactAppearanceButtonWidth(btnBackdrop), TextRenderer.MeasureText(Lang.T("btn.backdrop.change"), btnBackdrop.Font, Size.Empty, TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding).Width + Theme.S(28));
                int compactAppearanceButtonWidthResult = CompactAppearanceButtonWidth(btnBackdropReset);
                int scaledDimension3 = Theme.S(8);
                bool actionsFitBesidePreview = width2 >= compactAppearanceButtonWidthLimit + compactAppearanceButtonWidthResult + scaledDimension3;
                int left3 = (actionsFitBesidePreview ? left2 : left);
                int top3 = (actionsFitBesidePreview ? (top2 + height + Theme.S(8)) : (Math.Max(backdropPreview.Bottom, lblBackdropState.Bottom) + Theme.S(12)));
                int remainingLeft = sLimit - left3 - left;
                bool stackActions = remainingLeft < compactAppearanceButtonWidthLimit + compactAppearanceButtonWidthResult + scaledDimension3;
                btnBackdropReset.SetBounds(left3, top3, Math.Min(compactAppearanceButtonWidthResult, remainingLeft), Theme.S(32));
                btnBackdrop.SetBounds(stackActions ? left3 : (btnBackdropReset.Right + scaledDimension3), stackActions ? (btnBackdropReset.Bottom + scaledDimension3) : top3, Math.Min(compactAppearanceButtonWidthLimit, remainingLeft), Theme.S(32));
                Control control2 = settingsAppearanceEditorPanel.Controls["SettingsBackdropDimTitle"];
                int top4 = Math.Max(Math.Max(backdropPreview.Bottom, lblBackdropState.Bottom), btnBackdrop.Bottom) + Theme.S(16);
                int scaledDimension4 = ((control2 == null) ? Theme.S(100) : TextRenderer.MeasureText(control2.Text, control2.Font, Size.Empty, TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding).Width);
                int compactAppearancePickerWidthResult = CompactAppearancePickerWidth(pickBackdropDim);
                bool valuesMatch = sLimit - left * 2 >= scaledDimension4 + Theme.S(16) + compactAppearancePickerWidthResult;
                if (control2 != null)
                {
                    control2.SetBounds(left, top4, Math.Min(availableWidth, scaledDimension4 + Theme.S(4)), Theme.S(32));
                }
                int left4 = (valuesMatch ? (left + scaledDimension4 + Theme.S(16)) : left);
                pickBackdropDim.SetBounds(left4, valuesMatch ? top4 : (top4 + Theme.S(34)), Math.Min(compactAppearancePickerWidthResult, Math.Max(1, sLimit - left4 - left)), Theme.S(32));
                int bottom = pickBackdropDim.Bottom;
                int top5 = (sideBySide ? top : (bottom + Theme.S(28)));
                settingsAppearanceEditorPanel.AccentIconBounds = new Rectangle(sLimitOffset + left, top5, scaledDimension2, scaledDimension2);
                Control control3 = settingsAppearanceEditorPanel.Controls["SettingsAccentTitle"];
                Control control4 = settingsAppearanceEditorPanel.Controls["SettingsAccentHint"];
                if (control3 != null)
                {
                    control3.SetBounds(sLimitOffset + left + Theme.S(34), top5, Math.Max(1, remainingWidth - left * 2 - Theme.S(34)), Theme.S(24));
                }
                if (control4 != null)
                {
                    control4.Visible = false;
                }
                int top6 = top5 + Theme.S(36);
                int scaledDimension5 = Theme.S(30);
                int height2 = Theme.S(24);
                int width3 = Theme.S(82);
                int sOffset = sLimitOffset + left + width3 + Theme.S(8);
                int lowerBound = Math.Max(1, remainingWidth - left * 2 - width3 - Theme.S(8));
                int lowerBound2 = Math.Max(1, (lowerBound + scaledDimension5 - height2) / scaledDimension5);
                PerformancePreset[] visibleOrderResult = PresetValue.VisibleOrder();
                foreach (PerformancePreset performancePreset in visibleOrderResult)
                {
                    Label label = modeAccentLabels[(int)performancePreset];
                    if (label != null)
                    {
                        label.SetBounds(sLimitOffset + left, top6, width3, height2);
                    }
                    int processedCount = 0;
                    foreach (ColorSwatch item in modeSwatches[(int)performancePreset])
                    {
                        item.SetBounds(sOffset + processedCount % lowerBound2 * scaledDimension5, top6 + processedCount / lowerBound2 * scaledDimension5, height2, height2);
                        processedCount++;
                    }
                    top6 += Math.Max(Theme.S(32), (processedCount + lowerBound2 - 1) / lowerBound2 * scaledDimension5);
                }
                int height3 = Math.Max(bottom, top6) + Theme.S(16);
                Control control5 = settingsAppearanceEditorPanel.Controls["SettingsAppearanceSeparator"];
                if (control5 != null)
                {
                    if (sideBySide)
                    {
                        control5.SetBounds(sLimit + scaledDimension / 2, Theme.S(12), Math.Max(1, Theme.S(1)), Math.Max(1, height3 - Theme.S(24)));
                    }
                    else
                    {
                        control5.SetBounds(left, bottom + Theme.S(14), availableWidth, Math.Max(1, Theme.S(1)));
                    }
                }
                settingsAppearanceEditorPanel.SetBounds(0, nextTop, width, height3);
                settingsAppearanceEditorPanel.Invalidate();
                nextTop = settingsAppearanceEditorPanel.Bottom + Theme.S(12);
            }
            if (motionAppearance != null && !motionAppearance.IsDisposed && motionAppearance.Parent == panel)
            {
                motionAppearance.SetBounds(0, nextTop, width, motionAppearance.MeasureHeight(width));
                motionAppearance.PerformLayout();
                nextTop = motionAppearance.Bottom + Theme.S(4);
            }
            panel.AutoScrollMinSize = new Size(0, nextTop);
            panel.AutoScrollPosition = autoScrollPosition;
        }
        private static int CompactAppearanceTextHeight(string text, Font font, int width)
        {
            return TextRenderer.MeasureText(text, font, new Size(Math.Max(1, width), int.MaxValue), TextFormatFlags.NoPrefix | TextFormatFlags.WordBreak | TextFormatFlags.NoPadding).Height;
        }
        private static int CompactAppearanceButtonWidth(PillButton button)
        {
            return Math.Max(Theme.S(72), TextRenderer.MeasureText(button.Text, button.Font, Size.Empty, TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding).Width + Theme.S(28));
        }
        private static int CompactAppearancePickerWidth(TierPicker picker)
        {
            int scaledDimension = Theme.S(48);
            string[] labels = picker.Labels;
            foreach (string entryText in labels)
            {
                scaledDimension = Math.Max(scaledDimension, TextRenderer.MeasureText(entryText, DsType.Font(DsText.Label, true), Size.Empty, TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding).Width + Theme.S(20));
            }
            return scaledDimension * picker.Labels.Length + Theme.S(4) * (picker.Labels.Length - 1);
        }
        private void LayoutSettingsWorkspace()
        {
            if (arrangingSettingsWorkspace || settingsWorkspaceViewport == null || settingsWorkspaceSurface == null || settingsTabPanels == null || settingsWorkspaceSurface.IsDisposed || pageSettings == null || pageSettings.IsDisposed)
            {
                return;
            }
            arrangingSettingsWorkspace = true;
            try
            {
                pageSettings.AutoScroll = false;
                int left = Theme.S(20);
                int top = Theme.S(12);
                int scaledDimension = Theme.S(12);
                settingsWorkspaceViewport.SetBounds(0, 0, pageSettings.ClientSize.Width, pageSettings.ClientSize.Height);
                int width = Math.Max(Theme.S(300), settingsWorkspaceViewport.ClientSize.Width - left * 2);
                int tabGap = Theme.S(6);
                int tabHeight = Theme.S(44);
                int tabX = Theme.S(10);
                int tabY = Theme.S(4);
                foreach (SettingsWorkspaceTab settingsWorkspaceTab in settingsWorkspaceTabs)
                {
                    int tabWidth = Math.Min(width, Math.Max(Theme.S(124), TextRenderer.MeasureText(settingsWorkspaceTab.Text, Theme.UI(10f, true), Size.Empty, TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding).Width + Theme.S(44)));
                    if (tabX > 0 && tabX + tabWidth > width)
                    {
                        tabX = Theme.S(10);
                        tabY += tabHeight + tabGap;
                    }
                    settingsWorkspaceTab.SetBounds(tabX, tabY, tabWidth, tabHeight);
                    tabX += tabWidth + tabGap;
                }
                int lowerBound = Math.Max(1, settingsWorkspaceViewport.ClientSize.Height - top - scaledDimension);
                int frameTopValue = tabY + tabHeight + Theme.S(18);
                int top2 = frameTopValue + Theme.S(8);
                bool aboutSelected = settingsTabs.Index == AboutTab;
                int height = lowerBound;
                int height2 = Math.Max(1, height - top2 - Theme.S(8));
                settingsWorkspaceSurface.FrameTop = frameTopValue;
                settingsWorkspaceSurface.BackColor = Theme.Bg;
                settingsWorkspaceSurface.SetBounds(left, top, width, height);
                int left2 = Theme.S(8);
                settingsWorkspaceSurface.HeaderLine = 0;
                for (int j = 0; j < settingsTabPanels.Length; j++)
                {
                    DBPanel dBPanel = settingsTabPanels[j];
                    dBPanel.SetBounds(left2, top2, width - left2 * 2, height2);
                    if (dBPanel != pageAbout) dBPanel.AutoScroll = true;
                    dBPanel.BackColor = Theme.Card;
                }
                DBPanel dBPanel2 = settingsTabPanels[settingsTabs.Index];
                for (int pass = 0; pass < 2; pass++)
                {
                    LayoutSettingsGeneral(settingsTabPanels[0]);
                    LayoutSettingsAppearance(settingsTabPanels[AppearanceTab]);
                    LayoutAiSettings(settingsTabPanels[AiTab]);
                    LayoutSettingsAdvanced(settingsTabPanels[AdvancedTab]);
                    LayoutAboutViewport();
                    LayoutContributors(settingsTabPanels[ContributorsTab]);
                    if (!aboutSelected) height = Math.Min(lowerBound, top2 + dBPanel2.AutoScrollMinSize.Height + Theme.S(8));
                    settingsWorkspaceSurface.Height = height;
                    dBPanel2.Height = Math.Max(1, height - top2 - Theme.S(8));
                }
                settingsWorkspaceSurface.DivisionX = 0;
                settingsWorkspaceSurface.DivisionTop = 0;
                settingsWorkspaceSurface.DivisionBottom = 0;
                settingsWorkspaceSurface.Invalidate();
            }
            finally
            {
                arrangingSettingsWorkspace = false;
            }
        }
        private static string PanelText(string chinese, string english, string portuguese)
        {
            return Lang.Effective == Lang.Portuguese ? portuguese : Lang.Text(chinese, english);
        }

        private void LayoutSettingsGeneral(DBPanel panel)
        {
            var startup = SettingsTile(panel, "SettingsStartup");
            var behavior = SettingsTile(panel, "SettingsAutoHide");
            var updates = SettingsTile(panel, "SettingsUpdateOff");
            var language = SettingsTile(panel, "SettingsLanguage");
            var grace = SettingsTile(panel, "SettingsExitGrace");
            var logs = SettingsTile(panel, "SettingsLogs");
            var shader = SettingsTile(panel, "SettingsShader");
            var reset = SettingsTile(panel, "SettingsReset");
            var uninstall = SettingsTile(panel, "SettingsUninstall");
            foreach (var tile in new[] { startup, behavior, updates, language, grace, logs, shader, reset, uninstall }) if (tile == null) return;
            startup.GroupTitle = PanelText("启动与行为", "Startup & behavior", "Inicialização e comportamento");
            language.GroupTitle = PanelText("语言与退局", "Language & game exit", "Idioma e saída do jogo");
            logs.GroupTitle = PanelText("日志与维护", "Logs & maintenance", "Logs e manutenção");
            reset.GroupTitle = PanelText("重置与卸载", "Reset & uninstall", "Redefinição e desinstalação");
            // 两行分组 每行左右两组 底边对齐 窄屏时依次竖排
            LayoutSettingsGroups(panel, new[]
            {
                new[] { new[] { startup, behavior, updates }, new[] { language, grace } },
                new[] { new[] { logs, shader }, new[] { reset, uninstall } }
            });
        }

        private void LayoutSettingsAdvanced(DBPanel panel)
        {
            var showOverclock = SettingsTile(panel, "SettingsShowOverclock");
            var showInterrupts = SettingsTile(panel, "SettingsShowInterrupts");
            if (showOverclock == null || showInterrupts == null) return;
            showOverclock.GroupTitle = PanelText("页面显示", "Page visibility", "Exibição de páginas");
            LayoutSettingsGroups(panel, new[] { new[] { new[] { showOverclock, showInterrupts } } });
        }

        // 每行最多两组 宽屏左右并排并补齐较矮一组的高度 只有一组时占满整宽
        private void LayoutSettingsGroups(DBPanel panel, SettingsWorkspaceTile[][][] rows)
        {
            Point saved = new Point(0, -panel.AutoScrollPosition.Y);
            panel.AutoScrollPosition = Point.Empty;
            int width = SettingsContentWidth(panel);
            bool wide = width >= Theme.S(810);
            int split = (width - 1) / 2;
            int y = 0, tab = 0, divisionBottom = 0;
            for (int r = 0; r < rows.Length; r++)
            {
                SettingsWorkspaceTile[][] groups = rows[r];
                bool pair = wide && groups.Length > 1;
                bool lastRow = r == rows.Length - 1;
                if (pair)
                {
                    int[][] heights = new int[2][];
                    int[] sums = new int[2];
                    for (int g = 0; g < 2; g++)
                    {
                        heights[g] = new int[groups[g].Length];
                        for (int i = 0; i < groups[g].Length; i++)
                        {
                            heights[g][i] = groups[g][i].MeasureHeight(g == 0 ? split : width - split - 1);
                            sums[g] += heights[g][i];
                        }
                    }
                    int shorter = sums[0] < sums[1] ? 0 : 1, extra = Math.Abs(sums[0] - sums[1]), count = heights[shorter].Length;
                    for (int i = 0; i < count; i++) heights[shorter][i] += extra * (i + 1) / count - extra * i / count;
                    for (int g = 0; g < 2; g++)
                    {
                        int top = y;
                        for (int i = 0; i < groups[g].Length; i++)
                        {
                            var tile = groups[g][i];
                            tile.TabIndex = tab++;
                            tile.BottomSeparator = !(lastRow && i == groups[g].Length - 1);
                            tile.SetBounds(g == 0 ? 0 : split + 1, top, g == 0 ? split : width - split - 1, heights[g][i]);
                            top += heights[g][i];
                            tile.ArrangeContent();
                        }
                    }
                    y += Math.Max(sums[0], sums[1]);
                    divisionBottom = y;
                }
                else
                {
                    for (int g = 0; g < groups.Length; g++)
                        for (int i = 0; i < groups[g].Length; i++)
                        {
                            var tile = groups[g][i];
                            int height = tile.MeasureHeight(width);
                            tile.TabIndex = tab++;
                            tile.BottomSeparator = !(lastRow && g == groups.Length - 1 && i == groups[g].Length - 1);
                            tile.SetBounds(0, y, width, height);
                            y += height;
                            tile.ArrangeContent();
                        }
                }
            }
            var category = panel as SettingsWorkspaceCategoryPanel;
            if (category != null)
            {
                bool split2 = wide && divisionBottom > 0;
                category.DivisionX = split2 ? split : 0;
                category.DivisionBottom = split2 ? divisionBottom - Theme.S(4) : 0;
                category.Invalidate();
            }
            panel.AutoScrollMinSize = new Size(0, y);
            panel.AutoScrollPosition = saved;
        }
        private void LayoutSettingsAppearance(DBPanel panel)
        {
            LayoutCompactSettingsAppearance(panel);
        }
        private void WhiteBounds(Control control, int x, int y, int width, int height)
        {
            control.SetBounds(Theme.S(x), Theme.S(y) + pageWhitelist.AutoScrollPosition.Y, Theme.S(Math.Max(1, width)), Theme.S(Math.Max(1, height)));
        }
        private void SetWhiteDashboard(bool wide)
        {
            if (whiteFilters.VerticalChoices == wide) return;
            Control toolbar = wide ? whiteContent : pageWhitelist;
            toolbar.Controls.Add(processRulesTabs);
            toolbar.Controls.AddRange(whiteActions);
            whiteFilters.VerticalChoices = wide;
            whiteFilters.DrawChoice = wide ? (Action<Graphics, Rectangle, int, float>)PaintWhiteSource : null;
            processRulesTabs.DrawChoice = wide ? (Action<Graphics, Rectangle, int, float>)PaintWhiteTab : null;
            processRulesTabs.WrapChoices = !wide;
            processRulesTabs.TabStop = !wide;
            Color bg = wide ? Theme.Card : Theme.Bg;
            whiteFilters.BackColor = processRulesTabs.BackColor = whiteSearchPanel.BackColor = whiteCount.BackColor = lblWhiteHint.BackColor = bg;
            btnRemoveWhitelist.Bg = bg;
            foreach (PillButton action in whiteActions) action.Bg = bg;
            lblWhiteHint.ForeColor = wide ? Theme.Dim : Theme.Faint;
            whiteRailWidth = 0;
            SyncWhitelistRemoveAction();
            whiteContent.Invalidate();
        }

        private int[] WhiteActionWidths()
        {
            Font font = DsType.Font(DsText.Body, true);
            return Array.ConvertAll(whiteActions, action => Math.Max(80, Dpi.U(TextRenderer.MeasureText(action.Text, font).Width) + 22));
        }

        private static int WhiteActionSpan(int[] widths, int start, int count)
        {
            int span = Math.Max(0, count - 1) * 8;
            for (int i = 0; i < count; i++) span += widths[start + i];
            return span;
        }

        private int LayoutWhiteHead(int left, int room)
        {
            const int group = 3, minSearch = 200, row = 44;
            int[] widths = WhiteActionWidths();
            int inline = 0;
            foreach (int count in new[] { widths.Length, group })
            {
                if (room - WhiteActionSpan(widths, 0, count) - 16 < minSearch) continue;
                inline = count;
                break;
            }
            int search = Math.Min(388, inline == 0 ? room : room - WhiteActionSpan(widths, 0, inline) - 16);
            SetOverviewBounds(whiteSearchPanel, left, 13, search, 36);
            int y = 13;
            for (int start = 0; start < widths.Length;)
            {
                int count = start < inline ? inline : group;
                if (start >= inline) y += row;
                int x = left + room - WhiteActionSpan(widths, start, count);
                for (int i = start; i < start + count; i++)
                {
                    SetOverviewBounds(whiteActions[i], x, y, widths[i], 36);
                    x += widths[i] + 8;
                }
                start += count;
            }
            return y + 49;
        }

        private void LayoutWhiteDashboard(int width, int height)
        {
            const int margin = 18, top = 10, rail = 252, gap = 12, footer = 52;
            int h = height - top - 8, right = width - margin * 2, x = rail + gap;
            whiteRailWidth = Theme.S(rail);
            WhiteBounds(whiteContent, margin, top, right, h);
            int titleTop = Math.Min(198, h - 290);
            SetOverviewBounds(processRulesTabs, 16, titleTop, rail - 32, 36);
            SetOverviewBounds(whiteFilters, 12, titleTop + 40, rail - 24, Math.Min(212, h-titleTop-112));
            int toolbar = LayoutWhiteHead(x+14, right-x-28);
            whiteSearch.SetBounds(Theme.S(40),Theme.S(9),whiteSearchPanel.Width-Theme.S(50),Theme.S(24));
            SetOverviewBounds(whitePanel, x, toolbar+10, right-x, h-toolbar-footer-20);
            int remove = Math.Max(116, Dpi.U(TextRenderer.MeasureText(btnRemoveWhitelist.Text, btnRemoveWhitelist.Font).Width)+24);
            SetOverviewBounds(whiteCount, x+38, h-footer, 120, footer);
            SetOverviewBounds(lblWhiteHint, x+164, h-footer, right-x-192-remove, footer);
            SetOverviewBounds(btnRemoveWhitelist, right-remove-12, h-footer+9, remove, 34);
        }

        private void LayoutWhitelistViewport()
        {
            if (whiteArranging || pageWhitelist == null || processRulesTabs == null
                || whiteContent == null || whiteContent.IsDisposed)
            {
                return;
            }
            whiteArranging = true;
            pageWhitelist.SuspendLayout();
            int scrollY = Math.Max(0, -pageWhitelist.AutoScrollPosition.Y);
            try
            {
                bool wide = pageWhitelist.Width >= Theme.S(920) && pageWhitelist.Height >= Theme.S(480);
                SetWhiteDashboard(wide);
                if (wide)
                {
                    pageWhitelist.AutoScrollPosition = Point.Empty;
                    pageWhitelist.AutoScrollMinSize = Size.Empty;
                    pageWhitelist.AutoScroll = false;
                    LayoutWhiteDashboard(Dpi.U(pageWhitelist.ClientSize.Width), Dpi.U(pageWhitelist.ClientSize.Height));
                    return;
                }
                for (int attempt = 0; attempt < 2; attempt++)
                {
                    int clientWidth = pageWhitelist.ClientSize.Width;
                    int width = Dpi.U(clientWidth);
                    int margin = width < 600 ? 16 : 24;
                    int contentWidth = Math.Max(1, width - margin * 2);
                    const int tabsTop = 16, actionHeight = 38, actionGap = 8;
                    int tabWidth = Math.Min(contentWidth, 360);
                    int tabHeight = (int)Math.Ceiling(processRulesTabs.WrappedHeightFor(Theme.S(tabWidth)) / Dpi.Scale);
                    WhiteBounds(processRulesTabs, margin, tabsTop, tabWidth, tabHeight);

                    int contentTop = tabsTop + Math.Max(tabHeight, actionHeight) + 12;
                    int minContentHeight;
                    {
                        int[] widths = WhiteActionWidths();
                        int span = WhiteActionSpan(widths, 0, widths.Length);
                        bool inlineActions = contentWidth - span >= tabWidth + 16;
                        int actionX = inlineActions ? contentWidth - span : 0;
                        int actionY = inlineActions ? tabsTop + Math.Max(0, tabHeight - actionHeight) / 2 : contentTop;
                        for (int i = 0; i < widths.Length; i++)
                        {
                            int actionWidth = Math.Min(contentWidth, widths[i]);
                            if (actionX > 0 && actionX + actionWidth > contentWidth)
                            {
                                actionX = 0;
                                actionY += actionHeight + actionGap;
                            }
                            WhiteBounds(whiteActions[i], margin + actionX, actionY, actionWidth, actionHeight);
                            actionX += actionWidth + actionGap;
                        }
                        if (!inlineActions) contentTop = actionY + actionHeight + 12;

                        bool compact = contentWidth < 560;
                        minContentHeight = compact ? 244 : 202;
                        int whiteHeight = Math.Max(minContentHeight, Dpi.U(pageWhitelist.ClientSize.Height) - contentTop - margin);
                        WhiteBounds(whiteContent, margin, contentTop, contentWidth, whiteHeight);
                        LayoutWhitelistContent(contentWidth, whiteHeight, compact);
                    }

                    int scrollHeight = Theme.S(contentTop + minContentHeight + margin);
                    bool needsScroll = scrollHeight > pageWhitelist.ClientSize.Height;
                    pageWhitelist.AutoScrollMargin = Size.Empty;
                    pageWhitelist.AutoScrollMinSize = needsScroll ? new Size(0, scrollHeight) : Size.Empty;
                    pageWhitelist.AutoScroll = needsScroll;
                    if (clientWidth == pageWhitelist.ClientSize.Width) break;
                }
                pageWhitelist.AutoScrollPosition = new Point(0, Math.Min(scrollY, DockScrollLimit(pageWhitelist)));
            }
            finally
            {
                pageWhitelist.ResumeLayout(true);
                whiteArranging = false;
            }
        }
        private void LayoutWhitelistContent(int width, int height, bool compact)
        {
            const int gap = 10, footerHeight = 34;
            int searchWidth = compact ? width : 200;
            SetOverviewBounds(whiteSearchPanel, 0, 0, searchWidth, 38);
            whiteSearch.SetBounds(Theme.S(40), Theme.S(10), Math.Max(1, whiteSearchPanel.Width - Theme.S(52)), Theme.S(24));
            SetOverviewBounds(whiteFilters, compact ? 0 : searchWidth + 12, compact ? 48 : 0, compact ? width : 280, 38);

            int listTop = compact ? 96 : 50;
            int footerTop = height - footerHeight;
            SetOverviewBounds(whitePanel, 0, listTop, width, footerTop - listTop - gap);
            int countWidth = Math.Min(122, width / 3);
            int removeWidth = Math.Max(96, Dpi.U(TextRenderer.MeasureText(btnRemoveWhitelist.Text, btnRemoveWhitelist.Font).Width) + 20);
            SetOverviewBounds(whiteCount, 2, footerTop, countWidth, footerHeight);
            lblWhiteHint.Visible = width >= 400;
            SetOverviewBounds(lblWhiteHint, countWidth + 12, footerTop, width - countWidth - removeWidth - 22, footerHeight);
            SetOverviewBounds(btnRemoveWhitelist, width - removeWidth, footerTop, removeWidth, footerHeight);
        }
        private void LayoutWorkspaceViewport()
        {
            if (root == null || root.IsDisposed)
            {
                return;
            }
            int width = Theme.S(WinW);
            int scaledDimension = Theme.S(WinH);
            root.Size = new Size(width, scaledDimension);
            CenterRoot();
            int height = Math.Min(scaledDimension, Theme.S(TopH));
            if (nav != null)
            {
                Size size = nav.MeasureFloatingDock(Math.Max(1, width - Theme.S(32)));
                nav.SetBounds((width - size.Width) / 2, Math.Max(height, scaledDimension - size.Height - Theme.S(16)), size.Width, size.Height);
            }
            if (tuningNav != null)
            {
                tuningNav.Visible = false;
            }
            if (lblSub != null)
            {
                lblSub.Visible = false;
            }
            Control control = root.Controls["WorkspaceTopBar"];
            if (control != null)
            {
                control.SetBounds(0, 0, width, height);
                LayoutWorkspaceHeader(control);
            }
            int remainingTop = ((nav == null) ? scaledDimension : (nav.Top - Theme.S(8)));
            if (pages != null)
            {
                DBPanel[] pagesSnapshot = pages;
                foreach (DBPanel dBPanel in pagesSnapshot)
                {
                    if (dBPanel == pageAbout) continue;
                    dBPanel.SetBounds(0, height, width, Math.Max(1, remainingTop - height));
                    if (dBPanel != pageOverview && dBPanel != pageLibrary && dBPanel != pageWhitelist && dBPanel != pagePolicy && dBPanel != pageAntiCheat && dBPanel != pageAbout && dBPanel != pageCoreScheduling && dBPanel != pageSettings && dBPanel != pageAudit && dBPanel != pageGraphics && dBPanel != pageIrq)
                    {
                        dBPanel.AutoScroll = true;
                    }
                    DBPanel[] value;
                    if (!pageTabPanels.TryGetValue(dBPanel, out value))
                    {
                        continue;
                    }
                    DBPanel[] valueSnapshot = value;
                    foreach (DBPanel dBPanel2 in valueSnapshot)
                    {
                        dBPanel2.SetBounds(dBPanel2.Left, dBPanel2.Top, Math.Max(1, dBPanel.ClientSize.Width - dBPanel2.Left - Theme.S(20)), Math.Max(1, dBPanel.ClientSize.Height - dBPanel2.Top - Theme.S(8)));
                    }
                }
            }
            int width2 = Math.Min(Theme.S(230), Math.Max(1, width - Theme.S(160)));
            if (coreBackBar != null)
            {
                coreBackBar.SetBounds(Theme.S(10), 0, width2, Math.Min(height, Theme.S(60)));
            }
            if (overviewBackBar != null)
            {
                overviewBackBar.SetBounds(Theme.S(10), 0, width2, Math.Min(height, Theme.S(60)));
            }
            LayoutLibraryViewport();
            LayoutWhitelistViewport();
            LayoutPerformanceViewport();
            LayoutAboutViewport();
            LayoutAuditViewport();
            LayoutCoreViewport();
            LayoutSettingsWorkspace();
            if (nav != null)
            {
                nav.BringToFront();
            }
            if (curPage != null)
            {
                pageBaseLeft = curPage.Left;
            }
        }
        private void LayoutWorkspaceHeader(Control bar)
        {
            int scaledDimension = Theme.S(4);
            int width = Theme.S(40);
            int height = Math.Min(bar.Height, Theme.S(60));
            Control control = bar.Controls["WindowClose"];
            Control control3 = bar.Controls["WindowMinimize"];
            if (control != null)
            {
                control.SetBounds(bar.Width - scaledDimension - width, 0, width, height);
            }
            if (control3 != null)
            {
                control3.SetBounds(bar.Width - scaledDimension - width * 2, 0, width, height);
            }
            bool tallHeader = TopH > 60;
            int remainingWidth = (tallHeader ? (bar.Width - Theme.S(24)) : (bar.Width - scaledDimension - width * 2 - Theme.S(14)));
            int rowY = Theme.S(tallHeader ? 64 : 8);
            int width2 = Theme.S(94);
            int scaledDimension2 = Theme.S(12);
            int width3 = Math.Min(Theme.S(188), Math.Max(Theme.S(100), remainingWidth - width2 - scaledDimension2 - Theme.S(24)));
            if (modeButton != null)
            {
                modeButton.SetBounds(Math.Max(0, remainingWidth - width3), rowY, width3, Theme.S(44));
            }
            if (themeSwitch != null)
            {
                themeSwitch.SetBounds(Math.Max(0, remainingWidth - width3 - scaledDimension2 - width2), rowY, width2, Theme.S(44));
            }
            Control control4 = ((coreBackBar != null && coreBackBar.Visible) ? coreBackBar : ((overviewBackBar != null && overviewBackBar.Visible) ? overviewBackBar : null));
            int floor = (tallHeader ? Theme.S(24) : ((control4 != null) ? (control4.Right + Theme.S(20)) : Theme.S(196)));
            int layoutHeaderLinksResult = LayoutHeaderLinks(themeSwitch.Left, rowY, scaledDimension2, floor);
            Control control5 = bar.Controls["WorkspaceBrand"];
            if (control5 != null)
            {
                int remainingS = (tallHeader ? (bar.Width - scaledDimension - width * 2 - Theme.S(12)) : (layoutHeaderLinksResult - Theme.S(20)));
                control5.SetBounds(Theme.S(24), Theme.S(4), Math.Max(1, Math.Min(Theme.S(270), remainingS - Theme.S(24))), Theme.S(52));
                control5.Visible = control4 == null;
            }
        }
        private void LayoutModeFlyout()
        {
            modeFlyout.FitViewport(new Size(Math.Max(1, root.ClientSize.Width - Theme.S(24)), Math.Max(1, root.ClientSize.Height - Theme.S(24))));
            Point point = root.PointToClient(modeButton.PointToScreen(Point.Empty));
            modeFlyout.Left = Math.Max(Theme.S(12), Math.Min(point.X + modeButton.Width - modeFlyout.Width, root.ClientSize.Width - modeFlyout.Width - Theme.S(12)));
            modeFlyout.Top = Math.Max(Theme.S(12), Math.Min(point.Y + modeButton.Height + Theme.S(8), root.ClientSize.Height - modeFlyout.Height - Theme.S(12)));
        }
        private int LayoutHeaderLinks(int right, int rowY, int gap, int floor)
        {
            if (btnDonate == null || headerWebsite == null)
            {
                return right;
            }
            RogLinkButton[] rogLinkButtonItems = new RogLinkButton[2] { btnDonate, headerWebsite };
            int[] integerValues = new int[2]
            {
                HeaderLinkWidth(btnDonate),
                HeaderLinkWidth(headerWebsite)
            };
            int scaledDimension = Theme.S(44);
            for (int iterationIndex = rogLinkButtonItems.Length; iterationIndex >= 0; iterationIndex--)
            {
                for (int i = 0; i < 2; i++)
                {
                    int left = right;
                    for (int j = 0; j < iterationIndex; j++)
                    {
                        left -= gap + ((i == 0) ? integerValues[j] : scaledDimension);
                    }
                    if (iterationIndex > 0 && left < floor)
                    {
                        continue;
                    }
                    left = right;
                    for (int k = 0; k < rogLinkButtonItems.Length; k++)
                    {
                        rogLinkButtonItems[k].Visible = k < iterationIndex;
                        if (k < iterationIndex)
                        {
                            int width = ((i == 0) ? integerValues[k] : scaledDimension);
                            left -= gap + width;
                            rogLinkButtonItems[k].SetBounds(left, rowY, width, Theme.S(44));
                        }
                    }
                    return left;
                }
            }
            return right;
        }
        private static int HeaderLinkWidth(RogLinkButton link)
        {
            Size size = TextRenderer.MeasureText(link.Text, DsType.Font(DsText.Body, true), Size.Empty, TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
            return Theme.S(81) + size.Width;
        }
        private int AutoCardHeight(string desc, int cardW, Control host, int minHeight)
        {
            return AutoCardHeight(desc, cardW, host, minHeight, 0);
        }
        private int AutoCardHeight(string desc, int cardW, Control host, int minHeight, int valueReserve)
        {
            if (string.IsNullOrEmpty(desc))
            {
                return minHeight;
            }
            int scaledDimension = Theme.S(42);
            int scaledDimensionOffset = scaledDimension + ((host != null) ? (host.Width + Theme.S(14)) : 0);
            int scaledDimension2 = Theme.S(20);
            int remainingScaledDimension2 = Theme.S(cardW) - scaledDimension - scaledDimensionOffset - valueReserve - scaledDimension2;
            if (remainingScaledDimension2 <= 0)
            {
                return minHeight;
            }
            Font font = DsType.Font(DsText.Description);
            int height = TextRenderer.MeasureText("Ag", font).Height;
            if (height <= 0)
            {
                return minHeight;
            }
            int height2 = TextRenderer.MeasureText(desc, font, new Size(remainingScaledDimension2, int.MaxValue), TextFormatFlags.WordBreak).Height;
            int heightRatio = (height2 + height - 1) / height;
            if (heightRatio < 1)
            {
                heightRatio = 1;
            }
            if (heightRatio > 3)
            {
                heightRatio = 3;
            }
            int scaledDimension3 = Theme.S(100);
            if (scaledDimension3 <= 0)
            {
                return minHeight;
            }
            int sOffset = heightRatio * height + Theme.S(17) + Theme.S(44);
            int scaledDimension3Ratio = (sOffset * 100 + scaledDimension3 - 1) / scaledDimension3;
            if (scaledDimension3Ratio <= minHeight)
            {
                return minHeight;
            }
            return scaledDimension3Ratio;
        }
        private int FullTextCardHeight(string desc, int width, Control host, int minimum)
        {
            int remainingS = Theme.S(width - 84 - 20) - ((host != null) ? (host.Width + Theme.S(14)) : 0);
            if (remainingS <= 0)
            {
                return minimum;
            }
            Font font = DsType.Font(DsText.Description);
            int heightLimit = Math.Max(1, TextRenderer.MeasureText("Ag", font).Height);
            int height = TextRenderer.MeasureText(desc ?? "", font, new Size(remainingS, int.MaxValue), TextFormatFlags.WordBreak).Height;
            height = (height + heightLimit - 1) / heightLimit * heightLimit;
            int heightOffset = height + Theme.S(64);
            int sLimit = Math.Max(1, Theme.S(100));
            return Math.Max(minimum, (heightOffset * 100 + sLimit - 1) / sLimit);
        }
        internal static float FitFontSize(string text, int widthPx, bool bold, float maxSize, float minSize)
        {
            if (string.IsNullOrEmpty(text) || widthPx <= 0)
            {
                return maxSize;
            }
            for (float iterationIndex = maxSize; iterationIndex > minSize; iterationIndex -= 0.5f)
            {
                if (TextRenderer.MeasureText(text, Theme.UI(iterationIndex, bold), new Size(int.MaxValue, int.MaxValue), TextFormatFlags.NoPadding).Width <= widthPx)
                {
                    return iterationIndex;
                }
            }
            return minSize;
        }
        private static void FitLabelFont(Label label, bool bold, float maxSize, float minSize)
        {
            if (label != null && !label.IsDisposed && label.Width > 0)
            {
                float size = FitFontSize(label.Text, label.Width, bold, maxSize, minSize);
                Font font = Theme.UI(size, bold);
                if (!object.ReferenceEquals(label.Font, font))
                {
                    label.Font = font;
                }
            }
        }
        protected override void OnResize(EventArgs e)
        {
            CoreViewState coreViewState = CaptureCoreViewState();
            SetModeFlyout(false);
            if (base.WindowState == FormWindowState.Minimized)
            {
            }
            base.OnResize(e);
            CenterRoot();
            RestoreCoreViewState(coreViewState);
            ScheduleFit();
            SyncUiActivity();
        }
        private void CenterRoot()
        {
            if (root == null || root.IsDisposed) return;
            int x = (base.ClientSize.Width - root.Width) / 2;
            int y = (base.ClientSize.Height - root.Height) / 2;
            if (x < 0) x = 0;
            if (y < 0) y = 0;
            if (root.Left != x || root.Top != y) root.Location = new Point(x, y);
        }
        private void ScheduleFit()
        {
            if (fitting || base.IsDisposed || !base.IsHandleCreated) return;
            if (base.WindowState == FormWindowState.Minimized) return;
            if (!Dpi.FitDiffers(base.ClientSize.Width, base.ClientSize.Height)) return;
            if (moveSizeLoop) { fitDeferredByDrag = true; return; }
            if (fitTimer == null)
            {
                fitTimer = new System.Windows.Forms.Timer();
                fitTimer.Interval = 220;
                fitTimer.Tick += OnFitTick;
            }
            fitTimer.Stop();
            fitTimer.Start();
        }
    }
}
