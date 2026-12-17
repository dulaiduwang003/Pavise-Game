using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;

namespace PaviseApp
{
    internal enum SystemEnhancementPart
    {
        MemoryIntegrity, VirtualizationSecurity, Hypervisor,
        CpuBasic, CpuExpanded, AudioIdle,
        NetworkThrottling, BackgroundCpuReserve, GamesScheduling, GamesGpuPriority, GamesIoPriority,
        KernelAutologgers
    }

    internal static partial class PerformanceTuning
    {
        internal const string EnvironmentVbsPartsKey = "EnvVbsPartsV1";
        internal const string EnvironmentMultimediaPartsKey = "EnvMultimediaPartsV1";
        private const string SystemEnhancementStatePrefix = "EnvEnhancementV1.";

        internal static readonly SystemEnhancementPart[] SystemEnhancementParts =
            (SystemEnhancementPart[])Enum.GetValues(typeof(SystemEnhancementPart));

        private static readonly Dictionary<SystemEnhancementPart, bool> enhancementWork =
            new Dictionary<SystemEnhancementPart, bool>();

        internal sealed class SystemEnhancementObservation
        {
            internal bool Requested;
            internal bool Busy;
            internal bool Supported;
            internal string State;
        }

        internal sealed class EnvironmentBundleObservation
        {
            internal int EnabledCount;
            internal bool Busy;
            internal bool RestartRequired;
            internal string State;
        }

        internal static bool EnvironmentBundleBusy()
        {
            lock (gate) return busy.Count != 0;
        }

        private static string EnhancementKey(SystemEnhancementPart part)
        {
            return SystemEnhancementStatePrefix + part;
        }

        private static bool LegacyEnhancementRequested(string group)
        {
            bool saved;
            if (Settings.TryLoadStoredBool(group, out saved)) return saved;
            return Settings.LoadCached(EnvironmentBundleKey, false);
        }

        private static int ReadEnhancementMask(string key, string group, int all)
        {
            int value;
            if (int.TryParse(Settings.LoadStr(key, ""), NumberStyles.None, CultureInfo.InvariantCulture, out value))
                return value & all;

            bool saved;
            if (Settings.TryLoadStoredBool(group, out saved)) return saved ? all : 0;
            return Settings.LoadCached(EnvironmentBundleKey, false) || group == EnvironmentVbsKey && VbsTweak.OwnsState ? all : 0;
        }

        internal static bool SystemEnhancementRequested(SystemEnhancementPart part)
        {
            if (part <= SystemEnhancementPart.Hypervisor)
                return (ReadEnhancementMask(EnvironmentVbsPartsKey, EnvironmentVbsKey, (int)VbsParts.All) & (int)VbsPart(part)) != 0;
            if (part == SystemEnhancementPart.CpuBasic || part == SystemEnhancementPart.CpuExpanded)
                return LegacyEnhancementRequested(PerformanceActionCatalog.CpuMitigations)
                    && (part == SystemEnhancementPart.CpuBasic || CpuMitigationsExpanded);
            if (part == SystemEnhancementPart.AudioIdle) return LegacyEnhancementRequested(PerformanceActionCatalog.AudioIdle);
            if (part == SystemEnhancementPart.KernelAutologgers) return Settings.LoadCached(AutologgerSlimTweak.PreferenceKey, false);
            return (ReadEnhancementMask(EnvironmentMultimediaPartsKey, PerformanceActionCatalog.MultimediaProfile,
                (int)MultimediaParts.All) & (int)MultimediaPart(part)) != 0;
        }

        private static bool EnhancementRequested(SystemEnhancementPart part, int vbs, int multimedia,
            bool cpu, bool expanded, bool audio, bool autologgers)
        {
            if (part <= SystemEnhancementPart.Hypervisor) return (vbs & (int)VbsPart(part)) != 0;
            if (part == SystemEnhancementPart.CpuBasic) return cpu;
            if (part == SystemEnhancementPart.CpuExpanded) return cpu && expanded;
            if (part == SystemEnhancementPart.AudioIdle) return audio;
            if (part == SystemEnhancementPart.KernelAutologgers) return autologgers;
            return (multimedia & (int)MultimediaPart(part)) != 0;
        }

