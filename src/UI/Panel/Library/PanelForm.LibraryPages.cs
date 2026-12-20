using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace PaviseApp
{
    internal partial class PanelForm : Form
    {
        private GameProfile CorePageProfile()
        {
            if (string.IsNullOrEmpty(coreProfileId))
            {
                return null;
            }
            foreach (GameProfile profile in gameMode.GetProfiles())
            {
                if (string.Equals(profile.Id, coreProfileId, StringComparison.OrdinalIgnoreCase))
                {
                    return profile;
                }
            }
            return null;
        }
        private string EnvironmentGameDvrStatus()
        {
            string automaticExecutionStateResult = gameMode.AutomaticExecutionState("GameDvrOff");
            switch (automaticExecutionStateResult)
            {
            case "failed":
            case "restore-failed":
            case "stopped":
                return GameMode.AutomationStateLabel(automaticExecutionStateResult);
            default:
                if (!gameMode.KillGameDvr)
                {
                    return Lang.T((automaticExecutionStateResult == "restored") ? "env.dvr.restored" : "env.performance.off");
                }
                if (!gameMode.Enabled)
                {
                    return Lang.T("env.dvr.waiting");
                }
                return Lang.T((automaticExecutionStateResult == "applied") ? "env.dvr.active" : "env.performance.pending");
            }
        }
#if PAVISE_SELFTEST || PAVISE_PERFLAB
        internal Func<List<string>, Dictionary<string, bool>> RunningQueryForTest;
#endif
#if PAVISE_SELFTEST
        internal Func<GameProfile, GameCardExtension> LibraryExtensionForTest;
#endif
        public void NotifyLibraryChanged()
        {
            try
            {
                if (!base.IsHandleCreated || base.IsDisposed)
                {
                    return;
                }
                BeginInvoke((MethodInvoker)delegate
                {
                    if (base.IsDisposed) return;
                    if (lstGames != null) RefreshGames();
                    if (curPage == pageCoreScheduling) SyncCorePlacementMarkers(CorePageProfile());
                    if (openRenderAffinityDialog != null) openRenderAffinityDialog.RefreshPlacementMarkers();
                });
            }
            catch
            {
            }
        }

        private readonly Dictionary<string, string> schedulingSaveErrors = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        private string RecordSchedulingSave(string profileId, string policyKey, string failure)
        {
            string key = profileId + "|" + policyKey;
            if (failure == null) schedulingSaveErrors.Remove(key);
            else schedulingSaveErrors[key] = failure;
            return failure;
        }
        private void ToggleGameCoreScheduling(GameLibraryItem item)
        {
            if (item == null || item.Profile == null)
            {
                return;
            }
            string id = item.Profile.Id;
            GameProfile gameProfile = FindLibraryProfile(id);
            if (gameProfile == null)
            {
                RefreshGames();
                return;
            }
            if (PolicyResolver.For(gameProfile).ManualCores == null)
            {
                OpenLibraryCoreScheduling(id);
                return;
            }
            bool schedulingUnavailable = !PolicyResolver.For(gameProfile).AutoCoresAllowed;
            string error = SaveCoreConfigurationWithRender(gameProfile, ManualCorePlan.Raw(gameProfile), PolicyResolver.For(gameProfile).ManualCores, schedulingUnavailable);
            if (error != null && !gameMode.ProfileStoreSaveFailed)
            {
                PaviseDialog.Warn(LibraryDialogOwner, Lang.T("lib.cores.range"), Lang.T(error));
            }
            RefreshGames();
            SelectProfile(id);
        }
        private void ToggleGameFullscreenOptimizations(GameLibraryItem item)
        {
            if (fullscreenOptimizationsChangeBusy || item == null || item.Profile == null)
            {
                return;
            }
            fullscreenOptimizationsChangeBusy = true;
            string id = item.Profile.Id;
            try
            {
                GameProfile gameProfile = FindLibraryProfile(id);
                if (gameProfile != null && ApplyGameSetting(id, PolicyCatalog.KeyGameFullscreenOptimizations, gameProfile.DisableFullscreenOptimizations ? "0" : "1") != null && !gameMode.ProfileStoreSaveFailed)
                {
                    PaviseDialog.Warn(LibraryDialogOwner, Lang.T("lib.fso"), Lang.T("lib.fso.failed"));
                }
            }
            finally
            {
                fullscreenOptimizationsChangeBusy = false;
                if (!base.IsDisposed && !base.Disposing)
                {
                    RefreshGames();
                    SelectProfile(id);
                }
            }
        }
        private void ToggleGameFrameGeneration(GameLibraryItem item)
        {
            if (item == null || item.Profile == null) return;
            GameProfile profile = FindLibraryProfile(item.Profile.Id);
            if (profile == null) return;
            bool enabled = !FrameGenerationService.IsEnabled(profile);
            // 系统不支持时只能关 不能开
            if (enabled && !FrameGenerationService.OsSupported)
            {
                RefreshGames();
                SelectProfile(profile.Id);
                return;
            }
            if (enabled)
            {
                int multiplier = FrameGenerationService.MultiplierFor(profile);
                string example = Lang.T(multiplier == 3 ? "lib.framegen.confirm.3x" : "lib.framegen.confirm.2x");
                string body = example + "\n\n" + Lang.T("lib.framegen.confirm");
                if (!PaviseDialog.Confirm(LibraryDialogOwner, Lang.F("lib.framegen.confirm.title", multiplier), body,
                    DlgKind.Warn, Lang.F("lib.framegen.confirm.ok", multiplier), Lang.T("lib.framegen.confirm.off")))
                {
                    RefreshGames();
                    SelectProfile(profile.Id);
                    return;
                }
            }
            SaveGameSetting(profile.Id, FrameGenerationService.PreferenceKey, enabled ? "1" : "0", "lib.framegen", "lib.framegen.save.failed");
        }

        private void SetGameFrameGenerationMultiplier(string profileId, int multiplier)
        {
            SaveGameSetting(profileId, FrameGenerationService.MultiplierKey, multiplier.ToString(System.Globalization.CultureInfo.InvariantCulture),
                "lib.framegen", "lib.framegen.save.failed");
        }

        private static string[] BoostScopeLabels()
        {
            return new[] { Lang.T("boostscope.threads"), Lang.T("boostscope.process") };
        }

        private static int BoostScopeIndex(GameProfile profile)
        {
            return Math.Max(0, Array.IndexOf(BoostScope.Choices, BoostScope.Normalize(BoostScope.Choice(profile))));
        }

        // 提优范围逐游戏保存 存成显式值 不跟随全局 下一局生效
        private void SetGameBoostScope(string profileId, int index)
        {
            if (index < 0 || index >= BoostScope.Choices.Length) return;
            SaveGameSetting(profileId, BoostScope.Key, BoostScope.Choices[index], "boostscope.title", "lib.family.save.failed");
        }

        private void SaveGameSetting(string profileId, string key, string value, string titleKey, string failureKey)
        {
            if (ApplyGameSetting(profileId, key, value) != null)
            {
                if (!gameMode.ProfileStoreSaveFailed)
                    PaviseDialog.Warn(LibraryDialogOwner, Lang.T(titleKey), Lang.T(failureKey));
            }
            RefreshGames();
            SelectProfile(profileId);
        }

        // 逐游戏设置的保存 卡片深度调优和 MCP 共用 不弹窗 失败时返回文案键 界面刷新由调用方负责
        internal string ApplyGameSetting(string profileId, string key, string value, string expectedExecutablePath = null)
        {
            bool saved;
            if (key == PolicyCatalog.KeySuppressFamily)
            {
                bool on = PolicyCatalog.Canonical(key, value) == "1";
                string blocked = on ? FamilySuppressionBlock(FindLibraryProfile(profileId)) : null;
                if (blocked != null) return blocked;
                saved = gameMode.SetProfileFamilySuppression(profileId, on, expectedExecutablePath);
                GameProfile current = saved || expectedExecutablePath == null ? null : FindLibraryProfile(profileId);
                if (current != null && !GameMode.SameLibraryPath(current.ExecutablePath, expectedExecutablePath)) return "lib.family.changed";
            }
            else if (key == BoostScope.Key)
            {
                // 提优范围的逐游戏选择存在软件设置里 不写游戏库文件
                saved = gameMode.SetGameBoostScope(profileId, value);
            }
            else
            {
                saved = gameMode.SetProfileOverride(profileId, key, value);
            }
            if (key == PolicyCatalog.KeyBoost || key == ThreadBoostSelection.Key)
                RecordSchedulingSave(profileId, key, saved ? null : "lib.family.save.failed");
            return saved ? null : "lib.family.save.failed";
        }

        // 压制家族进程要等这款游戏观测到渲染后才能开启
        private string FamilySuppressionBlock(GameProfile profile)
        {
            return profile != null && !gameMode.HasRendererObservation(profile) ? "lib.family.gated.body" : null;
        }

        internal static string FrameGenerationTitle() { return Lang.T("lib.framegen") + " · " + Lang.T("lib.framegen.experimental"); }

        // 关闭 CFG 前确认风险 恢复直接保存 写入和撤销都由逐 exe 设置组件按记录完成
        private void ToggleGameControlFlowGuard(GameLibraryItem item)
        {
            if (cfgChangeBusy || item == null || item.Profile == null)
            {
                return;
            }
            string id = item.Profile.Id;
            GameProfile current = FindLibraryProfile(id);
            if (current == null)
            {
                RefreshGames();
                return;
            }
            bool disable = !current.DisableControlFlowGuard;
            if (disable && !PaviseDialog.Confirm(LibraryDialogOwner, Lang.T("lib.cfg"), Lang.T("lib.cfg.confirm"), DlgKind.Warn))
            {
                return;
            }
            cfgChangeBusy = true;
            try
            {
                if (ApplyGameSetting(id, PolicyCatalog.KeyGameControlFlowGuard, disable ? "1" : "0") != null && !gameMode.ProfileStoreSaveFailed)
                {
                    PaviseDialog.Warn(LibraryDialogOwner, Lang.T("lib.cfg"), Lang.T("lib.cfg.failed"));
                }
            }
            finally
            {
                cfgChangeBusy = false;
                if (!base.IsDisposed && !base.Disposing)
                {
                    RefreshGames();
                    SelectProfile(id);
                }
            }
        }

        private void ToggleGameCetShadowStack(GameLibraryItem item)
        {
            if (cetChangeBusy || item == null || item.Profile == null)
            {
                return;
            }
            string id = item.Profile.Id;
            GameProfile current = FindLibraryProfile(id);
            if (current == null)
            {
                RefreshGames();
                return;
            }
            bool disable = !current.DisableCetShadowStack;
            if (disable && !PaviseDialog.Confirm(LibraryDialogOwner, Lang.T("lib.cet"), Lang.T("lib.cet.confirm"), DlgKind.Warn))
            {
                return;
            }
            cetChangeBusy = true;
            try
            {
                if (ApplyGameSetting(id, PolicyCatalog.KeyGameCetShadowStack, disable ? "1" : "0") != null && !gameMode.ProfileStoreSaveFailed)
                {
                    PaviseDialog.Warn(LibraryDialogOwner, Lang.T("lib.cet"), Lang.T("lib.cet.failed"));
                }
            }
            finally
            {
                cetChangeBusy = false;
                if (!base.IsDisposed && !base.Disposing)
                {
                    RefreshGames();
                    SelectProfile(id);
                }
            }
        }
        // 逐游戏 ACE 压制 不弹确认 保存后对局循环下一轮写入或归还
        private void ToggleGameAceSuppression(GameLibraryItem item)
        {
            if (aceChangeBusy || item == null || item.Profile == null) return;
            string id = item.Profile.Id;
            GameProfile current = FindLibraryProfile(id);
            if (current == null)
            {
                RefreshGames();
                return;
            }
            bool enable = !PolicyResolver.For(current).AceSuppression;
            aceChangeBusy = true;
            try
            {
                if (ApplyGameSetting(id, PolicyCatalog.KeyGameAceSuppression, enable ? "1" : "0") != null && !gameMode.ProfileStoreSaveFailed)
                    PaviseDialog.Warn(LibraryDialogOwner, Lang.T("lib.acesuppress"), Lang.T("lib.family.save.failed"));
            }
            finally
            {
                aceChangeBusy = false;
                if (!base.IsDisposed && !base.Disposing)
                {
                    RefreshGames();
                    SelectProfile(id);
                }
            }
        }

        // 性能优先级和游戏线程提优只有逐游戏开关 默认开 这里保存这款游戏的开或关 下局生效
        private void ToggleGamePerformancePriority(GameLibraryItem item)
        {
            ToggleGameBoostOverride(item, PolicyCatalog.KeyBoost, "1", "0", policy => policy.BoostGame, Lang.T("gm.scheduling.resources.title"));
        }

        private void ToggleGameThreadBoost(GameLibraryItem item)
        {
            ToggleGameBoostOverride(item, ThreadBoostSelection.Key, "on", "off", policy => policy.ThreadBoostOn, Lang.T("auto.threadboost"));
        }

        private void ToggleGameBoostOverride(GameLibraryItem item, string key, string onValue, string offValue, Func<PolicySnapshot, bool> current, string title)
        {
            if (boostChangeBusy || item == null || item.Profile == null) return;
            boostChangeBusy = true;
            string id = item.Profile.Id;
            try
            {
                GameProfile profile = FindLibraryProfile(id);
                if (profile == null) return;
                bool enable = !current(PolicyResolver.For(profile));
                bool saved = ApplyGameSetting(id, key, enable ? onValue : offValue) == null;
                if (!saved && !gameMode.ProfileStoreSaveFailed)
                    PaviseDialog.Warn(LibraryDialogOwner, title, Lang.T("lib.family.save.failed"));
            }
            finally
            {
                boostChangeBusy = false;
                if (!base.IsDisposed && !base.Disposing)
                {
                    RefreshGames();
                    SelectProfile(id);
                }
            }
        }

        // 逐游戏最高性能优先 只支持 NVIDIA 开启前确认驱动接口可用 保存后由游戏库核对立即写入或还原
        private async void ToggleGameNvMaxPerf(GameLibraryItem item)
        {
            if (nvMaxPerfChangeBusy || item == null || item.Profile == null)
            {
                return;
            }
            string id = item.Profile.Id;
            GameProfile current = FindLibraryProfile(id);
            if (current == null)
            {
                RefreshGames();
                return;
            }
            bool enable = !PolicyResolver.For(current).NvMaxPerf;
            string targetPath = current.ExecutablePath;
            GameConfigurationDialog initiator = libraryConfigurationDialog;
            nvMaxPerfChangeBusy = true;
            try
            {
                if (enable)
                {
                    bool available = await Task.Run((Func<bool>)NvDrsTweaks.DriverAvailable);
                    if (base.IsDisposed || base.Disposing || (initiator != null && (initiator.IsDisposed || libraryConfigurationDialog != initiator || !initiator.Visible)))
                    {
                        return;
                    }
                    current = FindLibraryProfile(id);
                    if (current == null || !string.Equals(current.ExecutablePath, targetPath, StringComparison.OrdinalIgnoreCase))
                    {
                        return;
                    }
                    if (!available)
                    {
                        PaviseDialog.Warn(LibraryDialogOwner, Lang.T("lib.nvmaxperf"), Lang.T("lib.rebar.driver"));
                        return;
                    }
                }
                if (ApplyGameSetting(id, PolicyCatalog.KeyGameNvMaxPerf, enable ? "1" : "0") != null && !gameMode.ProfileStoreSaveFailed)
                {
                    PaviseDialog.Warn(LibraryDialogOwner, Lang.T("lib.nvmaxperf"), Lang.T("lib.family.save.failed"));
                }
            }
            finally
            {
                nvMaxPerfChangeBusy = false;
                if (!base.IsDisposed && !base.Disposing)
                {
                    RefreshGames();
                    SelectProfile(id);
                }
            }
        }

        private async void ToggleGameRebar(GameLibraryItem item)
        {
            if (rebarChangeBusy || item == null || item.Profile == null)
            {
                return;
            }
            string id = item.Profile.Id;
            GameProfile current = FindLibraryProfile(id);
            if (current == null)
            {
                RefreshGames();
                return;
            }
            bool enable = !PolicyResolver.For(current).NvRebar;
            string value = "0";
            string targetPath = current.ExecutablePath;
            GameConfigurationDialog initiator = libraryConfigurationDialog;
            rebarChangeBusy = true;
            try
            {
                if (enable)
                {
                    string blocked = await Task.Run((Func<string>)RebarProbe.NvidiaEnableBlockReason);
                    if (base.IsDisposed || base.Disposing || (initiator != null && (initiator.IsDisposed || libraryConfigurationDialog != initiator || !initiator.Visible)))
                    {
                        return;
                    }
                    current = FindLibraryProfile(id);
                    if (current == null || !string.Equals(current.ExecutablePath, targetPath, StringComparison.OrdinalIgnoreCase))
                    {
                        return;
                    }
                    if (blocked != null)
                    {
                        PaviseDialog.Warn(LibraryDialogOwner, Lang.T("lib.rebar"), Lang.T(blocked));
                        return;
                    }
                    using (TierPicker size = new TierPicker
                    {
                        Labels = new[] { "1 GB", "1.5 GB" },
                        AccessibleName = Lang.T("lib.rebar.size"),
                        Size = new Size(Theme.S(180), Theme.S(30))
                    })
                    {
                        if (!PaviseDialog.Confirm(LibraryDialogOwner, Lang.T("lib.rebar"), Lang.T("lib.rebar.warn"), DlgKind.Warn, size, 468) || base.IsDisposed || base.Disposing)
                        {
                            return;
                        }
                        value = size.Index == 1 ? "2" : "1";
                    }
                    current = FindLibraryProfile(id);
                    if (current == null || !string.Equals(current.ExecutablePath, targetPath, StringComparison.OrdinalIgnoreCase))
                    {
                        return;
                    }
                }
                if (ApplyGameSetting(id, PolicyCatalog.KeyGameRebar, value) != null && !gameMode.ProfileStoreSaveFailed)
                {
                    PaviseDialog.Warn(LibraryDialogOwner, Lang.T("lib.rebar"), Lang.T("lib.family.save.failed"));
                }
            }
            finally
            {
                rebarChangeBusy = false;
                if (!base.IsDisposed && !base.Disposing)
                {
                    RefreshGames();
                    SelectProfile(id);
                }
            }
        }
        private void ToggleGameFamilySuppression(GameLibraryItem item)
        {
            if (familyChangeBusy || item == null || item.Profile == null)
            {
                return;
            }
            familyChangeBusy = true;
            string id = item.Profile.Id;
            try
            {
                GameProfile gameProfile = FindLibraryProfile(id);
                if (gameProfile == null || !FamilyBoundary.SupportsLolOptimization(gameProfile.ExecutablePath))
                {
                    return;
                }
                bool familyProtected = !gameProfile.SuppressFamilyBackground;
                string executablePath = gameProfile.ExecutablePath;
                string blocked = familyProtected ? FamilySuppressionBlock(gameProfile) : null;
                if (blocked != null)
                {
                    PaviseDialog.Warn(LibraryDialogOwner, Lang.T("lib.family.suppress"), Lang.T(blocked));
                    return;
                }
                if (familyProtected)
                {
                    using (FamilySuppressionDialog familySuppressionDialog = new FamilySuppressionDialog(gameProfile.Name, executablePath))
                    {
                        if (familySuppressionDialog.ShowDialog(LibraryDialogOwner) != DialogResult.OK)
                        {
                            return;
                        }
                    }
                    GameProfile gameProfile2 = FindLibraryProfile(id);
                    if (gameProfile2 == null)
                    {
                        return;
                    }
                    if (!string.Equals(gameProfile2.ExecutablePath, executablePath, StringComparison.OrdinalIgnoreCase))
                    {
                        PaviseDialog.Warn(LibraryDialogOwner, Lang.T("lib.family.suppress"), Lang.T("lib.family.changed"));
                        return;
                    }
                }
                string failure = ApplyGameSetting(id, PolicyCatalog.KeySuppressFamily, familyProtected ? "1" : "0", executablePath);
                if (failure != null && (failure != "lib.family.save.failed" || !gameMode.ProfileStoreSaveFailed))
                {
                    PaviseDialog.Warn(LibraryDialogOwner, Lang.T("lib.family.suppress"), Lang.T(failure));
                }
            }
            finally
            {
                familyChangeBusy = false;
                RefreshGames();
                SelectProfile(id);
            }
        }
        private GameProfile FindLibraryProfile(string id)
        {
            foreach (GameProfile profile in gameMode.GetProfiles())
            {
                if (string.Equals(profile.Id, id, StringComparison.OrdinalIgnoreCase))
                {
                    return profile;
                }
            }
            return null;
        }
        private static ToolStripMenuItem GameSettingMenu(ContextMenuStrip menu, string name, string title, string[] labels,
            string[] itemNames, int selectedIndex, Action<int> save)
        {
            var parent = new ToolStripMenuItem(title + " · " + labels[selectedIndex]) { Name = name };
            var choices = (ToolStripDropDownMenu)parent.DropDown;
            choices.Renderer = menu.Renderer;
            choices.BackColor = Theme.Card;
            choices.ShowImageMargin = choices.ShowCheckMargin = false;
            int width = Theme.S(120);
            for (int i = 0; i < labels.Length; i++)
            {
                int index = i;
                var entry = new ToolStripMenuItem(labels[i]) { Name = itemNames[i], ForeColor = Theme.Fg, Checked = i == selectedIndex };
                if (entry.Checked) entry.Tag = new MenuBadge(Lang.T("schedule.manual.selected"), true);
                entry.Click += delegate { save(index); };
                choices.Items.Add(entry);
                width = Math.Max(width, Theme.S(54) + TextRenderer.MeasureText(labels[i] + " " + Lang.T("schedule.manual.selected"), menu.Font).Width);
            }
            choices.MinimumSize = new Size(width, 0);
            menu.Items.Add(parent);
            return parent;
        }

        private ContextMenuStrip BuildLibraryMoreMenu(GameLibraryItem selected)
        {
            string id = selected.Profile.Id;
            ContextMenuStrip contextMenuStrip = new ContextMenuStrip();
            contextMenuStrip.Renderer = new TechMenuRenderer();
            contextMenuStrip.BackColor = Theme.Card;
            contextMenuStrip.ForeColor = Theme.Fg;
            contextMenuStrip.Font = Theme.UI(9f, false);
            contextMenuStrip.ShowImageMargin = false;
            contextMenuStrip.ShowCheckMargin = false;
            contextMenuStrip.AutoSize = false;
            contextMenuStrip.Padding = new Padding(Theme.S(6));
            contextMenuStrip.DropShadowEnabled = false;
            ContextMenuStrip contextMenuStrip2 = contextMenuStrip;
            Action<Action> invoke = delegate(Action action)
            {
                if (FindLibraryProfile(id) != null)
                {
                    action();
                }
            };
            contextMenuStrip2.Items.Add(Lang.T("lib.rename"), null, delegate
            {
                invoke(delegate
                {
                    RenameGame(id);
                });
            });
            contextMenuStrip2.Items.Add(AutoText("更换封面…", "Change cover…"), null, delegate
            {
                invoke(delegate
                {
                    ChooseLibraryCover(id);
                });
            });
            ToolStripMenuItem toolStripMenuItem = new ToolStripMenuItem(AutoText("恢复默认封面", "Restore default cover"));
            toolStripMenuItem.Enabled = GameCoverStore.HasCustom(selected.Profile);
            ToolStripMenuItem toolStripMenuItem2 = toolStripMenuItem;
            toolStripMenuItem2.Click += delegate
            {
                invoke(delegate
                {
                    ResetLibraryCover(id);
                });
            };
            contextMenuStrip2.Items.Add(toolStripMenuItem2);
            ToolStripMenuItem toolStripMenuItem3 = new ToolStripMenuItem(Lang.T(selected.Profile.ForceTrigger ? "v15.library.force.on" : "v15.library.force"));
            toolStripMenuItem3.Checked = selected.Profile.ForceTrigger;
            if (toolStripMenuItem3.Checked)
            {
                toolStripMenuItem3.Tag = new MenuBadge(PerformancePolicy.Text("已启用", "Enabled"), true);
            }
            toolStripMenuItem3.Click += delegate
            {
                invoke(delegate
                {
                    ToggleForceTrigger(id);
                });
            };
            contextMenuStrip2.Items.Add(toolStripMenuItem3);
            bool frameGenerationEnabled = FrameGenerationService.IsEnabled(selected.Profile);
            ToolStripMenuItem frameGeneration = new ToolStripMenuItem(FrameGenerationTitle());
            frameGeneration.Name = "libraryFrameGenerationMenu";
            frameGeneration.Checked = frameGenerationEnabled;
            frameGeneration.ToolTipText = FrameGenerationService.OsSupported ? Lang.T("lib.framegen.tip") : Lang.T("lib.framegen.os");
            frameGeneration.Enabled = FrameGenerationService.OsSupported || frameGenerationEnabled;
            frameGeneration.AccessibleDescription = frameGeneration.ToolTipText;
            string frameBadge = frameGenerationEnabled ? AutoText("已启用", "Enabled") : null;
            if (frameGenerationEnabled) frameGeneration.Tag = new MenuBadge(frameBadge, true);
            frameGeneration.Click += delegate { ToggleGameFrameGeneration(selected); };
            contextMenuStrip2.Items.Add(frameGeneration);
            var multiplierMenu = GameSettingMenu(contextMenuStrip2, "libraryFrameGenerationMultiplierMenu", Lang.T("lib.framegen.multiplier"),
                new[] { "2×", "3×" }, new[] { "libraryFrameGeneration2x", "libraryFrameGeneration3x" }, FrameGenerationService.MultiplierFor(selected.Profile) - 2,
                index => invoke(() => SetGameFrameGenerationMultiplier(id, index + 2)));
            int labelWidth = TextRenderer.MeasureText(multiplierMenu.Text, contextMenuStrip2.Font).Width;
            int scaledDimension = Math.Max(Theme.S(230), Theme.S(54) + labelWidth);
            if (frameGenerationEnabled)
                scaledDimension = Math.Max(scaledDimension, Theme.S(54) + TextRenderer.MeasureText(
                    frameGeneration.Text + " " + frameBadge, contextMenuStrip2.Font).Width);
            contextMenuStrip2.Items.Add(new ToolStripSeparator());
            ToolStripMenuItem toolStripMenuItem4 = new ToolStripMenuItem(Lang.T("btn.remove"));
            toolStripMenuItem4.ForeColor = Theme.Danger;
            ToolStripMenuItem toolStripMenuItem5 = toolStripMenuItem4;
            toolStripMenuItem5.Click += delegate
            {
                invoke(delegate
                {
                    RemoveLibraryGame(id);
                });
            };
            contextMenuStrip2.Items.Add(toolStripMenuItem5);
            int vertical = contextMenuStrip2.Padding.Vertical;
            foreach (ToolStripItem item in contextMenuStrip2.Items)
            {
                item.AutoSize = false;
                item.Margin = Padding.Empty;
                item.Size = new Size(scaledDimension - contextMenuStrip2.Padding.Horizontal, Theme.S(item is ToolStripSeparator ? 9 : 36));
                vertical += item.Height;
            }
            contextMenuStrip2.Size = new Size(scaledDimension, vertical);
            contextMenuStrip2.PerformLayout();
            using (GraphicsPath path = Theme.TechPath(new Rectangle(0, 0, scaledDimension, vertical), Theme.S(8)))
            {
                contextMenuStrip2.Region = new Region(path);
                return contextMenuStrip2;
            }
        }
        private void RenameGame(string keepId)
        {
            GameProfile gameProfile = FindLibraryProfile(keepId);
            if (gameProfile != null)
            {
                string promptResult = PaviseDialog.Prompt(this, Lang.T("lib.rename"), Lang.F("lib.rename.sub", gameProfile.Name), gameProfile.Name);
                if (!string.IsNullOrEmpty(promptResult) && promptResult != gameProfile.Name)
                {
                    ApplyRenameGame(keepId, promptResult);
                    SelectProfile(keepId);
                }
            }
        }
        // 重命名 卡片菜单和 MCP 共用
        internal bool ApplyRenameGame(string profileId, string name)
        {
            bool renamed = gameMode.RenameProfile(profileId, name);
            RefreshGames();
            return renamed;
        }
        private void SelectProfile(string profileId)
        {
            if (lstGames == null || string.IsNullOrEmpty(profileId))
            {
                return;
            }
            for (int i = 0; i < lstGames.Items.Count; i++)
            {
                GameLibraryItem gameLibraryItem = lstGames.Items[i];
                if (gameLibraryItem != null && gameLibraryItem.Profile != null && string.Equals(gameLibraryItem.Profile.Id, profileId, StringComparison.OrdinalIgnoreCase))
                {
                    lstGames.SelectedIndex = i;
                    break;
                }
            }
        }
        private void ReleaseGameRunningRefresh()
        {
            Interlocked.Exchange(ref nextRunningProbeTicks, 0L);
            Interlocked.Exchange(ref runningBusy, 0);
        }
        private void FinishGameRunningRefresh()
        {
            Interlocked.Exchange(ref runningBusy, 0);
            if (Interlocked.Exchange(ref runningPending, 0) != 0 && !base.IsDisposed && UiActive && curPage == pageLibrary)
            {
                RefreshGameRunningStates(true);
            }
        }
        private void ApplyRunningStates(Dictionary<string, bool> states)
        {
            bool tilesChanged = false;
            foreach (GameLibraryItem item in lstGames.Items)
            {
                GameLibraryItem gameLibraryItem = item as GameLibraryItem;
                if (gameLibraryItem != null && gameLibraryItem.Profile != null)
                {
                    string executablePath = gameLibraryItem.Profile.ExecutablePath;
                    bool value;
                    if (!string.IsNullOrEmpty(executablePath) && states.TryGetValue(executablePath, out value) && value != gameLibraryItem.Running)
                    {
                        gameLibraryItem.Running = value;
                        tilesChanged = true;
                    }
                }
            }
            if (tilesChanged)
            {
                lstGames.RefreshRows();
                RefreshLibraryInspector();
            }
        }
        private void AddDroppedGames(string[] files)
        {
            if (files == null)
            {
                return;
            }
            List<string> list = new List<string>();
            var hits = new List<ScanHit>();
            foreach (string filePath in files)
            {
                if (!string.IsNullOrEmpty(filePath))
                {
                    if (Directory.Exists(filePath))
                    {
                        list.Add(filePath);
                    }
                    else
                    {
                        // 拖进来的文件和添加窗口一样处理 同一个游戏会问用户
                        string executablePath, resolveError;
                        if (!GameExecutableResolver.TryResolve(filePath, out executablePath, out resolveError))
                        {
                            PaviseDialog.Warn(this, "PAVISE AUTO", resolveError);
                            break;
                        }
                        if (gameMode.GetProfiles().Exists(p => GameMode.SameLibraryPath(p.ExecutablePath, executablePath))) continue;
                        hits.Add(new ScanHit { Exe = executablePath });
                    }
                }
            }
            if (hits.Count > 0)
            {
                string error;
                int added = AddGamesResolvingFamilies(hits, out error);
                if (added == 0 && !string.IsNullOrEmpty(error) && !gameMode.ProfileStoreSaveFailed) PaviseDialog.Warn(this, "PAVISE AUTO", error);
            }
            RefreshGames();
            if (list.Count > 0)
            {
                ShowAddGameDialog(list);
            }
        }
        private static bool RunningIn(Dictionary<string, bool> states, string executablePath)
        {
            bool value;
            if (!string.IsNullOrEmpty(executablePath) && states.TryGetValue(executablePath, out value))
            {
                return value;
            }
            return false;
        }
        private static bool TryLibraryRunningFromSnapshot(ProcessSnapshot snapshot, int session,
            Dictionary<string, List<string>> candidates, Dictionary<string, bool> running)
        {
            if (snapshot == null || snapshot.Count == 0 || snapshot.ByPid.Count != snapshot.Count)
            {
                return false;
            }
            var matches = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (ProcEntry process in snapshot.Entries)
            {
                List<string> paths;
                if (string.IsNullOrEmpty(process.Name))
                {
                    if (process.Pid > 4 && process.Session == session) return false;
                    continue;
                }
                if (!candidates.TryGetValue(process.Name, out paths))
                {
                    continue;
                }
                if (process.Session != session || process.Pid <= 4 || process.Creation <= 0 || string.IsNullOrEmpty(process.Path))
                {
                    return false;
                }
                foreach (string path in paths)
                {
                    if (string.Equals(path, process.Path, StringComparison.OrdinalIgnoreCase))
                    {
                        matches.Add(path);
                    }
                }
            }
            foreach (string path in matches)
            {
                running[path] = true;
            }
            return true;
        }

        private Dictionary<string, bool> QueryLibraryRunningState(List<string> paths, bool force)
        {
            Dictionary<string, bool> dictionary = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
            Dictionary<string, List<string>> dictionary2 = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            foreach (string path in paths)
            {
                if (string.IsNullOrEmpty(path) || dictionary.ContainsKey(path))
                {
                    continue;
                }
                dictionary[path] = false;
                string fileNameWithoutExtension;
                try
                {
                    fileNameWithoutExtension = Path.GetFileNameWithoutExtension(path);
                }
                catch
                {
                    continue;
                }
                if (!string.IsNullOrEmpty(fileNameWithoutExtension))
                {
                    List<string> value;
                    if (!dictionary2.TryGetValue(fileNameWithoutExtension, out value))
                    {
                        value = (dictionary2[fileNameWithoutExtension] = new List<string>());
                    }
                    value.Add(path);
                }
            }
            if (!force && dictionary2.Count > 0 && gameMode != null)
            {
                int session;
                ProcessSnapshot snapshot = gameMode.RecentLibraryProcessSnapshot(out session);
                if (TryLibraryRunningFromSnapshot(snapshot, session, dictionary2, dictionary))
                {
                    return dictionary;
                }
            }
#if PAVISE_SELFTEST || PAVISE_PERFLAB
            if (RunningQueryForTest == null) throw new InvalidOperationException("Library running state was not mocked");
            return RunningQueryForTest(paths);
#endif
            if (dictionary2.Count == 0)
            {
                return dictionary;
            }
            Process[] runningProcesses = null;
            try
            {
                runningProcesses = Process.GetProcesses();
                Process[] processItems = runningProcesses;
                foreach (Process process in processItems)
                {
                    List<string> value2 = null;
                    int probeRunningValue = 0;
                    try
                    {
                        dictionary2.TryGetValue(process.ProcessName, out value2);
                        probeRunningValue = process.Id;
                    }
                    catch
                    {
                        continue;
                    }
                    if (value2 == null)
                    {
                        continue;
                    }
                    IntPtr intPtr = Native.OpenProcess(4096, false, probeRunningValue);
                    if (intPtr == IntPtr.Zero)
                    {
                        continue;
                    }
                    string imagePathResult;
                    try
                    {
                        imagePathResult = Native.ImagePath(intPtr);
                    }
                    finally
                    {
                        Native.CloseHandle(intPtr);
                    }
                    if (string.IsNullOrEmpty(imagePathResult))
                    {
                        continue;
                    }
                    foreach (string item in value2)
                    {
                        if (string.Equals(item, imagePathResult, StringComparison.OrdinalIgnoreCase))
                        {
                            dictionary[item] = true;
                        }
                    }
                }
            }
            catch
            {
            }
            finally
            {
                if (runningProcesses != null)
                {
                    Process[] processItems2 = runningProcesses;
                    foreach (Process process2 in processItems2)
                    {
                        process2.Dispose();
                    }
                }
            }
            return dictionary;
        }
        private int gameIconGeneration;
        private bool gameIconsDisposed;

        private bool TryGetGameIcon(string executablePath, out Bitmap icon)
        {
            lock (gameIconCache) return gameIconCache.TryGetValue(executablePath ?? "", out icon);
        }

        private Bitmap GameIcon(string executablePath)
        {
            string key = executablePath ?? "";
            Bitmap value;
            int generation;
            lock (gameIconCache)
            {
                if (gameIconCache.TryGetValue(key, out value)) return value;
                if (gameIconsDisposed) return null;
                generation = gameIconGeneration;
            }
            try
            {
                using (Icon icon = Icon.ExtractAssociatedIcon(executablePath))
                {
                    value = icon.ToBitmap();
                }
            }
            catch
            {
                value = null;
            }
            lock (gameIconCache)
            {
                Bitmap cached = null;
                if (generation == gameIconGeneration && !gameIconCache.TryGetValue(key, out cached))
                {
                    gameIconCache[key] = value;
                    return value;
                }
                if (value != null) value.Dispose();
                return cached;
            }
        }

        private void DisposeGameIcons()
        {
            lock (gameIconCache)
            {
                gameIconsDisposed = Disposing || IsDisposed;
                gameIconGeneration++;
                foreach (Bitmap icon in gameIconCache.Values)
                {
                    try { if (icon != null) icon.Dispose(); }
                    catch { }
                }
                gameIconCache.Clear();
            }
        }
        private void BuildLibraryPage()
        {
            libraryViewport = Size.Empty;
            gameListPanel = null;
            lblLibraryHint = null;
            pageLibrary.AutoScroll = false;
            Native.Dark(pageLibrary);
            librarySearchPanel = new LibrarySearchSurface
            {
                Name = "librarySearchPanel",
                Fill = Theme.Card,
                Border = Theme.StrokeHi,
                Radius = Theme.S(10),
                BackColor = Theme.Bg
            };
            librarySearch = Theme.MakeTextBox(0, 0, Theme.S(220));
            librarySearch.Name = "librarySearch";
            librarySearch.BorderStyle = BorderStyle.None;
            librarySearch.BackColor = Theme.Card;
            librarySearch.Text = librarySearchText;
            librarySearch.AccessibleName = AutoText("搜索游戏", "Search games");
            librarySearch.HandleCreated += delegate
            {
                SendLibraryCue(librarySearch.Handle, 5377, new IntPtr(1), librarySearch.AccessibleName);
            };
            librarySearch.TextChanged += delegate
            {
                librarySearchText = librarySearch.Text;
                if (lstGames != null)
                {
                    lstGames.FilterText = librarySearchText;
                    AdjustLibraryCardDensity();
                }
            };
            librarySearchPanel.Controls.Add(librarySearch);
            pageLibrary.Controls.Add(librarySearchPanel);
            libraryAdd = new PillButton(Lang.T("v15.library.add"), BtnKind.Primary)
            {
                Name = "libraryAdd"
            };
            libraryAdd.Click += delegate
            {
                ShowAddGameDialog();
            };
            swAutoAdd = new FamilySuppressionSwitch
            {
                Name = "libraryAutoAdd",
                Text = Lang.Effective == Lang.Portuguese ? "Auto" : Lang.T("v15.library.autoadd"),
                Checked = gameMode.AutoAddFullscreen,
                AccessibleName = Lang.T("v15.library.autoadd"),
                AccessibleDescription = Lang.T("v15.library.autoadd.desc")
            };
            swAutoAdd.Click += delegate
            {
                ApplyAutoAdd(!gameMode.AutoAddFullscreen);
            };
            libraryAutoSettings = new SettingsButton(Lang.T("v15.library.autoadd.settings"), Lang.T("autoignore.title"))
            {
                Name = "libraryAutoIgnore"
            };
            libraryAutoSettings.Click += delegate
            {
                ShowAutoIgnoreDialog();
            };
            lblLibraryCount = CardLabel(pageLibrary, "", 0, 0, 120, 28, 8.2f, false, Theme.Dim);
            pageLibrary.Controls.AddRange(new Control[3] { libraryAdd, swAutoAdd, libraryAutoSettings });
            lstGames = new GameLibraryGallery
            {
                Name = "LibraryGallery",
                IconProvider = GameIcon,
                CachedIconLookup = TryGetGameIcon,
                ConfigurationPresenter = OpenLibraryConfiguration
            };
            lstGames.FilterText = librarySearchText;
            lstGames.SelectedIndexChanged += delegate
            {
                GameLibraryItem selectedItem = lstGames.SelectedItem;
                librarySelectedId = ((selectedItem == null) ? null : selectedItem.Profile.Id);
            };
            lstGames.MoreRequested += delegate(object sender, GameLibraryEventArgs e)
            {
                ShowLibraryMore(e.Item, e.Anchor);
            };
            lstGames.KeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Delete && e.Modifiers == Keys.None && lstGames.SelectedItem != null)
                {
                    e.Handled = true;
                    e.SuppressKeyPress = true;
                    RemoveLibraryGame(lstGames.SelectedItem.Profile.Id);
                }
            };
            pageLibrary.Controls.Add(lstGames);
            pageLibrary.SizeChanged += delegate
            {
                libraryViewport = Size.Empty;
                LayoutLibraryViewport();
            };
            ApplyLibraryFilter();
            RefreshGames();
            if (!string.IsNullOrEmpty(librarySelectedId))
            {
                SelectProfile(librarySelectedId);
            }
            LayoutLibraryViewport();
        }
        // 自动入库开关 游戏库页和 MCP 共用
        internal void ApplyAutoAdd(bool on)
        {
            gameMode.AutoAddFullscreen = on;
            if (swAutoAdd != null && !swAutoAdd.IsDisposed) swAutoAdd.Checked = gameMode.AutoAddFullscreen;
        }
        private void ApplyLibraryFilter()
        {
            if (lstGames != null)
            {
                lstGames.Filter = null;
                lstGames.FilterText = librarySearchText;
                AdjustLibraryCardDensity();
            }
        }
        private void AdjustLibraryCardDensity()
        {
            for (int i = 0; i < 2; i++)
            {
                int columnCountRatio = (lstGames.VisibleItemCount + lstGames.ColumnCount - 1) / lstGames.ColumnCount;
                int uResult = Dpi.U(lstGames.ClientSize.Height);
                int cardTextWidth = ((columnCountRatio > 0 && columnCountRatio <= 3) ? ((uResult - 4 - Math.Max(0, columnCountRatio - 1) * lstGames.CardGap) / columnCountRatio - 32) : 170);
                lstGames.PreferredCardHeight = Math.Max(128, Math.Min(170, cardTextWidth));
            }
        }
        private void RemoveLibraryGame(string id)
        {
            gameMode.RemoveProfile(id);
            RefreshGames();
        }
        private void ChooseLibraryCover(string id)
        {
            GameProfile gameProfile = FindLibraryProfile(id);
            if (gameProfile == null)
            {
                return;
            }
            OpenFileDialog openFileDialog = new OpenFileDialog();
            openFileDialog.Title = AutoText("更换游戏封面", "Change game cover");
            openFileDialog.Filter = AutoText("图片", "Images") + "|*.jpg;*.jpeg;*.png;*.bmp";
            openFileDialog.CheckFileExists = true;
            openFileDialog.Multiselect = false;
            using (OpenFileDialog openFileDialog2 = openFileDialog)
            {
                if (openFileDialog2.ShowDialog(this) == DialogResult.OK)
                {
                    string error = ApplyLibraryCover(id, openFileDialog2.FileName);
                    if (error != null)
                    {
                        PaviseDialog.Warn(this, "PAVISE AUTO", error);
                    }
                }
            }
        }
        private void ResetLibraryCover(string id)
        {
            string error = ApplyLibraryCover(id, null);
            if (error != null)
            {
                PaviseDialog.Warn(this, "PAVISE AUTO", error);
            }
        }
        // 换封面和恢复默认封面 卡片菜单和 MCP 共用 图片路径为空时恢复默认 失败返回原因
        internal string ApplyLibraryCover(string id, string imagePath)
        {
            GameProfile gameProfile = FindLibraryProfile(id);
            if (gameProfile == null)
            {
                return null;
            }
            string error;
            bool saved = imagePath == null ? GameCoverStore.TryReset(gameProfile, out error) : GameCoverStore.TrySet(gameProfile, imagePath, out error);
            if (!saved)
            {
                return error ?? "";
            }
            if (lstGames != null && !lstGames.IsDisposed)
            {
                lstGames.RefreshRows();
            }
            return null;
        }
        private int[] whiteSourceCounts = new int[4];
        private int whiteRailWidth;
        private static readonly string[] WhiteSymbols = { "tiles", "white", "gamepad", "shield" };

        private void PaintWhiteTab(Graphics g, Rectangle r, int index, float hover)
        {
            var title = processRulesTabs.Labels[index];
            var font = Theme.UI(10f, true);
            var flags = TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix;
            TextRenderer.DrawText(g, title, font, r, Theme.Fg, flags);
            int end = TextRenderer.MeasureText(g, title, font, Size.Empty, flags).Width + Theme.S(12);
            if (end < r.Width) using (var line = new Pen(Theme.StrokeHi)) g.DrawLine(line, end, r.Height/2, r.Width, r.Height/2);
        }

        private void PaintWhiteSource(Graphics g, Rectangle r, int index, float hover)
        {
            bool current = whiteFilterIndex == index;
            Color ink = current ? Theme.Accent : Theme.Dim;
            if (current || hover > 0)
            {
                DsPaint.TechFrame(g, Rectangle.Inflate(r, -1, -1), Theme.S(7),
                    Col.Lerp(Theme.Card, Theme.Accent, current ? .115f : .06f * hover),
                    Col.Lerp(Theme.Card, Theme.Accent, current ? .3f : .1f * hover));
                if (current) using (var b = new SolidBrush(ink))
                    g.FillRectangle(b, 0, r.Top + Theme.S(8), Theme.S(3), r.Height - Theme.S(16));
            }
            int s = Theme.S(18);
            Glyphs.Draw(g, WhiteSymbols[index], new Rectangle(Theme.S(14), r.Top + (r.Height-s)/2, s, s), ink);
            var flags = TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine;
            TextRenderer.DrawText(g, whiteFilters.Labels[index], Theme.UI(10f, current),
                new Rectangle(Theme.S(45),r.Top,r.Width-Theme.S(100),r.Height), current ? Theme.Fg : Theme.Dim, flags | TextFormatFlags.EndEllipsis);
            TextRenderer.DrawText(g, whiteSourceCounts[index].ToString(), Theme.UI(10f,true),
                new Rectangle(0,r.Top,r.Width-Theme.S(16),r.Height), ink, flags | TextFormatFlags.Right);
        }

        private void PaintWhiteWorkspace(object sender, PaintEventArgs e)
        {
            var host = (Control)sender;
            var g = e.Graphics;
            WorkspaceCanvasSurface.Paint(g, host, e.ClipRectangle);
            if (whiteRailWidth <= 0 || whitePanel == null || host != whiteContent) return;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            int w = whiteRailWidth, h = host.Height;
            var rail = new Rectangle(0, 0, w-1, h-1);
            var head = new Rectangle(whitePanel.Left, 0, whitePanel.Width-1, whitePanel.Top-Theme.S(10)-1);
            var bar = Rectangle.FromLTRB(head.Left, whitePanel.Bottom+Theme.S(10), head.Right, h-1);
            foreach (Rectangle frame in new[] { rail, head, bar })
                DsPaint.TechFrame(g, frame, Theme.S(9), Theme.Card, Theme.Stroke);
            using (var line = new Pen(Theme.Accent, Math.Max(1,Theme.S(1))))
            {
                g.DrawLine(line,1,1,Theme.S(58),1);
                g.DrawLine(line,w-Theme.S(13),1,w-2,Theme.S(12));
            }
            var flags = TextFormatFlags.NoPadding | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix;
            Glyphs.DrawDock(g,"white",new Rectangle(Theme.S(16),Theme.S(17),Theme.S(19),Theme.S(19)),Theme.Accent);
            TextRenderer.DrawText(g, Lang.T("nav.processrules"), Theme.UI(12.2f,true),
                new Rectangle(Theme.S(44),0,w-Theme.S(52),Theme.S(53)),Theme.Fg,flags | TextFormatFlags.EndEllipsis);

            int y = Theme.S(52), bottom = processRulesTabs.Top - Theme.S(4);
            var state = g.Save();
            var art = Rectangle.FromLTRB(1, y, w-2, bottom);
            g.SetClip(art, CombineMode.Intersect);
            g.TranslateTransform(art.Left, art.Top);
            IrqArt.Board(g, art.Size, "protected");
            g.Restore(state);

            int foot = whiteFilters.Bottom + Theme.S(3);
            if (h - foot >= Theme.S(62))
            {
                var drop = new Rectangle(Theme.S(14), Math.Max(foot, h-Theme.S(100)), w-Theme.S(28), Math.Min(Theme.S(86), h-foot-Theme.S(14)));
                using (var p = new Pen(Theme.StrokeHi) { DashStyle = DashStyle.Dash })
                using (var path = Theme.TechPath(drop, Theme.S(8))) g.DrawPath(p,path);
                int top = drop.Top + (drop.Height-Theme.S(46))/2;
                int mid = drop.Left+drop.Width/2;
                if (drop.Height >= Theme.S(68))
                {
                    using (var p = new Pen(Theme.Accent, Math.Max(1f, Dpi.Scale*1.25f)))
                    {
                        int tick=Theme.S(5);
                        g.DrawLine(p,mid,top,mid,top+3*tick);
                        g.DrawLines(p,new[] { new Point(mid-tick,top+2*tick), new Point(mid,top+3*tick), new Point(mid+tick,top+2*tick) });
                        g.DrawLines(p,new[] { new Point(mid-2*tick,top+3*tick), new Point(mid-2*tick,top+4*tick),
                            new Point(mid+2*tick,top+4*tick), new Point(mid+2*tick,top+3*tick) });
                    }
                    drop.Y += Theme.S(26); drop.Height -= Theme.S(26);
                }
                TextRenderer.DrawText(g, PanelText("拖入 EXE 或快捷方式添加","Drop an EXE or shortcut here","Arraste um EXE ou atalho"),
                    Theme.UI(8.7f,false), drop, Theme.Dim, flags | TextFormatFlags.HorizontalCenter);
            }
            IrqArt.Draw(g,"bars",new Rectangle(bar.Left+Theme.S(14),bar.Top+(bar.Height-Theme.S(16))/2,Theme.S(16),Theme.S(16)),Theme.Accent);
        }

        private void BuildWhitelistPage()
        {
            Interlocked.Increment(ref whiteVersion);
            pageWhitelist.AutoScroll = false;
            Native.Dark(pageWhitelist);
            processRulesTabs = new TierPicker
            {
                Name = "ProcessRulesTabs",
                BackColor = Theme.Bg,
                StrongSelection = true,
                WrapChoices = true,
                AccessibleName = Lang.T("white.tabs.name")
            };
            processRulesTabs.IndexChanged = SelectProcessRulesTab;
            whiteContent = new DBPanel { Name = "WhitelistContent", BackColor = Theme.Bg };
            whiteContent.Paint += PaintWhiteWorkspace;
            whiteContent.SizeChanged += delegate { whiteContent.Invalidate(); };
            whiteSearchPanel = new WhitelistSearchSurface
            {
                Name = "WhitelistSearchSurface",
                Fill = Theme.Card,
                Border = Theme.StrokeHi,
                Radius = Theme.S(10),
                BackColor = Theme.Bg
            };
            whiteSearch = Theme.MakeTextBox(0, 0, Theme.S(200));
            whiteSearch.Name = "WhitelistSearch";
            whiteSearch.BorderStyle = BorderStyle.None;
            whiteSearch.BackColor = Theme.Card;
            whiteSearch.Text = whiteSearchText;
            whiteSearch.AccessibleName = Lang.T("white.search");
            whiteSearch.HandleCreated += delegate
            {
                SendWhitelistCue(whiteSearch.Handle, 5377, new IntPtr(1), Lang.T("white.search"));
            };
            whiteSearch.TextChanged += delegate
            {
                whiteSearchText = whiteSearch.Text;
                FilterWhitelistRows();
            };
            whiteSearchPanel.Controls.Add(whiteSearch);
            whiteFilters = new TierPicker
            {
                Name = "WhitelistFilter",
                StrongSelection = true,
                Labels = new string[4]
                {
                    AutoText("全部", "All"),
                    AutoText("手动", "Manual"),
                    Lang.Effective == Lang.Portuguese ? "Plataf." : AutoText("平台", "Platforms"),
                    AutoText("内置", "Built-in")
                },
                Index = whiteFilterIndex,
                AccessibleName = AutoText("白名单来源筛选", "Filter whitelist source")
            };
            whiteFilters.IndexChanged = delegate(int index)
            {
                whiteFilterIndex = index;
                FilterWhitelistRows();
            };
            whiteCount = new Label
            {
                Name = "WhitelistCount",
                BackColor = Theme.Bg,
                ForeColor = Theme.Dim,
                Font = Theme.Mono(8f),
                TextAlign = ContentAlignment.MiddleLeft,
                AutoEllipsis = true
            };
            whitePick = new PillButton(Lang.T("white.action.pick"), BtnKind.Primary)
            {
                Name = "whitelistPick"
            };
            whitePick.Click += delegate
            {
                PickRunningForWhitelist();
            };
            whiteAddMenuButton = new PillButton(Lang.T("white.add.menu") + " \u25be")
            {
                Name = "WhitelistAddMenu",
                AccessibleName = Lang.T("white.add.more"),
                AccessibleRole = AccessibleRole.ButtonDropDown
            };
            whiteMoreButton = new PillButton("\u2026")
            {
                Name = "WhitelistMoreActions",
                AccessibleName = Lang.T("white.actions.more"),
                AccessibleRole = AccessibleRole.ButtonDropDown
            };
            whiteAddMenu = CreateWhitelistMenu(whiteAddMenuButton);
            AddWhitelistMenuItem(whiteAddMenu, "whitelistKeyword", Lang.T("white.action.keyword"), AddWhitelistKeyword);
            AddWhitelistMenuItem(whiteAddMenu, "whitelistBrowse", Lang.T("white.action.exe"), BrowseForWhitelist);
            whiteActionsMenu = CreateWhitelistMenu(whiteMoreButton);
            btnRestorePlatformProtection = AddWhitelistMenuItem(whiteActionsMenu, "restorePlatformProtection", Lang.T("white.platform.restore"),
                delegate { RunWhitelistOp(ApplyPlatformProtectionRestore); });
            btnRestorePlatformProtection.AccessibleDescription = Lang.T("white.platform.hint");
            AddWhitelistMenuItem(whiteActionsMenu, "whitelistRestorePreset", Lang.T("white.action.reset"), RestoreWhitelistPreset);
            AddWhitelistMenuItem(whiteActionsMenu, "whitelistResetExemptions", Lang.T("white.exempt.reset"), ResetBuiltinExemptions);
            whitePanel = new EmptyStatePanel
            {
                Name = "WhitelistSurface",
                BackColor = Theme.Bg,
                Fill = Theme.Card,
                Border = Theme.Stroke,
                Radius = Theme.S(12),
                Padding = new Padding(Theme.S(8)),
                EmptyGlyph = "white"
            };
            whitePanel.EmptyTitle = AutoText("没有匹配的应用", "No matching apps");
            whitePanel.EmptyDetail = AutoText("调整筛选，或添加需要保护的程序。", "Change the filter or add an app to protect.");
            WhitelistRow.RuleIcon = delegate(WhitelistItem item) { return WhitelistIcon(item.View.Rule); };
            lstWhite = new WhitelistList
            {
                Name = "WhitelistRules",
                Dock = DockStyle.Fill
            };
            lstWhite.AccessibleName = Lang.T("nav.white");
            Native.Dark(lstWhite);
            lstWhite.SelectionChanged += delegate
            {
                SyncWhitelistRemoveAction();
            };
            lstWhite.DetailsRequested += delegate
            {
                ShowSelectedAutomaticExemption();
            };
            lstWhite.DeleteRequested += delegate
            {
                BeginInvoke(new MethodInvoker(RemoveSelectedWhitelist));
            };
            lstWhite.ToggleRequested += delegate(object sender, EventArgs e)
            {
                ToggleBuiltinExemption((WhitelistRow)sender);
            };
            whiteMenu = new ContextMenuStrip
            {
                Font = Theme.UI(9f, false),
                BackColor = Theme.Card,
                ForeColor = Theme.Fg,
                ShowImageMargin = false,
                DropShadowEnabled = false,
                Renderer = new TechMenuRenderer()
            };
            whiteMenu.Opening += OnWhiteMenuOpening;
            lstWhite.ContextMenuStrip = whiteMenu;
            ContextMenuStrip ownedMenu = whiteMenu;
            whitePanel.Disposed += delegate
            {
                ownedMenu.Dispose();
            };
            whitePanel.Controls.Add(lstWhite);
            Control[] controlItems = new Control[] { pageWhitelist, whiteContent, whitePanel, lstWhite };
            foreach (Control control in controlItems)
            {
                control.AllowDrop = true;
                control.DragEnter += OnWhiteDragEnter;
                control.DragDrop += OnWhiteDragDrop;
            }
            Native.Dark(whitePanel);
            btnRemoveWhitelist = new PillButton(Lang.T("btn.remove"))
            {
                Name = "whitelistRemove",
                Enabled = false,
                Visible = false
            };
            btnRemoveWhitelist.Click += delegate
            {
                RemoveSelectedWhitelist();
            };
            lblWhiteHint = new Label
            {
                Name = "WhitelistSelectionHint",
                BackColor = Theme.Bg,
                ForeColor = Theme.Faint,
                Font = Theme.UI(8f, false),
                AutoEllipsis = true,
                TextAlign = ContentAlignment.MiddleLeft
            };
            whiteContent.Controls.AddRange(new Control[] { whiteSearchPanel, whiteFilters, whiteMoreButton,
                whitePanel, whiteCount, lblWhiteHint, btnRemoveWhitelist });
            pageWhitelist.Controls.AddRange(new Control[] { processRulesTabs, whitePick, whiteAddMenuButton, whiteContent });
            pageWhitelist.SizeChanged += delegate
            {
                LayoutWhitelistViewport();
            };
            SyncProcessRulesTabLabels();
            RefreshWhitelist(false);
            SyncWhitelistPlatformHint();
            SelectProcessRulesTab(processRulesTabIndex);
        }
    }
}
