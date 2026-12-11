using System;
using System.Collections.Generic;

namespace PaviseApp
{
    internal partial class PanelForm
    {
        private ConfigurationPresetCoordinator configurationPresets;
        private ConfigurationPresetBackend configurationPresetBackend;

        private ConfigurationPresetCoordinator ConfigurationPresets
        {
            get
            {
                return configurationPresets;
            }
        }

        private void InitializeConfigurationPresets()
        {
            configurationPresetBackend = new ConfigurationPresetBackend(this);
            configurationPresets = new ConfigurationPresetCoordinator(configurationPresetBackend);
            gameMode.ConfigurationPresetProfilesSaved = configurationPresetBackend.ObserveProfiles;
        }

        internal static string ConfigurationPresetValueLabel(ConfigurationPresetEntry entry, string value)
        {
            if (value == null) return Lang.T("config.preset.unknown");
            if (entry.Key == ConfigurationPresetCatalog.Power)
            {
                if (value == "managed") return Lang.T("config.preset.managed");
                if (value == "off") return Lang.T("config.preset.power.off");
                return PowerPlan.PlanLabelOf(value);
            }
            if (entry.Key == LaboratoryPower.IdleKey) return Lang.T("config.preset.idle." + value);
            return Lang.T(value == "on" ? "config.preset.on" : "config.preset.off");
        }

        private void ObserveConfigurationPresetPreference(string key)
        {
            if (configurationPresetBackend != null) configurationPresetBackend.ObserveGlobal(key);
        }