        private static VbsParts VbsPart(SystemEnhancementPart part)
        {
            return (VbsParts)(1 << (int)part);
        }

        private static MultimediaParts MultimediaPart(SystemEnhancementPart part)
        {
            return (MultimediaParts)(1 << (part - SystemEnhancementPart.NetworkThrottling));
        }

        private static string EnhancementGroup(SystemEnhancementPart part)
        {
            if (part <= SystemEnhancementPart.Hypervisor) return EnvironmentVbsKey;
            if (part <= SystemEnhancementPart.CpuExpanded) return PerformanceActionCatalog.CpuMitigations;
            if (part == SystemEnhancementPart.AudioIdle) return PerformanceActionCatalog.AudioIdle;
            if (part == SystemEnhancementPart.KernelAutologgers) return AutologgerSlimTweak.PreferenceKey;
            return PerformanceActionCatalog.MultimediaProfile;
        }

        internal static SystemEnhancementObservation ReadSystemEnhancement(SystemEnhancementPart part)
        {
            return ReadSystemEnhancements()[(int)part];
        }

        internal static SystemEnhancementObservation[] ReadSystemEnhancements()
        {
            var result = new SystemEnhancementObservation[SystemEnhancementParts.Length];
            bool expansionSupported = CpuMitigationsExpansionSupported();
            string boot = Boot();
            int vbs = ReadEnhancementMask(EnvironmentVbsPartsKey, EnvironmentVbsKey, (int)VbsParts.All);
            int multimedia = ReadEnhancementMask(EnvironmentMultimediaPartsKey, PerformanceActionCatalog.MultimediaProfile, (int)MultimediaParts.All);
            bool cpu = LegacyEnhancementRequested(PerformanceActionCatalog.CpuMitigations);
            bool expanded = CpuMitigationsExpanded;
            bool audio = LegacyEnhancementRequested(PerformanceActionCatalog.AudioIdle);
            bool autologgers = Settings.LoadCached(AutologgerSlimTweak.PreferenceKey, false);
            RecheckVbsProblems(vbs);
            EnhancementLiveEffect[] live = null;
            lock (gate)
            {
                foreach (SystemEnhancementPart part in SystemEnhancementParts)
                {
                    bool requested = EnhancementRequested(part, vbs, multimedia, cpu, expanded, audio, autologgers);
                    bool supported = part != SystemEnhancementPart.CpuExpanded || expansionSupported;
                    string group = EnhancementGroup(part);
                    string key = EnhancementKey(part);
                    bool applying;
                    bool working = enhancementWork.TryGetValue(part, out applying);
                    if (!working && (part == SystemEnhancementPart.CpuBasic || part == SystemEnhancementPart.CpuExpanded))
                    {
                        SystemEnhancementPart paired = part == SystemEnhancementPart.CpuBasic
                            ? SystemEnhancementPart.CpuExpanded : SystemEnhancementPart.CpuBasic;
                        working = enhancementWork.TryGetValue(paired, out applying);
                    }

                    string state = ReadStateLocked(key, () => boot);
                    if (string.IsNullOrEmpty(state) && (requested || part == SystemEnhancementPart.AudioIdle))
                    {
                        state = ReadStateLocked(group, () => boot);
                        // 旧版整组停止只说明当时没应用上 失败隔离不跨进程 迁移后按可重试的失败显示
                        if (state == "stopped" && part != SystemEnhancementPart.AudioIdle) state = "failed";
                    }
                    if (string.IsNullOrEmpty(state)) state = requested ? "unverified" : "off";
                    if (!requested && (state == "pending-reboot" || state == "ready")) state = "restore-failed";
                    if (requested && (state == "off" || state == "restored" || state == "restore-pending-reboot")) state = "unverified";
                    if (supported && !working && part <= SystemEnhancementPart.CpuExpanded
                        && (requested ? state == "pending-reboot" || state == "ready" || state == "unverified"
                            : state == "restore-pending-reboot" && part <= SystemEnhancementPart.VirtualizationSecurity))
                    {
                        if (live == null) live = SystemEnhancementLiveState.ReadSnapshot();
                        state = ResolveEnhancementLiveState(state, requested, live[(int)part]);
                    }
                    if (working) state = applying ? "working" : "restoring";
                    else if (retiredCpuRecoveryFailed && group == PerformanceActionCatalog.CpuMitigations) state = "restore-failed";
                    else if (!supported) state = "unsupported";
                    result[(int)part] = new SystemEnhancementObservation
                    { Requested = requested, Supported = supported, Busy = working, State = state };
                }
            }
            return result;
        }

