using System;
using System.Collections.Generic;
using System.Drawing;
using System.Threading;
using System.Windows.Forms;

namespace PaviseApp
{
    internal partial class PanelForm : Form
    {
        private void BuildAuditPage()
        {
            Native.Dark(pageAudit);
            int pageHeaderResult = PageHeader(pageAudit, Lang.T("nav.audit"), Lang.T("audit.sub"), 2, false);
            btnAuditRun = new PillButton(Lang.F("audit.rerun", 120), BtnKind.Primary);
            btnAuditRun.SetBounds(Theme.S(30), Theme.S(pageHeaderResult), Theme.S(150), Theme.S(34));
            btnAuditRun.Click += delegate
            {
                StartAudit();
            };
            pageAudit.Controls.Add(btnAuditRun);
            int auditPageValue = 158;
            int auditPageValue2 = 150;
            lblAuditStatus = CardLabel(pageAudit, "", 30 + auditPageValue, pageHeaderResult + 8, ContentW - auditPageValue - auditPageValue2 - 12, 20, 8f, false, Theme.Dim);
            btnAuditFixAll = new PillButton(Lang.T("audit.fixall.none"), BtnKind.Primary);
            btnAuditFixAll.SetBounds(Theme.S(30 + ContentW - auditPageValue2), Theme.S(pageHeaderResult), Theme.S(auditPageValue2), Theme.S(34));
            btnAuditFixAll.Enabled = false;
            btnAuditFixAll.Click += delegate
            {
                OnAuditFixAllClick();
            };
            pageAudit.Controls.Add(btnAuditFixAll);
            btnAuditCancel = new PillButton(Lang.T("dlg.cancel"), BtnKind.Normal);
            btnAuditCancel.Name = "auditCancel";
            btnAuditCancel.Bounds = btnAuditFixAll.Bounds;
            btnAuditCancel.Visible = false;
            btnAuditCancel.Click += delegate
            {
                CancelAudit();
            };
            pageAudit.Controls.Add(btnAuditCancel);
            pageHeaderResult += 44;
            auditScroll = new DBPanel();
            auditScroll.SetBounds(Theme.S(20), Theme.S(pageHeaderResult), Theme.S(PageW - 40), Theme.S(Math.Max(180, PageH - pageHeaderResult - 8)));
            auditScroll.BackColor = Theme.Bg;
            auditScroll.AutoScroll = true;
            auditScroll.Visible = false;
            Native.Dark(auditScroll);
            pageAudit.Controls.Add(auditScroll);
            auditScan = new ScanView();
            auditScan.SetBounds(Theme.S(30), Theme.S(pageHeaderResult + 6), Theme.S(ContentW), Theme.S(Math.Max(380, PageH - pageHeaderResult - 20)));
            pageAudit.Controls.Add(auditScan);
            btnAuditStart = new PillButton(Lang.T("audit.start"), BtnKind.Primary);
            btnAuditStart.Bg = Theme.Card;
            btnAuditStart.Click += delegate
            {
                StartAudit();
            };
            auditScan.Controls.Add(btnAuditStart);
            RestoreAuditPagePresentation();
            pageAudit.SizeChanged += delegate
            {
                LayoutAuditViewport();
            };
            LayoutAuditViewport();
        }
        // 取消正在进行的体检 取消按钮和 MCP 共用
        private void CancelAudit()
        {
            auditCancelRequested = true;
            btnAuditCancel.Enabled = false;
            auditScan.ReportProgress(0f, Lang.T("irqcheck.dialog.stopping"));
        }
        // interactive 为 false 时供 MCP 使用 不弹确认和结果窗口 显卡中断采样改在后台线程执行
        private Dictionary<string, AuditFix> BuildAuditFixes()
        {
            return CreateAuditFixes(true);
        }
        private Dictionary<string, AuditFix> CreateAuditFixes(bool interactive)
        {
            Dictionary<string, AuditFix> dictionary = new Dictionary<string, AuditFix>(StringComparer.Ordinal);
            dictionary.Add("memcompress", new AuditFix
            {
                CanFix = () => auditReport != null && auditReport.MemoryCompressionCanEnable,
                CanRevert = () => MemCompressTweak.OwnsState,
                FixWithResult = MemCompressTweak.EnableCompression,
                RevertWithResult = MemCompressTweak.Restore,
                UseWorker = true,
                ShowOutcome = interactive ? ShowAuditMemoryCompressionOutcome : (Action<bool, bool>)null,
                FixLabel = "audit.mem.enable"
            });
            AuditFix irq = new AuditFix
            {
                CanFix = () => auditReport != null && auditReport.GpuIrq != null && (auditReport.GpuIrq.Outcome == GpuIrqOutcome.NeedsPlacement || auditReport.GpuIrq.Outcome == GpuIrqOutcome.NeedsVerification) && !GpuIrqCheck.AwaitingReboot(GpuIrqCheck.LoadState()) && !gameMode.IsActive,
                CanRevert = () => false,
                FixLabel = ((auditReport != null && auditReport.GpuIrq != null && auditReport.GpuIrq.Outcome == GpuIrqOutcome.NeedsVerification) ? "irqcheck.btn.verify" : "audit.irq.apply")
            };
            if (interactive)
            {
                irq.Fix = delegate
                {
                    auditIrqFix = RunIrqCheck();
                };
            }
            else
            {
                irq.UseWorker = true;
                irq.FixWithResult = delegate
                {
                    if (IrqCheckBlockedKey() != null) return false;
                    GpuIrqResult result = ApplyIrqCheck(() => auditCancelRequested || AuditFixUiClosing(), progress => auditFixProgress = progress);
                    auditFixProgress = -1f;
                    auditIrqFix = result;
                    return result != null && result.Outcome != GpuIrqOutcome.Failed && result.Outcome != GpuIrqOutcome.RolledBack && result.Outcome != GpuIrqOutcome.Cancelled;
                };
            }
            dictionary.Add("gpuirq", irq);
            AuditFix irqRestore = new AuditFix
            {
                CanFix = () => false,
                CanRevert = () => GpuIrqCheck.HasResidue
            };
            if (interactive)
            {
                irqRestore.Revert = delegate
                {
                    OnIrqRestore(null, EventArgs.Empty);
                };
            }
            else
            {
                irqRestore.RevertWithResult = () => !gameMode.IsActive && ApplyIrqRestore();
            }
            dictionary.Add("gpuirqrestore", irqRestore);
            dictionary.Add("msi", new AuditFix
            {
                CanFix = () => MsiModeTweak.Disabled().Count > 0,
                CanRevert = () => MsiModeTweak.EnabledByPavise,
                Fix = delegate
                {
                    MsiModeTweak.Enable();
                },
                Revert = delegate
                {
                    MsiModeTweak.Restore();
                },
                ConfirmKey = interactive ? "audit.msi.confirm" : null
            });
            dictionary.Add("net", new AuditFix
            {
                CanFix = () => NetTweak.NeedsRepair(),
                CanRevert = () => NetTweak.RepairedByPavise,
                Fix = delegate
                {
                    NetTweak.Repair();
                },
                RevertWithResult = NetTweak.Restore
            });
            dictionary.Add("linkmetric", new AuditFix
            {
                CanFix = () => auditReport != null && auditReport.Machine.Exists(row => row.FixKey == "linkmetric" && row.Warn),
                CanRevert = () => LinkMetricTweak.RepairedByPavise,
                FixWithResult = LinkMetricTweak.Repair,
                RevertWithResult = () => LinkMetricTweak.Restore() && !LinkMetricTweak.RepairedByPavise,
                UseWorker = true
            });
            dictionary.Add("fth", new AuditFix
            {
                CanFix = () => FthTweak.NeedsRepair(),
                CanRevert = () => FthTweak.RepairedByPavise,
                Fix = delegate
                {
                    FthTweak.Repair();
                },
                Revert = delegate
                {
                    FthTweak.Restore();
                },
                ConfirmKey = interactive ? "audit.fth.confirm" : null
            });
            return dictionary;
        }
        private void BuildEnvironmentTimerOptions(Control parent, ref int y)
        {
            AddEnvironmentPerformanceOption(parent, ref y, "AutoGlobalTimer", "set.gtimer", "env.gtimer.manual");
            SyncEnvironmentPerformanceOptions();
        }
        private void BuildEnvironmentRecordingOption(Control parent, ref int y)
        {
            swEnvironmentGameDvr = MakeSwitch(gameMode.KillGameDvr, OnEnvironmentGameDvrToggle);
            swEnvironmentGameDvr.Name = "environmentGameDvrOff";
            swEnvironmentGameDvr.AccessibleName = Lang.T("set.dvr");
            string accessibleDescriptionValue = PerformanceRecordingDetail();
            swEnvironmentGameDvr.AccessibleDescription = accessibleDescriptionValue;
            int used;
            cardEnvironmentGameDvr = MakeAutoCard(parent, 6, y, ScrollContentW, FullTextCardHeight(accessibleDescriptionValue, ScrollContentW, swEnvironmentGameDvr, 88), Lang.T("set.dvr"), accessibleDescriptionValue, swEnvironmentGameDvr, out used);
            cardEnvironmentGameDvr.Height += Theme.S(17);
            y += used + 17 + 8;
            SyncEnvironmentGameDvr();
        }
        private void BuildEnvironmentWindowedOption(Control parent, ref int y)
        {
            swEnvironmentWindowed = MakeSwitch(false, OnEnvironmentWindowedToggle);
            swEnvironmentWindowed.Name = "environmentWindowedOptimizations";
            swEnvironmentWindowed.AccessibleName = Lang.T("env.windowed");
            string desc = Lang.T("env.windowed.desc");
            swEnvironmentWindowed.AccessibleDescription = desc;
            int used;
            cardEnvironmentWindowed = MakeAutoCard(parent, 6, y, ScrollContentW, FullTextCardHeight(desc, ScrollContentW, swEnvironmentWindowed, 88), Lang.T("env.windowed"), desc, swEnvironmentWindowed, out used);
            cardEnvironmentWindowed.Height += Theme.S(17);
            y += used + 17 + 8;
            SyncEnvironmentWindowed();
        }
        private void BuildPerformanceTuningEnvironment(Control parent, ref int y)
        {
            string title = Lang.T("env.enhance.title");
            string buttonText = Lang.T("env.enhance.adjust");
            string summary = SystemEnhancementSummary();
            systemEnhancementAdjust = new GameCardDetailsButton
            {
                Name = "environment" + PerformanceTuning.EnvironmentBundleKey,
                ShowAdjustLabel = true,
                Text = buttonText,
                AccessibleName = title + " · " + buttonText,
                AccessibleDescription = summary,
                Size = new Size(Theme.S(82), Theme.S(30))
            };
            systemEnhancementAdjust.Click += ShowSystemEnhancementDialog;
            int used;
            cardPerformanceEnvironmentBundle = MakeAutoCard(parent, 6, y, ScrollContentW, 100,
                title, summary, systemEnhancementAdjust, out used);
            y += used + 8;
        }
        private void BuildSettingsPage()
        {
            Interlocked.Increment(ref slowVersion);
            InitializeSettingsWorkspace();
            BuildAiSettingsPage(settingsTabPanels[AiTab]);
            Control scroll = settingsTabPanels[0];
            swAuto = MakeSwitch(TaskHelper.IsStartupTaskEnabledCached(), OnAutoToggle);
            swAuto.Enabled = Volatile.Read(ref startupTaskChanging) == 0;
            AddSettingsTile(scroll, "SettingsStartup", Lang.T("set.autostart"), Lang.T("set.autostart.n"), "startup", swAuto).Summary = AutoText("登录后在托盘启动", "Start in the tray after sign-in");
            swAutoHide = MakeSwitch(Settings.Load("AutoHideOnGame", true), OnAutoHideToggle);
            AddSettingsTile(scroll, "SettingsAutoHide", Lang.T("set.autohide"), Lang.T("set.autohide.n"), "hide", swAutoHide).Summary = Lang.T("set.autohide.n");
            int[] exitGraceChoices = ExitGraceChoices;
            TierPicker pickExitGrace = new TierPicker
            {
                Name = "GameExitGracePicker"
            };
            string[] labelsValue = new string[exitGraceChoices.Length];
            for (int i = 0; i < exitGraceChoices.Length; i++)
            {
                labelsValue[i] = Lang.F("set.exitgrace.seconds", exitGraceChoices[i]);
            }
            pickExitGrace.Labels = labelsValue;
            pickExitGrace.Index = Array.IndexOf(exitGraceChoices, gameMode.ExitGraceSeconds);
            pickExitGrace.Size = new Size(Theme.S(404), Theme.S(40));
            pickExitGrace.IndexChanged = delegate(int index)
            {
                if (index >= 0 && index < exitGraceChoices.Length && !ApplyExitGraceSeconds(exitGraceChoices[index]))
                {
                    PaviseDialog.Warn(this, "PAVISE AUTO", Lang.T("set.exitgrace.fail"));
                }
            };
            AddSettingsTile(scroll, "SettingsExitGrace", Lang.T("set.exitgrace"), Lang.T("set.exitgrace.n"), "clock", pickExitGrace).Summary = AutoText("默认 8 秒 · 修改后立即生效", "Default: 8 s · Changes apply immediately");
            TierPicker tierPicker = new TierPicker();
            tierPicker.Name = "SettingsLanguagePicker";
            TierPicker tierPicker2 = tierPicker;
            int[] languages = { Lang.Chinese, Lang.TraditionalChinese, Lang.English, Lang.Portuguese };
            tierPicker2.Labels = new[]
            {
                Lang.T("lang.zh-hans"),
                Lang.T("lang.zh-hant"),
                Lang.T("lang.en"),
                "PT-BR"
            };
            tierPicker2.Index = Math.Max(0, Array.IndexOf(languages, Lang.Cur));
            tierPicker2.Size = new Size(Theme.S(296), Theme.S(40));
            tierPicker2.IndexChanged = delegate(int index)
            {
                if (index >= 0 && index < languages.Length && !ApplyLanguage(languages[index]))
                {
                    PaviseDialog.Warn(this, "PAVISE AUTO", Lang.T("env.performance.savefail"));
                }
            };
            AddSettingsTile(scroll, "SettingsLanguage", Lang.T("set.lang"), Lang.T("set.lang.n"), "language", tierPicker2).Summary = Lang.T("set.lang.summary");
            swUpdateOff = MakeSwitch(UpdateChecker.Disabled, OnUpdateOffToggle);
            AddSettingsTile(scroll, "SettingsUpdateOff", Lang.T("set.updateoff"), Lang.T("set.updateoff.n"), "update", swUpdateOff).Summary = AutoText("不检查新版本 不显示更新提示", "No version checks and no update prompts");
            // 维护项并入常规页
            PillButton pillButton = new PillButton(Lang.T("workflow.attention.action.logs"));
            pillButton.Name = "settingsOpenLogs";
            pillButton.Bg = Theme.Card;
            pillButton.Size = new Size(Theme.S(136), Theme.S(40));
            PillButton pillButton2 = pillButton;
            pillButton2.Click += delegate
            {
                nav.Select(7);
            };
            AddSettingsTile(scroll, "SettingsLogs", Lang.Ui("log.category.diagnostics"), Lang.Ui("v20.log.sub"), "logs", pillButton2).Summary = AutoText("查看运行记录与故障详情", "View activity and failure details");
            btnWipeAll = new PillButton(Lang.T("btn.wipe"), BtnKind.Normal)
            {
                Bg = Theme.Card,
                Size = new Size(Theme.S(136), Theme.S(40))
            };
            btnWipeAll.Click += delegate
            {
                OnWipeAll();
            };
            AddSettingsTile(scroll, "SettingsReset", Lang.T("btn.wipe"), Lang.T("set.reset.desc"), "reset", btnWipeAll).Summary = AutoText("恢复本软件修改并清除配置", "Restore Pavise changes and clear its settings");
            btnUninstall = new PillButton(Lang.T("btn.uninstall"), BtnKind.Danger)
            {
                Bg = Theme.Card,
                Size = new Size(Theme.S(128), Theme.S(40))
            };
            btnUninstall.Click += delegate
            {
                OnUninstall();
            };
            AddSettingsTile(scroll, "SettingsUninstall", Lang.T("btn.uninstall"), Lang.T("set.uninstall.desc"), "uninstall", btnUninstall).Summary = AutoText("恢复修改后移除 Pavise", "Restore changes, then remove Pavise");
            btnShaderGo = new PillButton(Lang.T("btn.clean"))
            {
                Size = new Size(Theme.S(112), Theme.S(40))
            };
            btnShaderGo.Click += delegate(object s, EventArgs e)
            {
                OnShaderClean((PillButton)s);
            };
            cardShader = AddSettingsTile(scroll, "SettingsShader", Lang.T("btn.shader"), Lang.T("set.shader.n"), "shader", btnShaderGo);
            ((SettingsWorkspaceTile)cardShader).Summary = AutoText("清理后首次启动游戏需重新编译", "Games recompile shaders on their next launch");
            cardShader.Value = " ";
            SyncShaderCleanupPresentation();
            scroll = settingsTabPanels[AppearanceTab];
            BuildUiScaleSetting(scroll);
            BuildAppearanceSection(scroll);
            LayoutSettingsWorkspace();
        }
        private void BuildUiScaleSetting(Control parent)
        {
            TechSelect picker = new TechSelect
            {
                Name = "SettingsUiScalePicker",
                Size = new Size(Theme.S(220), Theme.S(34)),
                AccessibleName = Lang.T("set.scale")
            };
            string[] choices = new string[10];
            choices[0] = Lang.T("set.scale.windows");
            for (int i = 1; i < choices.Length; i++)
            {
                choices[i] = ((75 + i * 25).ToString(System.Globalization.CultureInfo.InvariantCulture)) + "%";
            }
            picker.SetItems(choices);
            int currentPercent = Dpi.ScalePreferencePercent;
            picker.SetSilently(currentPercent == 0 ? 0 : 1 + (currentPercent - 100) / 25);
            picker.SelectionChanged += delegate(int index)
            {
                int percent = index == 0 ? 0 : 100 + (index - 1) * 25;
                if (!ApplyUiScale(percent))
                {
                    picker.SetSilently(Dpi.ScalePreferencePercent == 0 ? 0 : 1 + (Dpi.ScalePreferencePercent - 100) / 25);
                    PaviseDialog.Warn(this, "PAVISE AUTO", Lang.T("set.scale.fail"));
                }
            };
            AddSettingsTile(parent, "SettingsUiScale", Lang.T("set.scale"), Lang.T("set.scale.n"), "appearance", picker);
        }
        private static readonly int[] ExitGraceChoices = new int[6] { 0, 2, 5, 8, 15, 30 };
        // 以下设置写入由设置页和 MCP 共用 不弹窗
        private bool ApplyExitGraceSeconds(int seconds)
        {
            bool saved = Array.IndexOf(ExitGraceChoices, seconds) >= 0 && gameMode.TrySetExitGraceSeconds(seconds);
            TierPicker picker = FindSettingsControl("GameExitGracePicker") as TierPicker;
            if (picker != null) picker.Index = Array.IndexOf(ExitGraceChoices, gameMode.ExitGraceSeconds);
            return saved;
        }
        // 失败时按原语言重建 选择器也回到原值
        private bool ApplyLanguage(int language)
        {
            bool saved = Lang.Set(language);
            BeginInvoke(new MethodInvoker(RebuildUi));
            return saved;
        }
        // 0 跟随 Windows 其余为 100 到 300 的 25 档 比例变化时重建界面
        private bool ApplyUiScale(int percent)
        {
            if (!Dpi.IsScalePreferencePercent(percent)) return false;
            string storedValue = percent.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (!Settings.SaveStr("UiScalePercent", storedValue)) return false;
            Dpi.UpdateWindowEnvironment(base.Handle);
            if (Dpi.SetScalePreference(percent))
            {
                BeginInvoke(new MethodInvoker(delegate
                {
                    if (base.IsDisposed || base.Disposing || runtimeShutdownBusy) return;
                    Dpi.UpdateWindow(base.Handle);
                    RebuildUiForScale();
                }));
            }
            else
            {
                TechSelect picker = FindSettingsControl("SettingsUiScalePicker") as TechSelect;
                if (picker != null) picker.SetSilently(Dpi.ScalePreferencePercent == 0 ? 0 : 1 + (Dpi.ScalePreferencePercent - 100) / 25);
            }
            return true;
        }
        private Control FindSettingsControl(string name)
        {
            if (settingsTabPanels == null) return null;
            foreach (Control panel in settingsTabPanels)
            {
                if (panel == null || panel.IsDisposed) continue;
                Control[] found = panel.Controls.Find(name, true);
                if (found.Length > 0) return found[0];
            }
            return null;
        }

    }
}
