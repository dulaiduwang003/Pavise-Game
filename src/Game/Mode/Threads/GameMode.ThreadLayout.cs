using System;
using System.Collections.Generic;

namespace PaviseApp
{
    internal partial class GameMode
    {
        private readonly Dictionary<string, ThreadLayoutCaptureRequest> threadLayoutCapturePhases = new Dictionary<string, ThreadLayoutCaptureRequest>(StringComparer.Ordinal);
        private long threadLayoutSerial = -1;
        private string threadLayoutIdentity;
        private bool threadLayoutPhaseLimitReported;
        private ThreadLayoutCaptureRequest threadLayoutCapture;
        private static string ThreadLayoutIdentity(CriticalRuntimeSource source)
        { return source.Serial + "|" + source.Profile + "|" + source.Pid + "|" + source.Birth + "|" + source.RuleText; }

        private void BeginThreadLayoutDiagnostics(CriticalRuntimeSource source)
        {
            string identity = ThreadLayoutIdentity(source);
            if (identity == threadLayoutIdentity) return;
            threadLayoutIdentity = identity;
            if (threadLayoutSerial != source.Serial)
            {
                foreach (ThreadLayoutCaptureRequest phase in threadLayoutCapturePhases.Values) phase.Cancel();
                threadLayoutCapturePhases.Clear();
                threadLayoutPhaseLimitReported = false;
                threadLayoutSerial = source.Serial;
            }
            threadLayoutCapture = null;
        }

        private ThreadLayoutCaptureRequest EnsureThreadLayoutCapture(CriticalRuntimeSource source)
        {
            string identity = ThreadLayoutIdentity(source);
            if (threadLayoutCapture != null && threadLayoutCapture.Identity == identity) return threadLayoutCapture;
            ThreadLayoutCaptureRequest request;
            if (!threadLayoutCapturePhases.TryGetValue(identity, out request))
            {
                if (threadLayoutCapturePhases.Count >= 16)
                {
                    if (!threadLayoutPhaseLimitReported)
                    {
                        threadLayoutPhaseLimitReported = true;
                        Logger.Warn(Logger.Text("线程识别 本局规则身份数量达到上限；保留原采集记录，不再新增阶段", "Thread identification: rule identity count for this match reached its limit; original capture records kept, no new phases"));
                    }
                    return null;
                }
                GameDetection detection = activeDetection;
                bool captureLogic = !source.Rule.IsManualPin && detection != null && detection.Profile != null
                    && detection.Profile.Id == source.Profile && !ClassicThreadBoostWanted();
                request = new ThreadLayoutCaptureRequest(source.Pid, source.Birth, identity, AutoCores.NowTicks,
                    delegate(string stage, string detail, bool usable)
                    {
                        string line = Logger.Text("线程识别 会话=", "Thread identification session=") + source.Serial + Logger.Text(" 游戏=", " game=") + source.Profile + " PID=" + source.Pid
                            + Logger.Text(" 创建=", " birth=") + source.Birth + Logger.Text(" 阶段=", " phase=") + stage + Logger.Text("；", "; ") + detail;
                        // 识别失败会自动重试 不算警告
                        Logger.Info(line);
                    }, captureLogic ? FrameLayoutCapture.Render : FrameLayoutCapture.Presenter);
                threadLayoutCapturePhases.Add(identity, request);
            }
            threadLayoutCapture = request;
            FrameCoordination.ConfigureLayoutObservation(request);
            return request;
        }

        private void EndThreadLayoutDiagnostics()
        {
            if (threadLayoutIdentity == null) return;
            if (threadLayoutCapture != null) threadLayoutCapture.Cancel();
            FrameCoordination.ConfigureLayoutObservation(null);
            threadLayoutIdentity = null;
        }
    }
}
