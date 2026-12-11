using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows.Forms;

namespace PaviseApp
{
    internal static class RetiredRestoreDialog
    {
        internal static void ShowWhenVisible(Form owner, Action show)
        {
            if (owner.IsDisposed || owner.Disposing) return;
            bool queued = false;
            EventHandler onDisplay = null;
            onDisplay = delegate
            {
                if (queued || !CanShow(owner)) return;
                queued = true;
                owner.BeginInvoke((MethodInvoker)delegate
                {
                    queued = false;
                    if (!CanShow(owner)) return;
                    owner.VisibleChanged -= onDisplay;
                    owner.Resize -= onDisplay;
                    show();
                });
            };
            owner.VisibleChanged += onDisplay;
            owner.Resize += onDisplay;
            onDisplay(owner, EventArgs.Empty);
        }

        private static bool CanShow(Form owner)
        {
            return !owner.IsDisposed && !owner.Disposing && owner.IsHandleCreated
                && owner.Visible && owner.WindowState != FormWindowState.Minimized;
        }

        internal static void Show(IWin32Window owner, RetiredAction[] restored)
        {
            Show(owner, restored, PaviseDialog.Run, () => RestartComputer(owner));
        }

        internal static void Show(IWin32Window owner, RetiredAction[] restored,
            Func<IWin32Window, string, string, DlgKind, string, string, DialogResult> show, Action restart)
        {
            if (restored.Length == 0) return;
            bool needsRestart = false;
            var body = new StringBuilder(Lang.T("retired.restore.intro")).AppendLine();
            foreach (RetiredAction action in restored)
            {
                bool actionNeedsRestart = action.RequiresRestart;
                needsRestart |= actionNeedsRestart;
                string status = actionNeedsRestart ? "retired.restore.afterRestart"
                    : action is RetiredNvBackgroundFps ? "retired.restore.noRestart" : "retired.restore.applied";
                body.AppendLine().Append("• ").Append(Lang.F("retired.restore.item",
                    Lang.T("retired.restore." + action.Id), Lang.T(status)));
            }
            string title = Lang.T("retired.restore.title");
            if (!needsRestart)
            {
                show(owner, title, body.ToString(), DlgKind.Info, Lang.T("dlg.ok"), null);
                return;
            }
            body.AppendLine().AppendLine().Append(Lang.T("retired.restore.recommend"));
            string restartNow = Lang.T("retired.restore.restart");
            if (show(owner, title, body.ToString(), DlgKind.Info, restartNow, Lang.T("retired.restore.later")) != DialogResult.OK)
                return;
            if (show(owner, Lang.T("retired.restore.confirmTitle"), Lang.T("retired.restore.confirmBody"),
                DlgKind.Warn, restartNow, Lang.T("dlg.cancel")) == DialogResult.OK)
                restart();
        }

        private static void RestartComputer(IWin32Window owner)
        {
            try
            {
                var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "shutdown.exe"), "/r /t 0")
                {
                    UseShellExecute = false,
                    CreateNoWindow = true
                };
                using (Process process = Process.Start(start))
                {
                    if (process != null && (!process.WaitForExit(3000) || process.ExitCode == 0)) return;
                }
            }
            catch (Exception error)
            {
                Logger.LogFailure("RetiredRestoreRestart", error);
            }
            PaviseDialog.Warn(owner, Lang.T("retired.restore.confirmTitle"), Lang.T("retired.restore.restartFailed"));
        }
    }
}