        // 内核读回可提前确认生效或还原 唤醒和服务运行本身不证明配置已重载
        private static string ResolveEnhancementLiveState(string state, bool requested, EnhancementLiveEffect live)
        {
            if (!requested)
                return state == "restore-pending-reboot" && live == EnhancementLiveEffect.Inactive ? "restored" : state;
            if (live == EnhancementLiveEffect.Active) return "ready";
            if (live == EnhancementLiveEffect.Inactive && state == "ready") return "not-effective";
            return state;
        }

        // 存下来的失败 不支持或旧版整组失败只代表当时 每次启动按系统实际值重判一次 结果只放内存
        private static void RecheckVbsProblems(int requested)
        {
            foreach (SystemEnhancementPart part in SystemEnhancementParts)
            {
                if (part > SystemEnhancementPart.Hypervisor) break;
                VbsParts flag = VbsPart(part);
                if ((requested & (int)flag) == 0) continue;
                string key = EnhancementKey(part);
                lock (gate)
                {
                    if (states.ContainsKey(key) || busy.Contains(key)) continue;
                    string saved = Settings.LoadStr(key + "State", "");
                    if (saved.Length == 0) saved = Settings.LoadStr(EnvironmentVbsKey + "State", "");
                    if (saved != "failed" && saved != "stopped" && saved != "unsupported" && !EnhancementBlocked(saved)) continue;
                }
                string state = !VbsTweak.AlreadyOff(flag) ? VbsTweak.BlockedState(flag) ?? "failed"
                    : (VbsTweak.OwnedParts & flag) != 0 ? "unverified" : "external";
                lock (gate)
                {
                    if (!states.ContainsKey(key) && !busy.Contains(key)) states[key] = state;
                }
            }
        }

        internal static bool EnhancementBlocked(string state)
        {
            return state == "policy-forced" || state == "uefi-locked";
        }

        internal static EnvironmentBundleObservation ReadEnvironmentBundle(SystemEnhancementObservation[] parts = null)
        {
            var result = new EnvironmentBundleObservation { State = "off", RestartRequired = retiredCpuRestartRequired };
            foreach (SystemEnhancementObservation row in parts ?? ReadSystemEnhancements())
            {
                if (row.Requested) result.EnabledCount++;
                result.Busy |= row.Busy;
                result.RestartRequired |= row.State == "pending-reboot" || row.State == "restore-pending-reboot";
                if (row.State == "failed" || row.State == "stopped" || row.State == "restore-failed") result.State = row.State;
            }
            if (result.Busy) result.State = "working";
            else if (retiredCpuRecoveryFailed) result.State = "restore-failed";
            else if (result.State == "off")
            {
                if (result.RestartRequired) result.State = "pending-reboot";
                else if (result.EnabledCount != 0) result.State = "ready";
            }
            return result;
        }

        internal static bool SetSystemEnhancement(SystemEnhancementPart part, bool on, Action<bool> completed = null)
        {
            if ((int)part < 0 || (int)part >= SystemEnhancementParts.Length) return false;
            string group = EnhancementGroup(part);
            string key = EnhancementKey(part);
            lock (gate)
            {
                if (EnvironmentWorkClosing || busy.Contains(key) || busy.Contains(group)) return false;
                enhancementWork.Add(part, on);
                busy.Add(key);
                if (group == PerformanceActionCatalog.CpuMitigations || group == PerformanceActionCatalog.AudioIdle || group == AutologgerSlimTweak.PreferenceKey) busy.Add(group);
            }
            try
            {
                if (QueueEnvironmentWork(delegate { RunEnhancementWork(part, on, completed); })) return true;
            }
            catch (Exception error)
            {
                Logger.Info(Logger.Format("系统环境配置队列 | {0}", "Environment configuration queue | {0}", error.Message));
            }
            FinishEnhancementWork(part);
            return false;
        }

