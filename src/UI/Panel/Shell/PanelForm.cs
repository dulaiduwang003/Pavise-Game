using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;

namespace PaviseApp
{
    internal partial class PanelForm : Form
    {
        private sealed class AuditFix
        {
            public Func<bool> CanFix;

            public Func<bool> CanRevert;

            public Action Fix;

            public Func<bool> FixWithResult;

            public Action Revert;

            public Func<bool> RevertWithResult;

            public string ConfirmKey;

            public string FixLabel;

            public bool UseWorker;

            public Action<bool, bool> ShowOutcome;
        }

        private sealed class CoreEditorDraftSnapshot
        {
            internal string Profile;

            internal string Expected;

            internal string Topology;

            internal string Error;

            internal ulong Mask;

            internal bool Isolation;

            internal GameProfile Baseline;

            internal string EnabledValue;
        }

        private sealed class CoreQuickChoice
        {
            internal ulong Mask;

            internal int Threads;
        }

        private sealed class CoreViewState
        {
            internal float MatrixY;

            internal float RailY;
        }

        private sealed class CoreRailGlyph : Control
        {
            private readonly string key;

            internal CoreRailGlyph(string glyph)
            {
                key = glyph;
                BackColor = Theme.Card;
                base.TabStop = false;
                SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                DsPaint.FillBackground(e.Graphics, this, Theme.Card);
                if (key == "chip")
                {
                    Glyphs.Draw(e.Graphics, key, base.ClientRectangle, Theme.Accent);
                }
                else
                {
                    PerformanceFeatureIcons.Draw(e.Graphics, base.ClientRectangle, "GmThreadBoostStrategyV1", Theme.Accent);
                }
            }
        }

        private sealed class CoreThreadSurface : RoundPanel
        {
            internal CoreThreadSurface()
            {
                UseBackdrop = true;
                BackColor = Theme.Card;
            }

            protected override void OnPaintBackground(PaintEventArgs e)
            {
                DsPaint.CardBackground(e.Graphics, this, Theme.Card);
            }

            protected override void OnPaint(PaintEventArgs e)
            {
            }
        }

        internal sealed class EnvironmentGraphicsObservation
        {

            internal bool GlobalTimerOn;

            internal bool GlobalTimerOwned;

            internal EnvironmentTuningObservation Tuning;
        }

        internal sealed class EnvironmentTuningObservation
        {
            internal PerformanceTuning.SystemEnhancementObservation[] Parts;
            internal int EnabledCount;
            internal bool RestartPending;
        }

        private sealed class EnvironmentObservationCycle
        {
            internal int Busy;

            internal int Version;

            internal int SettingsVersion = -1;

            internal DateTime StartedUtc = DateTime.MinValue;

            internal EnvironmentGraphicsObservation Snapshot;
        }

        private sealed class LibrarySearchSurface : RoundPanel
        {
            protected override void OnPaint(PaintEventArgs e)
            {
                base.OnPaint(e);
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                using (Pen pen = new Pen(Theme.Dim, Math.Max(1.2f, Theme.S(1))))
                {
                    int left = Theme.S(14);
                    int top = Theme.S(10);
                    int width = Theme.S(12);
                    e.Graphics.DrawEllipse(pen, left, top, width, width);
                    e.Graphics.DrawLine(pen, left + width - Theme.S(1), top + width - Theme.S(1), left + width + Theme.S(5), top + width + Theme.S(5));
                }
            }
        }

        private sealed class LibraryGameConfiguration : DBPanel
        {
            private readonly PanelForm owner;

            private readonly FamilySuppressionSwitch core;

            // 性能优先级和游戏线程提优只在这里逐游戏设置 默认开
            private readonly FamilySuppressionSwitch performance, threadBoost;
            private readonly TechSelect performancePriority;
            private readonly FamilySuppressionSwitch affinity;
            private readonly System.Windows.Forms.Timer failureTimer = new System.Windows.Forms.Timer { Interval = 2000 };

            // 反作弊压制只在开了这款游戏的对局里生效 默认关
            private readonly FamilySuppressionSwitch antiCheat;

            private readonly FamilySuppressionSwitch family;

            private readonly FamilySuppressionSwitch rebar;

            // NVIDIA 预渲染 1 帧 默认关 启动游戏前写入 退局恢复
            private readonly FamilySuppressionSwitch lowLatency;
            private readonly FamilySuppressionSwitch frameGeneration;
            private readonly TechSelect frameGenerationMultiplier;

            private readonly FamilySuppressionSwitch fullscreen;

            // 关闭 CFG 写进系统的逐程序设置 默认关 开启前确认风险
            private readonly FamilySuppressionSwitch controlFlowGuard;

            private readonly GameCardDetailsButton coreDetails;

            private readonly Label extensionTitle;

            private readonly Label cpuTitle;

            private readonly Label otherTitle;

            private readonly Label displayTitle;

            private readonly GameDisplayOptionRow displayRefresh;

            private readonly GameDisplayOptionRow displayResolution;

            private readonly GameDisplayOptionRow displayHdr;

            private string[] displayRefreshTokens = new string[0];

            private string[] displayResolutionTokens = new string[0];

            private bool refreshingDisplay;

            private readonly ToolTip tips = new ToolTip();

            private GameLibraryItem item;

            private GameCardExtension extension;

            private bool arranging;

            private bool showLolOptimization;

            private string extensionKey;

