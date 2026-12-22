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
            public string ConfirmRevertKey;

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

            internal bool TimerTickOn;

            internal bool GlobalTimerOn;

            internal bool GlobalTimerOwned;

            internal bool WindowedReadable;

            internal bool WindowedSupported;

            internal bool WindowedOn;

            internal bool WindowedOwned;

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
            private readonly FamilySuppressionSwitch affinity;

            // 提优范围一行 选择框加自动档的判定状态和重新判定
            private readonly BoostScopeRow boostScopeRow;
            private readonly TechSelect boostScope;
            private readonly int boostScopeSelectWidth;
            private readonly System.Windows.Forms.Timer failureTimer = new System.Windows.Forms.Timer { Interval = 2000 };

            // 反作弊压制只在开了这款游戏的对局里生效 默认关

            private readonly FamilySuppressionSwitch family;

            private readonly FamilySuppressionSwitch rebar;

            // NVIDIA 最高性能优先 默认关 写进这款游戏的驱动配置 一直保留到关闭
            private readonly FamilySuppressionSwitch nvMaxPerf;
            // 只有游戏会用到的显卡是 NVIDIA 时才显示 NVIDIA 专属行
            private bool nvidiaRows = true;
            private readonly FamilySuppressionSwitch frameGeneration;
            private readonly TechSelect frameGenerationMultiplier;

            private readonly FamilySuppressionSwitch fullscreen;
            private readonly BoostScopeRow displayRow;

            private readonly GameCardDetailsButton displaySettings;

            // 关闭 CFG 与 CET 硬件影子栈 写进系统的逐程序设置 默认关 开启前确认风险
            private readonly FamilySuppressionSwitch controlFlowGuard;
            private readonly FamilySuppressionSwitch cetShadowStack;

            // 逐游戏 ACE 压制 默认关 只在这款游戏对局中压 ACE 退局恢复
            private readonly FamilySuppressionSwitch aceSuppression;

            private readonly GameCardDetailsButton coreDetails;

            private readonly Label extensionTitle;

            private readonly Label cpuTitle;

            private readonly Label otherTitle;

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
                performance = MakeOption("libraryPerformanceToggle", Lang.T("gm.scheduling.resources.title"), false, form.ToggleGamePerformancePriority);
                threadBoost = MakeOption("libraryThreadBoostToggle", Lang.T("auto.threadboost"), false, form.ToggleGameThreadBoost);
                boostScopeRow = new BoostScopeRow { Name = "libraryBoostScopeRow", Text = Lang.T("boostscope.title") };
                Controls.Add(boostScopeRow);
                string[] scopeLabels = BoostScopeLabels();
                int scopeLabelWidth = 0;
                foreach (string label in scopeLabels) scopeLabelWidth = Math.Max(scopeLabelWidth, TextRenderer.MeasureText(label, DsType.Font(DsText.Body)).Width);
                boostScopeSelectWidth = Dpi.U(scopeLabelWidth) + 62;
                boostScope = new TechSelect { Name = "libraryBoostScopeSettings", CurrentBadge = Lang.T("schedule.manual.selected") };
                boostScope.SetItems(scopeLabels);
                boostScope.SelectionChanged += delegate(int index) { if (item != null) form.SetGameBoostScope(item.Profile.Id, index); };
                Controls.Add(boostScope);
                family = MakeOption("libraryFamilyToggle", Lang.T("lib.family.suppress"), false, form.ToggleGameFamilySuppression);
                rebar = MakeOption("libraryRebarToggle", Lang.T("lib.rebar"), false, form.ToggleGameRebar);
                nvMaxPerf = MakeOption("libraryNvMaxPerfToggle", Lang.T("lib.nvmaxperf"), false, form.ToggleGameNvMaxPerf);
                frameGeneration = MakeOption("libraryFrameGenerationToggle", FrameGenerationTitle(), true, form.ToggleGameFrameGeneration);
                frameGenerationMultiplier = MakeRowSelect(frameGeneration, "libraryFrameGenerationSettings", 80,
                    new[] { "2×", "3×" }, (id, index) => form.SetGameFrameGenerationMultiplier(id, index + 2));
                fullscreen = MakeOption("libraryFullscreenToggle", Lang.T("lib.fso"), false, form.ToggleGameFullscreenOptimizations);
                controlFlowGuard = MakeOption("libraryCfgToggle", Lang.T("lib.cfg"), false, form.ToggleGameControlFlowGuard);
                cetShadowStack = MakeOption("libraryCetToggle", Lang.T("lib.cet"), false, form.ToggleGameCetShadowStack);
                aceSuppression = MakeOption("libraryAceToggle", Lang.T("lib.acesuppress"), false, form.ToggleGameAceSuppression);
                // 显示设置和其他行同一种行样式 右侧调整按钮打开弹窗
                displayRow = new BoostScopeRow { Name = "libraryDisplayRow", Text = Lang.T("lib.display.title"), IconKey = "fullscreen" };
                Controls.Add(displayRow);
                displaySettings = new GameCardDetailsButton { Name = "libraryDisplaySettings", ShowAdjustLabel = true, AccessibleName = Lang.T("lib.display.title") };
                displaySettings.Click += delegate { ShowDisplayOptions(); };
                Controls.Add(displaySettings);
                core.IconKey = "core";
                core.DetailsWidth = 62;
                performance.IconKey = "core";
                threadBoost.IconKey = "core";
                family.IconKey = "family";
                rebar.IconKey = "rebar";
                nvMaxPerf.IconKey = "rebar";
                frameGeneration.IconKey = "fullscreen";
                fullscreen.IconKey = "fullscreen";
                controlFlowGuard.IconKey = "cfg";
                cetShadowStack.IconKey = "cfg";
                aceSuppression.IconKey = "cfg";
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
                cpuTitle = SectionLabel("libraryCpuTitle", "");
                otherTitle = SectionLabel("libraryOtherTitle", AutoText("其他", "Other"));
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
                threadBoost.TabIndex = 4;
                boostScope.TabIndex = 5;
                family.TabIndex = 8;
                rebar.TabIndex = 8;
                nvMaxPerf.TabIndex = 10;
                frameGeneration.TabIndex = 11;
                frameGenerationMultiplier.TabIndex = 12;
                aceSuppression.TabIndex = 14;
                controlFlowGuard.TabIndex = 15;
                cetShadowStack.TabIndex = 16;
                RefreshItem(initial);
                failureTimer.Tick += delegate { RefreshSchedulingFailures(); };
                HandleCreated += delegate { failureTimer.Enabled = Visible; };
                VisibleChanged += delegate { failureTimer.Enabled = Visible && IsHandleCreated && !Disposing; };
                HandleDestroyed += delegate { failureTimer.Stop(); };
            }

            private void ShowDisplayOptions()
            {
                if (item == null || item.Profile == null) return;
                GameProfile profile = owner.FindLibraryProfile(item.Profile.Id);
                if (profile == null) return;
                var policy = new GameDisplayPolicy(profile);
                var capabilities = owner.gameMode.ReadGameDisplayCapabilities(profile.Id, owner.IsHandleCreated ? owner.Handle : IntPtr.Zero);
                using (var dialog = new GameDisplaySettingsDialog(policy, capabilities,
                    (refresh, resolution, hdr) => owner.gameMode.SetGameDisplayPolicy(profile.Id, refresh, resolution, hdr)))
                {
                    dialog.ShowDialog(FindForm() ?? owner);
                }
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
                    displaySettings.Enabled = false;
                    Arrange();
                    return;
                }
                GameProfile profile = item.Profile;
                displaySettings.Enabled = !owner.gameMode.ProfileStoreSaveFailed;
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
                threadBoost.Checked = corePolicy.ThreadBoostOn;
                performance.Summary = threadBoost.Summary = "";
                performance.Enabled = threadBoost.Enabled = !owner.boostChangeBusy;
                int scopeIndex = BoostScopeIndex(profile);
                boostScope.SetSilently(scopeIndex);
                boostScope.Enabled = !owner.boostChangeBusy;
                boostScope.AccessibleName = profile.Name + " · " + Lang.T("boostscope.title");
                string scopeHelp = BoostScopeHelp(scopeIndex);
                boostScope.AccessibleDescription = scopeHelp;
                tips.SetToolTip(boostScope, scopeHelp);
                tips.SetToolTip(boostScopeRow, scopeHelp);
                family.Checked = showLolOptimization && profile.SuppressFamilyBackground;
                family.Gated = !item.RendererObserved;
                rebar.Checked = corePolicy.NvRebar;
                rebar.Summary = rebar.Checked ? (corePolicy.NvRebarLarge ? "1.5 GB" : "1 GB") : "";
                nvMaxPerf.Checked = corePolicy.NvMaxPerf;
                nvidiaRows = GpuInventory.ShowsVendorOptions(GpuVendor.Nvidia);
                rebar.Visible = rebar.TabStop = nvMaxPerf.Visible = nvMaxPerf.TabStop = nvidiaRows;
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
                family.Enabled = !owner.familyChangeBusy;
                rebar.Enabled = !owner.rebarChangeBusy;
                nvMaxPerf.Enabled = !owner.nvMaxPerfChangeBusy;
                fullscreen.Enabled = !owner.fullscreenOptimizationsChangeBusy;
                controlFlowGuard.Checked = profile.DisableControlFlowGuard;
                controlFlowGuard.Enabled = !owner.cfgChangeBusy;
                cetShadowStack.Checked = profile.DisableCetShadowStack;
                cetShadowStack.Enabled = !owner.cetChangeBusy;
                aceSuppression.Checked = corePolicy.AceSuppression;
                aceSuppression.Enabled = !owner.aceChangeBusy;
                FamilySuppressionSwitch[] familySuppressionSwitchItems = new FamilySuppressionSwitch[10] { core, performance, threadBoost, family, rebar, nvMaxPerf, fullscreen, controlFlowGuard, cetShadowStack, aceSuppression };
                string[] textEntries = new string[10]
                {
                    "lib.cores.toggle.tip",
                    "gm.scheduling.resources.detail",
                    "lib.threadboost.tip",
                    item.RendererObserved ? "lib.family.tip" : "lib.family.gated.body",
                    "lib.rebar.tip",
                    "lib.nvmaxperf.tip",
                    "lib.fso.tip",
                    "lib.cfg.tip",
                    "lib.cet.tip",
                    "lib.acesuppress.tip"
                };
                for (int i = 0; i < familySuppressionSwitchItems.Length; i++)
                {
                    familySuppressionSwitchItems[i].AccessibleName = profile.Name + " · " + familySuppressionSwitchItems[i].Text;
                    familySuppressionSwitchItems[i].AccessibleDescription = Lang.T(textEntries[i]);
                    tips.SetToolTip(familySuppressionSwitchItems[i], familySuppressionSwitchItems[i].AccessibleDescription);
                }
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

            private static string BoostScopeHelp(int index)
            {
                return Lang.T(index == 0 ? "boostscope.threads.detail" : "boostscope.process.detail");
            }

            // 提优范围这一行只有标题和右侧的选择框 不带开关
            private sealed class BoostScopeRow : Control
            {
                internal BoostScopeRow()
                {
                    TabStop = false;
                    SetStyle(ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
                }

                internal static Color Surface
                {
                    get { return Col.Lerp(Theme.Inset, Theme.Accent, 0.015f); }
                }

                internal int TitleWidth
                {
                    get { return TextRenderer.MeasureText(Text, Theme.UI(8f, true), Size.Empty, TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding).Width; }
                }

                internal int SelectWidth;

                internal string IconKey = "core";

                protected override void OnTextChanged(EventArgs e)
                {
                    base.OnTextChanged(e);
                    Invalidate();
                }

                protected override void OnPaintBackground(PaintEventArgs e)
                {
                    using (SolidBrush brush = new SolidBrush(Theme.Card)) e.Graphics.FillRectangle(brush, ClientRectangle);
                }

                protected override void OnPaint(PaintEventArgs e)
                {
                    if (Width < 2 || Height < 2) return;
                    Graphics graphics = e.Graphics;
                    graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                    Rectangle rectangle = new Rectangle(0, 0, Width - 1, Height - 1);
                    using (System.Drawing.Drawing2D.GraphicsPath path = Theme.TechPath(rectangle, Theme.S(6)))
                    {
                        using (SolidBrush brush = new SolidBrush(Surface)) graphics.FillPath(brush, path);
                        using (Pen pen = new Pen(Theme.Stroke)) graphics.DrawPath(pen, path);
                    }
                    GameTuningIcons.Draw(graphics, new Rectangle(Theme.S(10), (Height - Theme.S(14)) / 2, Theme.S(14), Theme.S(14)), IconKey, Theme.Dim);
                    int left = Theme.S(32);
                    int right = Math.Max(left + 1, Width - SelectWidth - Theme.S(8));
                    TextRenderer.DrawText(graphics, Text, Theme.UI(8f, true), new Rectangle(left, 0, right - left, Height), Enabled ? Theme.Fg : Theme.Faint,
                        TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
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
                SetFailure(performance, PolicyCatalog.KeyBoost, performanceKey, Lang.T("gm.scheduling.resources.detail"));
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
                    // 隐藏的厂商专属行不占位
                    var otherRows = new List<FamilySuppressionSwitch>();
                    if (nvidiaRows) otherRows.AddRange(new[] { rebar, nvMaxPerf });
                    else rebar.Bounds = nvMaxPerf.Bounds = Rectangle.Empty;
                    otherRows.AddRange(new[] { frameGeneration, fullscreen, aceSuppression, controlFlowGuard, cetShadowStack });
                    family.Bounds = Rectangle.Empty;
                    int minimumOtherWidth = Theme.S(240);
                    foreach (FamilySuppressionSwitch row in otherRows)
                        if (row != fullscreen || !nvidiaRows)
                            minimumOtherWidth = Math.Max(minimumOtherWidth, row.PreferredSize.Width);

                    // 双栏先保证标题、开关和调整按钮能完整显示，行内摘要按剩余宽度自动显隐。
                    int summaryColumn = Math.Max(Math.Max(core.NaturalSummaryLeft(), affinity.NaturalSummaryLeft()),
                        Math.Max(performance.NaturalSummaryLeft(), threadBoost.NaturalSummaryLeft()));
                    int switchAndDetails = Theme.S(44) + Theme.S(Math.Max(core.DetailsWidth, affinity.DetailsWidth));
                    int minimumSchedulingWidth = Math.Max(Theme.S(384), summaryColumn + switchAndDetails);
                    if (nvidiaRows) minimumSchedulingWidth = Math.Max(minimumSchedulingWidth, fullscreen.PreferredSize.Width);
                    // 提优范围一行要放下标题和选择框
                    int scopeSelectPixels = Theme.S(boostScopeSelectWidth);
                    boostScopeRow.SelectWidth = scopeSelectPixels;
                    minimumSchedulingWidth = Math.Max(minimumSchedulingWidth, Theme.S(32) + boostScopeRow.TitleWidth + Theme.S(20) + scopeSelectPixels);
                    int gap = Theme.S(16);
                    int available = width - gap;
                    bool twoColumns = available >= minimumSchedulingWidth + minimumOtherWidth;
                    bool fullscreenOnLeft = twoColumns && nvidiaRows;
                    int schedulingWidth = twoColumns
                        ? Math.Max(minimumSchedulingWidth, Math.Min(available / 2, available - minimumOtherWidth))
                        : width;
                    int otherLeft = twoColumns ? schedulingWidth + gap : 0;
                    int otherWidth = width - otherLeft;

                    cpuTitle.Text = fullscreenOnLeft ? AutoText("调度、优先级与显示", "Scheduling, priority and display")
                        : AutoText("调度与优先级", "Scheduling & priority");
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
                    boostScopeRow.SetBounds(0, threadBoost.Bottom + Theme.S(8), schedulingWidth, Theme.S(40));
                    int scopeWidth = Theme.S(boostScopeSelectWidth - 8);
                    boostScope.Bg = BoostScopeRow.Surface;
                    boostScope.SetBounds(boostScopeRow.Right - scopeWidth - Theme.S(4), boostScopeRow.Top + Theme.S(4), scopeWidth, Theme.S(32));
                    boostScope.BringToFront();
                    fullscreen.TabIndex = fullscreenOnLeft ? 6 : 13;
                    if (fullscreenOnLeft)
                    {
                        otherRows.Remove(fullscreen);
                        fullscreen.SetBounds(0, boostScopeRow.Bottom + Theme.S(8), schedulingWidth, Theme.S(40));
                    }
                    int otherTop = twoColumns ? cpuTitle.Top : boostScopeRow.Bottom + Theme.S(12);
                    otherTitle.SetBounds(otherLeft + Theme.S(4), otherTop, Math.Max(1, otherWidth - Theme.S(8)), Theme.S(22));
                    int rowTop = otherTitle.Bottom + Theme.S(4);
                    for (int i = 0; i < otherRows.Count; i++)
                    {
                        FamilySuppressionSwitch row = otherRows[i];
                        // 渲染亲和性展开提示时，两栏从第三行起一起下移。
                        if (twoColumns && i == 2) rowTop = performance.Top;
                        row.SetBounds(otherLeft, rowTop, otherWidth, Theme.S(40));
                        rowTop = row.Bottom + Theme.S(8);
                    }
                    ArrangeRowSelect(frameGeneration, frameGenerationMultiplier);
                    displayRow.SelectWidth = Theme.S(68);
                    int displayTop = fullscreenOnLeft ? Math.Max(rowTop, fullscreen.Bottom + Theme.S(8)) : rowTop;
                    displayRow.SetBounds(0, displayTop, width, Theme.S(40));
                    displaySettings.TabIndex = 17;
                    displaySettings.Bg = BoostScopeRow.Surface;
                    displaySettings.SetBounds(displayRow.Right - Theme.S(65), displayRow.Top + Theme.S(2), Theme.S(64), Theme.S(36));
                    displaySettings.BringToFront();
                    int uOffset = Dpi.U(Math.Max(displayRow.Bottom, cetShadowStack.Bottom)) + 8;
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

        private bool autoIgnoreDialogOpen;

        private PerformanceFeatureGrid performanceGrid;

        private readonly List<Action> automationSync = new List<Action>();

        private bool automationUpdating;

        private DBPanel coreEditor;

        private CoreMatrix coreEditMatrix;

        private Toggle coreIsolationToggle;

        private Label coreEditorTitle;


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
        private Label coreSharedRangeHint;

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

        private Toggle swEnvironmentWindowed;

        private SettingCard cardEnvironmentWindowed;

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

        private bool nvMaxPerfChangeBusy;

        private bool fullscreenOptimizationsChangeBusy;

        private bool cfgChangeBusy;
        private bool cetChangeBusy;
        private bool aceChangeBusy;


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
            InitializeConfigurationPresets();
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
