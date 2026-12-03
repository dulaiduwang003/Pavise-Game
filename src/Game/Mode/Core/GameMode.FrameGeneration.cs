using System.Collections.Generic;
using System.Globalization;

namespace PaviseApp
{
    internal partial class GameMode
    {
        internal bool SetFrameGenerationLevel(string profileId, int level)
        {
            bool enabledForGame = level != 1;
            string multiplier = level.ToString(CultureInfo.InvariantCulture);
            if (enabledForGame && PolicyCatalog.Canonical(FrameGenerationService.MultiplierKey, multiplier) != multiplier)
                return false;

            lock (sync)
            {
                if (stopping || ProfileStoreSaveFailed) return false;
                GameProfile current = FindProfileLocked(profileId);
                if (current == null) return false;
                if (FrameGenerationService.IsEnabled(current) == enabledForGame
                    && (!enabledForGame || FrameGenerationService.MultiplierFor(current) == level)) return true;

                GameProfile draft = current.Clone();
                if (!PolicyResolver.SetOverride(draft, FrameGenerationService.PreferenceKey, enabledForGame ? "1" : "0"))
                    return false;
                if (enabledForGame && !PolicyResolver.SetOverride(draft, FrameGenerationService.MultiplierKey, multiplier))
                    return false;
                var next = new List<GameProfile>(profiles);
                int index = next.IndexOf(current);
                next[index] = draft;
                if (!SaveProfileSnapshotLocked(next)) return false;
                profiles[index] = draft;
            }
            SyncFrameGeneration();
            RaiseLibraryChanged();
            return true;
        }

        private void SyncFrameGeneration()
        {
            lock (sync)
            {
                var detection = activeDetection;
                if (active && enabled && !panicReq && !stopping && !ProfileStoreSaveFailed && gameGoneSinceTicks == 0
                    && detection != null && detection.Profile != null && detection.RendererCandidateSelected
                    && !detection.RendererSafetyOnly && !detection.RequiresGpuConfirm)
                {
                    GameProfile profile = FindProfileLocked(detection.Profile.Id);
                    if (FrameGenerationService.IsEnabled(profile))
                    {
                        FrameGenerationService.Request(profile.Id, detection.RendererPid, detection.RendererCreation,
                            FrameGenerationService.MultiplierFor(profile));
                        return;
                    }
                }
                FrameGenerationService.Request(null, 0, 0);
            }
        }
    }
}