            internal LibraryGameConfiguration(PanelForm form, GameLibraryItem initial)
            {
                owner = form;
                base.Name = "LibraryCardConfiguration";
                BackColor = Theme.Card;
                AutoScroll = false;
                core = MakeOption("libraryCoreToggle", Lang.T("lib.cores.range"), true, form.ToggleGameCoreScheduling);
                performance = MakeOption("libraryPerformanceToggle", Lang.T("gm.scheduling.resources.title"), true, form.ToggleGamePerformancePriority);
                string[] priorityLabels = GameCpuPriorityLabels();
                int priorityWidth = Math.Max(TextRenderer.MeasureText(priorityLabels[0], DsType.Font(DsText.Body)).Width,
                    TextRenderer.MeasureText(priorityLabels[1], DsType.Font(DsText.Body)).Width);
                performancePriority = MakeRowSelect(performance, "libraryPerformancePrioritySettings", Dpi.U(priorityWidth) + 62,
                    priorityLabels, form.SetGameCpuPriority);
                threadBoost = MakeOption("libraryThreadBoostToggle", Lang.T("auto.threadboost"), false, form.ToggleGameThreadBoost);
                antiCheat = MakeOption("libraryAceToggle", Lang.T("lib.ace"), false, form.ToggleGameAntiCheatSuppression);
                family = MakeOption("libraryFamilyToggle", Lang.T("lib.family.suppress"), false, form.ToggleGameFamilySuppression);
                rebar = MakeOption("libraryRebarToggle", Lang.T("lib.rebar"), false, form.ToggleGameRebar);
                lowLatency = MakeOption("libraryLowLatencyToggle", Lang.T("lib.lowlatency"), false, form.ToggleGameLowLatency);
                frameGeneration = MakeOption("libraryFrameGenerationToggle", FrameGenerationTitle(), true, form.ToggleGameFrameGeneration);
                frameGenerationMultiplier = MakeRowSelect(frameGeneration, "libraryFrameGenerationSettings", 80,
                    new[] { "2×", "3×" }, (id, index) => form.SetGameFrameGenerationMultiplier(id, index + 2));
                fullscreen = MakeOption("libraryFullscreenToggle", Lang.T("lib.fso"), false, form.ToggleGameFullscreenOptimizations);
                controlFlowGuard = MakeOption("libraryCfgToggle", Lang.T("lib.cfg"), false, form.ToggleGameControlFlowGuard);
                core.IconKey = "core";
                core.DetailsWidth = 62;
                performance.IconKey = "core";
                threadBoost.IconKey = "core";
                antiCheat.IconKey = "ace";
                family.IconKey = "family";
                rebar.IconKey = "rebar";
                lowLatency.IconKey = "lowlatency";
                frameGeneration.IconKey = "fullscreen";
                fullscreen.IconKey = "fullscreen";
                controlFlowGuard.IconKey = "cfg";
                coreDetails = new GameCardDetailsButton
                {
                    Name = "libraryCoreSettings",
                    ShowAdjustLabel = true,
                    OwnerRow = core,
                    AccessibleName = Lang.T("lib.cores.range")
                };
                GameCardDetailsButton gameCardDetailsButton = coreDetails;
                EventHandler value = delegate
                {
                    if (item != null)
                    {
                        owner.OpenLibraryCoreScheduling(item.Profile.Id);
                    }
                };
                gameCardDetailsButton.Click += value;
                // 原生 CheckBox 只绘制开关行 调整按钮由外层面板管理显示与点击层级
                base.Controls.Add(coreDetails);
                coreDetails.BringToFront();
                core.DetailsOverlay = coreDetails;
                extensionTitle = SectionLabel("libraryExtensionTitle", AutoText("游戏专属", "Game options"));
                // 渲染可选核心受游戏核心范围约束 资源优先级在渲染调度的调整窗口内统一保存
                cpuTitle = SectionLabel("libraryCpuTitle", AutoText("调度与优先级", "Scheduling & priority"));
                otherTitle = SectionLabel("libraryOtherTitle", AutoText("其他", "Other"));
                displayTitle = SectionLabel("libraryDisplayTitle", Lang.T("lib.display.group"));
                displayRefresh = MakeDisplayRow("libraryDisplayRefreshRow", "libraryDisplayRefreshSelect", Lang.T("lib.display.refresh"), "display", delegate(int idx)
                {
                    if (!refreshingDisplay && item != null && item.Profile != null && idx >= 0 && idx < displayRefreshTokens.Length)
                    {
                        form.SetGameDisplayRefreshRate(item.Profile.Id, displayRefreshTokens[idx]);
                    }
                });
                displayResolution = MakeDisplayRow("libraryDisplayResolutionRow", "libraryDisplayResolutionSelect", Lang.T("lib.display.resolution"), "display", delegate(int idx)
                {
                    if (!refreshingDisplay && item != null && item.Profile != null && idx >= 0 && idx < displayResolutionTokens.Length)
                    {
                        form.SetGameDisplayResolution(item.Profile.Id, displayResolutionTokens[idx]);
                    }
                });
                displayHdr = MakeDisplayRow("libraryDisplayHdrRow", "libraryDisplayHdrSelect", Lang.T("lib.display.hdr"), "hdr", delegate(int idx)
                {
                    if (!refreshingDisplay && item != null && item.Profile != null && idx >= 0 && idx < 3)
                    {
                        form.SetGameDisplayHdr(item.Profile.Id, idx == 1 ? "on" : (idx == 2 ? "off" : "unchanged"));
                    }
                });
                displayHdr.Selector.MaxVisibleItems = 4;
                displayHdr.Selector.SetItems(new[]
                {
                    Lang.T("lib.display.unchanged"),
                    Lang.T("lib.display.hdr.on"),
                    Lang.T("lib.display.hdr.off")
                });
                owner.BuildCriticalThreadEditor(this, form.ContentW);
                affinity = owner.criticalThreadEnabled;
                owner.criticalThreadEditor.SizeChanged += delegate
                {
                    Arrange();
                };
                core.TabIndex = 0;
                coreDetails.TabIndex = 1;
                owner.criticalThreadEditor.TabIndex = 2;
                performance.TabIndex = 3;
                performancePriority.TabIndex = 4;
                threadBoost.TabIndex = 5;
                antiCheat.TabIndex = 6;
                family.TabIndex = 7;
                rebar.TabIndex = 8;
                lowLatency.TabIndex = 9;
                frameGeneration.TabIndex = 10;
                frameGenerationMultiplier.TabIndex = 11;
                fullscreen.TabIndex = 12;
                controlFlowGuard.TabIndex = 13;
                displayRefresh.TabIndex = 14;
                displayResolution.TabIndex = 15;
                displayHdr.TabIndex = 16;
                RefreshItem(initial);
                failureTimer.Tick += delegate { RefreshSchedulingFailures(); };
                HandleCreated += delegate { failureTimer.Enabled = Visible; };
                VisibleChanged += delegate { failureTimer.Enabled = Visible && IsHandleCreated && !Disposing; };
                HandleDestroyed += delegate { failureTimer.Stop(); };
            }

            internal static string CoreRangeSummary(ManualCorePlan plan)
            {
                int count = AutoCores.CountBits(plan.GameMask);
                string ranges = "CPU" + CpuTopology.DescribeRanges(plan.GameMask);
                return (count <= 1 ? ranges : count + AutoText(" 核 · ", " CPUs · ") + ranges)
                    + (plan.Isolation ? AutoText(" · 隔离", " · isolated") : "");
            }

            private Label SectionLabel(string name, string text)
            {
                Label label = new Label
                {
                    Name = name,
                    Text = text,
                    Font = Theme.UI(9f, true),
                    ForeColor = Theme.Dim,
                    BackColor = Theme.Card,
                    TextAlign = ContentAlignment.MiddleLeft,
                    AutoSize = false,
                    TabStop = false,
                    UseMnemonic = false
                };
                base.Controls.Add(label);
                return label;
            }

            private TechSelect MakeRowSelect(FamilySuppressionSwitch row, string name, int width, string[] labels, Action<string, int> save)
            {
                var select = new TechSelect { Name = name, CurrentBadge = Lang.T("schedule.manual.selected") };
                select.SetItems(labels);
                select.SelectionChanged += delegate(int index) { if (item != null) save(item.Profile.Id, index); };
                row.DetailsWidth = width;
                row.DetailsOverlay = select;
                Controls.Add(select);
                return select;
            }

