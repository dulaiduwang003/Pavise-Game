using System;
using System.Collections.Generic;
using System.Threading;

namespace PaviseApp
{
    internal sealed class CoreRangeSwitchDraft
    {
        internal readonly string ExpectedOverride;
        internal readonly bool PreserveOverride;

        internal CoreRangeSwitchDraft(string expectedOverride, bool preserveOverride)
        {
            ExpectedOverride = expectedOverride;
            PreserveOverride = preserveOverride;
        }
    }

    internal struct CorePlacementMarkers
    {
        internal readonly ulong AceMask, RenderMask;
        internal readonly bool Running;
        internal readonly string AceMismatchKey, RenderMismatchKey;

        internal CorePlacementMarkers(ulong aceMask, ulong renderMask, bool running, string aceMismatchKey, string renderMismatchKey)
        {
            AceMask = aceMask; RenderMask = renderMask; Running = running;
            AceMismatchKey = aceMismatchKey; RenderMismatchKey = renderMismatchKey;
        }
    }

    internal partial class GameMode
    {
        private GameProfile criticalSessionPreference;
        private PolicySnapshot coreSessionPolicy;
        private long criticalPreferenceSerial;
        private ulong sessionRenderCoreForecast;

        internal CorePlacementMarkers ReadCorePlacementMarkers(GameProfile profile, CriticalThreadRule renderDraft = null, bool draftPreview = false, ulong? allocated = null)
        {
            if (profile == null) return default(CorePlacementMarkers);
            bool running;
            ulong render = 0;
            string renderMismatch = null;
            lock (sync)
            {
                running = active && Interlocked.Read(ref gameGoneSinceTicks) == 0 && activeDetection != null
                    && activeDetection.Profile != null && string.Equals(activeDetection.Profile.Id, profile.Id, StringComparison.OrdinalIgnoreCase);
                if (running)
                {
                    GameProfile saved = FindProfileLocked(profile.Id);
                    CriticalThreadUiState view = criticalThreadUi;
                    if (saved != null && PolicyResolver.For(saved).GameSchedulingOn && view != null && !view.Pending
                        && view.RenderPlacementMask != 0 && CriticalThreadSnapshotCurrent(view, profile.Id))
                    {
                        render = view.RenderPlacementMask;
                        CriticalThreadRule nextRule = PolicyResolver.GameSchedulingRule(saved);
                        if (nextRule != null && nextRule.IsManualPin && nextRule.ManualMask != render
                            && nextRule.Encode() != view.RuleSignature)
                            renderMismatch = "core.marker.render.savedLater";
                        else if (criticalPreferenceSerial == view.GameSerial && sessionRenderCoreForecast != 0 && sessionRenderCoreForecast != render)
                            renderMismatch = "core.marker.render.liveRange";
                    }
                }
            }
            if (!running && PolicyResolver.For(profile).GameSchedulingOn)
                render = PredictRenderCoreMask(profile, draftPreview ? renderDraft : PolicyResolver.GameSchedulingRule(profile), allocated);
            string aceMismatch;
            ulong ace = ReadAceCoreMarkers(profile, running, out aceMismatch);
            return new CorePlacementMarkers(ace, render, running, aceMismatch, renderMismatch);
        }

        internal static ulong PredictRenderCoreMask(GameProfile profile, CriticalThreadRule rule, ulong? systemAllocated = null)
        {
            if (rule == null || !rule.PinsRenderThread) return 0;
            ulong all = CpuTopology.AllMask;
            ulong[] physical = CpuTopology.PhysicalCoreMasks();
            bool trusted = IntPtr.Size == 8 && !CpuTopology.MultiGroup && CpuTopology.TopologySourcesAgree && !CpuTopology.AllMaskReconciled;
            ulong allocated = systemAllocated ?? (AutoCores.LiveAllocated() & ~CoreIsolationClient.ActiveMask);
            CriticalThreadAllowedRange scope = CriticalThreadAllowedRange.FromProfile(profile, all, physical, allocated, AutoCores.Supported, trusted);
            if (scope.Error != null) return 0;
            ulong allowed = scope.Mask & ~AutoCores.WholeCores(allocated, physical);
            if (rule.IsManualPin)
                return rule.Topology == ManualCorePlan.Stamp(all, physical) && (rule.ManualMask & allowed) == rule.ManualMask
                    && RenderTargetShapeError(rule, rule.ManualMask) == null ? rule.ManualMask : 0;
            string reason;
            return ChooseDualRenderCores(allowed, physical, out reason);
        }