        private static void RunEnhancementWork(SystemEnhancementPart part, bool on, Action<bool> completed)
        {
            bool succeeded = false;
            try
            {
                lock (SystemConfigurationGate.Sync)
                {
                    if (!EnvironmentWorkClosing)
                        using (BeginUserRestore()) succeeded = ChangeEnhancement(part, on);
                }
            }
            catch (Exception error)
            {
                string key = part == SystemEnhancementPart.AudioIdle ? PerformanceActionCatalog.AudioIdle : EnhancementKey(part);
                SetState(key, on ? "failed" : "restore-failed");
                Logger.Info(Logger.Format("系统环境配置 | {0} | {1}", "Environment configuration | {0} | {1}", part, error.Message));
            }
            finally
            {
                FinishEnhancementWork(part);
                if (completed != null)
                {
                    try { completed(succeeded); }
                    catch (Exception error)
                    {
                        Logger.Info(Logger.Format("系统环境完成 | {0}", "Environment completion | {0}", error.Message));
                    }
                }
            }
        }

        private static void FinishEnhancementWork(SystemEnhancementPart part)
        {
            lock (gate)
            {
                enhancementWork.Remove(part);
                busy.Remove(EnhancementKey(part));
                string group = EnhancementGroup(part);
                if (group == PerformanceActionCatalog.CpuMitigations || group == PerformanceActionCatalog.AudioIdle || group == AutologgerSlimTweak.PreferenceKey) busy.Remove(group);
                Monitor.PulseAll(gate);
            }
        }

        private static bool ChangeEnhancement(SystemEnhancementPart part, bool on)
        {
            string group = EnhancementGroup(part);
            if (group == EnvironmentVbsKey)
                return ChangeMaskedEnhancement(part, on, EnvironmentVbsPartsKey, (int)VbsParts.All, (int)VbsPart(part));
            if (group == PerformanceActionCatalog.MultimediaProfile)
                return ChangeMaskedEnhancement(part, on, EnvironmentMultimediaPartsKey, (int)MultimediaParts.All, (int)MultimediaPart(part));
            if (group == PerformanceActionCatalog.CpuMitigations) return ChangeCpuEnhancement(part, on);
            if (group == AutologgerSlimTweak.PreferenceKey) return ChangeAutologgerEnhancement(on);
            if (!Settings.SaveDurable(group, on)) throw new InvalidOperationException("Environment preference persistence failed");
            return ApplyEnvironment(group, on);
        }

        private static bool ChangeAutologgerEnhancement(bool on)
        {
            string key = EnhancementKey(SystemEnhancementPart.KernelAutologgers);
            if (!Settings.SaveDurable(AutologgerSlimTweak.PreferenceKey, on))
                throw new InvalidOperationException("Environment preference persistence failed");
            bool changed = false;
            Func<bool> prepare = delegate { return !EnvironmentWorkClosing && SaveEnvironmentBoot(key); };
            bool success = on
                ? AutologgerSlimTweak.Apply(prepare, out changed)
                : !AutologgerSlimTweak.HasResidue || RestoreWithBudget(
                    new PerformanceActionStore.Receipt { Id = AutologgerSlimTweak.PreferenceKey, Target = SystemEnhancementPart.KernelAutologgers.ToString() }, 3,
                    delegate
                    {
                        bool restored;
                        bool ok = AutologgerSlimTweak.Restore(prepare, out restored);
                        changed |= restored;
                        return ok;
                    });
            string state = EnhancementCompletionState(key, on, changed, success);
            SetState(key, state);
            if (!success)
                Logger.Info(Logger.Format("系统增强 {0} | {1}", "System enhancement {0} | {1}", SystemEnhancementPart.KernelAutologgers, Lang.T("env.enhance.state." + state)));
            return success;
        }