            private GameDisplayOptionRow MakeDisplayRow(string rowName, string selectName, string titleText, string iconKey, Action<int> onChanged)
            {
                GameDisplayOptionRow row = new GameDisplayOptionRow();
                row.Name = rowName;
                row.Title = titleText;
                row.IconKey = iconKey;
                row.Surface = Theme.Card;
                row.Selector.Name = selectName;
                row.Selector.SelectionChanged += onChanged;
                base.Controls.Add(row);
                return row;
            }

            private FamilySuppressionSwitch MakeOption(string name, string text, bool isCore, Action<GameLibraryItem> action)
            {
                FamilySuppressionSwitch familySuppressionSwitch = new FamilySuppressionSwitch(isCore);
                familySuppressionSwitch.Name = name;
                familySuppressionSwitch.Text = text;
                familySuppressionSwitch.Surface = Theme.Card;
                FamilySuppressionSwitch familySuppressionSwitch2 = familySuppressionSwitch;
                familySuppressionSwitch2.Click += delegate
                {
                    if (item != null)
                    {
                        action(item);
                    }
                };
                base.Controls.Add(familySuppressionSwitch2);
                return familySuppressionSwitch2;
            }

            internal void RefreshItem(GameLibraryItem fresh)
            {
                item = fresh;
                if (item == null || item.Profile == null)
                {
                    ApplySchedulingStatus(null, null, null, null);
                    showLolOptimization = false;
                    family.Visible = family.TabStop = family.Checked = false;
                    Arrange();
                    return;
                }
                GameProfile profile = item.Profile;
                showLolOptimization = FamilyBoundary.SupportsLolOptimization(profile.ExecutablePath);
                // 压制家族进程放在英雄联盟卡片里 对局真无头右侧 这一行只保留状态不再显示
                family.Visible = family.TabStop = false;
                owner.SyncCriticalThreadEditor(profile);
                PolicySnapshot corePolicy = PolicyResolver.For(profile);
                core.Checked = corePolicy.AutoCoresAllowed;
                ManualCorePlan corePlan = corePolicy.ManualCores;
                core.Summary = !core.Checked ? ""
                    : corePlan == null ? AutoText("尚未选择范围", "No range selected")
                    : CoreRangeSummary(corePlan);
                core.SummaryColor = core.Checked && corePlan == null ? Theme.Warning : Color.Empty;
                // 没单独关掉的游戏显示为开
                performance.Checked = corePolicy.BoostGame;
                performancePriority.SetSilently(GameCpuPriorityIndex(corePolicy));
                performancePriority.Enabled = !owner.boostChangeBusy;
                performancePriority.AccessibleName = profile.Name + " · " + Lang.T("lib.priority.cpu.class");
                performancePriority.AccessibleDescription = Lang.T("gm.scheduling.resources.detail");
                tips.SetToolTip(performancePriority, performancePriority.AccessibleDescription);
                threadBoost.Checked = corePolicy.ThreadBoostOn;
                performance.Summary = threadBoost.Summary = "";
                performance.Enabled = threadBoost.Enabled = !owner.boostChangeBusy;
                family.Checked = showLolOptimization && profile.SuppressFamilyBackground;
                family.Gated = !item.RendererObserved;
                rebar.Checked = corePolicy.NvRebar;
                rebar.Summary = rebar.Checked ? (corePolicy.NvRebarLarge ? "1.5 GB" : "1 GB") : "";
                lowLatency.Checked = corePolicy.NvLowLatency;
                frameGeneration.Checked = FrameGenerationService.IsEnabled(profile);
                frameGeneration.AccessibleName = profile.Name + " · " + frameGeneration.Text;
                bool frameGenerationOs = FrameGenerationService.OsSupported;
                frameGeneration.Enabled = frameGenerationOs || frameGeneration.Checked;
                frameGeneration.Summary = frameGenerationOs ? "" : Lang.T("lib.framegen.os");
                frameGenerationMultiplier.Visible = frameGenerationOs;
                frameGeneration.AccessibleDescription = frameGenerationOs ? Lang.T("lib.framegen.tip") : Lang.T("lib.framegen.os");
                tips.SetToolTip(frameGeneration, frameGeneration.AccessibleName + Environment.NewLine + frameGeneration.AccessibleDescription);
                frameGenerationMultiplier.SetSilently(FrameGenerationService.MultiplierFor(profile) - 2);
                frameGenerationMultiplier.AccessibleName = profile.Name + " · " + Lang.T("lib.framegen.multiplier");
                tips.SetToolTip(frameGenerationMultiplier, frameGenerationMultiplier.AccessibleName);
                fullscreen.Checked = profile.DisableFullscreenOptimizations;
                antiCheat.Checked = AntiCheatSuppressionPolicy.Enabled(profile);
                antiCheat.Summary = Lang.T(antiCheat.Checked ? "lib.ace.on" : "lib.ace.off");
                antiCheat.Enabled = !owner.antiCheatChangeBusy;
                family.Enabled = !owner.familyChangeBusy;
                rebar.Enabled = !owner.rebarChangeBusy;
                lowLatency.Enabled = !owner.lowLatencyChangeBusy;
                fullscreen.Enabled = !owner.fullscreenOptimizationsChangeBusy;
                controlFlowGuard.Checked = profile.DisableControlFlowGuard;
                controlFlowGuard.Enabled = !owner.cfgChangeBusy;
                FamilySuppressionSwitch[] familySuppressionSwitchItems = new FamilySuppressionSwitch[9] { core, performance, threadBoost, antiCheat, family, rebar, lowLatency, fullscreen, controlFlowGuard };
                string[] textEntries = new string[9]
                {
                    "lib.cores.toggle.tip",
                    "gm.scheduling.resources.detail",
                    "lib.threadboost.tip",
                    "lib.ace.tip",
                    item.RendererObserved ? "lib.family.tip" : "lib.family.gated.body",
                    "lib.rebar.tip",
                    "lib.lowlatency.tip",
                    "lib.fso.tip",
                    "lib.cfg.tip"
                };
                for (int i = 0; i < familySuppressionSwitchItems.Length; i++)
                {
                    familySuppressionSwitchItems[i].AccessibleName = profile.Name + " · " + familySuppressionSwitchItems[i].Text;
                    familySuppressionSwitchItems[i].AccessibleDescription = Lang.T(textEntries[i]);
                    tips.SetToolTip(familySuppressionSwitchItems[i], familySuppressionSwitchItems[i].AccessibleDescription);
                }
                RefreshDisplayRows(profile);
                RefreshSchedulingFailures();
                string profileIdentity = profile.Id + "|" + profile.Root + "|" + profile.ExecutablePath;
                if (extensionKey != profileIdentity)
                {
                    if (extension != null)
                    {
                        extension.Dispose();
                    }
                    extension = null;
                    extensionKey = profileIdentity;
#if PAVISE_SELFTEST
                    if (true) extension = owner.LibraryExtensionForTest == null ? null : owner.LibraryExtensionForTest(profile);
                    else
#endif
                    extension = GameExtension.CreateCard(profile);
                    if (extension != null)
                    {
                        extension.Name = "LibraryGameExtension";
                        extension.SetSurface(Theme.Card);
                        extension.FamilyToggleRequested = delegate
                        {
                            if (item != null) owner.ToggleGameFamilySuppression(item);
                        };
                        base.Controls.Add(extension);
                    }
                }
                if (extension != null)
                    extension.SetFamilyOption(showLolOptimization, family.Checked, !owner.familyChangeBusy,
                        Lang.T(item.RendererObserved ? "lib.family.tip" : "lib.family.gated.body"));
                Arrange();
                Invalidate(true);
            }

