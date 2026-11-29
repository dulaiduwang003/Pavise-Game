using System;
using System.Collections.Generic;

namespace PaviseApp
{
    internal static class UpdatePause
    {
        internal const string Flag = "PrevUpdatePaused";

        private static readonly string[] Names = new string[2] { "wuauserv", "UsoSvc" };

        private static readonly ServicePauser pauser = new ServicePauser(Names, "PrevUpdatePaused");

        // 恢复说明未变化时只做周期性记录
        private static string lastPendingLine = "";

        private static long nextPendingRepeat;

        public static bool HasResidue
        {
            get
            {
                return pauser.HasResidue;
            }
        }

        internal static string[] CaptureConfirmedStops() { return pauser.CaptureConfirmedStops(); }

        public static bool Activate()
        {
            List<string> justStopped;
            List<string> confirmedStopped;
            bool ledgerLost;
            bool result = pauser.Activate(out justStopped, out confirmedStopped, out ledgerLost);
            if (ledgerLost)
            {
                Logger.Info(() => Lang.T("log.updatepause.1"));
                return false;
            }
            if (justStopped.Count > 0)
            {
                Logger.Success(() => Lang.T("log.updatepause.2") + string.Join(" + ", justStopped.ToArray()));
            }
            string[] refused = pauser.LastRefused();
            if (refused.Length > 0)
            {
                Logger.WarnFormat("Windows 更新服务未能暂停 仍在运行：{0}", "Windows Update service could not be paused and is still running: {0}", string.Join(" + ", refused));
            }
            return result;
        }

        public static bool Restore()
        {
            bool hadLedger = pauser.HadLedger;
            List<string> remain;
            bool restoreSucceeded = pauser.Restore(out remain);
            if (hadLedger)
            {
                if (restoreSucceeded)
                {
                    lastPendingLine = "";
                    Logger.Success(() => Lang.T("log.updatepause.3"));
                }
                else
                {
                    string detail = pauser.DescribePending();
                    Func<string> build = () => Lang.T("log.updatepause.4") + ((remain.Count == 0) ? Lang.T("t.versionmigrations.2") : string.Join(",", remain.ToArray()))
                        + (detail.Length == 0 ? "" : Logger.Text("（", " (") + detail + Logger.Text("）", ")")) + Lang.T("log.svcpause.6");
                    string line = build();
                    long now = System.DateTime.UtcNow.Ticks;
                    if (line != lastPendingLine || now >= nextPendingRepeat)
                    {
                        lastPendingLine = line;
                        nextPendingRepeat = now + System.TimeSpan.FromMinutes(10).Ticks;
                        Logger.Info(build);
                    }
                }
            }
                    // 服务启停中的等待交还调度方 不计为恢复失败
            if (!restoreSucceeded) pauser.ReportWait();
            return restoreSucceeded;
        }

        public static void HealFromCrash()
        {
            if (pauser.HasResidue)
            {
                Restore();
            }
        }
    }
}
