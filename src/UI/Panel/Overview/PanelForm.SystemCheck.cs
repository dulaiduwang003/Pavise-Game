using System;
using System.Collections.Generic;
using System.Drawing;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace PaviseApp
{
    internal partial class PanelForm : Form
    {
        private void RestoreAuditPagePresentation()
        {
            auditRendered = false;
            if (Volatile.Read(ref auditBusy) == AuditFixInProgress && auditReport != null)
            {
                RenderAudit(auditReport);
                ShowAuditFixPending();
            }
            else if (Volatile.Read(ref auditBusy) != 0)
            {
                ShowAuditRunning();
            }
            else if (auditReport != null)
            {
                RenderAudit(auditReport);
            }
            else
            {
                ShowAuditIdle();
            }
        }
        private void CompleteAuditRefresh(int version, AuditReport report)
        {
            if (version != Volatile.Read(ref auditRunVersion))
            {
                return;
            }
            Interlocked.Exchange(ref auditBusy, 0);
            if (!base.IsDisposed && !runtimeShutdownBusy && auditScroll != null && !auditScroll.IsDisposed && lblAuditStatus != null && !lblAuditStatus.IsDisposed)
            {
                SetAuditButtons(true);
                if (report == null)
                {
                    lblAuditStatus.Text = PerformancePolicy.Text("检查结果刷新失败，可点“重新体检”", "The results could not be refreshed; run the checkup again");
                    UpdateFixAllState();
                }
                else
                {
                    lblAuditStatus.Text = "";
                    RenderAudit(report, true);
                }
            }
        }
        private void CompleteAudit(int version, AuditReport report)
        {
            if (version != Volatile.Read(ref auditRunVersion))
            {
                return;
            }
            Interlocked.Exchange(ref auditBusy, 0);
            if (base.IsDisposed || runtimeShutdownBusy || auditScan == null || auditScan.IsDisposed || btnAuditCancel == null || btnAuditCancel.IsDisposed)
            {
                return;
            }
            btnAuditCancel.Visible = false;
            auditScan.Stop();
            SetAuditButtons(true);
            if (report == null)
            {
                lblAuditStatus.Text = Lang.T((auditCancelRequested || (gameMode != null && gameMode.IsActive)) ? "audit.cancelled" : "audit.failed");
                if (!auditRendered)
                {
                    ShowAuditIdle();
                    return;
                }
                auditScan.Visible = false;
                auditScroll.Visible = true;
                SetToolbarVisible(true);
            }
            else
            {
                lblAuditStatus.Text = "";
                RenderAudit(report);
            }
        }
        private void ReportAuditProgressForRun(int version, float ratio, string caption)
        {
            try
            {
                PostUiStateResult(delegate
                {
                    if (!base.IsDisposed && !runtimeShutdownBusy && auditBusy != 0 && !auditCancelRequested && version == Volatile.Read(ref auditRunVersion) && auditScan != null && !auditScan.IsDisposed)
                    {
                        auditScan.ReportProgress(ratio, caption);
                    }
                });
            }
            catch
            {
            }
        }
        private void SetAuditButtons(bool enabled)
        {
            btnAuditRun.Enabled = enabled;
            if (!enabled)
            {
                btnAuditFixAll.Enabled = false;
                btnAuditFixAll.Invalidate();
            }
        }
        private void RenderAudit(AuditReport report)
        {
            RenderAudit(report, false);
        }
        private void RenderAudit(AuditReport report, bool keepScroll)
        {
            Point autoScrollPosition = auditScroll.AutoScrollPosition;
            auditReport = report;
            auditScan.Stop();
            auditScan.Visible = false;
            btnAuditStart.Visible = false;
            auditScroll.Visible = true;
            SetToolbarVisible(true);
            auditScroll.SuspendLayout();
            auditScroll.AutoScrollPosition = Point.Empty;
            Control[] controlItems = new Control[auditScroll.Controls.Count];
            auditScroll.Controls.CopyTo(controlItems, 0);
            auditScroll.Controls.Clear();
            Control[] controlItems2 = controlItems;
            foreach (Control control in controlItems2)
            {
                control.Dispose();
            }
            int sy = 2;
            sy = RenderAuditGroup(Lang.T("audit.sec.capability"), report.Capability, sy);
            sy = RenderAuditGroup(Lang.T("audit.sec.machine"), report.Machine, sy);
            sy = RenderAuditGroup(Lang.T("audit.sec.persistent"), report.Persistent, sy);
            sy = RenderAuditGroup(Lang.T("audit.sec.verdicts"), report.Verdicts, sy);
            CardLabel(auditScroll, Lang.T("audit.footer"), 8, sy + 4, AuditContentWidth - 16, 34, 7.6f, false, Theme.Faint);
            auditScroll.ResumeLayout();
            auditScroll.PerformLayout();
            LayoutAuditViewport();
            auditScroll.AutoScrollPosition = (keepScroll ? new Point(0, -autoScrollPosition.Y) : Point.Empty);
            auditRendered = true;
        }
        private int RenderAuditGroup(string title, List<AuditRow> rows, int sy)
        {
            Section(auditScroll, title, 6, sy);
            sy += 26;
            Dictionary<string, AuditFix> dictionary = BuildAuditFixes();
            foreach (AuditRow row in rows)
            {
                AuditFix value = null;
                bool canFix = false;
                bool canRevert = false;
                if (row.FixKey != null && dictionary.TryGetValue(row.FixKey, out value))
                {
                    try
                    {
                        canFix = value.CanFix();
                        canRevert = !canFix && value.CanRevert();
                    }
                    catch
                    {
                    }
                }
                bool hasAction = canFix || canRevert;
                AuditFix boundFix = value;
                Action onClick = (hasAction ? ((Action)delegate
                {
                    OnAuditFixClick(boundFix);
                }) : null);
                string btnText = Lang.T(canFix ? (value.FixLabel ?? "audit.fix") : "audit.fix.revert");
                AuditRowCard auditRowCard = new AuditRowCard(row.Name, row.Value, row.Note ?? "", Lang.F("audit.evidence.format", SystemAudit.EvidenceText(row.Evidence)), row.Warn, hasAction, btnText, canFix, onClick, AuditContentWidth);
                auditRowCard.SetBounds(Theme.S(6), Theme.S(sy), Theme.S(AuditContentWidth), Theme.S(auditRowCard.LogicalHeight));
                auditRowCard.Name = "auditRow_" + (row.FixKey ?? "info");
                auditScroll.Controls.Add(auditRowCard);
                sy += auditRowCard.LogicalHeight + 8;
            }
            sy += 8;
            return sy;
        }
        private void ShowAuditMemoryCompressionOutcome(bool restore, bool done)
        {
            if (done)
            {
                PaviseDialog.Info(this, "PAVISE AUTO", Lang.T(restore ? "log.memcompress.6" : "audit.mem.enabled"));
            }
            else
            {
                PaviseDialog.Warn(this, "PAVISE AUTO", Lang.T("audit.mem.failed"));
            }
        }
        private static string IrqReasonText(string key)
        {
            if (!string.IsNullOrEmpty(key))
            {
                return Lang.T(key);
            }
            return "";
        }
        internal static string IrqResultText(GpuIrqResult r, out DlgKind kind)
        {
            kind = DlgKind.Info;
            string maskTextResult = ((r.Gpu == null) ? "—" : GpuIrqCheck.MaskText(r.Gpu.Seen));
            string irqcheckOutFailedText;
            switch (r.Outcome)
            {
            case GpuIrqOutcome.Failed:
                kind = DlgKind.Danger;
                irqcheckOutFailedText = Lang.F("irqcheck.out.failed", r.Detail);
                break;
            case GpuIrqOutcome.AwaitingReboot:
                kind = DlgKind.Warn;
                irqcheckOutFailedText = Lang.T("irqcheck.out.awaiting");
                break;
            case GpuIrqOutcome.NoEvidence:
                kind = DlgKind.Warn;
                irqcheckOutFailedText = Lang.F("irqcheck.out.noevidence", (r.Gpu == null) ? 0 : r.Gpu.Events, 300L);
                break;
            case GpuIrqOutcome.NoRegion:
                irqcheckOutFailedText = Lang.T("irqcheck.out.noregion");
                break;
            case GpuIrqOutcome.Restored:
                kind = DlgKind.Warn;
                irqcheckOutFailedText = Lang.T("irqcheck.out.restored") + ((r.Detail.Length > 0) ? (" · " + r.Detail) : "");
                break;
            case GpuIrqOutcome.NoTarget:
                irqcheckOutFailedText = Lang.T("irqcheck.reason.notarget");
                break;
            case GpuIrqOutcome.Clear:
                kind = DlgKind.Success;
                irqcheckOutFailedText = Lang.F("irqcheck.out.clear", maskTextResult, GpuIrqCheck.MaskText(r.Region));
                break;
            case GpuIrqOutcome.Scheduled:
                kind = DlgKind.Warn;
                irqcheckOutFailedText = Lang.F("irqcheck.out.scheduled", maskTextResult, GpuIrqCheck.MaskText(r.Region), GpuIrqCheck.MaskText(r.Target));
                break;
            case GpuIrqOutcome.Verified:
                kind = DlgKind.Success;
                irqcheckOutFailedText = Lang.F("irqcheck.out.verified", maskTextResult);
                break;
            case GpuIrqOutcome.RolledBack:
                kind = DlgKind.Danger;
                irqcheckOutFailedText = Lang.F("irqcheck.out.rolledback", r.Detail);
                break;
            case GpuIrqOutcome.Skipped:
                irqcheckOutFailedText = Lang.F("irqcheck.out.skipped", IrqReasonText(GpuIrqCheck.LoadState().Reason));
                break;
            default:
                irqcheckOutFailedText = Lang.T("irqcheck.out.cancelled");
                break;
            }
            if (r.Outcome == GpuIrqOutcome.Failed || r.Outcome == GpuIrqOutcome.AwaitingReboot || r.Outcome == GpuIrqOutcome.Cancelled)
            {
                return irqcheckOutFailedText;
            }
            if (r.Slow == null || r.Slow.Count == 0)
            {
                return irqcheckOutFailedText + "\r\n\r\n" + Lang.T("irqcheck.out.noslow");
            }
            StringBuilder stringBuilder = new StringBuilder(irqcheckOutFailedText);
            stringBuilder.Append("\r\n\r\n").Append(Lang.T("irqcheck.out.slow"));
            foreach (SlowDriver item in r.Slow)
            {
                stringBuilder.Append("\r\n· ").Append((item.Device.Length > 0) ? (item.Device + " (" + item.Driver + ")") : item.Driver).Append("  ")
                    .Append(Lang.F("irqcheck.slow.row", item.MaxUs.ToString("F0"), item.P99Us.ToString("F0")));
            }
            return stringBuilder.ToString();
        }
        // 显卡中断检查的前置条件 返回语言键 可以开始时返回 null
        private string IrqCheckBlockedKey()
        {
            if (!Native.IsElevated()) return "irqcheck.needadmin";
            if (gameMode.IsActive) return "irqcheck.ingame";
            if (GpuIrqCheck.AwaitingReboot(GpuIrqCheck.LoadState())) return "irqcheck.out.awaiting";
            return null;
        }
        // 采样并放置显卡中断 对话框和 MCP 共用 游戏开始即取消
        private GpuIrqResult ApplyIrqCheck(Func<bool> cancelled, Action<float> progress)
        {
            return GpuIrqCheck.Run(() => cancelled() || gameMode.IsActive, progress);
        }
        private GpuIrqResult RunIrqCheck()
        {
            string blocked = IrqCheckBlockedKey();
            if (blocked != null)
            {
                if (blocked == "irqcheck.out.awaiting") PaviseDialog.Info(this, Lang.T("nav.irq"), Lang.T(blocked));
                else PaviseDialog.Warn(this, Lang.T("nav.irq"), Lang.T(blocked));
                return null;
            }
            GpuIrqResult result;
            using (IrqCheckDialog irqCheckDialog = new IrqCheckDialog(ApplyIrqCheck))
            {
                irqCheckDialog.ShowDialog(this);
                result = irqCheckDialog.Result;
            }
            if (result == null)
            {
                return null;
            }
            DlgKind kind;
            string body = IrqResultText(result, out kind);
            switch (kind)
            {
            case DlgKind.Success:
                PaviseDialog.Success(this, Lang.T("irqcheck.dialog.title"), body);
                break;
            case DlgKind.Danger:
                PaviseDialog.Error(this, Lang.T("irqcheck.dialog.title"), body);
                break;
            case DlgKind.Warn:
                PaviseDialog.Warn(this, Lang.T("irqcheck.dialog.title"), body);
                break;
            default:
                PaviseDialog.Info(this, Lang.T("irqcheck.dialog.title"), body);
                break;
            }
            return result;
        }
    }
}