            private void RefreshDisplayRows(GameProfile profile)
            {
                GameDisplayPolicy dp = profile.DisplayPolicy;
                refreshingDisplay = true;
                try
                {
                    List<int> rates = new List<int>(GameDisplayLease.SupportedRefreshRates());
                    if (dp.RefreshHz > 0 && !rates.Contains(dp.RefreshHz))
                    {
                        rates.Add(dp.RefreshHz);
                        rates.Sort();
                    }
                    string[] hzTokens = new string[rates.Count + 1];
                    string[] hzLabels = new string[rates.Count + 1];
                    hzTokens[0] = "0";
                    hzLabels[0] = Lang.T("lib.display.unchanged");
                    int selectedHzIndex = 0;
                    for (int i = 0; i < rates.Count; i++)
                    {
                        hzTokens[i + 1] = rates[i].ToString(System.Globalization.CultureInfo.InvariantCulture);
                        hzLabels[i + 1] = hzTokens[i + 1] + " Hz";
                        if (rates[i] == dp.RefreshHz)
                        {
                            selectedHzIndex = i + 1;
                        }
                    }
                    displayRefreshTokens = hzTokens;
                    displayRefresh.Selector.SetItems(hzLabels);
                    displayRefresh.Selector.SetSilently(selectedHzIndex);
                    displayRefresh.ActiveHighlight = dp.RefreshHz > 0;
                    displayRefresh.Enabled = !owner.displayChangeBusy;

                    List<string> resolutions = new List<string>(GameDisplayLease.SupportedResolutions());
                    if (dp.HasResolution && !resolutions.Exists(delegate(string r) { return string.Equals(r, dp.ResolutionString, StringComparison.OrdinalIgnoreCase); }))
                    {
                        resolutions.Add(dp.ResolutionString);
                    }
                    string[] resTokens = new string[resolutions.Count + 1];
                    string[] resLabels = new string[resolutions.Count + 1];
                    resTokens[0] = "unchanged";
                    resLabels[0] = Lang.T("lib.display.unchanged");
                    int selectedResIndex = 0;
                    for (int i = 0; i < resolutions.Count; i++)
                    {
                        resTokens[i + 1] = resolutions[i];
                        resLabels[i + 1] = resolutions[i].Replace("x", " \u00d7 ");
                        if (dp.HasResolution && string.Equals(resolutions[i], dp.ResolutionString, StringComparison.OrdinalIgnoreCase))
                        {
                            selectedResIndex = i + 1;
                        }
                    }
                    displayResolutionTokens = resTokens;
                    displayResolution.Selector.SetItems(resLabels);
                    displayResolution.Selector.SetSilently(selectedResIndex);
                    displayResolution.ActiveHighlight = dp.HasResolution;
                    displayResolution.Enabled = !owner.displayChangeBusy;

                    int hdrIndex = dp.Hdr == GameDisplayHdrMode.On ? 1 : (dp.Hdr == GameDisplayHdrMode.Off ? 2 : 0);
                    displayHdr.Selector.SetSilently(hdrIndex);
                    displayHdr.ActiveHighlight = dp.Hdr != GameDisplayHdrMode.Unchanged;
                    displayHdr.Enabled = !owner.displayChangeBusy;

                    GameDisplayOptionRow[] dRows = new[] { displayRefresh, displayResolution, displayHdr };
                    string[] dTips = new[] { "lib.display.refresh.tip", "lib.display.resolution.tip", "lib.display.hdr.tip" };
                    for (int i = 0; i < dRows.Length; i++)
                    {
                        string tip = Lang.T(dTips[i]);
                        dRows[i].AccessibleName = profile.Name + " \u00b7 " + dRows[i].Title;
                        dRows[i].AccessibleDescription = tip;
                        dRows[i].Selector.AccessibleName = dRows[i].AccessibleName;
                        dRows[i].Selector.AccessibleDescription = tip;
                        tips.SetToolTip(dRows[i], tip);
                        tips.SetToolTip(dRows[i].Selector, tip);
                    }
                }
                finally
                {
                    refreshingDisplay = false;
                }
            }

            private static void ArrangeRowSelect(FamilySuppressionSwitch row, TechSelect select)
            {
                int width = Theme.S(row.DetailsWidth - 8);
                select.SetBounds(row.Right - width - Theme.S(4), row.Top + Theme.S(4), width, Theme.S(32));
                select.BringToFront();
            }

            internal void RefreshSchedulingFailures()
            {
                if (item == null || item.Profile == null || owner.gameMode == null) return;
                string id = item.Profile.Id;
                string coreFailure, affinityFailure, performanceKey, boostKey;
                owner.gameMode.GetAffinityFailures(id, out coreFailure, out affinityFailure);
                owner.gameMode.GetPriorityFailureKeys(id, out performanceKey, out boostKey);
                ApplySchedulingStatus(coreFailure, affinityFailure, performanceKey, boostKey);
            }

            private void ApplySchedulingStatus(string coreKey, string affinityKey, string performanceKey, string boostKey)
            {
                SetFailure(core, PolicyCatalog.KeyAutoCores, coreKey, Lang.T("lib.cores.toggle.tip"));
                SetFailure(affinity, PolicyCatalog.KeyGameScheduling, affinityKey, owner.criticalThreadHelp.Text);
                string realtimeStatusKey = item != null && item.Profile != null && owner.gameMode != null
                    ? owner.gameMode.GetRealtimePriorityStatusKey(item.Profile.Id) : null;
                string realtimeStatus = Lang.T(realtimeStatusKey) ?? "";
                bool denied = realtimeStatusKey == "lib.runtime.realtime.privilege" || realtimeStatusKey == "lib.runtime.realtime.denied";
                bool realtimeWarning = denied || realtimeStatusKey == "lib.runtime.realtime.high" || realtimeStatusKey == "lib.runtime.realtime.notApplied";
                if ((realtimeWarning && performanceKey == "lib.runtime.priority.cpu") || (denied && performanceKey == "lib.runtime.priority.access"))
                    performanceKey = null;
                if (performance.Summary != realtimeStatus)
                {
                    performance.Summary = realtimeStatus;
                    performance.SummaryColor = realtimeWarning ? Theme.Warning : Color.Empty;
                    performance.Invalidate();
                }
                string priorityHelp = Lang.T("gm.scheduling.resources.detail");
                if (realtimeStatus.Length > 0) priorityHelp = realtimeStatus + Environment.NewLine + priorityHelp;
                SetFailure(performance, PolicyCatalog.KeyBoost, performanceKey, priorityHelp);
                performancePriority.AccessibleDescription = priorityHelp;
                if (tips.GetToolTip(performancePriority) != priorityHelp) tips.SetToolTip(performancePriority, priorityHelp);
                SetFailure(threadBoost, ThreadBoostSelection.Key, boostKey, Lang.T("lib.threadboost.tip"));
            }