        private void CaptureSessionCorePreferencesLocked(GameProfile profile, PolicySnapshot policy)
        {
            if (!Monitor.IsEntered(sync)) throw new InvalidOperationException("Session preference gate required");
            coreSessionPolicy = policy;
            criticalPreferenceSerial = gameSessionStarts;
            criticalSessionPreference = profile == null ? null : profile.Clone();
            if (criticalSessionPreference != null)
            {
                criticalSessionPreference.Overrides["GmAutoCoresV2"] = policy.ValueOf("GmAutoCoresV2");
                // 资源草案与调度策略均下局生效 继承全局时也冻结本局解析值
                criticalSessionPreference.Overrides[PolicyCatalog.KeyBoost] = policy.ValueOf(PolicyCatalog.KeyBoost);
            }
            // 提优范围也在开局解析一次 整局不变
            CaptureSessionBoostScopeLocked(profile);
        }

        private GameProfile CriticalPreferenceProfileLocked(string profileId)
        {
            if (!Monitor.IsEntered(sync)) throw new InvalidOperationException("Session preference gate required");
            GameProfile stored = FindProfileLocked(profileId);
            if (stored == null) return null;
            if (active && criticalSessionPreference != null && criticalPreferenceSerial == gameSessionStarts
                && string.Equals(criticalSessionPreference.Id, profileId, StringComparison.OrdinalIgnoreCase))
                return criticalSessionPreference;
            return stored;
        }

        private void DisableSessionCriticalPreferenceLocked(string profileId)
        {
            if (criticalSessionPreference != null && string.Equals(criticalSessionPreference.Id, profileId, StringComparison.OrdinalIgnoreCase))
                criticalSessionPreference.Overrides[CriticalThreadRule.Key] = CriticalThreadRule.UnifiedOff().Encode();
        }

        internal static string ValidateCriticalPreference(GameProfile profile)
        {
            string raw = CriticalThreadRule.Raw(profile);
            if (raw == null) return null;
            CriticalThreadRule rule = CriticalThreadRule.ParseForRuntime(raw);
            if (rule == null) return PerformancePolicy.Text("渲染亲和性规则无效，请重新设置", "The render affinity rule is invalid; configure it again");
            if (rule.IsOff || rule.IsUnified && !rule.ManualTarget) return null;
            CriticalThreadAllowedRange scope = CriticalThreadAllowedRange.For(profile);
            return scope.Error ?? rule.Validate(CpuTopology.AllMask, CpuTopology.PhysicalCoreMasks(), scope.Mask,
                AutoCores.LiveAllocated() & ~CoreIsolationClient.ActiveMask,
                IntPtr.Size == 8 && !CpuTopology.MultiGroup && CpuTopology.TopologySourcesAgree && !CpuTopology.AllMaskReconciled);
        }

        internal string SaveCoreConfiguration(string profileId, string expectedPlan, string expectedRule, string expectedEnabled,
            ManualCorePlan plan, bool enabled, CriticalThreadRule renderRule, string expectedResourceOverride = null,
            bool expectedResourceEnabled = false, bool? resourceEnabled = null, CoreRangeSwitchDraft switchDraft = null)
        {
            string error;
            bool withdraw;
            lock (sync)
                error = SaveCoreConfigurationLocked(profileId, expectedPlan, expectedRule, expectedEnabled, plan, enabled, renderRule,
                    expectedResourceOverride, expectedResourceEnabled, resourceEnabled, switchDraft, out withdraw);
            if (error != null) return error;
            if (withdraw) RequestPolicyApply("DisableRenderFromCoreConfiguration");
            RaiseLibraryChanged();
            return null;
        }

