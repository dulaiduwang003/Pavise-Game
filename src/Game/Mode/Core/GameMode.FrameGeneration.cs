namespace PaviseApp
{
    internal partial class GameMode
    {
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
                    if (FrameGenerationService.IsEnabled(profile) && FrameGenerationProbe.Current().Available)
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