            private void SetFailure(FamilySuppressionSwitch row, string key, string runtimeKey, string help)
            {
                string saveFailure = null;
                if (item != null && item.Profile != null)
                    owner.schedulingSaveErrors.TryGetValue(item.Profile.Id + "|" + key, out saveFailure);
                string failure = (row.Checked ? Lang.T(runtimeKey) : null) ?? Lang.T(saveFailure);
                if (row.Failure != failure)
                {
                    row.Failure = failure;
                    row.Invalidate();
                }
                string description = failure == null ? help : failure + Environment.NewLine + help;
                if (row.AccessibleDescription != description) row.AccessibleDescription = description;
                if (tips.GetToolTip(row) != description) tips.SetToolTip(row, description);
            }

            protected override void OnSizeChanged(EventArgs e)
            {
                base.OnSizeChanged(e);
                Arrange();
            }

            private void Arrange()
            {
                if (arranging || core == null || affinity == null || coreDetails == null)
                {
                    return;
                }
                arranging = true;
                int contentHeight;
                try
                {
                    int width = Math.Max(1, base.Width);
                    FamilySuppressionSwitch[] otherRows = new[] { rebar, lowLatency, frameGeneration, fullscreen, controlFlowGuard };
                    family.Bounds = Rectangle.Empty;
                    int minimumOtherWidth = Theme.S(240);
                    foreach (FamilySuppressionSwitch row in otherRows)
                        minimumOtherWidth = Math.Max(minimumOtherWidth, row.PreferredSize.Width);

                    // 左栏标题后要容纳摘要、开关和“调整”。两栏都放得下才并排。
                    int summaryColumn = Math.Max(Math.Max(core.NaturalSummaryLeft(), affinity.NaturalSummaryLeft()),
                        Math.Max(performance.NaturalSummaryLeft(), threadBoost.NaturalSummaryLeft()));
                    int minimumSchedulingWidth = Math.Max(performance.PreferredSize.Width, Math.Max(Theme.S(384), summaryColumn + Theme.S(200)));
                    int gap = Theme.S(16);
                    int available = width - gap;
                    bool twoColumns = available >= minimumSchedulingWidth + minimumOtherWidth;
                    int schedulingWidth = twoColumns
                        ? Math.Max(minimumSchedulingWidth, Math.Min(available * 3 / 5, available - minimumOtherWidth))
                        : width;
                    int otherLeft = twoColumns ? schedulingWidth + gap : 0;
                    int otherWidth = width - otherLeft;

                    cpuTitle.SetBounds(Theme.S(4), Theme.S(2), Math.Max(1, schedulingWidth - Theme.S(8)), Theme.S(22));
                    core.SetBounds(0, cpuTitle.Bottom + Theme.S(4), schedulingWidth, Theme.S(40));
                    coreDetails.SetBounds(Math.Max(0, core.Width - Theme.S(65)), core.Top + Theme.S(2), Theme.S(64), Theme.S(36));
                    coreDetails.BringToFront();
                    owner.criticalThreadEditor.SetBounds(0, core.Bottom + Theme.S(8), schedulingWidth, owner.criticalThreadEditor.Height);
                    // 核心范围和渲染调度的行内摘要保持同列
                    if (core.SummaryLeft != summaryColumn || affinity.SummaryLeft != summaryColumn)
                    {
                        core.SummaryLeft = affinity.SummaryLeft = performance.SummaryLeft = threadBoost.SummaryLeft = summaryColumn;
                        core.Invalidate();
                        owner.criticalThreadEnabled.Invalidate();
                    }
                    // 亲和性下面接这款游戏的性能优先级和游戏线程提优 三项同属“调度与优先级”
                    performance.SetBounds(0, owner.criticalThreadEditor.Bottom + Theme.S(8), schedulingWidth, Theme.S(40));
                    threadBoost.SetBounds(0, performance.Bottom + Theme.S(8), schedulingWidth, Theme.S(40));
                    antiCheat.SetBounds(0, threadBoost.Bottom + Theme.S(8), schedulingWidth, Theme.S(40));
                    int otherTop = twoColumns ? cpuTitle.Top : antiCheat.Bottom + Theme.S(12);
                    otherTitle.SetBounds(otherLeft + Theme.S(4), otherTop, Math.Max(1, otherWidth - Theme.S(8)), Theme.S(22));
                    int rowTop = otherTitle.Bottom + Theme.S(4);
                    foreach (FamilySuppressionSwitch row in otherRows)
                    {
                        row.SetBounds(otherLeft, rowTop, otherWidth, Theme.S(40));
                        rowTop = row.Bottom + Theme.S(8);
                    }
                    ArrangeRowSelect(performance, performancePriority);
                    ArrangeRowSelect(frameGeneration, frameGenerationMultiplier);
                    int uOffset = Dpi.U(Math.Max(antiCheat.Bottom, controlFlowGuard.Bottom)) + 8;
                    displayTitle.SetBounds(Theme.S(4), Theme.S(uOffset + 4), Math.Max(1, width - Theme.S(8)), Theme.S(22));
                    displayRefresh.SetBounds(0, displayTitle.Bottom + Theme.S(4), width, Theme.S(40));
                    displayResolution.SetBounds(0, displayRefresh.Bottom + Theme.S(8), width, Theme.S(40));
                    displayHdr.SetBounds(0, displayResolution.Bottom + Theme.S(8), width, Theme.S(40));
                    uOffset = Dpi.U(displayHdr.Bottom) + 8;
                    extensionTitle.Visible = extension != null;
                    if (extension != null)
                    {
                        extensionTitle.SetBounds(Theme.S(4), Theme.S(uOffset + 8), Math.Max(1, width - Theme.S(8)), Theme.S(24));
                        int px = extension.PreferredHeightForWidth(width);
                        extension.SetBounds(0, Theme.S(uOffset + 40), width, px);
                        extension.Visible = true;
                        uOffset += 44 + Dpi.U(px);
                    }
                    contentHeight = Theme.S(uOffset);
                }
                finally
                {
                    arranging = false;
                }
                // 高度变化可能让视口增减滚动条，此时允许按最终宽度重新排版。
                base.Height = contentHeight;
                Invalidate(true);
            }

            protected override void Dispose(bool disposing)
            {
                if (disposing)
                {
                    failureTimer.Dispose();
                    tips.Dispose();
                }
                base.Dispose(disposing);
            }
        }

        internal sealed class WhitelistItem
        {
            public readonly WhitelistRuleView View;

            public string Key;

            public string Title;

            public string Subtitle;

            public string Badge;

            public string StateText;

