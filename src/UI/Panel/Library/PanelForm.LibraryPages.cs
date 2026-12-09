using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Text;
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

        private static string[] GameCpuPriorityLabels()
        {
            return new[] { Lang.T("lib.priority.cpu.high"), Lang.T("lib.priority.cpu.realtime") };
        }

        private static int GameCpuPriorityIndex(PolicySnapshot policy)
        {
            return policy.GameCpuPriorityClass == Native.REALTIME_PRIORITY_CLASS ? 1 : 0;
        }

        private void SetGameCpuPriority(string profileId, int index)
        {
            SaveGameSetting(profileId, PolicyCatalog.KeyGameCpuPriorityClass, index == 1 ? "realtime" : "high",
                "lib.priority.cpu.class", "lib.family.save.failed");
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
        // 开启前确认风险 关闭直接保存 对局中改动由反作弊引擎立即撤销并按回执恢复
        private void ToggleGameAntiCheatSuppression(GameLibraryItem item)
        {
            if (antiCheatChangeBusy || item == null || item.Profile == null)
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
            bool enable = !AntiCheatSuppressionPolicy.Enabled(current);
            if (enable && !PaviseDialog.Confirm(LibraryDialogOwner, Lang.T("lib.ace"), Lang.T("lib.ace.confirm"), DlgKind.Warn))
            {
                return;
            }
            antiCheatChangeBusy = true;
            try
            {
                if (ApplyGameSetting(id, AntiCheatSuppressionPolicy.Key, enable ? AntiCheatSuppressionPolicy.On : AntiCheatSuppressionPolicy.Off) != null && !gameMode.ProfileStoreSaveFailed)
                {
                    PaviseDialog.Warn(LibraryDialogOwner, Lang.T("lib.ace"), Lang.T("lib.ace.failed"));
                }
            }
            finally
            {
                antiCheatChangeBusy = false;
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

        // 只支持 NVIDIA 开启前确认驱动接口可用 关闭直接保存
        private async void ToggleGameLowLatency(GameLibraryItem item)
        {
            if (lowLatencyChangeBusy || item == null || item.Profile == null)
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
            bool enable = !PolicyResolver.For(current).NvLowLatency;
            string targetPath = current.ExecutablePath;
            GameConfigurationDialog initiator = libraryConfigurationDialog;
            lowLatencyChangeBusy = true;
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
                        PaviseDialog.Warn(LibraryDialogOwner, Lang.T("lib.lowlatency"), Lang.T("lib.rebar.driver"));
                        return;
                    }
                }
                if (ApplyGameSetting(id, PolicyCatalog.KeyGameLowLatency, enable ? "1" : "0") != null && !gameMode.ProfileStoreSaveFailed)
                {
                    PaviseDialog.Warn(LibraryDialogOwner, Lang.T("lib.lowlatency"), Lang.T("lib.family.save.failed"));
                }
            }
            finally
            {
                lowLatencyChangeBusy = false;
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
            var priorityMenu = GameSettingMenu(contextMenuStrip2, "libraryPerformancePriorityMenu", Lang.T("lib.priority.cpu.class"),
                GameCpuPriorityLabels(), new[] { "libraryPerformanceHigh", "libraryPerformanceRealtime" }, GameCpuPriorityIndex(PolicyResolver.For(selected.Profile)),
                index => invoke(() => SetGameCpuPriority(id, index)));
            priorityMenu.ToolTipText = Lang.T("gm.scheduling.resources.detail");
            int labelWidth = Math.Max(TextRenderer.MeasureText(multiplierMenu.Text, contextMenuStrip2.Font).Width,
                TextRenderer.MeasureText(priorityMenu.Text, contextMenuStrip2.Font).Width);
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
            whiteAddMenuButton = new PillButton("\u25be")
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
            BuildFocusSuppressionSection();
            pageWhitelist.SizeChanged += delegate
            {
                LayoutWhitelistViewport();
            };
            SyncProcessRulesTabLabels();
            RefreshWhitelist(false);
            SyncWhitelistPlatformHint();
            SelectProcessRulesTab(processRulesTabIndex);
        }

        private void ExportGamePresetInteractive(string profileId)
        {
            GameProfile profile = FindLibraryProfile(profileId);
            if (profile == null) return;
            PortableGamePreset preset = PortableGamePreset.Export(profile);
            string json = preset.ToJson();
            using (SaveFileDialog dlg = new SaveFileDialog())
            {
                dlg.Title = Lang.T("lib.preset.export.title");
                dlg.Filter = Lang.T("lib.preset.export.filter");
                dlg.DefaultExt = "json";
                dlg.AddExtension = true;
                dlg.OverwritePrompt = true;
                dlg.FileName = SanitizePresetFileName(profile.Name) + ".pavise-preset.json";
                if (dlg.ShowDialog(LibraryDialogOwner) != DialogResult.OK) return;
                try
                {
                    File.WriteAllText(dlg.FileName, json, new UTF8Encoding(false));
                    PaviseDialog.Info(LibraryDialogOwner, Lang.T("lib.preset.export.title"), Lang.T("lib.preset.export.saved"));
                }
                catch
                {
                    PaviseDialog.Warn(LibraryDialogOwner, Lang.T("lib.preset.export.title"), Lang.T("lib.preset.export.failed"));
                }
            }
        }

        private void ImportGamePresetInteractive(string profileId)
        {
            GameProfile profile = FindLibraryProfile(profileId);
            if (profile == null) return;
            using (OpenFileDialog dlg = new OpenFileDialog())
            {
                dlg.Title = Lang.T("lib.preset.import.title");
                dlg.Filter = Lang.T("lib.preset.export.filter");
                dlg.CheckFileExists = true;
                dlg.Multiselect = false;
                if (dlg.ShowDialog(LibraryDialogOwner) != DialogResult.OK) return;
                string raw;
                try
                {
                    raw = File.ReadAllText(dlg.FileName, Encoding.UTF8);
                }
                catch
                {
                    PaviseDialog.Warn(LibraryDialogOwner, Lang.T("lib.preset.import.title"),
                        string.Format(Lang.T("lib.preset.import.invalid"), Lang.T("lib.preset.err.json")));
                    return;
                }
                PortableGamePreset preset;
                string err;
                if (!PortableGamePreset.ParseJson(raw, out preset, out err))
                {
                    PaviseDialog.Warn(LibraryDialogOwner, Lang.T("lib.preset.import.title"),
                        string.Format(Lang.T("lib.preset.import.invalid"), err));
                    return;
                }
                PreviewAndApplyPortablePreset(profileId, preset);
            }
        }

        private void ApplyPresetTemplateInteractive(string profileId, string templateId)
        {
            PortableGamePreset preset = PortableGamePreset.FromTemplate(templateId);
            if (preset == null) return;
            PreviewAndApplyPortablePreset(profileId, preset);
        }

        private PortablePresetImportPlan BuildLibraryPresetPlan(PortableGamePreset preset, GameProfile target, bool replaceExisting)
        {
            PortablePresetImportPlan plan = PortableGamePreset.BuildImportPlan(preset, target, null, GameMode.ValidateCriticalPreference, replaceExisting);
            string famVal;
            if (plan.OverridesToApply.TryGetValue(PolicyCatalog.KeySuppressFamily, out famVal)
                && famVal == "1"
                && !gameMode.HasRendererObservation(target))
            {
                plan.OverridesToApply.Remove(PolicyCatalog.KeySuppressFamily);
                string before = null;
                if (target.Overrides != null) target.Overrides.TryGetValue(PolicyCatalog.KeySuppressFamily, out before);
                for (int i = 0; i < plan.Diff.Count; i++)
                {
                    if (plan.Diff[i].Key == PolicyCatalog.KeySuppressFamily)
                    {
                        plan.Diff[i].Action = "skipped";
                        plan.Diff[i].Before = before;
                        plan.Diff[i].After = null;
                        plan.Diff[i].Reason = "incompatible-target";
                        plan.Diff[i].Message = Lang.T("lib.family.gated.body");
                        break;
                    }
                }
                plan.Warnings.Add(new PortablePresetSkippedItem
                {
                    Key = PolicyCatalog.KeySuppressFamily,
                    Reason = "incompatible-target",
                    Message = Lang.T("lib.family.gated.body")
                });
                plan.HasChanges = false;
                foreach (PortablePresetDiffItem d in plan.Diff)
                {
                    if (d.Action == "add" || d.Action == "update" || d.Action == "remove")
                    {
                        plan.HasChanges = true;
                        break;
                    }
                }
            }
            return plan;
        }

        private void PreviewAndApplyPortablePreset(string profileId, PortableGamePreset preset)
        {
            GameProfile target = FindLibraryProfile(profileId);
            if (target == null || preset == null) return;
            PortablePresetImportPlan plan = BuildLibraryPresetPlan(preset, target, false);
            var changes = new List<PortablePresetDiffItem>();
            foreach (PortablePresetDiffItem item in plan.Diff)
            {
                if (item.Action == "add" || item.Action == "update" || item.Action == "remove")
                {
                    changes.Add(item);
                }
            }

            var sb = new StringBuilder();
            string presetTitle = string.IsNullOrWhiteSpace(preset.Name) ? Lang.T("lib.preset.import") : preset.Name;
            sb.Append(string.Format(Lang.T("lib.preset.preview.header"), target.Name, presetTitle));
            if (!string.IsNullOrWhiteSpace(preset.Notes))
            {
                sb.AppendLine(preset.Notes);
            }
            if (changes.Count == 0)
            {
                sb.AppendLine();
                sb.AppendLine(Lang.T("lib.preset.preview.nochanges"));
            }
            else
            {
                sb.AppendLine();
                sb.AppendLine(string.Format(Lang.T("lib.preset.preview.changes"), changes.Count));
                int shown = Math.Min(12, changes.Count);
                for (int i = 0; i < shown; i++)
                {
                    PortablePresetDiffItem d = changes[i];
                    string beforeText = d.Before ?? "-";
                    string afterText = d.After ?? "-";
                    sb.AppendLine("  • " + d.Key + ": " + beforeText + " -> " + afterText);
                }
            }
            if (plan.Warnings.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine(string.Format(Lang.T("lib.preset.preview.skipped"), plan.Warnings.Count));
                int shownWarn = Math.Min(8, plan.Warnings.Count);
                for (int i = 0; i < shownWarn; i++)
                {
                    PortablePresetSkippedItem w = plan.Warnings[i];
                    sb.AppendLine("  • " + w.Key + ": " + w.Message);
                }
            }
            string previewText = sb.ToString().TrimEnd();
            if (changes.Count == 0)
            {
                PaviseDialog.Info(LibraryDialogOwner, Lang.T("lib.preset.preview.title"), previewText);
                return;
            }
            if (!PaviseDialog.Confirm(LibraryDialogOwner, Lang.T("lib.preset.preview.title"), previewText, DlgKind.Info))
            {
                return;
            }
            int changed;
            if (!gameMode.ApplyPortablePreset(profileId, plan, out changed))
            {
                if (!gameMode.ProfileStoreSaveFailed)
                {
                    PaviseDialog.Warn(LibraryDialogOwner, Lang.T("lib.preset.import.title"), Lang.T("lib.preset.apply.failed"));
                }
                return;
            }
            RefreshGames();
            SelectProfile(profileId);
            PaviseDialog.Info(LibraryDialogOwner, Lang.T("lib.preset.import.title"),
                string.Format(Lang.T("lib.preset.apply.done"), target.Name, changed));
        }

        private static string SanitizePresetFileName(string raw)
        {
            string s = string.IsNullOrWhiteSpace(raw) ? "game" : raw.Trim();
            foreach (char invalid in Path.GetInvalidFileNameChars())
            {
                s = s.Replace(invalid, '_');
            }
            return string.IsNullOrWhiteSpace(s) ? "game" : s;
        }
    }
}