        private string SaveCoreConfigurationLocked(string profileId, string expectedPlan, string expectedRule, string expectedEnabled,
            ManualCorePlan plan, bool enabled, CriticalThreadRule renderRule, string expectedResourceOverride,
            bool expectedResourceEnabled, bool? resourceEnabled, CoreRangeSwitchDraft switchDraft, out bool withdraw)
        {
            withdraw = false;
            if (stopping || ProfileStoreSaveFailed) return "schedule.manual.savefailed";
            GameProfile current = FindProfileLocked(profileId);
            if (current == null || ManualCorePlan.Raw(current) != expectedPlan || CriticalThreadRule.Raw(current) != expectedRule
                || PolicyResolver.For(current).ValueOf("GmAutoCoresV2") != expectedEnabled)
                return "schedule.manual.changed";
            string currentEnabled;
            current.Overrides.TryGetValue("GmAutoCoresV2", out currentEnabled);
            // 草案同时核验继承来源和有效值 避免覆盖其他入口刚写入的同值显式设置
            if (switchDraft != null && (currentEnabled != switchDraft.ExpectedOverride
                || switchDraft.PreserveOverride && (enabled ? "1" : "0") != expectedEnabled))
                return "schedule.manual.changed";
            string resourceError = ResourcePriorityDraftError(current, expectedResourceOverride, expectedResourceEnabled, resourceEnabled);
            if (resourceError != null) return resourceError;
            if (plan != null)
            {
                string validation = plan.ValidateCurrent(AutoCores.LiveAllocated() & ~CoreIsolationClient.ActiveMask);
                if (validation != null) return validation;
            }
            if (enabled && plan == null) return "schedule.manual.required";
            GameProfile next = current.Clone();
            if (plan == null) next.Overrides.Remove("GmManualCorePlanV2");
            else next.Overrides["GmManualCorePlanV2"] = plan.Encode();
            if (switchDraft == null || !switchDraft.PreserveOverride)
                next.Overrides["GmAutoCoresV2"] = enabled ? "1" : "0";
            if (resourceEnabled.HasValue) next.Overrides[PolicyCatalog.KeyBoost] = resourceEnabled.Value ? "1" : "0";
            bool schedulingDisabled = renderRule != null ? renderRule.IsOff : expectedRule != null;
            if (renderRule != null) next.Overrides[CriticalThreadRule.Key] = renderRule.Encode();
            else if (schedulingDisabled) next.Overrides[CriticalThreadRule.Key] = CriticalThreadRule.UnifiedOff().Encode();
            else next.Overrides.Remove(CriticalThreadRule.Key);
            if (RenderModeSaveWouldEnable(current, next))
                return "lib.threads.save.modefirst";
            string conflict = ValidateCriticalPreference(next);
            if (conflict != null) return conflict;
            string currentResource, nextResource;
            current.Overrides.TryGetValue(PolicyCatalog.KeyBoost, out currentResource);
            next.Overrides.TryGetValue(PolicyCatalog.KeyBoost, out nextResource);
            string nextEnabled;
            next.Overrides.TryGetValue("GmAutoCoresV2", out nextEnabled);
            if (ManualCorePlan.Raw(next) == expectedPlan && CriticalThreadRule.Raw(next) == expectedRule
                && currentEnabled == nextEnabled && currentResource == nextResource) return null;
            List<GameProfile> list = new List<GameProfile>(profiles);
            int index = list.IndexOf(current);
            list[index] = next;
            if (!SaveProfileSnapshotLocked(list)) return "schedule.manual.savefailed";
            profiles[index] = next;
            if (activeDetection != null && activeDetection.Profile != null && activeDetection.Profile.Id == profileId)
                activeDetection.Profile = next.Clone();
            if (stickyDetection != null && stickyDetection.Profile != null && stickyDetection.Profile.Id == profileId)
                stickyDetection.Profile = next.Clone();
            if (schedulingDisabled)
            {
                DisableSessionCriticalPreferenceLocked(profileId);
                CriticalRuntimeSource source = Volatile.Read(ref criticalSource);
                withdraw = source != null && source.Profile == profileId;
                if (withdraw) RevokeCriticalThreadIntent("DisableRenderFromCoreConfiguration");
            }
            return null;
        }
    }
}
