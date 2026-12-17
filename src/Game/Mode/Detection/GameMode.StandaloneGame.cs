using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace PaviseApp
{
    internal partial class GameMode
    {
        private GameDetection standaloneGame;
        private bool standaloneGameEnabledGuard;

        internal GameDetection RegisterStandaloneGame(Process process)
        {
            GameProcessSnapshot identity;
            if (!GameSessionDetector.TryCaptureProcessIdentity(process.Id, selfSession, out identity)
                || identity.ParentPid != selfPid || identity.Creation != process.StartTime.ToFileTimeUtc()
                || !GameSessionDetector.IsPaviseHostImage(identity.Path) || process.HasExited)
                throw new InvalidOperationException(Lang.Text("无法核验本次试玩进程", "Could not verify the launched game process"));

            var detection = new GameDetection {
                Profile = new GameProfile {
                    Id = "builtin:standalone:" + Guid.NewGuid().ToString("N"),
                    Name = IrqBench.GameTitle,
                    ExecutablePath = identity.Path
                },
                RendererPid = identity.Pid,
                RendererCreation = identity.Creation,
                RendererName = identity.Name,
                RendererPath = identity.Path,
                RendererCandidateSelected = true,
                Evidence = Lang.Text("内置试玩", "Built-in play session")
            };
            detection.FamilyNames.Add(identity.Name);
            detection.FamilyPids.Add(identity.Pid);

            try
            {
                bool guardChanged;
                lock (sync)
                {
                    if (stopping || panicReq || ProfileStoreSaveFailed || standaloneGame != null)
                        throw new InvalidOperationException(Lang.Text("Pavise 暂时无法接管试玩", "Pavise cannot take over the game right now"));
                    standaloneGame = detection;
                    standaloneGameEnabledGuard = !enabled;
                    guardChanged = SetGuardEnabledLocked(true);
                    if (!guardChanged) InvalidateRendererHandoff();
                }
                RequestFullGameDetection();
                if (!guardChanged) SyncFrameCaptureReservation();
                CompleteGuardEnabledChange(true, guardChanged);
                return detection;
            }
            catch
            {
                EndStandaloneGame(detection);
                throw;
            }
        }

        internal void EndStandaloneGame(GameDetection detection)
        {
            bool guardChanged;
            lock (sync)
            {
                if (detection == null || !ReferenceEquals(standaloneGame, detection)) return;
                standaloneGame = null;
                guardChanged = standaloneGameEnabledGuard && SetGuardEnabledLocked(false);
                standaloneGameEnabledGuard = false;
                if (!guardChanged) InvalidateRendererHandoff();
            }
            RequestFullGameDetection();
            if (!guardChanged) SyncFrameCaptureReservation();
            CompleteGuardEnabledChange(false, guardChanged);
        }

        private string FindStandaloneGame(GameDetection registered, HashSet<int> gamePids)
        {
            if (!VerifyRendererCandidate(registered) || ReleaseRendererBackground(registered) != BackgroundReleaseState.Ready)
                return null;
            GameDetection detection = RendererHandoffTracker.Copy(registered);
            detection.RendererForeground = RendererForegroundPid() == detection.RendererPid;
            lock (sync)
            {
                if (!ReferenceEquals(standaloneGame, registered) || !enabled || stopping || panicReq || ProfileStoreSaveFailed)
                    return null;
                SetActiveDetectionLocked(detection);
            }
            gamePids.Add(detection.RendererPid);
            if (armedAwaitingElection)
            {
                armedAwaitingElection = false;
                UpdateArmedStatus(null, null, true);
            }
            return detection.Profile.Name;
        }
    }
}
