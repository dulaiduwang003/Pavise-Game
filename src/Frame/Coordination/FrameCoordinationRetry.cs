using System;

namespace PaviseApp
{
    internal sealed class FrameCoordinationRetry
    {
        internal const int BaseDelayMs = 10000;

        private int failures;

        internal int DelayMs { get; private set; }

        internal void Observe(FrameCoordinationSample sample)
        {
            FrameCaptureIssue frameCaptureIssue = ((sample == null) ? FrameCaptureIssue.CaptureFailed : sample.Issue);
            if (sample != null && (sample.Valid || frameCaptureIssue == FrameCaptureIssue.InsufficientEvidence || frameCaptureIssue == FrameCaptureIssue.Canceled || frameCaptureIssue == FrameCaptureIssue.TargetChanged))
            {
                failures = 0;
                DelayMs = 10000;
            }
            else
            {
                if (failures < 5)
                {
                    failures++;
                }
                DelayMs = Math.Min(300000, 10000 << failures - 1);
            }
        }

        internal void Reset()
        {
            failures = 0;
            DelayMs = 0;
        }
    }
}