        private static bool ChangeMaskedEnhancement(SystemEnhancementPart part, bool on, string maskKey, int all, int bit)
        {
            string group = EnhancementGroup(part);
            int mask = ReadEnhancementMask(maskKey, group, all);
            int selected = on ? mask | bit : mask & ~bit;
            bool previous;
            bool saved = Settings.TryLoadStoredBool(group, out previous);
            string previousMask = Settings.LoadStr(maskKey, "");
            bool persisted = false;
            try
            {
                persisted = Settings.SaveStrDurable(maskKey, selected.ToString(CultureInfo.InvariantCulture))
                    && Settings.SaveDurable(group, selected != 0);
                if (!persisted) throw new InvalidOperationException("Environment selection persistence failed");
            }
            finally
            {
                if (!persisted)
                {
                    if (Settings.LoadStr(maskKey, "") != previousMask) Settings.SaveStrDurable(maskKey, previousMask);
                    bool prior = saved ? previous : mask != 0;
                    if (Settings.LoadCached(group, prior) != prior) Settings.SaveDurable(group, prior);
                }
            }

            bool success = true;
            foreach (SystemEnhancementPart candidate in SystemEnhancementParts)
            {
                if (EnhancementGroup(candidate) != group || EnvironmentWorkClosing) continue;
                int flag = group == EnvironmentVbsKey ? (int)VbsPart(candidate) : (int)MultimediaPart(candidate);
                if ((selected & flag) != 0 && candidate != part) continue;
                bool requested = (selected & flag) != 0;
                bool succeeded;
                // 一项回执异常只标在它自己那一行 本次点击和其余项照常处理
                try
                {
                    succeeded = group == EnvironmentVbsKey
                        ? ChangeVbsEnhancement(candidate, requested, candidate == part)
                        : ChangeMultimediaEnhancement(candidate, requested, candidate == part);
                }
                catch (Exception error)
                {
                    succeeded = false;
                    SetState(EnhancementKey(candidate), requested ? "failed" : "restore-failed");
                    Logger.Info(Logger.Format("系统增强 {0} | {1}", "System enhancement {0} | {1}", candidate, error.Message));
                }
                success &= succeeded;
            }
            return success && !EnvironmentWorkClosing;
        }

        private static bool ChangeVbsEnhancement(SystemEnhancementPart part, bool on, bool explicitChange)
        {
            VbsParts flag = VbsPart(part);
            bool owns = (VbsTweak.OwnedParts & flag) != 0;
            if (!on && !owns && !explicitChange) return true;
            string key = EnhancementKey(part);
            bool changed = false;
            Func<bool> prepare = delegate { changed = !EnvironmentWorkClosing && SaveEnvironmentBoot(key); return changed; };
            bool success = false;
            string state;
            try
            {
                success = on ? VbsTweak.Disable(flag, prepare) : !owns || RestoreWithBudget(
                    new PerformanceActionStore.Receipt { Id = EnvironmentVbsKey, Target = part.ToString() }, 3,
                    () => VbsTweak.Restore(flag, prepare));
                state = EnhancementCompletionState(key, on, changed, success);
            }
            catch (NotSupportedException blocked)
            {
                state = on ? blocked.Message : "restore-failed";
            }
            SetState(key, state);
            if (!success)
                Logger.Info(Logger.Format("系统增强 {0} | {1}", "System enhancement {0} | {1}", part, Lang.T("env.enhance.state." + state)));
            return success;
        }

        private static string EnhancementCompletionState(string key, bool on, bool changed, bool succeeded)
        {
            if (!succeeded) return on ? "failed" : "restore-failed";
            if (changed) return on ? "configured" : "restored";
            string previous = Settings.LoadStr(key + "State", "");
            if (previous == (on ? "configured" : "restored")) return previous;
            return on ? "external" : "off";
        }

