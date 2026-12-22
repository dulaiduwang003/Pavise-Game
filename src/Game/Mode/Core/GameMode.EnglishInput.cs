using System;
using System.Threading;

namespace PaviseApp
{
    internal partial class GameMode
    {
        internal const string EnglishInputPreferenceKey = "GmEnglishInputV2";

        private int englishInputGeneration;

        private long englishInputCreationFloor;

        private EnglishInputOnce englishInputOnce;

        internal bool EnglishInputEnabled
        {
            get { return Settings.LoadCached(EnglishInputPreferenceKey, false); }
        }

        internal bool TrySetEnglishInputEnabled(bool on)
        {
            if (!Settings.Save(EnglishInputPreferenceKey, on)) return false;
            if (!on) InvalidateEnglishInputWork();
            return true;
        }

        private void InitializeEnglishInput()
        {
            Interlocked.Exchange(ref englishInputCreationFloor, DateTime.UtcNow.ToFileTimeUtc());
            englishInputOnce = new EnglishInputOnce(new GameInputLanguage());
        }

        private Func<bool> CaptureEnglishInputAdmission(bool entry, out string profileId, out string profileName, out GameInputProcess process, out bool wanted)
        {
            int generation;
            long creationFloor;
            string id;
            GameInputProcess renderer;
            bool preference;
            lock (sync)
            {
                generation = Volatile.Read(ref englishInputGeneration);
                creationFloor = Volatile.Read(ref englishInputCreationFloor);
                GameDetection detection = activeDetection;
                profileId = id = detection != null && detection.Profile != null ? detection.Profile.Id : null;
                profileName = detection != null && detection.Profile != null ? detection.Profile.Name : "";
                bool rendererConfirmed = detection != null && detection.RendererCandidateSelected && !detection.RendererSafetyOnly && !detection.RequiresGpuConfirm;
                process = renderer = rendererConfirmed ? new GameInputProcess(detection.RendererPid, detection.RendererCreation) : default(GameInputProcess);
                PolicySnapshot policy = sessionPolicy;
                wanted = preference = EnglishInputEnabled && !string.IsNullOrEmpty(id) && creationFloor > 0 && (!renderer.IsValid || renderer.Creation >= creationFloor)
                    && (policy == null || string.IsNullOrEmpty(policy.ProfileId) || string.Equals(policy.ProfileId, id, StringComparison.OrdinalIgnoreCase));
            }
            return delegate
            {
                if (!preference || !EnglishInputEnabled || creationFloor != Volatile.Read(ref englishInputCreationFloor) || generation != Volatile.Read(ref englishInputGeneration)
                    || !Volatile.Read(ref active) || !enabled || stopping || panicReq || Volatile.Read(ref standbyCleanerRestorePending) != 0
                    || ProfileStoreSaveFailed || Volatile.Read(ref stickyGraceOnly) || Volatile.Read(ref gameGoneSinceTicks) != 0)
                {
                    return false;
                }
                GameDetection current = Volatile.Read(ref activeDetection);
                if (current == null || current.Profile == null || !string.Equals(current.Profile.Id, id, StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }
                bool confirmed = current.RendererCandidateSelected && !current.RendererSafetyOnly && !current.RequiresGpuConfirm;
                if (confirmed && current.RendererCreation > 0 && current.RendererCreation < creationFloor)
                {
                    return false;
                }
                return entry || (confirmed && renderer.IsValid && renderer.Creation >= creationFloor && current.RendererPid == renderer.Pid && current.RendererCreation == renderer.Creation);
            };
        }

        private void BeginEnglishInputSession()
        {
            EnglishInputOnce once = englishInputOnce;
            if (once == null) return;
            string profileId;
            string profileName;
            GameInputProcess process;
            bool wanted;
            Func<bool> admission = CaptureEnglishInputAdmission(true, out profileId, out profileName, out process, out wanted);
            once.Begin(profileId, process, wanted, admission);
        }

        private void StepEnglishInputSession()
        {
            EnglishInputOnce once = englishInputOnce;
            if (once == null) return;
            string profileId;
            string profileName;
            GameInputProcess process;
            bool wanted;
            Func<bool> admission = CaptureEnglishInputAdmission(false, out profileId, out profileName, out process, out wanted);
            EnglishInputOutcome outcome = once.Step(profileId, process, admission);
            if (outcome == null) return;
            string key;
            switch (outcome.Result)
            {
                case EnglishInputResult.Changed: key = "englishinput.changed"; break;
                case EnglishInputResult.AlreadyEnglish: key = "englishinput.already"; break;
                case EnglishInputResult.Unconfirmed: key = "englishinput.unconfirmed"; break;
                case EnglishInputResult.Denied: key = "englishinput.denied"; break;
                case EnglishInputResult.NoEnglishLayout: key = "englishinput.nolayout"; break;
                case EnglishInputResult.TargetChanged: key = "englishinput.targetchanged"; break;
                case EnglishInputResult.Expired: key = "englishinput.expired"; break;
                case EnglishInputResult.Canceled: key = "englishinput.canceled"; break;
                case EnglishInputResult.HistoryFull: key = "englishinput.historyfull"; break;
                default: key = "englishinput.unavailable"; break;
            }
            Logger.Info(() => string.Format(Lang.T("log.englishinput.result"), profileName, Lang.T(key), outcome.Error));
        }

        private void InvalidateEnglishInputWork()
        {
            Interlocked.Increment(ref englishInputGeneration);
            EnglishInputOnce once = englishInputOnce;
            if (once != null) once.Cancel();
        }

        private void EndEnglishInputSession()
        {
            InvalidateEnglishInputWork();
            EnglishInputOnce once = englishInputOnce;
            if (once != null) once.End();
        }

        private bool RestoreEndedEnglishInput()
        {
            EnglishInputOnce once = englishInputOnce;
            if (once == null) return true;
            string key;
            switch (once.RestoreEnded(!stopping))
            {
                case EnglishInputRestoreResult.None: return true;
                case EnglishInputRestoreResult.Pending: return false;
                case EnglishInputRestoreResult.Restored: key = "englishinput.restore.done"; break;
                case EnglishInputRestoreResult.Skipped: key = "englishinput.restore.skipped"; break;
                default: key = "englishinput.restore.failed"; break;
            }
            Logger.Info(() => Lang.T(key));
            return true;
        }

        private bool DrainEnglishInput(int timeoutMs)
        {
            EnglishInputOnce once = englishInputOnce;
            return once == null || once.Drain(timeoutMs);
        }
    }
}