            public string Glyph;

            public string Details;

            // 自动行对应的内置保护组 id 没有对应组的行留空
            public string GroupId;

            public bool Automatic;

            // 平台规则等非自动行也可能有可展示的匹配说明
            public bool DetailsAvailable;

            // 进程访问受限历史 点开可查看与清空
            public bool AccessHistory;

            // 用户手动添加的外设关键词 不来自规则视图 删除时走关键词存储
            public string Keyword;

            public WhitelistItem(WhitelistRuleView view)
            {
                View = view;
            }

            public override string ToString()
            {
                if (View != null)
                {
                    return View.Rule.Value;
                }
                return Title ?? "";
            }
        }

        private sealed class PageHook
        {
            public readonly DBPanel Panel;

            public readonly Action<bool> OnActiveChanged;

            public readonly Action OnTick;

            public PageHook(DBPanel panel, Action<bool> onActiveChanged, Action onTick)
            {
                Panel = panel;
                OnActiveChanged = onActiveChanged;
                OnTick = onTick;
            }
        }

        [StructLayout(LayoutKind.Sequential, Pack = 4)]
        private struct PowerBroadcastSetting
        {
            internal Guid PowerSetting;

            internal uint DataLength;
        }

        private sealed class UiPalette
        {
            private readonly Color[] colors = new Color[25]
            {
                Theme.Bg,
                Theme.Nav,
                Theme.Card,
                Theme.CardHover,
                Theme.Inset,
                Theme.Stroke,
                Theme.StrokeHi,
                Theme.Fg,
                Theme.Dim,
                Theme.Faint,
                Theme.Green,
                Theme.Danger,
                Theme.Warning,
                Theme.TrackOff,
                Theme.Accent,
                Theme.Accent2,
                Theme.Sel,
                Theme.DimTint,
                Theme.OnAccent,
                Theme.ModeColor(PerformancePreset.Standard),
                Theme.ModeColor(PerformancePreset.Competitive),
                Theme.ModeColor(PerformancePreset.Extreme),
                Theme.ModeColor2(PerformancePreset.Standard),
                Theme.ModeColor2(PerformancePreset.Competitive),
                Theme.ModeColor2(PerformancePreset.Extreme)
            };

            internal Color Remap(Color source, UiPalette next)
            {
                if (source.IsEmpty || source.A == 0)
                {
                    return source;
                }
                int toArgbMask = source.ToArgb() & 0xFFFFFF;
                for (int i = 0; i < colors.Length; i++)
                {
                    if ((colors[i].ToArgb() & 0xFFFFFF) == toArgbMask)
                    {
                        return Color.FromArgb(source.A, next.colors[i].R, next.colors[i].G, next.colors[i].B);
                    }
                }
                return source;
            }
        }







        internal const int DescMaxLines = 3;

        internal const int CollapseChevronW = 20;

        internal const float StatusFontMax = 14.5f;

        internal const float StatusFontMin = 9.5f;




        private Label lblAboutUpdate;

        private AboutHeroPanel aboutHeroPanel;

        private RoundPanel aboutIdentityPanel;

        private RoundPanel aboutReleasePanel;

        private Label[] aboutHeroLabels;

        private Control[][] aboutMetricControls;

        private bool aboutArranging;

        private Size aboutViewport;

        private int aboutContentTop;

        private bool auditArranging;

        private DBPanel pageAudit;

        private DBPanel auditScroll;

        private ScanView auditScan;

        private PillButton btnAuditStart;

        private Label lblAuditStatus;

        private PillButton btnAuditRun;

        private PillButton btnAuditFixAll;

        private PillButton btnAuditCancel;

        private int auditBusy;

        private int auditRunVersion;

        private bool auditRendered;

        private volatile bool auditCancelRequested;

        private AuditReport auditReport;

        private GpuIrqResult auditIrqFix;

        private bool autoIgnoreDialogOpen;

        private PerformanceFeatureGrid performanceGrid;

        private readonly List<Action> automationSync = new List<Action>();

        private bool automationUpdating;

        private DBPanel coreEditor;

        private CoreMatrix coreEditMatrix;

        private Toggle coreIsolationToggle;

        private Label coreEditorTitle;

        private Label coreEditorHelp;

        private Label coreEditorIsolation;

        private Label coreEditorResult;

        private PlanComparison corePlanPreview;

        private PillButton coreSaveButton;

        private PillButton coreResetButton;

        private GameProfile coreDraftBaseline;

        private string coreDraftEnabledValue;

        private string coreDraftProfile;

        private string coreDraftExpected;

        private string coreDraftTopology;

        private string coreSaveError;

        private CoreEditorDraftSnapshot coreRebuildDraft;

        private string coreProfileId;

        private AdvancedBackBar coreBackBar;

        private DBPanel coreScrollPanel;

        private CoreMatrix coreMatrix;

        private RoundPanel coreStatusPanel;

        private RoundPanel coreLivePanel;

        private RoundPanel coreMapPanel;

        private Label lblCoreState;

        private Label lblCoreReason;

        private Label lblCoreRule;

        private Label lblCorePlan;

        private Label lblCoreReserved;

        private Label lblCoreTelemetry;


        private Panel coreQuickPanel;

        private RoundPanel criticalThreadEditor;

        private Label criticalThreadTitle;

        private Label criticalThreadHelp;

        private Label criticalThreadCompanion;

        private Label criticalThreadResult;

        private Label criticalThreadRuntime;

        private FamilySuppressionSwitch criticalThreadEnabled;

        private bool criticalThreadIssue;

        private string criticalThreadProfile;

        private string criticalThreadExpected;

        private string criticalThreadError;

        private ulong criticalThreadAll;

        private ulong criticalThreadAllowed;

        private ulong criticalThreadReserved;

        private ulong[] criticalThreadPhysical = new ulong[0];

        private bool criticalThreadTopologyTrusted;

        private bool criticalThreadSyncing;

        private string criticalThreadAllowedError;

        private CriticalThreadUiState criticalThreadView;

        private CoreIdentityStrip coreIdentity;

        private DBPanel coreMatrixViewport;

        private DBPanel coreRightRail;

        private DBPanel coreActions;

        private Label coreSelectedCount;

        private Label coreTopologyCount;

        private Label coreIsolationHint;

        private PerformanceInfoButton coreRangeInfo;

        private PerformanceInfoButton coreIsolationInfo;

        private Control coreIsolationGlyph;

        private bool coreWorkspaceArranging;

        private bool coreWorkspaceSyncing;

        private bool coreWorkspaceCompact;

        private string coreWorkspaceLayoutKey;

        private int coreMatrixLayoutWidth;

        private string coreCpuLine;

        private float coreLayoutScale = 1f;

        private DataOperationProgressCard dataOperationPanel;

        private EnvironmentObservationCycle environmentObservation = new EnvironmentObservationCycle();

        private readonly ProcessActionFailureBudget environmentObservationFailures = new ProcessActionFailureBudget();
        private readonly ProcessActionFailureBudget runningObservationFailures = new ProcessActionFailureBudget();
        private int environmentConfigurationGeneration = -1;
        private string environmentConfigurationSignature;