        private static bool ChangeMultimediaEnhancement(SystemEnhancementPart part, bool on, bool explicitChange)
        {
            string id = PerformanceActionCatalog.MultimediaProfile;
            string key = EnhancementKey(part);
            MultimediaParts flag = MultimediaPart(part);
            var result = new EnvironmentChangeResult();
            if (on)
            {
                var targets = new List<string>();
                foreach (string target in PerformanceActionBackend.EnvironmentTargets(id))
                    if (MultimediaProfile.Part(target) == flag) targets.Add(target);
                if (targets.Count == 0)
                {
                    SetState(key, "unsupported");
                    return false;
                }
                foreach (string target in targets)
                {
                    if (EnvironmentWorkClosing || !result.Succeeded) break;
                    ApplyEnvironmentTarget(id, target, result, key);
                }
                if (!result.Succeeded || EnvironmentWorkClosing)
                {
                    result.RecoveryFailed |= !RestoreMultimediaEnhancement(flag, key, result);
                    result.Succeeded = false;
                }
            }
            else if (!RestoreMultimediaEnhancement(flag, key, result)) result.Succeeded = false;

            if (on || explicitChange || result.Changed || !result.Succeeded)
                SetState(key, result.RecoveryFailed ? "restore-failed" : EnhancementCompletionState(key, on, result.Changed, result.Succeeded));
            return result.Succeeded;
        }

        private static bool RestoreMultimediaEnhancement(MultimediaParts flag, string key, EnvironmentChangeResult result)
        {
            List<PerformanceActionStore.Receipt> receipts;
            if (!ReadRecoveryReceipts(out receipts)) return false;
            bool succeeded = true;
            foreach (PerformanceActionStore.Receipt receipt in receipts)
            {
                if (receipt.Id != PerformanceActionCatalog.MultimediaProfile || MultimediaProfile.Part(receipt.Target) != flag) continue;
                bool restored = RestoreWithBudget(receipt, 5, () => PerformanceActionBackend.RestoreMultimedia(receipt, delegate
                {
                    bool saved = SaveEnvironmentBoot(key);
                    result.Changed |= saved;
                    return saved;
                }));
                if (restored) ActionFailureStore.CancelApply(receipt.Id, receipt.Target);
                succeeded &= restored;
            }
            return succeeded;
        }

        private static volatile bool retiredCpuRecoveryFailed, retiredCpuRestartRequired;

        internal static bool RecoverRetiredCpuMitigations()
        {
            lock (SystemConfigurationGate.Sync)
            {
                retiredCpuRecoveryFailed = true;
                try
                {
                    if (!RestoreRetiredCpuSettings()) return false;
                }
                catch (FormatException) { return false; }
                catch (OverflowException) { return false; }
                catch (UnauthorizedAccessException) { return false; }
                catch (System.Security.SecurityException) { return false; }
                catch (System.IO.IOException) { return false; }
                retiredCpuRecoveryFailed = false;
                retiredCpuRestartRequired = State(PerformanceActionCatalog.CpuMitigations) == "restore-pending-reboot";
                return true;
            }
        }

        private static bool RestoreRetiredCpuSettings()
        {
            const string id = PerformanceActionCatalog.CpuMitigations;
            string[] targets = PerformanceActionBackend.EnvironmentTargets(id);
            var pending = new List<PerformanceActionStore.Receipt>();
            // 只查这两个固定目标。先核对两份记录，再处理写入中断或已提交的旧版设置。
            foreach (string target in targets)
            {
                string raw;
                if (!Settings.TryLoadStr(PerformanceActionStore.Slot(id, target), out raw)) return false;
                if (raw.Length == 0) continue;
                var receipt = PerformanceActionStore.Unpack(raw);
                if (receipt.Id != id || receipt.Target != target || PerformanceActionStore.Pack(receipt) != raw) return false;
                if (CpuMitigationPolicy.IsRetiredChange(receipt.Original, receipt.Expected,
                    target.EndsWith("\nFeatureSettingsOverrideMask", StringComparison.Ordinal)))
                    pending.Add(receipt);
            }

            bool ignored;
            if (pending.Count == 0 && !Settings.TryLoadStoredBool(CpuMitigationPolicy.RetiredPreferenceKey, out ignored)) return true;
            bool changed = false;
            Func<bool> beforeWrite = delegate
            {
                if (!SaveEnvironmentBoot(id)) return false;
                changed = true;
                return true;
            };
            foreach (var receipt in pending)
            {
                // Restore 会在写入前比对当前值和回执，外部已改动的字段只解除托管。
                if (!RestoreWithBudget(receipt, 5, () => PerformanceActionBackend.RestoreRetiredCpuSetting(receipt, beforeWrite)))
                {
                    SetState(id, "restore-failed");
                    return false;
                }
            }
            if (pending.Count != 0) ActionFailureStore.CancelApply(id, "system");
            if (changed)
            {
                SetState(id, "restored");
                Logger.Info(Logger.Text("已恢复旧版 CPU 缓解策略的原值，请重启电脑。",
                    "Restored the CPU settings saved by an earlier version. Restart Windows to finish."));
            }
            return Settings.TryRemove(SystemEnhancementStatePrefix + "CpuDeepState", true)
                && Settings.TryRemove(SystemEnhancementStatePrefix + "CpuDeepBoot", true)
                && Settings.TryRemove(CpuMitigationPolicy.RetiredPreferenceKey, true);
        }

