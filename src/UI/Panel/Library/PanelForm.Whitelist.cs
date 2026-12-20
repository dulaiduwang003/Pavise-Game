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
            RunWhitelistOp(() => ApplyWhitelistTargets(list));
        }
        // 界面添加和 MCP 共用 返回 null 表示至少加入一项
        private string ApplyWhitelistTargets(IEnumerable<string> files)
        {
            int processedCount = 0;
            string whitelistLastError = null;
            foreach (string item in files)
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
            RunWhitelistOp(ApplyWhitelistPresetReset);
        }
        private string ApplyWhitelistPresetReset()
        {
            // 恢复默认也清掉同属自定义白名单的关键词
            string keywordError = PeripheralUserKeywords.Clear();
            return (!gameMode.ResetWhitelist()) ? gameMode.WhitelistLastError : keywordError;
        }
        private string ApplyPlatformProtectionRestore()
        {
            return (!gameMode.RestorePlatformProtection()) ? gameMode.WhitelistLastError : null;
        }
        private void SelectProcessRulesTab(int index)
        {
            index = 0;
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
                    whiteContent.Visible = whitelist;
                    whitePick.Visible = whitelist;
                    whiteAddMenuButton.Visible = whitelist;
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
            // 重点压制已移除 只剩白名单一页
            string whitelistLabel = Lang.T("nav.white") + "  " + whiteRows.Count;
            string[] labels = processRulesTabs.Labels;
            if (labels != null && labels.Length == 1 && labels[0] == whitelistLabel) return;
            processRulesTabs.Labels = new[] { whitelistLabel };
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
            item.Key = "keyword:" + keyword;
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
            RunWhitelistOp(() => ApplyWhitelistRuleRemoval(key));
        }
        private string ApplyWhitelistRuleRemoval(string key)
        {
            return (!gameMode.RemoveWhitelistRule(key)) ? gameMode.WhitelistLastError : null;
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
                    item.Key = "platform:" + whiteView.PlatformId;
                    item.DetailsAvailable = true;
                    item.Details = Lang.T("white.platform.badge") + " · " + PlatformDisplayName(whiteView.PlatformId) + "\r\n\r\n" + DetailSection("white.auto.details.processes", whiteView.Rule.Value);
                    list2.Add(item);
                }
                else if (whiteView.Required)
                {
                    continue;
                }
                else
                {
                    item.Key = "manual:" + whiteView.Key;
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
            string trimmed = (whiteSearchText ?? "").Trim();
            List<WhitelistItem> visible = new List<WhitelistItem>();
            var sourceCounts = new int[4];
            foreach (WhitelistItem item in whiteRows)
            {
                int source = ((item.View != null && item.View.PlatformId != null) ? 2 : ((!item.Automatic && (item.View == null || !item.View.Required)) ? 1 : 3));
                if (trimmed.Length <= 0 || WhitelistContains(item.Title, trimmed) || WhitelistContains(item.Subtitle, trimmed) || WhitelistContains(item.Details, trimmed) || (item.View != null && WhitelistContains(item.View.Rule.Value, trimmed)))
                {
                    sourceCounts[0]++;
                    sourceCounts[source]++;
                    if (whiteFilterIndex == 0 || whiteFilterIndex == source) visible.Add(item);
                }
            }
            whiteSourceCounts = sourceCounts;
            if (whiteFilters != null && whiteFilters.VerticalChoices) whiteFilters.Invalidate();
            lstWhite.Rebind(visible);
            if (btnRestorePlatformProtection != null)
            {
                btnRestorePlatformProtection.Enabled = PlatformRuntimePolicy.Mask != 0;
            }
            whitePanel.ShowEmpty = visible.Count == 0;
            lstWhite.Visible = !whitePanel.ShowEmpty;
            whitePanel.Invalidate();
            if (whiteCount != null)
            {
                int visibleCount = visible.Count;
                int totalCount = whiteRows.Count;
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
            list.Add(AutomaticExemption("white.auto.system", Lang.F("white.auto.system.list", systemNames), "shield", DetailSection("white.auto.details.processes", systemNames) + "\r\n\r\n" + Lang.T("white.auto.details.system.note"), "system"));
            string[] value = NetAcceleratorCatalog.ProcessNamesForDisplay();
            string[] value2 = NetAcceleratorCatalog.TokensForDisplay();
            list.Add(AutomaticExemption("white.auto.accel", Lang.F("white.auto.accel.list", string.Join(" · ", value)), "chart", DetailSection("white.auto.details.processes", string.Join(" · ", value)) + "\r\n\r\n" + DetailSection("white.auto.details.namekeywords", string.Join(" · ", value2)), "accelerator"));
            string[] value3 = HardwareControlCatalog.ProcessNamesForDisplay();
            string[] value4 = HardwareControlCatalog.TokensForDisplay();
            list.Add(AutomaticExemption("white.auto.hardware", Lang.F("white.auto.hardware.list", string.Join(" · ", value3)), "chip", DetailSection("white.auto.details.processes", string.Join(" · ", value3)) + "\r\n\r\n" + DetailSection("white.auto.details.tokens", string.Join(" · ", value4)) + "\r\n\r\n" + Lang.T("white.auto.details.hardware.note"), "hardware"));
            List<string> list2 = new List<string>();
            List<string> list3 = new List<string>();
            AcGroup[] groups = AntiCheatCatalog.Groups;
            foreach (AcGroup acGroup in groups)
            {
                list3.Add(acGroup.Name);
                // ACE 在普通后台治理里同样只保护 另有逐游戏「ACE 压制」开关
                list2.Add(acGroup.Name + " · " + Lang.T(acGroup.Key == "ace" ? "ac.ace.scope" : "ac.protectiononly") + "\r\n" + string.Join(" · ", acGroup.Procs));
            }
            AcProtectionGroup[] protectionOnlyGroups = AntiCheatCatalog.ProtectionOnlyGroups;
            foreach (AcProtectionGroup acProtectionGroup in protectionOnlyGroups)
            {
                list3.Add(acProtectionGroup.Name);
                list2.Add(acProtectionGroup.Name + " · " + Lang.T("ac.protectiononly") + "\r\n" + string.Join(" · ", acProtectionGroup.PatternsForDisplay()));
            }
            list.Add(AutomaticExemption("white.auto.anticheat", Lang.F("white.auto.anticheat.list", string.Join(" · ", list3.ToArray())), "acshield", Lang.T("white.auto.details.groups") + "\r\n\r\n" + string.Join("\r\n\r\n", list2.ToArray()) + "\r\n\r\n" + DetailSection("white.auto.details.tokens", string.Join(" · ", AntiCheatCatalog.NameTokensForDisplay())) + "\r\n\r\n" + DetailSection("white.auto.details.anticheatdirs", string.Join(" · ", AntiCheatCatalog.DirectoryNamesForDisplay())), "anticheat"));
            string[] value5 = PeripheralCatalog.NameKeywordsForDisplay();
            string[] value6 = PeripheralCatalog.DescriptionWordsForDisplay();
            list.Add(AutomaticExemption("white.auto.peripheral", Lang.F("white.auto.peripheral.list", string.Join(" · ", value5)), "settings", DetailSection("white.auto.details.namekeywords", string.Join(" · ", value5)) + "\r\n\r\n" + DetailSection("white.auto.details.descriptionwords", string.Join(" · ", value6)) + "\r\n\r\n" + Lang.T("white.auto.details.peripheral.note"), "peripheral"));
            string[] overlayNames = OverlayHostCatalog.ProcessNamesForDisplay();
            list.Add(AutomaticExemption("white.auto.overlay", Lang.F("white.auto.overlay.list", overlayNames.Length), "gamepad", DetailSection("white.auto.details.processes", string.Join(" · ", overlayNames)) + "\r\n\r\n" + Lang.T("white.auto.details.overlay.note"), "overlay"));
            string[] restricted = ProtectedGameRoster.Names();
            if (restricted.Length > 0)
            {
                WhitelistItem history = AutomaticExemption("ac.roster", string.Format(AutoText("{0} 个游戏 · {1}", "{0} games · {1}"), restricted.Length, string.Join(" · ", restricted)), "shield",
                    Lang.T("ac.roster.confirm") + "\r\n\r\n" + string.Join("\r\n", restricted), "roster");
                history.AccessHistory = true;
                history.Badge = AutoText("历史记录", "History");
                history.StateText = AutoText("查看与清空", "View and clear");
                list.Add(history);
            }
            string streamingProducts = string.Join(" · ", StreamingToolCatalog.ProductsForDisplay());
            list.Add(AutomaticExemption("white.auto.streaming", Lang.F("white.auto.streaming.list", streamingProducts), "chart", DetailSection("white.auto.details.products", streamingProducts) + "\r\n\r\n" + DetailSection("white.auto.details.processes", string.Join(" · ", StreamingToolCatalog.ProcessNamesForDisplay())) + "\r\n\r\n" + Lang.T("white.auto.details.streaming.note"), "streaming"));
            // 语音通话软件内置保护 对局中开黑不因后台治理卡语音
            string voiceProducts = string.Join(" · ", VoiceChatCatalog.ProductsForDisplay());
            list.Add(AutomaticExemption("white.auto.voice", Lang.F("white.auto.voice.list", voiceProducts), "pulse", DetailSection("white.auto.details.voiceproducts", voiceProducts) + "\r\n\r\n" + DetailSection("white.auto.details.processes", string.Join(" · ", VoiceChatCatalog.ProcessNamesForDisplay())) + "\r\n\r\n" + Lang.T("white.auto.details.voice.note"), "voice"));
            return list;
        }
        private static WhitelistItem AutomaticExemption(string titleKey, string subtitle, string glyph, string details, string groupId = null)
        {
            WhitelistItem whitelistItem = new WhitelistItem(null);
            whitelistItem.Automatic = true;
            whitelistItem.Title = Lang.T(titleKey);
            whitelistItem.Subtitle = subtitle;
            whitelistItem.Badge = Lang.T("white.auto.badge");
            whitelistItem.StateText = Lang.T("white.auto.state");
            whitelistItem.Glyph = glyph;
            whitelistItem.Details = details;
            whitelistItem.GroupId = groupId;
            whitelistItem.Key = "auto:" + (groupId ?? whitelistItem.Title);
            if (groupId != null && BuiltinProtectionCatalog.IsGroupEditable(groupId) && !BuiltinProtectionCatalog.IsGroupEnabled(groupId))
            {
                whitelistItem.StateText = Lang.T("white.exempt.off");
            }
            return whitelistItem;
        }
        private void ToggleBuiltinExemption(WhitelistRow row)
        {
            if (row == null || row.Item == null || string.IsNullOrEmpty(row.Item.GroupId))
            {
                return;
            }
            bool wanted = row.ToggleChecked;
            if (!ApplyBuiltinExemption(row.Item.GroupId, wanted))
            {
                row.SetToggleSilently(!wanted);
                PaviseDialog.Info(this, "PAVISE AUTO", Lang.T("white.exempt.savefailed"));
                return;
            }
            row.SetToggleSilently(wanted);
            row.Invalidate();
            SyncWhitelistRemoveAction();
        }
        // 内置豁免组停用恢复 界面开关和 MCP 共用
        private bool ApplyBuiltinExemption(string groupId, bool enabled)
        {
            if (!WhitelistOverrides.SetEnabled(groupId, enabled)) return false;
            gameMode.ApplyBuiltinExemptionChange("WhitelistExemptionChanged");
            return true;
        }
        private void ResetBuiltinExemptions()
        {
            if (!PaviseDialog.Confirm(this, "PAVISE AUTO", Lang.T("white.exempt.reset.confirm"), DlgKind.Warn)) return;
            ApplyBuiltinExemptionsReset();
        }
        private void ApplyBuiltinExemptionsReset()
        {
            WhitelistOverrides.ResetAll();
            gameMode.ApplyBuiltinExemptionChange("ResetWhitelistExemptions");
            RefreshWhitelist(true);
        }
        // 进程访问受限历史 详情弹窗和 MCP 共用
        private bool ApplyAccessHistoryClear()
        {
            ProtectedGameRoster.Clear();
            RefreshWhitelist(false);
            return ProtectedGameRoster.Names().Length == 0;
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
    }
}
