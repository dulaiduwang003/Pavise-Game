using System;
using System.Collections.Generic;
using System.Globalization;

namespace PaviseApp
{
    internal partial class GameMode
    {
        private bool gameDisplayNeedsRelease;

        internal bool SetGameDisplayPolicy(string profileId, string refresh, string resolution, string hdr)
        {
            string refreshValue = refresh == null ? null : GameDisplayPolicy.Canonical(GameDisplayPolicy.RefreshKey, refresh);
            string resolutionValue = resolution == null ? null : GameDisplayPolicy.Canonical(GameDisplayPolicy.ResolutionKey, resolution);
            string hdrValue = hdr == null ? null : GameDisplayPolicy.Canonical(GameDisplayPolicy.HdrKey, hdr);
            if ((refresh != null && refreshValue == null) || (resolution != null && resolutionValue == null)
                || (hdr != null && hdrValue == null) || (refresh == null && resolution == null && hdr == null)) return false;

            lock (sync)
            {
                if (stopping || ProfileStoreSaveFailed) return false;
                GameProfile previous = FindProfileLocked(profileId);
                if (previous == null) return false;

                GameProfile next = previous.Clone();
                bool changed = SetDisplayField(next, GameDisplayPolicy.RefreshKey, refreshValue);
                changed |= SetDisplayField(next, GameDisplayPolicy.ResolutionKey, resolutionValue);
                changed |= SetDisplayField(next, GameDisplayPolicy.HdrKey, hdrValue);
                if (!changed) return true;

                int index = profiles.IndexOf(previous);
                var updated = new List<GameProfile>(profiles);
                updated[index] = next;
                if (!SaveProfileSnapshotLocked(updated)) return false;
                profiles[index] = next;
            }
            RequestPolicyApply("SetGameDisplayPolicy");
            RaiseLibraryChanged();
            return true;
        }

        private static bool SetDisplayField(GameProfile profile, string key, string value)
        {
            if (value == null) return false;
            if (value == GameDisplayPolicy.Unchanged) return profile.Overrides.Remove(key);
            string previous;
            if (profile.Overrides.TryGetValue(key, out previous) && previous == value) return false;
            profile.Overrides[key] = value;
            return true;
        }

        // 游戏没在跑时 先列出 Pavise 窗口所在屏幕的模式 不用手动输入
        internal GameDisplayCapabilities ReadGameDisplayCapabilities(string profileId, IntPtr fallbackWindow)
        {
            GameDetection detection;
            lock (sync) detection = DisplayDetectionLocked(profileId, false);
            if (detection != null)
            {
                int pid = detection.RendererPid;
                long creation = detection.RendererCreation;
                IntPtr window = GameSessionDetector.FindDisplayWindow(pid, creation, false);
                GameDisplayCapabilities found = GameDisplayLease.Current.Capabilities(window, () => DisplayIdentityCurrent(profileId, pid, creation, window, false, null));
                if (found.State != "no-window") return found;
            }
            if (fallbackWindow == IntPtr.Zero) return new GameDisplayCapabilities();
            GameDisplayCapabilities preview = GameDisplayLease.Current.Capabilities(fallbackWindow, () => true);
            if (preview.State == "available") preview.State = "preview";
            return preview;
        }

        private void SyncGameDisplay()
        {
            string profileId;
            long session;
            GameDetection detection;
            GameDisplayPolicy policy;
            lock (sync)
            {
                profileId = activeDetection == null || activeDetection.Profile == null ? null : activeDetection.Profile.Id;
                detection = DisplayDetectionLocked(profileId, true);
                session = gameSessionStarts;
                policy = detection == null ? null : new GameDisplayPolicy(FindProfileLocked(profileId));
            }
            if (policy == null || !policy.Enabled)
            {
                ReleaseGameDisplay();
                return;
            }

            gameDisplayNeedsRelease = true;
            int pid = detection.RendererPid;
            long creation = detection.RendererCreation;
            IntPtr window = GameSessionDetector.FindDisplayWindow(pid, creation, true);
            string identity = session.ToString(CultureInfo.InvariantCulture) + "|" + profileId + "|"
                + creation.ToString(CultureInfo.InvariantCulture);
            GameDisplayLease.Current.Sync(identity, policy, window,
                () => DisplayIdentityCurrent(profileId, pid, creation, window, true, policy.Signature));
        }

        private void ReleaseGameDisplay()
        {
            if (gameDisplayNeedsRelease && GameDisplayLease.Current.Release()) gameDisplayNeedsRelease = false;
        }

        private GameDetection DisplayDetectionLocked(string profileId, bool applying)
        {
            GameDetection detection = activeDetection;
            if (!active || stopping || gameGoneSinceTicks != 0 || detection == null || detection.Profile == null
                || !detection.RendererCandidateSelected || detection.RendererSafetyOnly || detection.RequiresGpuConfirm
                || detection.RendererCreation <= 0 || detection.RendererPid <= 4
                || !string.Equals(detection.Profile.Id, profileId, StringComparison.OrdinalIgnoreCase))
                return null;
            if (applying && (!enabled || panicReq || ProfileStoreSaveFailed || sessionSwitchedOut)) return null;
            return detection;
        }

        private bool DisplayIdentityCurrent(string profileId, int pid, long creation, IntPtr window, bool applying, string signature)
        {
            lock (sync)
            {
                GameDetection detection = DisplayDetectionLocked(profileId, applying);
                if (detection == null || detection.RendererPid != pid || detection.RendererCreation != creation)
                    return false;
                if (applying && new GameDisplayPolicy(FindProfileLocked(profileId)).Signature != signature)
                    return false;
            }
            return GameSessionDetector.DisplayWindowCurrent(window, pid, creation, applying);
        }
    }
}