        private static bool ChangeCpuEnhancement(SystemEnhancementPart part, bool on)
        {
            if (retiredCpuRecoveryFailed && !RecoverRetiredCpuMitigations()) return false;
            string id = PerformanceActionCatalog.CpuMitigations;
            string expandedKey = CpuMitigationPolicy.ExpandedPreferenceKey;
            bool basic = LegacyEnhancementRequested(id);
            bool expanded = basic && CpuMitigationsExpanded;
            bool newBasic = part == SystemEnhancementPart.CpuBasic ? on : basic || on;
            bool newExpanded = newBasic && (part == SystemEnhancementPart.CpuExpanded ? on : expanded);
            string basicStateKey = EnhancementKey(SystemEnhancementPart.CpuBasic);
            string expandedStateKey = EnhancementKey(SystemEnhancementPart.CpuExpanded);
            if (newExpanded && !CpuMitigationsExpansionSupported())
            {
                SetState(expandedStateKey, "unsupported");
                return false;
            }

            SaveCpuEnhancementPreference(id, expandedKey, newBasic, newExpanded);
            string restoredState = "off";
            if (basic && expanded != newExpanded)
            {
                if (!ApplyEnvironment(id, false))
                {
                    SetState(basicStateKey, "restore-failed");
                    SetState(expandedStateKey, "restore-failed");
                    SaveCpuEnhancementPreference(id, expandedKey, basic, expanded);
                    return false;
                }
                restoredState = Settings.LoadStr(id + "State", "off");
            }

            bool succeeded = !newBasic && restoredState == "restored" || ApplyEnvironment(id, newBasic);
            string state = Settings.LoadStr(id + "State", "failed");
            if (newBasic && state == "external" && restoredState == "restored") state = "configured";
            string boot = Settings.LoadStr(id + "Boot", "");
            SetCpuEnhancementState(basicStateKey, state, boot);
            if (newExpanded || expanded || part == SystemEnhancementPart.CpuExpanded)
                SetCpuEnhancementState(expandedStateKey, newExpanded ? state : newBasic ? restoredState : state, boot);
            return succeeded;
        }

        private static void SaveCpuEnhancementPreference(string id, string expandedKey, bool basic, bool expanded)
        {
            bool savedBasic = LegacyEnhancementRequested(id);
            bool savedExpanded = CpuMitigationsExpanded;
            bool persisted = false;
            try
            {
                persisted = Settings.SaveDurable(expandedKey, expanded) && Settings.SaveDurable(id, basic);
                if (!persisted) throw new InvalidOperationException("CPU preference persistence failed");
            }
            finally
            {
                if (!persisted)
                {
                    if (CpuMitigationsExpanded != savedExpanded) Settings.SaveDurable(expandedKey, savedExpanded);
                    if (LegacyEnhancementRequested(id) != savedBasic) Settings.SaveDurable(id, savedBasic);
                }
            }
        }

        private static void SetCpuEnhancementState(string key, string state, string boot)
        {
            if ((state == "configured" || state == "restored") && !Settings.SaveStrDurable(key + "Boot", boot))
                state = "unverified";
            SetState(key, state);
        }
    }
}
