using System.Collections.Generic;

namespace PaviseApp
{
    internal sealed class PortablePresetHardware
    {
        internal readonly string RebarBlock;
        internal readonly bool NvidiaAvailable, FrameGenerationAvailable;

        internal PortablePresetHardware(string rebarBlock, bool nvidiaAvailable, bool frameGenerationAvailable)
        { RebarBlock = rebarBlock; NvidiaAvailable = nvidiaAvailable; FrameGenerationAvailable = frameGenerationAvailable; }

        internal static PortablePresetHardware Probe(PortableGamePreset preset)
        {
            return new PortablePresetHardware(
                preset.Requests(PolicyCatalog.KeyGameRebar) ? RebarProbe.NvidiaEnableBlockReason() : null,
                !preset.Requests(PolicyCatalog.KeyGameNvMaxPerf) || NvDrsTweaks.DriverAvailable(),
                !preset.Requests(PolicyCatalog.KeyGameFrameGeneration) || FrameGenerationService.OsSupported);
        }
    }

    internal partial class GameMode
    {
        internal PortablePresetPlan PreviewPortablePreset(string profileId, PortableGamePreset preset, PortablePresetHardware hardware)
        {
            lock (sync)
            {
                GameProfile profile = FindProfileLocked(profileId);
                return profile == null ? null : preset.Preview(profile, (key, value) => PortablePresetBlock(profile, key, value, hardware));
            }
        }

        private string PortablePresetBlock(GameProfile profile, string key, string value, PortablePresetHardware hardware)
        {
            if (value == null || value == "0") return null;
            // 游戏不会用到 NVIDIA 显卡时 NVIDIA 专属项不显示也不应用
            if (!PolicyCatalog.VendorOptionVisible(key)) return "lib.rebar.driver";
            switch (key)
            {
                case PolicyCatalog.KeyGameRebar:
                    return hardware.RebarBlock;
                case PolicyCatalog.KeyGameNvMaxPerf:
                    return hardware.NvidiaAvailable ? null : "lib.rebar.driver";
                case PolicyCatalog.KeyGameFrameGeneration:
                    return hardware.FrameGenerationAvailable ? null : "lib.framegen.os";
                case PolicyCatalog.KeySuppressFamily:
                    if (!FamilyBoundary.SupportsLolOptimization(profile.ExecutablePath)) return "lib.portable.lol";
                    RendererObservationStore store = rendererObservations;
                    bool observed = store != null && (profile.ForceTrigger
                        ? store.Has(profile.Id, profile.ExecutablePath) : store.HasPresentProof(profile.Id, profile.ExecutablePath));
                    return observed ? null : "lib.family.gated.body";
                case PolicyCatalog.KeyAutoCores:
                    ManualCorePlan range = ManualCorePlan.Parse(ManualCorePlan.Raw(profile));
                    if (range == null) return "lib.portable.range";
                    string invalid = range.ValidateCurrent(AutoCores.LiveAllocated() & ~CoreIsolationClient.ActiveMask);
                    if (invalid != null) return invalid;
                    GameProfile draft = profile.Clone();
                    draft.Overrides[key] = value;
                    return ValidateCriticalPreference(draft);
                case PolicyCatalog.KeyGameScheduling:
                    return PolicyResolver.GlobalValue(key) == "1" ? null : "lib.portable.master";
                default:
                    return null;
            }
        }

        internal string ApplyPortablePreset(PortablePresetPlan plan, PortablePresetHardware hardware, out int changed)
        {
            changed = 0;
            if (plan == null) return "lib.portable.changed";
            string id = plan.Baseline.Id;
            bool frameGeneration = false, launch = false, wantsStop = false, refreshPolicy = false;
            lock (familyPolicyGate)
            {
                lock (sync)
                {
                    if (stopping || ProfileStoreSaveFailed || !EnsureLibraryReadyLocked()) return "lib.portable.saveFailed";
                    GameProfile current = FindProfileLocked(id);
                    if (!plan.Matches(current)) return "lib.portable.changed";
                    if (plan.ChangeCount == 0) return null;

                    // 从当前档案克隆 预览之后别的入口改过名字或登记来源也要保留
                    GameProfile next = current.Clone();
                    bool family = false, nvidia = false, affinity = false;
                    foreach (PortablePresetChange row in plan.Rows)
                    {
                        if (row.Reason != null) continue;
                        string blocked = PortablePresetBlock(current, row.Key, row.After, hardware);
                        if (blocked != null) return blocked;
                        if (row.After == null) next.Overrides.Remove(row.Key);
                        else next.Overrides[row.Key] = row.After;

                        family |= row.Key == PolicyCatalog.KeySuppressFamily;
                        frameGeneration |= row.Key == PolicyCatalog.KeyGameFrameGeneration || row.Key == PolicyCatalog.KeyGameFrameMultiplier;
                        affinity |= row.Key == PolicyCatalog.KeyGameScheduling || row.Key == CriticalThreadRule.Key;
                        launch |= row.Key == PolicyCatalog.KeyGameFullscreenOptimizations;
                        nvidia |= row.Key == PolicyCatalog.KeyGameRebar || row.Key == PolicyCatalog.KeyGameNvMaxPerf;
                    }

                    int position = profiles.IndexOf(current);
                    var snapshot = new List<GameProfile>(profiles);
                    snapshot[position] = next;
                    if (!SaveProfileSnapshotLocked(snapshot)) return "lib.portable.saveFailed";
                    profiles[position] = next;
                    bool activeProfile = activeDetection != null && activeDetection.Profile != null && activeDetection.Profile.Id == id;
                    if (activeProfile) activeDetection.Profile = next.Clone();
                    if (stickyDetection != null && stickyDetection.Profile != null && stickyDetection.Profile.Id == id)
                        stickyDetection.Profile = next.Clone();
                    if (nvidia && sessionPolicy != null && sessionPolicy.ProfileId == id)
                        sessionPolicy = PolicyResolver.For(next);
                    if (family)
                    {
                        InvalidateFamilyPolicy();
                        firstSweep = true;
                    }
                    refreshPolicy = family || nvidia && activeProfile;
                    // 新亲和性下局采用 关闭则按现有语义立即撤权
                    if (affinity && activeProfile && !PolicyResolver.For(next).GameSchedulingOn)
                    {
                        DisableSessionCriticalPreferenceLocked(id);
                        RevokeCriticalThreadIntent("ApplyPortablePreset");
                        wantsStop = true;
                    }
                    changed = plan.ChangeCount;
                }
            }
            if (wantsStop) StopCriticalThreads(1000);
            if (frameGeneration) SyncFrameGeneration();
            if (launch)
            {
                ExeLaunchSettings.Invalidate();
                ExeLaunchSettings.Sync(true, -1L);
            }
            if (refreshPolicy) RequestPolicyApply("ApplyPortablePreset");
            RaiseLibraryChanged();
            return null;
        }
    }
}