        private sealed class ConfigurationPresetBackend : IConfigurationPresetBackend, IConfigurationPresetUndoBackend,
            IConfigurationPresetGuideBackend
        {
            private sealed class Edit
            {
                internal string Value;
                internal int Revision;
            }

            private sealed class GuideRead : IConfigurationPresetGuideRead
            {
                private readonly ConfigurationPresetBackend backend;
                private readonly IDisposable policyReads;
                private readonly Dictionary<string, string> globalValues = new Dictionary<string, string>();
                private readonly Dictionary<GameProfile, PolicySnapshot> gameOptions = new Dictionary<GameProfile, PolicySnapshot>();
                internal readonly Dictionary<string, int> Revisions = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                internal readonly Lazy<List<GameProfile>> Profiles;
                internal readonly Lazy<PerformanceTuning.SystemEnhancementObservation[]> Enhancements =
                    new Lazy<PerformanceTuning.SystemEnhancementObservation[]>(PerformanceTuning.ReadSystemEnhancements);
                internal readonly Lazy<string[]> MultimediaTargets = new Lazy<string[]>(ReadMultimediaTargets);
                internal readonly Lazy<bool> NvidiaGameSupported = new Lazy<bool>(NvDrsTweaks.DriverAvailable);

                internal GuideRead(ConfigurationPresetBackend backend)
                {
                    this.backend = backend;
                    Profiles = new Lazy<List<GameProfile>>(backend.panel.gameMode.GetProfiles);
                    lock (backend.editGate)
                        foreach (KeyValuePair<string, Edit> pair in backend.edits)
                            Revisions.Add(pair.Key, pair.Value.Revision);
                    policyReads = PolicyResolver.BeginReadScope();
                }

                internal string GlobalValue(string key)
                {
                    string value;
                    if (!globalValues.TryGetValue(key, out value)) globalValues.Add(key, value = backend.ReadGlobalValue(key));
                    return value;
                }

                internal PolicySnapshot GameOptions(GameProfile profile)
                {
                    PolicySnapshot options;
                    if (!gameOptions.TryGetValue(profile, out options)) gameOptions.Add(profile, options = PolicyResolver.For(profile));
                    return options;
                }

                public IEnumerable<ConfigurationPresetItem> Preview(ConfigurationPresetEntry entry, string target)
                {
                    return backend.Preview(entry, target, this);
                }

                public void Dispose() { policyReads.Dispose(); }
            }

            private readonly PanelForm panel;
            private readonly object editGate = new object();
            private readonly Dictionary<string, Edit> edits = new Dictionary<string, Edit>(StringComparer.OrdinalIgnoreCase);
            private List<ConfigurationPresetChange> persistedUndo = new List<ConfigurationPresetChange>();
            private ConfigurationPresetKind persistedPreset;
            private string persistedRaw;
            private bool undoDirty;

            internal ConfigurationPresetBackend(PanelForm panel) { this.panel = panel; }

            public List<ConfigurationPresetChange> LoadUndo(out ConfigurationPresetKind preset)
            {
                if (!Settings.TryLoadStr(ConfigurationPresetUndoStore.Key, out persistedRaw)) persistedRaw = null;
                persistedUndo = ConfigurationPresetUndoStore.Decode(persistedRaw, out persistedPreset);
                preset = persistedPreset;
                foreach (ConfigurationPresetChange change in persistedUndo)
                {
                    ConfigurationPresetItem item = change.Applied;
                    edits.Add(Identity(item.Entry.Key, item.GameId), new Edit { Value = item.Ownership });
                }
                return new List<ConfigurationPresetChange>(persistedUndo);
            }

            public bool ClearUndo()
            {
                lock (editGate)
                {
                    if (string.IsNullOrEmpty(persistedRaw)) return true;
                    if (!StoreUndo("") && !Settings.TryRemove(ConfigurationPresetUndoStore.Key, true)) return false;
                    persistedRaw = "";
                    persistedUndo.Clear();
                    undoDirty = false;
                    return true;
                }
            }

            public void SaveUndo(ConfigurationPresetKind preset, IList<ConfigurationPresetChange> changes)
            {
                lock (editGate)
                {
                    persistedPreset = preset;
                    persistedUndo = new List<ConfigurationPresetChange>();
                    foreach (ConfigurationPresetChange change in changes)
                    {
                        ConfigurationPresetItem item = change.Applied;
                        Edit edit;
                        if (edits.TryGetValue(Identity(item.Entry.Key, item.GameId), out edit)
                            && edit.Revision == item.Revision && edit.Value == item.Ownership)
                            persistedUndo.Add(change);
                    }
                    PersistCurrentUndo();
                }
            }

            public IEnumerable<ConfigurationPresetItem> Preview(ConfigurationPresetEntry entry, string target)
            {
                return Preview(entry, target, null);
            }

            public IConfigurationPresetGuideRead BeginGuideRead() { return new GuideRead(this); }

            private IEnumerable<ConfigurationPresetItem> Preview(ConfigurationPresetEntry entry, string target, GuideRead read)
            {
                if (ConfigurationPresetCatalog.IsPerGame(entry.Key))
                {
                    if (panel.gameMode.ProfileStoreReadUnavailable || panel.gameMode.ProfileStoreUnreadable)
                    {
                        yield return Item(entry, null, null, null, target, ConfigurationPresetText.ReadFailed, 0);
                        yield break;
                    }
                    bool anyChange = false;
                    foreach (GameProfile profile in read == null ? panel.gameMode.GetProfiles() : read.Profiles.Value)
                    {
                        string value = ReadGameValue(entry.Key, read == null ? PolicyResolver.For(profile) : read.GameOptions(profile));
                        if (value == target) continue;
                        anyChange = true;
                        yield return ReadGame(entry, profile.Id, profile.Name, target, profile, false, read, value);
                    }
                    if (!anyChange) yield return Item(entry, null, null, target, target, NvidiaGameBlock(entry, target, read), 0);
                }
                else
                {
                    yield return Read(entry, null, null, target, false, read);
                }
            }

            public ConfigurationPresetItem Read(ConfigurationPresetEntry entry, string gameId, string gameName, string target)
            {
                return Read(entry, gameId, gameName, target, true);
            }

            private ConfigurationPresetItem Read(ConfigurationPresetEntry entry, string gameId, string gameName, string target,
                bool persist, GuideRead read = null)
            {
                try
                {
                    if (ConfigurationPresetCatalog.IsPerGame(entry.Key))
                        return ReadGame(entry, gameId, gameName, target, panel.FindLibraryProfile(gameId), persist);
                    SystemEnhancementPart? part = entry.Enhancement;
                    var enhancements = !part.HasValue ? null : read == null ? PerformanceTuning.ReadSystemEnhancements() : read.Enhancements.Value;
                    var enhancement = part.HasValue ? enhancements[(int)part.Value] : null;
                    string value = enhancement != null ? On(enhancement.Requested)
                        : read == null ? ReadGlobalValue(entry.Key) : read.GlobalValue(entry.Key);
                    string detail = Block(entry, value, target, enhancements, read);
                    string state = enhancement == null ? null : enhancement.State;
                    string restartDetail = state == "pending-reboot" || state == "restore-pending-reboot" ? Lang.T("env.enhance.state." + state) : null;
                    string label = read != null && entry.Key == ConfigurationPresetCatalog.Power ? ConfigurationPresetValueLabel(entry, value) : null;
                    return Item(entry, null, null, value, target, detail, value == null ? -1 : ObserveValue(entry.Key, value, true, persist, read),
                        value, restartDetail, label);
                }
                catch (Exception)
                {
                    return Item(entry, gameId, gameName, null, target, ConfigurationPresetText.ReadFailed, -1);
                }
            }

            private ConfigurationPresetItem ReadGame(ConfigurationPresetEntry entry, string gameId, string gameName, string target,
                GameProfile profile, bool persist, GuideRead read = null, string value = null)
            {
                string id = Identity(entry.Key, gameId);
                if (profile == null)
                {
                    string reason = ConfigurationPresetText.Text("游戏已不在游戏库中", "Game is no longer in the library", "O jogo saiu da biblioteca");
                    return Item(entry, gameId, gameName, null, target, reason, Observe(id, null, true, persist));
                }
                string detail = panel.gameMode.ProfileStoreSaveFailed ? ConfigurationPresetText.WriteFailed : BusyReason() ?? NvidiaGameBlock(entry, target, read);
                string ownership = RawGameValue(entry.Key, profile);
                return Item(entry, gameId, profile.Name, value ?? ReadGameValue(entry.Key, PolicyResolver.For(profile)), target, detail,
                    ObserveValue(id, ownership, true, persist, read), ownership);
            }

            private string Block(ConfigurationPresetEntry entry, string value, string target,
                PerformanceTuning.SystemEnhancementObservation[] enhancements, GuideRead read)
            {
                string busy = BusyReason();
                if (busy != null) return busy;
                string key = entry.Key;
                if (entry.Enhancement.HasValue)
                {
                    SystemEnhancementPart part = entry.Enhancement.Value;
                    PerformanceTuning.SystemEnhancementObservation enhancement = enhancements[(int)part];
                    if (!enhancement.Supported) return Unsupported();
                    if (enhancement.Busy) return Lang.T("env.enhance.state.working");
                    if (value != target && !panel.elevated) return Administrator();
                    if (value != target && target == "off" && part == SystemEnhancementPart.CpuBasic
                        && enhancements[(int)SystemEnhancementPart.CpuExpanded].Requested) return ConfigurationPresetText.ManualEdit;
                    if (value != target && target == "on")
                    {
                        if (part <= SystemEnhancementPart.Hypervisor)
                        {
                            VbsParts flags = (VbsParts)(1 << (int)part);
                            string state = VbsTweak.BlockedState(flags);
                            if (PerformanceTuning.EnhancementBlocked(state) && !VbsTweak.AlreadyOff(flags))
                                return Lang.T("env.enhance.state." + state);
                        }
                        else if (part == SystemEnhancementPart.AudioIdle && PerformanceActionBackend.EnvironmentTargets(PerformanceActionCatalog.AudioIdle).Length == 0)
                            return Unsupported();
                        else if (part >= SystemEnhancementPart.NetworkThrottling
                            && !HasMultimediaTarget(part, read == null ? ReadMultimediaTargets() : read.MultimediaTargets.Value))
                            return Unsupported();
                    }
                }
                else if (key == ConfigurationPresetCatalog.Power)
                {
                    if (PowerPlan.HandheldBypass) return Unsupported();
                    if (value != target && panel.gameMode.IsActive && panel.gameMode.Enabled) return Lang.T("mode.locked.ingame");
                }
                else if (key == ConfigurationPresetCatalog.Windowed && !WindowedOptimization.Current.Supported)
                {
                    return ConfigurationPresetText.Text("需要 Windows 11 22H2 或更新版本", "Requires Windows 11 22H2 or later", "Requer Windows 11 22H2 ou posterior");
                }
                else if ((key == PolicyCatalog.KeyNvMaxPerf || key == PolicyCatalog.KeyNvShaderCache) && !panel.ManualPolicySupported(key))
                {
                    return NvidiaUnavailable();
                }
                else if (key == PolicyCatalog.KeyGlobalTimer && value != target)
                {
                    if (!panel.elevated) return Administrator();
                }
                else if (key == LaboratoryPower.EppKey && value != target && target == "on" && !LaboratoryEppEligibility.Current.Available)
                    return Unsupported();
                else if ((key == LaboratoryGpu.ClockKey || key == LaboratoryGpu.PowerKey) && value != null && value != target && target == "on")
                    return LaboratoryGpu.PreferenceBlock(key);
                return value == null ? ConfigurationPresetText.ReadFailed : null;
            }

            private static string[] ReadMultimediaTargets()
            {
                return PerformanceActionBackend.EnvironmentTargets(PerformanceActionCatalog.MultimediaProfile);
            }

            private static bool HasMultimediaTarget(SystemEnhancementPart part, string[] targets)
            {
                MultimediaParts flag = (MultimediaParts)(1 << (part - SystemEnhancementPart.NetworkThrottling));
                foreach (string target in targets)
                    if (MultimediaProfile.Part(target) == flag) return true;
                return false;
            }

            private static string NvidiaGameBlock(ConfigurationPresetEntry entry, string target, GuideRead read)
            {
                return entry.Key == PolicyCatalog.KeyGameLowLatency && target == "on"
                    && !(read == null ? NvDrsTweaks.DriverAvailable() : read.NvidiaGameSupported.Value)
                    ? NvidiaUnavailable() : null;
            }

            private static string NvidiaUnavailable()
            {
                return ConfigurationPresetText.Text("未检测到支持的 NVIDIA 驱动", "Supported NVIDIA driver unavailable", "Driver NVIDIA compatível indisponível");
            }

            public void Write(ConfigurationPresetItem item, Action<string> completed)
            {
                string key = item.Entry.Key;
                bool on = item.TargetValue == "on";
                SystemEnhancementPart? part = item.Entry.Enhancement;
                if (part.HasValue)
                {
                    if (part == SystemEnhancementPart.CpuExpanded && on && !PerformanceTuning.SystemEnhancementRequested(SystemEnhancementPart.CpuBasic))
                    {
                        completed(ConfigurationPresetText.Text("基础缓解开关尚未开启", "The basic mitigations switch is still off", "A opção de mitigações básicas ainda está desligada"));
                        return;
                    }
                    if (!panel.SubmitSystemEnhancement(part.Value, on, (success, observed) => completed(success ? null
                        : observed == null ? ConfigurationPresetText.WriteFailed
                            : Lang.T("env.enhance.state." + observed[(int)part.Value].State)), false))
                        completed(Lang.T("env.enhance.state.working"));
                    return;
                }

                if (item.GameId != null)
                {
                    string stored = key == PolicyCatalog.KeyThreadBoost ? item.TargetValue : (on ? "1" : "0");
                    string error = panel.ApplyGameSetting(item.GameId, key, stored);
                    completed(error == null ? null : Lang.T(error));
                    return;
                }

                bool saved;
                switch (key)
                {
                case PolicyCatalog.KeySuppress: saved = panel.ApplyBackgroundGovernance(on); break;
                case ConfigurationPresetCatalog.Power: saved = panel.ApplyPowerPlan(item.TargetValue) == PowerPlanChoice.Applied; break;
                case ConfigurationPresetCatalog.GameDvr: saved = panel.ApplyGameDvrSuppression(!on); break;
                case ConfigurationPresetCatalog.Windowed: saved = panel.ApplyWindowedOptimization(on); break;
                case PolicyCatalog.KeyGlobalTimer: saved = panel.ApplyEnvironmentPerformanceOption(key, on); break;
                default:
                    string stored = key == LaboratoryPower.IdleKey ? item.TargetValue : (on ? "1" : "0");
                    saved = LaboratorySelection.IsPreference(key) ? panel.SaveLaboratoryPreference(key, stored)
                        : panel.SaveManualPolicy(PolicyCatalog.ItemOf(key), stored);
                    break;
                }
                completed(saved ? null : ConfigurationPresetText.WriteFailed);
            }

            internal void ObserveGlobal(string key)
            {
                lock (editGate)
                    if (!edits.ContainsKey(key)) return;
                try
                {
                    string value = ReadGlobalValue(key);
                    if (value != null) Observe(key, value, false, true);
                }
                catch (Exception) { }
            }

            internal void ObserveManualCpuExpansion()
            {
                lock (editGate)
                {
                    string key = Lang.SystemEnhancementKey(SystemEnhancementPart.CpuBasic.ToString());
                    Edit edit;
                    if (!edits.TryGetValue(key, out edit)) return;
                    // 手动调整扩展缓解后 不再允许撤销会同时关闭扩展缓解的基础项
                    edit.Revision++;
                    undoDirty |= persistedUndo.RemoveAll(change => change.Applied.Entry.Key == key) != 0;
                    if (undoDirty) PersistCurrentUndo();
                }
            }

            internal void ObserveProfiles(IList<GameProfile> profiles)
            {
                lock (editGate)
                {
                    bool changed = false;
                    foreach (KeyValuePair<string, Edit> pair in edits)
                    {
                        int split = pair.Key.IndexOf('\0');
                        if (split < 0) continue;
                        string key = pair.Key.Substring(0, split), gameId = pair.Key.Substring(split + 1);
                        string value = null;
                        foreach (GameProfile profile in profiles)
                        {
                            if (!string.Equals(profile.Id, gameId, StringComparison.OrdinalIgnoreCase)) continue;
                            value = RawGameValue(key, profile);
                            break;
                        }
                        changed |= Update(pair.Key, pair.Value, value);
                    }
                    if (changed || undoDirty) PersistCurrentUndo();
                }
            }

            private int Observe(string id, string value, bool watch, bool persist)
            {
                return ObserveValue(id, value, watch, persist, null);
            }

            private int ObserveValue(string id, string value, bool watch, bool persist, GuideRead read)
            {
                lock (editGate)
                {
                    Edit edit;
                    edits.TryGetValue(id, out edit);
                    if (read != null)
                    {
                        // 后台读数不能覆盖采样期间已提交的改动
                        int expected;
                        if (!read.Revisions.TryGetValue(id, out expected)) expected = -1;
                        if (expected != (edit == null ? -1 : edit.Revision)) return expected;
                    }
                    if (edit != null)
                    {
                        undoDirty |= Update(id, edit, value);
                    }
                    else if (watch) edits.Add(id, edit = new Edit { Value = value });
                    if (persist && undoDirty) PersistCurrentUndo();
                    int revision = edit == null ? 0 : edit.Revision;
                    if (read != null) read.Revisions[id] = revision;
                    return revision;
                }
            }

            private bool Update(string id, Edit edit, string value)
            {
                if (edit.Value == value) return false;
                edit.Value = value;
                edit.Revision++;
                return persistedUndo.RemoveAll(change => string.Equals(Identity(change.Applied.Entry.Key, change.Applied.GameId), id,
                    StringComparison.OrdinalIgnoreCase)) != 0;
            }

            private bool StoreUndo(string next)
            {
                if (persistedRaw == next) return true;
                if (!Settings.SaveStrDurable(ConfigurationPresetUndoStore.Key, next)) return false;
                persistedRaw = next;
                return true;
            }

            private void PersistCurrentUndo()
            {
                string next = ConfigurationPresetUndoStore.Encode(persistedPreset, persistedUndo);
                if (StoreUndo(next))
                {
                    undoDirty = false;
                    return;
                }
                // 无法更新时尽量删除旧回执 当前进程仍可按内存记录撤销
                if (!string.IsNullOrEmpty(persistedRaw) && Settings.TryRemove(ConfigurationPresetUndoStore.Key, true)) persistedRaw = "";
            }

            private string ReadGlobalValue(string key)
            {
                bool on;
                switch (key)
                {
                case ConfigurationPresetCatalog.Power: return PowerPlan.EffectivePlanId;
                case ConfigurationPresetCatalog.GameDvr: return On(!panel.gameMode.KillGameDvr);
                case ConfigurationPresetCatalog.Windowed: return WindowedOptimization.Current.TryReadState(out on) ? On(on) : null;
                case PolicyCatalog.KeyGlobalTimer: return On(PerformancePolicy.EnvironmentPreference(key));
                case LaboratoryPower.IdleKey:
                    string idle;
                    return Settings.TryLoadStr(key, out idle) ? LaboratorySelection.CanonicalIdle(idle) : null;
                case LaboratoryPower.EppKey:
                case LaboratoryGpu.ClockKey:
                case LaboratoryGpu.PowerKey: return Settings.TryLoadBool(key, false, out on) ? On(on) : null;
                default:
                    SystemEnhancementPart? part = ConfigurationPresetCatalog.Find(key).Enhancement;
                    return part.HasValue ? On(PerformanceTuning.SystemEnhancementRequested(part.Value))
                        : Settings.TryLoadBool(key, PolicyCatalog.ItemOf(key).Fallback == "1", out on) ? On(on) : null;
                }
            }

            private static ConfigurationPresetItem Item(ConfigurationPresetEntry entry, string gameId, string gameName,
                string current, string target, string detail, int revision, string ownership = null, string restartDetail = null,
                string currentValueLabel = null)
            {
                var status = detail != null ? ConfigurationPresetItemStatus.Skipped
                    : current == target ? ConfigurationPresetItemStatus.Unchanged : ConfigurationPresetItemStatus.Change;
                return new ConfigurationPresetItem(entry, gameId, gameName, current, target, status, detail ?? restartDetail, revision,
                    ownership, currentValueLabel);
            }

            private static string Identity(string key, string gameId) { return ConfigurationPresetUndoStore.Identity(key, gameId); }
            private static string On(bool value) { return value ? "on" : "off"; }

            private static string ReadGameValue(string key, PolicySnapshot options)
            {
                if (key == PolicyCatalog.KeyBoost) return On(options.BoostGame);
                if (key == PolicyCatalog.KeyThreadBoost) return On(options.ThreadBoostOn);
                return On(options.NvLowLatency);
            }

            private static string RawGameValue(string key, GameProfile profile)
            {
                string raw;
                profile.Overrides.TryGetValue(key, out raw);
                return profile.ExecutablePath + "\0" + raw;
            }

            private string BusyReason()
            {
                return panel.PreferenceEditsAllowed ? null : ConfigurationPresetText.Text("Pavise 正在清理或退出",
                    "Pavise is cleaning up or closing", "O Pavise está limpando ou fechando");
            }

            private static string Unsupported()
            {
                return ConfigurationPresetText.Text("本机不支持", "Unsupported on this PC", "Sem suporte neste PC");
            }

            private static string Administrator()
            {
                return ConfigurationPresetText.Text("需要管理员权限", "Administrator rights required", "Requer permissões de administrador");
            }
        }
    }
}