        private readonly Dictionary<string, bool> environmentPreferenceOverrides = new Dictionary<string, bool>();

        private readonly Dictionary<string, Toggle> environmentPerformanceSwitches = new Dictionary<string, Toggle>();

        private readonly Dictionary<string, SettingCard> environmentPerformanceCards = new Dictionary<string, SettingCard>();

        private Toggle swEnvironmentGameDvr;

        private SettingCard cardEnvironmentGameDvr;

        private GameCardDetailsButton systemEnhancementAdjust;

        private SystemEnhancementDialog systemEnhancementDialog;

        private SettingCard cardPerformanceEnvironmentBundle;

        private DBPanel pageIrq;

        private GameLibraryGallery lstGames;

        private FamilySuppressionSwitch swAutoAdd;

        private Label lblLibraryHint;

        private Label lblLibraryCount;

        private bool familyChangeBusy;

        private bool boostChangeBusy;

        private bool rebarChangeBusy;

        private bool lowLatencyChangeBusy;

        private bool fullscreenOptimizationsChangeBusy;

        private bool cfgChangeBusy;

        private bool displayChangeBusy;

        private bool antiCheatChangeBusy;

        private EmptyStatePanel gameListPanel;

        private readonly Dictionary<string, Bitmap> gameIconCache = new Dictionary<string, Bitmap>(StringComparer.OrdinalIgnoreCase);

        private int runningBusy;

        private int runningPending;

        private int runningVersion;

        private long nextRunningProbeTicks;

        private static readonly long RunningProbeIntervalTicks = TimeSpan.FromSeconds(5.0).Ticks;

        private RoundPanel librarySearchPanel;

        private TextBox librarySearch;


        private PillButton libraryAdd;

        private SettingsButton libraryAutoSettings;

        private string librarySelectedId;

        private string librarySearchText = "";


        private bool libraryArranging;

        private Size libraryViewport;

        private GameConfigurationDialog libraryConfigurationDialog;

        private string libraryConfigurationCoreTarget;

        private LogStreamView logStream;

        private RoundPanel logWrap;

        private Label lblLogStreamHint;

        private Toggle swLogWrites;

        private bool logIssues = true;

        private PillButton logIssuesButton;

        private PillButton logNormalButton;

        private long logSeenVersion = -1L;

        private LogStreamView logSeenStream;

        private OverviewMemoryCleanupControl overviewMemoryCleanup;

        private ManualMemoryReport manualMemoryReport;

        private int manualMemoryPending;

        private volatile bool manualMemoryDisposed;

        private bool manualMemoryDisposeRegistered;

        private int manualMemoryProgressNumber = 1;

        private ManualMemoryStep manualMemoryProgressStep;

        private OverviewSpecItem[] overviewSpecs;

        private OverviewUsageItem[] overviewUsage;

        private OverviewHardwareInfo overviewHardware;

        private OverviewResourceSnapshot overviewResources;

        private readonly object overviewReaderGate = new object();

        private OverviewTelemetryReader overviewReader;

        private volatile int overviewHudGeneration;

        private int overviewTelemetryPending;

        private int overviewReaderGeneration = -1;

        private volatile bool overviewTelemetryActive;

        private bool overviewDisposeRegistered;

        private volatile bool overviewTelemetryDisposed;

        private bool uiForeground = true;
        private long overviewNextTelemetry;

        private Toggle swGame;

        private PaviseCore paviseCore;

        private StatusDot statusDot;

        private PerformanceInfoButton overviewArmedInfo;

        private Label lblStatus;

        private Label lblOverviewBoost;

        private Label lblHeroMode;

        private Label lblHeroSource;

        private LinkLabel btnUpdateHint;

        private DBPanel updateBadge;

        private UpdateResult latestUpdate;

        private RogLinkButton btnDonate;

        private Label lblOverviewGuard;

        private Panel overviewStatusDivider;

        private bool overviewArranging;

        private Size overviewViewport;

        private volatile bool donateLoading;

        private DonateDialog donateDialog;

        private readonly List<Action> policySync = new List<Action>();

        private Toggle swAuto;

        private Toggle swAutoHide;
        private Toggle swUpdateOff;

        private SettingCard cardShader;

        private PillButton btnShaderGo;

        private PillButton btnBackdrop;

        private PillButton btnBackdropReset;

        private TierPicker pickBackdropDim;

        private BackdropPreview backdropPreview;

        private Label lblBackdropState;

        private readonly Label[] modeAccentLabels = new Label[7];

        private static readonly Color[] AccentPalette = new Color[10]
        {
            Color.FromArgb(239, 190, 66),
            Color.FromArgb(255, 140, 40),
            Color.FromArgb(255, 61, 82),
            Color.FromArgb(240, 90, 170),
            Color.FromArgb(178, 118, 255),
            Color.FromArgb(48, 180, 255),
            Color.FromArgb(40, 200, 200),
            Color.FromArgb(69, 224, 154),
            Color.FromArgb(150, 214, 80),
            Color.FromArgb(120, 140, 255)
        };

        private readonly List<ColorSwatch>[] modeSwatches = new List<ColorSwatch>[7]
        {
            new List<ColorSwatch>(),
            new List<ColorSwatch>(),
            new List<ColorSwatch>(),
            new List<ColorSwatch>(),
            new List<ColorSwatch>(),
            new List<ColorSwatch>(),
            new List<ColorSwatch>()
        };

        private static int shaderCleaning;

        private static int shaderCleanupVersion;

        private int slowBusy;

        private int slowVersion;

        private int slowPending;

        private int wipeBusy;

        private bool runtimeShutdownBusy;

        private PillButton btnWipeAll;

        private PillButton btnUninstall;

        private TechTabs settingsTabs;

        private DBPanel[] settingsTabPanels;

        private DBPanel settingsWorkspaceViewport;

        private SettingsWorkspaceSurface settingsWorkspaceSurface;

        private readonly List<SettingsWorkspaceTab> settingsWorkspaceTabs = new List<SettingsWorkspaceTab>();

        private bool arrangingSettingsWorkspace;

        private Toggle swPolicyStandbyCleaner;

        private PerformanceFeatureCard cardPolicyStandbyCleaner;

        private WhitelistList lstWhite;

        private EmptyStatePanel whitePanel;

        private Label lblWhiteHint;

        private WhitelistSearchSurface whiteSearchPanel;

        private TextBox whiteSearch;

        private TierPicker whiteFilters;

        private Label whiteCount;

        private TierPicker processRulesTabs;

        private int processRulesTabIndex;

        private DBPanel whiteContent;

        private PillButton whitePick;

        private PillButton whiteAddMenuButton;

        private PillButton whiteMoreButton;

        private List<WhitelistRuleView> whiteViews = new List<WhitelistRuleView>();

        private List<WhitelistItem> whiteRows = new List<WhitelistItem>();

