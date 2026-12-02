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

        // 本局已经补做过一次找主逻辑线程的完整采样 不论结果都不再重试
        internal bool WorkerProbeDone;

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
