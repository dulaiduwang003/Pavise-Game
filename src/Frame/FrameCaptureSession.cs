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

        internal bool WriteProbed;

        internal bool LastAttemptInterrupted;
        internal bool NeedsForegroundStability;

        // 正常只补采一次。开局提前采样未找到角色，或切屏中断时，最多保留一次机会。
        internal bool WorkerProbeDone;
        internal int WorkerProbeAttempts;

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