        private string whiteSearchText = "";

        private int whiteFilterIndex;

        private bool whiteArranging;

        private ContextMenuStrip whiteMenu;

        private ContextMenuStrip whiteAddMenu;

        private ContextMenuStrip whiteActionsMenu;

        private ToolStripMenuItem btnRestorePlatformProtection;

        private PillButton btnRemoveWhitelist;

        private readonly Dictionary<string, Bitmap> whiteIconCache = new Dictionary<string, Bitmap>(StringComparer.OrdinalIgnoreCase);

        private readonly Dictionary<string, string> whiteNameCache = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        private int whiteBusy;

        private int whiteVersion;

        private int whitePending;

        private int whiteOpBusy;

        private bool shotMode;


        private readonly GameMode gameMode;

        private readonly bool elevated;

        private DBPanel pageOverview;

        private DBPanel pagePolicy;

        private DBPanel pageAntiCheat;

        private DBPanel pageLibrary;

        private DBPanel pageLog;

        private DBPanel pageSettings;

        private DBPanel pageAbout;

        private PictureBox aboutIcon;

        private DBPanel pageGraphics;

        private DBPanel pageEnvironment;

        private DBPanel pageWhitelist;

        private DBPanel pageCoreScheduling;

        private DBPanel[] pages;

        private NavRail nav;

        private AdvancedBackBar advBackBar;

        private ModeButton modeButton;

        private ThemeSwitch themeSwitch;

        private TechSelect powerButton;

        private StrategyFlyout modeFlyout;

        private readonly List<string> powerPlanChoices = new List<string>();

        private PerformancePreset visualMode;

        private bool visualEnabled;

        private bool visualActive;

        private string visualPolicySource;

        private bool modeVisualInitialized;

        private Label lblSub;

        private int builtLang;

        private System.Windows.Forms.Timer uiTimer;

        private volatile bool uiActive;

        private bool uiActivityKnown;

        private bool formFrameAttached;

        private DBPanel curPage;

        private int pageBaseLeft;

        private Icon appIcon;

        public bool RealExit;

        public Action ExitApp;

        public Action ResetApp;

        public Action UninstallApp;

        private DBPanel root;

        private System.Windows.Forms.Timer fitTimer;

        private bool fitting;

        private bool moveSizeLoop;

        private bool fitDeferredByDrag;

        private PageHook[] pageHooks;

        private RogLinkButton headerWebsite;

        private NavRail tuningNav;

        private AdvancedBackBar overviewBackBar;

        private int lastAdvancedPage = 2;

        private int mainReturnPage;

        private float navigationScale = 1f;

        private readonly Dictionary<int, PageViewPosition> pagePositions = new Dictionary<int, PageViewPosition>();

        private readonly Dictionary<DBPanel, Point> tabScrollPositions = new Dictionary<DBPanel, Point>();

        private PageReveal pageReveal;

        private static readonly Guid ActivePowerSchemeGuid = new Guid("31F9F286-5084-42FE-B720-2B0264993763");

        private IntPtr powerSchemeNotification;

        private readonly List<Label> accentLabels = new List<Label>();

        private readonly Dictionary<Control, DBPanel[]> pageTabPanels = new Dictionary<Control, DBPanel[]>();

        private Motion introMotion;

        private bool introActive;

        private bool introPending;

        private System.Windows.Forms.Timer autoHideTimer;

        private bool autoHideArmed;

        private bool lastGameActive;

        private System.Windows.Forms.Timer outroTimer;

        private readonly Stopwatch outroWatch = new Stopwatch();

        private bool outroActive;

        private int AuditContentWidth
        {
            get
            {
                return Math.Max(1, (int)Math.Floor((float)(auditScroll.Width - SystemInformation.VerticalScrollBarWidth - Theme.S(16)) / Dpi.Scale));
            }
        }

        private EnvironmentTuningObservation CachedEnvironmentTuning
        {
            get
            {
                if (environmentObservation.Snapshot != null)
                {
                    return environmentObservation.Snapshot.Tuning;
                }
                return null;
            }
        }

        private Form LibraryDialogOwner
        {
            get
            {
                if (libraryConfigurationDialog == null || libraryConfigurationDialog.IsDisposed || !libraryConfigurationDialog.Visible)
                {
                    return this;
                }
                return libraryConfigurationDialog;
            }
        }

        private static bool ShaderCleanupBusy
        {
            get
            {
                return Volatile.Read(ref shaderCleaning) != 0;
            }
        }

        private int BottomNavigationReserve
        {
            get
            {
                int scaledDimension = Theme.S(WinW);
                int scaledDimension2 = ((nav == null) ? Theme.S(76) : nav.MeasureFloatingDock(Math.Max(1, scaledDimension - Theme.S(32))).Height);
                return scaledDimension2 + Theme.S(24);
            }
        }

        private int WinW
        {
            get
            {
                return 1220;
            }
        }

        private int WinH
        {
            get
            {
                return 760;
            }
        }

        private int RailW
        {
            get
            {
                return 0;
            }
        }

        private int TopH
        {
            get
            {
                return 60;
            }
        }

        private int PageW
        {
            get
            {
                return WinW - RailW;
            }
        }

        private int PageH
        {
            get
            {
                return Math.Max(1, WinH - TopH - Dpi.U(BottomNavigationReserve));
            }
        }

        private int ContentW
        {
            get
            {
                return PageW - 60;
            }
        }

        private int ScrollContentW
        {
            get
            {
                return PageW - 40 - 12 - 20;
            }
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams createParams = base.CreateParams;
                createParams.ExStyle |= 16;
                return createParams;
            }
        }

        private bool IsInDeepTuning
        {
            get
            {
                if (pages != null && curPage != null)
                {
                    return IsAdvancedPage(Array.IndexOf(pages, curPage));
                }
                return false;
            }
        }

        protected override bool ShowWithoutActivation
        {
            get
            {
                return shotMode;
            }
        }

        internal bool UiActive
        {
            get
            {
                return uiActive;
            }
        }


        [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "SendMessageW")]
        private static extern IntPtr SendLibraryCue(IntPtr window, int message, IntPtr parameter, string text);

        [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "SendMessageW")]
        private static extern IntPtr SendWhitelistCue(IntPtr window, int message, IntPtr parameter, string text);

        public PanelForm(GameMode gm, Icon icon, bool isElevated)
        {
            gameMode = gm;
            elevated = isElevated;
            appIcon = (Icon)icon.Clone();
            lastAdvancedPage = LoadLastAdvancedPage();
            visualMode = gameMode.ActivePreset;
            visualEnabled = gameMode.Enabled;
            Theme.SetMode(visualMode, false);
            BuildUi(appIcon);
        }

        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr RegisterPowerSettingNotification(IntPtr recipient, ref Guid powerSettingGuid, uint flags);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool UnregisterPowerSettingNotification(IntPtr handle);

        [DllImport("user32.dll")]
        private static extern bool IsWindowEnabled(IntPtr hwnd);

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

    }
}
