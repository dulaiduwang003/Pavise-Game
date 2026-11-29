using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Threading;
using System.Windows.Forms;

namespace PaviseApp
{
    internal partial class PanelForm : Form
    {
#if PAVISE_SELFTEST || PAVISE_PERFLAB
        internal Func<bool, List<WhitelistRuleView>> WhitelistQueryForTest;
        internal Action<string> WhitelistWarningForTest;
#endif
        private List<WhitelistRuleView> QueryWhitelistState(bool deep)
        {
#if PAVISE_SELFTEST || PAVISE_PERFLAB
            if (WhitelistQueryForTest != null) return WhitelistQueryForTest(deep);
#endif
            if (!deep)
            {
                return gameMode.GetWhitelistRulesFast();
            }
            return gameMode.GetWhitelistRules();
        }
        private void AppendDetectedPlatformHint()
        {
            try
            {
                List<string> list = GamePlatformCatalog.DetectedPlatforms();
                if (list.Count != 0)
                {
                    for (int i = 0; i < list.Count; i++)
                    {
                        list[i] = PlatformDisplayName(list[i]);
                    }
                    if (whiteFilters != null)
                    {
                        TierPicker tierPicker = whiteFilters;
                        tierPicker.AccessibleDescription = tierPicker.AccessibleDescription + "\r\n" + Lang.F("white.platform.detected", string.Join(" · ", list.ToArray()));
                    }
                }
            }
            catch
            {
            }
        }
        private void WarnWhitelistOperation(string error)
        {
            if (!string.IsNullOrEmpty(error) && !base.IsDisposed && !base.Disposing)
            {
#if PAVISE_SELFTEST || PAVISE_PERFLAB
                if (WhitelistWarningForTest == null) throw new InvalidOperationException("Whitelist warning was not mocked");
                WhitelistWarningForTest(error);
                return;
#endif
                PaviseDialog.Warn(this, "PAVISE AUTO", error);
            }
        }
        private void RunWhitelistOp(Func<string> op)
        {
            if (Interlocked.CompareExchange(ref whiteOpBusy, 1, 0) != 0)
            {
                return;
            }
            try
            {
                QueueUiStateWork(delegate
                {
                    string error;
                    try
                    {
                        error = op();
                    }
                    catch (Exception ex2)
                    {
                        error = ex2.Message;
                    }
                    try
                    {
                        PostUiStateResult(delegate
                        {
                            try
                            {
                                if (!base.IsDisposed && !base.Disposing)
                                {
                                    WarnWhitelistOperation(error);
                                    RefreshWhitelist(true);
                                }
                            }
                            finally
                            {
                                Interlocked.Exchange(ref whiteOpBusy, 0);
                            }
                        });
                    }
                    catch
                    {
                        Interlocked.Exchange(ref whiteOpBusy, 0);
                    }
                });
            }
            catch (Exception ex)
            {
                Interlocked.Exchange(ref whiteOpBusy, 0);
                WarnWhitelistOperation(ex.Message);
            }
        }
        private void AddWhitelistFiles(IEnumerable<string> files)
        {
            List<string> list = new List<string>(files);
            RunWhitelistOp(delegate
            {
                int processedCount = 0;
                string whitelistLastError = null;
                foreach (string item in list)
                {
                    string whitelistTarget = ResolveWhitelistTarget(item);
                    if (!string.IsNullOrEmpty(whitelistTarget))
                    {
                        if (gameMode.AddWhitelistAuto(whitelistTarget))
                        {
                            processedCount++;
                        }
                        else if (whitelistLastError == null)
                        {
                            whitelistLastError = gameMode.WhitelistLastError;
                        }
                    }
                }
                return (processedCount != 0) ? null : whitelistLastError;
            });
        }
        internal static string ResolveWhitelistTarget(string raw)
        {
            if (string.IsNullOrEmpty(raw))
            {
                return null;
            }
            string trimTrimmed = raw.Trim().Trim('"');
            try
            {
                if (trimTrimmed.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase))
                {
                    string shortcut = GameExecutableResolver.ResolveShortcut(trimTrimmed);
                    if (!string.IsNullOrEmpty(shortcut))
                    {
                        trimTrimmed = shortcut;
                    }
                }
            }
            catch
            {
            }
            if (!trimTrimmed.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }
            return trimTrimmed;
        }
        private void BrowseForWhitelist()
        {
            using (OpenFileDialog openFileDialog = new OpenFileDialog())
            {
                openFileDialog.Filter = Lang.T("white.browse.filter");
                openFileDialog.Multiselect = true;
                if (openFileDialog.ShowDialog(this) == DialogResult.OK)
                {
                    AddWhitelistFiles(openFileDialog.FileNames);
                }
            }
        }
        private static ContextMenuStrip CreateWhitelistMenu(PillButton anchor)
        {
            var menu = new ContextMenuStrip
            {
                Font = Theme.UI(9f, false),
                BackColor = Theme.Card,
                ForeColor = Theme.Fg,
                ShowImageMargin = false,
                DropShadowEnabled = false,
                Renderer = new TechMenuRenderer()
            };
            anchor.Click += delegate
            {
                menu.Show(anchor, new Point(anchor.Width, anchor.Height + Theme.S(4)), ToolStripDropDownDirection.BelowLeft);
            };
            anchor.Disposed += delegate { menu.Dispose(); };
            return menu;
        }
        private static ToolStripMenuItem AddWhitelistMenuItem(ContextMenuStrip menu, string name, string text, Action action)
        {
            var item = new ToolStripMenuItem(text) { Name = name };
            item.Click += delegate { action(); };
            menu.Items.Add(item);
            return item;
        }
        private void RestoreWhitelistPreset()
        {
            if (!PaviseDialog.Confirm(this, "PAVISE AUTO", Lang.T("white.reset.confirm"), DlgKind.Warn)) return;
            RunWhitelistOp(delegate
            {
                // 恢复默认也清掉同属自定义白名单的关键词
                string keywordError = PeripheralUserKeywords.Clear();
                return (!gameMode.ResetWhitelist()) ? gameMode.WhitelistLastError : keywordError;
            });
        }
        private void SelectProcessRulesTab(int index)
        {
            const int setRedraw = 0x000B;
            const uint redrawInvalidate = 0x0001, redrawErase = 0x0004, redrawChildren = 0x0080,
                redrawNow = 0x0100, redrawFrame = 0x0400;
            DBPanel page = pageWhitelist;
            IntPtr redrawHandle = processRulesTabIndex != index && page.Visible && page.IsHandleCreated
                ? page.Handle : IntPtr.Zero;
            if (redrawHandle != IntPtr.Zero)
                Native.SendMessage(redrawHandle, setRedraw, IntPtr.Zero, IntPtr.Zero);
            try
            {
                page.SuspendLayout();
                try
                {
                    processRulesTabIndex = index;
                    processRulesTabs.Index = index;
                    bool whitelist = index == 0;
                    if (whitelist) focusSection.Hide();
                    whiteContent.Visible = whitelist;
                    whitePick.Visible = whitelist;
                    whiteAddMenuButton.Visible = whitelist;
                    if (!whitelist) focusSection.Show();
                    page.AllowDrop = whitelist;
                }
                finally { page.ResumeLayout(false); }

                LayoutWhitelistViewport();
            }
            finally
            {
                if (redrawHandle != IntPtr.Zero && page.IsHandleCreated && page.Handle == redrawHandle)
                {
                    Native.SendMessage(redrawHandle, setRedraw, new IntPtr(1), IntPtr.Zero);
                    Native.RedrawWindow(redrawHandle, IntPtr.Zero, IntPtr.Zero,
                        redrawInvalidate | redrawErase | redrawChildren | redrawNow | redrawFrame);
                }
            }
        }
        private void SyncProcessRulesTabLabels()
        {
            if (processRulesTabs == null || processRulesTabs.IsDisposed) return;
            string whitelistLabel = Lang.T("nav.white") + "  " + whiteRows.Count;
            string focusLabel = Lang.T("background.focus.title") + "  " + focusEntries.Length;
            string[] labels = processRulesTabs.Labels;
            if (labels != null && labels[0] == whitelistLabel && labels[1] == focusLabel) return;
            processRulesTabs.Labels = new[] { whitelistLabel, focusLabel };
            processRulesTabs.Invalidate();
            LayoutWhitelistViewport();
        }
        private void PickRunningForWhitelist()
        {
            HashSet<string> hashSet = WhitelistExecutablePaths(gameMode.GetWhitelistRulesFast());
            using (RunningPickerDialog runningPickerDialog = new RunningPickerDialog(hashSet, getGovernedPids: gameMode.GovernedBackgroundPids))
            {
                if (ShowDim(runningPickerDialog) == DialogResult.OK && runningPickerDialog.Selected.Count != 0)
                {
                    AddWhitelistFiles(runningPickerDialog.Selected);
                }
            }
        }
        internal static HashSet<string> WhitelistExecutablePaths(IEnumerable<WhitelistRuleView> views)
        {
            HashSet<string> hashSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (WhitelistRuleView item in views)
            {
                if (item.PlatformId == null && (item.Rule.Kind == WhitelistRuleKind.ExactPath || item.Rule.Kind == WhitelistRuleKind.ApplicationFamily))
                {
                    hashSet.Add(item.Rule.Value);
                }
            }
            return hashSet;
        }
        private void AddWhitelistKeyword()
        {
            if (Volatile.Read(ref whiteOpBusy) != 0) return;
            string text = PaviseDialog.Prompt(this, AutoText("添加外设关键词", "Add peripheral keyword"),
                AutoText("进程名、文件描述、产品名或公司名包含这个词的程序按外设驱动保护，不会被当作普通后台压制。可以填品牌名或驱动程序名，例如 flydigi、OemDrv。",
                    "Apps whose process name, file description, product or company contains this word are protected as peripheral drivers instead of being governed as ordinary background. Use a brand or driver name, for example flydigi or OemDrv."), "");
            if (text == null) return;
            RunWhitelistOp(() => PeripheralUserKeywords.Add(text));
        }
        private static WhitelistItem KeywordItem(string keyword)
        {
            WhitelistItem item = new WhitelistItem(null);
            item.Keyword = keyword;
            item.Title = keyword;
            item.Subtitle = AutoText("关键词 · 进程名、文件描述、产品名或公司名包含即按外设保护", "Keyword · protected as a peripheral driver when the process name, file description, product or company contains it");
            item.Badge = AutoText("关键词", "Keyword");
            item.StateText = "";
            item.Glyph = "search";
            return item;
        }
        private bool CanRemoveSelectedWhitelist()
        {
            WhitelistItem whitelistItem = ((lstWhite == null) ? null : (lstWhite.SelectedItem as WhitelistItem));
            if (whitelistItem != null && whitelistItem.Keyword != null)
            {
                return true;
            }
            if (whitelistItem != null && !whitelistItem.Automatic && whitelistItem.View != null)
            {
                return !whitelistItem.View.Required;
            }
            return false;
        }
        private void RemoveSelectedWhitelist()
        {
            WhitelistItem whitelistItem = lstWhite.SelectedItem as WhitelistItem;
            if (whitelistItem != null && whitelistItem.Keyword != null)
            {
                string keyword = whitelistItem.Keyword;
                RunWhitelistOp(() => PeripheralUserKeywords.Remove(keyword));
                return;
            }
            if (whitelistItem == null || whitelistItem.View == null)
            {
                return;
            }
            if (whitelistItem.View.Required)
            {
                PaviseDialog.Info(this, "PAVISE AUTO", Lang.T("white.required.locked"));
                return;
            }
            string key = whitelistItem.View.Key;
            RunWhitelistOp(() => (!gameMode.RemoveWhitelistRule(key)) ? gameMode.WhitelistLastError : null);
        }
        private void FinishWhitelistRefresh()
        {
            Interlocked.Exchange(ref whiteBusy, 0);
            if (Interlocked.Exchange(ref whitePending, 0) != 0 && !base.IsDisposed && UiActive)
            {
                RefreshWhitelist(true);
            }
        }
        private void FillWhitelist(List<WhitelistRuleView> views)
        {
            if (lstWhite == null || lstWhite.IsDisposed || whitePanel == null)
            {
                return;
            }
            whiteViews = ((views == null) ? new List<WhitelistRuleView>() : new List<WhitelistRuleView>(views));
            List<WhitelistItem> list = new List<WhitelistItem>();
            List<WhitelistItem> list2 = new List<WhitelistItem>();
            foreach (WhitelistRuleView whiteView in whiteViews)
            {
                WhitelistItem item = Decorate(new WhitelistItem(whiteView));
                if (whiteView.PlatformId != null)
                {
                    list2.Add(item);
                }
                else if (whiteView.Required)
                {
                    continue;
                }
                else
                {
                    list.Add(item);
                }
            }
            foreach (string keyword in PeripheralCatalog.UserKeywordsForDisplay())
            {
                list.Add(KeywordItem(keyword));
            }
            list.AddRange(list2);
            list.AddRange(AutomaticExemptionItems());
            whiteRows = list;
            FilterWhitelistRows();
            SyncProcessRulesTabLabels();
        }
        private void FilterWhitelistRows()
        {
            if (lstWhite == null || lstWhite.IsDisposed || whitePanel == null)
            {
                return;
            }
            WhitelistItem item = lstWhite.SelectedItem as WhitelistItem;
            string whitelistSelectionKeyResult = WhitelistSelectionKey(item);
            int topIndex = lstWhite.TopIndex;
            List<WhitelistItem> list = whiteRows;
            string trimmed = (whiteSearchText ?? "").Trim();
            lstWhite.BeginUpdate();
            try
            {
                lstWhite.Items.Clear();
                foreach (WhitelistItem item2 in list)
                {
                    int filterWhitelistRowsValue = ((item2.View != null && item2.View.PlatformId != null) ? 2 : ((!item2.Automatic && (item2.View == null || !item2.View.Required)) ? 1 : 3));
                    if ((whiteFilterIndex == 0 || whiteFilterIndex == filterWhitelistRowsValue) && (trimmed.Length <= 0 || WhitelistContains(item2.Title, trimmed) || WhitelistContains(item2.Subtitle, trimmed) || WhitelistContains(item2.Details, trimmed) || (item2.View != null && WhitelistContains(item2.View.Rule.Value, trimmed))))
                    {
                        int selectedIndex = lstWhite.Items.Add(item2);
                        if (whitelistSelectionKeyResult != null && string.Equals(WhitelistSelectionKey(item2), whitelistSelectionKeyResult, StringComparison.OrdinalIgnoreCase))
                        {
                            lstWhite.SelectedIndex = selectedIndex;
                        }
                    }
                }
                if (lstWhite.Items.Count > 0)
                {
                    lstWhite.TopIndex = Math.Min(topIndex, lstWhite.Items.Count - 1);
                }
            }
            finally
            {
                lstWhite.EndUpdate();
            }
            if (btnRestorePlatformProtection != null)
            {
                btnRestorePlatformProtection.Enabled = PlatformRuntimePolicy.Mask != 0;
            }
            whitePanel.ShowEmpty = lstWhite.Items.Count == 0;
            lstWhite.Visible = !whitePanel.ShowEmpty;
            whitePanel.Invalidate();
            if (whiteCount != null)
            {
                int visibleCount = lstWhite.Items.Count;
                int totalCount = list.Count;
                string count = visibleCount == totalCount ? totalCount.ToString() : visibleCount + " / " + totalCount;
                whiteCount.Text = Lang.Effective == Lang.Portuguese
                    ? count + (visibleCount == totalCount && totalCount == 1 ? " item" : " itens")
                    : AutoText(count + " 项", count + " entries");
            }
            SyncWhitelistRemoveAction();
        }
        private static bool WhitelistContains(string source, string query)
        {
            if (!string.IsNullOrEmpty(source))
            {
                return source.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0;
            }
            return false;
        }
        private static string WhitelistSelectionKey(WhitelistItem item)
        {
            if (item != null)
            {
                if (item.View == null)
                {
                    if (item.Keyword != null)
                    {
                        return "keyword:" + item.Keyword;
                    }
                    if (!item.Automatic)
                    {
                        return null;
                    }
                    return "auto:" + item.Title;
                }
                return item.View.Key;
            }
            return null;
        }
        private void DrawWhitelistItem(object sender, DrawItemEventArgs e)
        {
            if (e.Index < 0 || e.Index >= lstWhite.Items.Count)
            {
                return;
            }
            WhitelistItem whitelistItem = lstWhite.Items[e.Index] as WhitelistItem;
            bool keywordRow = whitelistItem != null && whitelistItem.Keyword != null;
            if (whitelistItem == null || (whitelistItem.View == null && !whitelistItem.Automatic && !keywordRow))
            {
                return;
            }
            Graphics graphics = e.Graphics;
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle bounds = e.Bounds;
            bool valuesMatch = (e.State & DrawItemState.Selected) != 0;
            bool hovered = !valuesMatch && e.Index == Theme.HoverIndex(lstWhite);
            bool requiredRule = !whitelistItem.Automatic && !keywordRow && whitelistItem.View.Required;
            bool hasMatches = !whitelistItem.Automatic && !keywordRow && whitelistItem.View.CurrentMatches > 0;
            using (SolidBrush brush = new SolidBrush(Theme.Card))
            {
                graphics.FillRectangle(brush, bounds);
            }
            Rectangle r = new Rectangle(bounds.Left + Theme.S(2), bounds.Top + Theme.S(2), Math.Max(1, bounds.Width - Theme.S(4)), Math.Max(1, bounds.Height - Theme.S(4)));
            using (GraphicsPath path = Theme.TechPath(r, Theme.S(6)))
            {
                if (valuesMatch || hovered)
                {
                    using (SolidBrush brush2 = new SolidBrush(valuesMatch ? Theme.Sel : Theme.CardHover))
                    {
                        graphics.FillPath(brush2, path);
                    }
                    using (Pen pen = new Pen(valuesMatch ? Col.Alpha(Theme.Accent, 140) : Theme.StrokeHi))
                    {
                        graphics.DrawPath(pen, path);
                    }
                }
            }
            if (valuesMatch)
            {
                using (Pen pen2 = new Pen(Theme.Accent, Math.Max(1f, Theme.S(2))))
                {
                    graphics.DrawLine(pen2, r.Left, r.Top + Theme.S(8), r.Left, r.Bottom - Theme.S(8));
                }
            }
            int scaledDimension = Theme.S(28);
            Rectangle rectangle = new Rectangle(bounds.Left + Theme.S(13), bounds.Top + (bounds.Height - scaledDimension) / 2, scaledDimension, scaledDimension);
            if (whitelistItem.Automatic || keywordRow)
            {
                DrawWhitelistAutomaticIcon(graphics, rectangle, whitelistItem.Glyph);
            }
            else
            {
                Bitmap bitmap = WhitelistIcon(whitelistItem.View.Rule);
                if (bitmap == null)
                {
                    DrawWhitelistDefaultIcon(graphics, rectangle, requiredRule, hasMatches);
                }
                else
                {
                    graphics.DrawImage(bitmap, rectangle);
                }
            }
            int uResult = Dpi.U(bounds.Width);
            bool showStatus = uResult >= 420;
            bool showMatchCount = uResult >= 640;
            int scaledDimension2 = (showStatus ? Theme.S(82) : 0);
            int scaledDimension3 = (showMatchCount ? Theme.S(100) : 0);
            int rightOffset = rectangle.Right + Theme.S(12);
            int sLimit = Math.Max(Theme.S(30), bounds.Right - rightOffset - scaledDimension2 - scaledDimension3 - Theme.S(22));
            TextRenderer.DrawText(graphics, whitelistItem.Title, Theme.UI(9.3f, true), new Rectangle(rightOffset, bounds.Top + Theme.S(6), sLimit, Theme.S(22)), requiredRule ? Theme.Dim : Theme.Fg, TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            TextRenderer.DrawText(graphics, whitelistItem.Subtitle, Theme.UI(7.7f, false), new Rectangle(rightOffset, bounds.Top + Theme.S(29), sLimit, Theme.S(18)), Theme.Faint, TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            if (showStatus)
            {
                Rectangle rectangle2 = new Rectangle(bounds.Right - scaledDimension3 - scaledDimension2 - Theme.S(11), bounds.Top + (bounds.Height - Theme.S(23)) / 2, scaledDimension2 - Theme.S(10), Theme.S(23));
                Color color = ((requiredRule || whitelistItem.Automatic || (!keywordRow && whitelistItem.View.PlatformId != null)) ? Theme.Dim : Theme.Accent);
                using (GraphicsPath path2 = Theme.TechPath(rectangle2, Theme.S(4)))
                {
                    using (SolidBrush brush3 = new SolidBrush(Col.Alpha(color, 15)))
                    {
                        graphics.FillPath(brush3, path2);
                    }
                    using (Pen pen3 = new Pen(Col.Alpha(color, 80)))
                    {
                        graphics.DrawPath(pen3, path2);
                    }
                }
                TextRenderer.DrawText(graphics, whitelistItem.Badge, Theme.UI(7.3f, false), rectangle2, color, TextFormatFlags.EndEllipsis | TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter);
            }
            if (showMatchCount && !requiredRule && !whitelistItem.Automatic && !keywordRow)
            {
                Rectangle rectangle3 = new Rectangle(bounds.Right - scaledDimension3 - Theme.S(10), bounds.Top, scaledDimension3, bounds.Height);
                int width = Theme.S(5);
                Color color2 = (hasMatches ? Theme.Green : Theme.Faint);
                using (SolidBrush brush4 = new SolidBrush(color2))
                {
                    graphics.FillEllipse(brush4, rectangle3.Left, rectangle3.Top + (rectangle3.Height - width) / 2, width, width);
                }
                TextRenderer.DrawText(graphics, whitelistItem.StateText, Theme.UI(7.6f, false), new Rectangle(rectangle3.Left + Theme.S(11), rectangle3.Top, rectangle3.Width - Theme.S(11), rectangle3.Height), color2, TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            }
            if (!valuesMatch && !hovered)
            {
                using (Pen pen4 = new Pen(Col.Alpha(Theme.Stroke, 100)))
                {
                    graphics.DrawLine(pen4, bounds.Left + Theme.S(13), bounds.Bottom - 1, bounds.Right - Theme.S(12), bounds.Bottom - 1);
                }
            }
            if (valuesMatch && lstWhite.Focused && (e.State & DrawItemState.Focus) != 0)
            {
                e.DrawFocusRectangle();
            }
        }
        private static void DrawWhitelistAutomaticIcon(Graphics g, Rectangle box, string glyph)
        {
            Rectangle r = box;
            r.Width--;
            r.Height--;
            using (GraphicsPath path = Theme.TechPath(r, Theme.S(5)))
            {
                using (SolidBrush brush = new SolidBrush(Col.Alpha(Theme.Accent, 18)))
                {
                    g.FillPath(brush, path);
                }
                using (Pen pen = new Pen(Col.Alpha(Theme.Accent, 108)))
                {
                    g.DrawPath(pen, path);
                }
            }
            int scaledDimension = Theme.S(19);
            Glyphs.Draw(g, string.IsNullOrEmpty(glyph) ? "shield" : glyph, new Rectangle(box.Left + (box.Width - scaledDimension) / 2, box.Top + (box.Height - scaledDimension) / 2, scaledDimension, scaledDimension), Col.Alpha(Theme.Accent, 210));
        }
        private static void DrawWhitelistDefaultIcon(Graphics g, Rectangle box, bool required, bool live)
        {
            Color c = (required ? Theme.Faint : (live ? Theme.Accent : Theme.Dim));
            Rectangle r = box;
            r.Width--;
            r.Height--;
            using (GraphicsPath path = Theme.TechPath(r, Theme.S(5)))
            {
                using (SolidBrush brush = new SolidBrush(Col.Alpha(c, required ? 12 : 20)))
                {
                    g.FillPath(brush, path);
                }
                using (Pen pen = new Pen(Col.Alpha(c, required ? 76 : 118)))
                {
                    g.DrawPath(pen, path);
                }
            }
            int scaledDimension = Theme.S(19);
            Rectangle b = new Rectangle(box.Left + (box.Width - scaledDimension) / 2, box.Top + (box.Height - scaledDimension) / 2, scaledDimension, scaledDimension);
            Glyphs.Draw(g, "shield", b, Col.Alpha(c, required ? 145 : 205));
            int width = Math.Max(2, Theme.S(2));
            int top = box.Top + box.Height / 2;
            int leftOffset = box.Left + box.Width / 2;
            using (Pen pen2 = new Pen(Col.Alpha(c, required ? 112 : 172), Math.Max(1f, Theme.S(1))))
            {
                g.DrawLine(pen2, leftOffset - Theme.S(4), top, leftOffset + Theme.S(4), top);
            }
            using (SolidBrush brush2 = new SolidBrush(Col.Alpha(c, required ? 160 : 225)))
            {
                g.FillEllipse(brush2, leftOffset - Theme.S(5) - width / 2, top - width / 2, width, width);
                g.FillEllipse(brush2, leftOffset - width / 2, top - width / 2, width, width);
                g.FillEllipse(brush2, leftOffset + Theme.S(5) - width / 2, top - width / 2, width, width);
            }
        }
        private Bitmap WhitelistIcon(WhitelistRule rule)
        {
            if (rule.Kind == WhitelistRuleKind.LegacyName)
            {
                return null;
            }
            string value = rule.Value;
            Bitmap value2;
            if (whiteIconCache.TryGetValue(value, out value2))
            {
                return value2;
            }
            try
            {
                using (Icon icon = Icon.ExtractAssociatedIcon(value))
                {
                    value2 = icon.ToBitmap();
                }
            }
            catch
            {
                value2 = null;
            }
            whiteIconCache[value] = value2;
            return value2;
        }
        private string WhitelistTitle(WhitelistRule rule)
        {
            if (rule.Kind == WhitelistRuleKind.LegacyName)
            {
                return rule.Value;
            }
            string value = rule.Value;
            string value2;
            if (whiteNameCache.TryGetValue(value, out value2))
            {
                return value2;
            }
            string productName = null;
            try
            {
                FileVersionInfo versionInfo = FileVersionInfo.GetVersionInfo(value);
                productName = (string.IsNullOrEmpty(versionInfo.FileDescription) ? versionInfo.ProductName : versionInfo.FileDescription);
                if (!string.IsNullOrEmpty(productName))
                {
                    productName = productName.Trim();
                }
            }
            catch
            {
            }
            if (string.IsNullOrEmpty(productName))
            {
                try
                {
                    productName = Path.GetFileNameWithoutExtension(value);
                }
                catch
                {
                    productName = value;
                }
            }
            whiteNameCache[value] = productName;
            return productName;
        }
        private static string PlatformDisplayName(string id)
        {
            if (string.IsNullOrEmpty(id) || !id.StartsWith("t.", StringComparison.Ordinal))
            {
                return id;
            }
            return Lang.T(id);
        }
        private static List<WhitelistItem> AutomaticExemptionItems()
        {
            List<WhitelistItem> list = new List<WhitelistItem>();
            string systemNames = string.Join(" · ", SystemProcessCatalog.PresetWhitelist);
            list.Add(AutomaticExemption("white.auto.system", Lang.F("white.auto.system.list", systemNames), "shield", DetailSection("white.auto.details.processes", systemNames) + "\r\n\r\n" + Lang.T("white.auto.details.system.note")));
            string[] value = NetAcceleratorCatalog.ProcessNamesForDisplay();
            string[] value2 = NetAcceleratorCatalog.TokensForDisplay();
            list.Add(AutomaticExemption("white.auto.accel", Lang.F("white.auto.accel.list", string.Join(" · ", value)), "chart", DetailSection("white.auto.details.processes", string.Join(" · ", value)) + "\r\n\r\n" + DetailSection("white.auto.details.namekeywords", string.Join(" · ", value2))));
            string[] value3 = HardwareControlCatalog.ProcessNamesForDisplay();
            string[] value4 = HardwareControlCatalog.TokensForDisplay();
            list.Add(AutomaticExemption("white.auto.hardware", Lang.F("white.auto.hardware.list", string.Join(" · ", value3)), "chip", DetailSection("white.auto.details.processes", string.Join(" · ", value3)) + "\r\n\r\n" + DetailSection("white.auto.details.tokens", string.Join(" · ", value4)) + "\r\n\r\n" + Lang.T("white.auto.details.hardware.note")));
            List<string> list2 = new List<string>();
            List<string> list3 = new List<string>();
            AcGroup[] groups = AntiCheatCatalog.Groups;
            foreach (AcGroup acGroup in groups)
            {
                list3.Add(acGroup.Name);
                string scope = acGroup.RecordOnly ? AutoText("仅记录", "Record only") : Lang.T(acGroup.Suppressible ? "ac.pergame" : "ac.protectiononly");
                list2.Add(acGroup.Name + " · " + scope + "\r\n" + string.Join(" · ", acGroup.Procs));
            }
            AcProtectionGroup[] protectionOnlyGroups = AntiCheatCatalog.ProtectionOnlyGroups;
            foreach (AcProtectionGroup acProtectionGroup in protectionOnlyGroups)
            {
                list3.Add(acProtectionGroup.Name);
                list2.Add(acProtectionGroup.Name + " · " + Lang.T("ac.protectiononly") + "\r\n" + string.Join(" · ", acProtectionGroup.PatternsForDisplay()));
            }
            list.Add(AutomaticExemption("white.auto.anticheat", Lang.F("white.auto.anticheat.list", string.Join(" · ", list3.ToArray())), "acshield", Lang.T("white.auto.details.groups") + "\r\n\r\n" + string.Join("\r\n\r\n", list2.ToArray()) + "\r\n\r\n" + DetailSection("white.auto.details.tokens", string.Join(" · ", AntiCheatCatalog.NameTokensForDisplay())) + "\r\n\r\n" + DetailSection("white.auto.details.anticheatdirs", string.Join(" · ", AntiCheatCatalog.DirectoryNamesForDisplay()))));
            string[] value5 = PeripheralCatalog.NameKeywordsForDisplay();
            string[] value6 = PeripheralCatalog.DescriptionWordsForDisplay();
            list.Add(AutomaticExemption("white.auto.peripheral", Lang.F("white.auto.peripheral.list", string.Join(" · ", value5)), "settings", DetailSection("white.auto.details.namekeywords", string.Join(" · ", value5)) + "\r\n\r\n" + DetailSection("white.auto.details.descriptionwords", string.Join(" · ", value6)) + "\r\n\r\n" + Lang.T("white.auto.details.peripheral.note")));
            string[] restricted = ProtectedGameRoster.Names();
            if (restricted.Length > 0)
            {
                WhitelistItem history = AutomaticExemption("ac.roster", string.Format(AutoText("{0} 个游戏 · {1}", "{0} games · {1}"), restricted.Length, string.Join(" · ", restricted)), "shield",
                    Lang.T("ac.roster.confirm") + "\r\n\r\n" + string.Join("\r\n", restricted));
                history.AccessHistory = true;
                history.Badge = AutoText("历史记录", "History");
                history.StateText = AutoText("查看与清空", "View and clear");
                list.Add(history);
            }
            string streamingProducts = string.Join(" · ", StreamingToolCatalog.ProductsForDisplay());
            list.Add(AutomaticExemption("white.auto.streaming", Lang.F("white.auto.streaming.list", streamingProducts), "chart", DetailSection("white.auto.details.products", streamingProducts) + "\r\n\r\n" + DetailSection("white.auto.details.processes", string.Join(" · ", StreamingToolCatalog.ProcessNamesForDisplay())) + "\r\n\r\n" + Lang.T("white.auto.details.streaming.note")));
            // 语音通话软件内置保护 对局中开黑不因后台治理卡语音
            string voiceProducts = string.Join(" · ", VoiceChatCatalog.ProductsForDisplay());
            list.Add(AutomaticExemption("white.auto.voice", Lang.F("white.auto.voice.list", voiceProducts), "pulse", DetailSection("white.auto.details.voiceproducts", voiceProducts) + "\r\n\r\n" + DetailSection("white.auto.details.processes", string.Join(" · ", VoiceChatCatalog.ProcessNamesForDisplay())) + "\r\n\r\n" + Lang.T("white.auto.details.voice.note")));
            return list;
        }
        private static WhitelistItem AutomaticExemption(string titleKey, string subtitle, string glyph, string details)
        {
            WhitelistItem whitelistItem = new WhitelistItem(null);
            whitelistItem.Automatic = true;
            whitelistItem.Title = Lang.T(titleKey);
            whitelistItem.Subtitle = subtitle;
            whitelistItem.Badge = Lang.T("white.auto.badge");
            whitelistItem.StateText = Lang.T("white.auto.state");
            whitelistItem.Glyph = glyph;
            whitelistItem.Details = details;
            return whitelistItem;
        }
    }
}
