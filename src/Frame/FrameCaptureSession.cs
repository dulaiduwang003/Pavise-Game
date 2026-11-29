namespace PaviseApp
{
    internal sealed class FrameCaptureSession
    {
        internal readonly int Pid;

        internal readonly long Birth;

        internal readonly FrameCoordinationRetry Retry = new FrameCoordinationRetry();

        internal bool Stopped;

        internal bool NoChangeNeeded;

        internal int Failures;

        internal bool LastAttemptInterrupted;
        internal bool NeedsForegroundStability;

        internal FrameCoordination.CaptureNotice PendingFailure;
        internal bool CaptureFailureLogged;
        internal string LastFailureKey;

        internal FrameCaptureSession(int pid, long birth)
        {
            Pid = pid;
            Birth = birth;
        }
    }
}
