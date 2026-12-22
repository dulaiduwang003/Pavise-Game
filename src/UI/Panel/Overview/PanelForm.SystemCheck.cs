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
            else if (Volatile.Read(ref auditBusy) != 0 && auditReport != null && auditSamplingVersion != Volatile.Read(ref auditRunVersion))
            {
                RenderAudit(auditReport);
                SetAuditButtons(false);
                lblAuditStatus.Text = PanelText("正在刷新检查结果…","Refreshing results…","Atualizando resultados…");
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
        private HashSet<string> auditWorkingKeys;

        private bool HasAuditWorkingKeys { get { return auditWorkingKeys != null && auditWorkingKeys.Count > 0; } }

        private bool AuditRefreshRunning()
        {
            return Volatile.Read(ref auditBusy) == 1 && auditSamplingVersion != Volatile.Read(ref auditRunVersion);
        }

        private void SyncAuditRowButtons()
        {
            if (auditScroll == null || auditScroll.IsDisposed) return;
            int busy = Volatile.Read(ref auditBusy);
            bool blocked = busy == AuditFixInProgress || (busy != 0 && !HasAuditWorkingKeys);
            foreach (Control control in auditScroll.Controls)
            {
                AuditRowCard card = control as AuditRowCard;
                if (card != null) card.SetButtonState(HasAuditWorkingKeys && auditWorkingKeys.Contains(card.FixKey ?? ""), blocked);
            }
        }

        private void CompleteAuditRefresh(int version, AuditReport report)
        {
            if (version != Volatile.Read(ref auditRunVersion))
            {
                return;
            }
            Interlocked.Exchange(ref auditBusy, 0);
            auditWorkingKeys = null;
            if (!base.IsDisposed && !runtimeShutdownBusy && auditScroll != null && !auditScroll.IsDisposed && lblAuditStatus != null && !lblAuditStatus.IsDisposed)
            {
                SetAuditButtons(true);
                if (report == null)
                {
                    if (auditReport != null) RenderAudit(auditReport, true);
                    auditStale = true;
                    SyncAuditDashboard();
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
            auditScanActive = false;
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
                auditStale = true;
                auditScan.Visible = false;
                auditScroll.Visible = true;
                SetToolbarVisible(true);
                LayoutAuditViewport();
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
            if (!ReferenceEquals(auditReport,report)) auditStale = false;
            auditReport = report;
            auditRating = report.Rate();
            auditScanActive = false;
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
            sy = RenderAuditGroup(Lang.T("audit.sec.machine"), report.Machine, sy);
            sy = RenderAuditGroup(Lang.T("audit.sec.persistent"), report.Persistent, sy);
            sy = RenderAuditGroup(Lang.T("audit.sec.verdicts"), report.Verdicts, sy);
            sy = RenderAuditGroup(Lang.T("audit.sec.capability"), report.Capability, sy);
            CardLabel(auditScroll, Lang.T("audit.footer"), 8, sy + 4, AuditContentWidth - 16, 34, 7.6f, false, Theme.Faint);
            auditScroll.ResumeLayout();
            auditScroll.PerformLayout();
            LayoutAuditViewport();
            auditScroll.AutoScrollPosition = (keepScroll ? new Point(0, -autoScrollPosition.Y) : Point.Empty);
            auditRendered = true;
            SyncAuditRowButtons();
        }
        private int RenderAuditGroup(string title, List<AuditRow> rows, int sy)
        {
            Section(auditScroll, title, 6, sy);
            sy += 26;
            Dictionary<string, AuditFix> dictionary = BuildAuditFixes();
            // Preserve source order inside each band without changing the report or MCP identifiers.
            var ordered = rows.FindAll(row => auditRating.Deductions.Contains(row));
            ordered.AddRange(rows.FindAll(row => !auditRating.Deductions.Contains(row)));
            foreach (AuditRow row in ordered)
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
                string boundKey = row.FixKey;
                bool boundRestore = canRevert;
                Action onClick = (hasAction ? ((Action)delegate
                {
                    OnAuditFixClick(boundKey, boundFix, boundRestore);
                }) : null);
                string btnText = Lang.T(canFix ? (value.FixLabel ?? "audit.fix") : "audit.fix.revert");
                bool deducted = auditRating.Score.HasValue && auditRating.Deductions.Contains(row);
                string evidence = (deducted ? "−" + AuditReport.PointsPerWarning + "   ·   " : "")
                    + Lang.F("audit.evidence.format", SystemAudit.EvidenceText(row.Evidence));
                AuditRowCard auditRowCard = new AuditRowCard(row.Name, row.Value, row.Note ?? "", evidence, row.Warn, hasAction, btnText, canFix, onClick, AuditContentWidth);
                auditRowCard.FixKey = row.FixKey;
                auditRowCard.Unverified = row.Evidence == SystemAudit.EvUnverified;
                auditRowCard.AccessibleName = row.Name + "  " + row.Value + "  " + evidence;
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

        private void ShowAuditAccessibilityOutcome(bool restore, bool done)
        {
            string title = Lang.T("t.legacypurge.14");
            if (!done)
            {
                PaviseDialog.Warn(this, title, PanelText("Windows 未能完成辅助功能热键调整。详情见日志。",
                    "Windows could not complete the accessibility shortcut change. See the log for details.",
                    "O Windows não concluiu a alteração dos atalhos de acessibilidade. Consulte o registro para saber mais."));
                return;
            }
            string message = restore
                ? PanelText("已还原原来的辅助功能设置。", "The original accessibility settings were restored.",
                    "As configurações originais de acessibilidade foram restauradas.")
                : PanelText("已关闭本次检测到的辅助功能热键，并通过回读核验。", "The detected accessibility shortcuts were turned off and the result was verified.",
                    "Os atalhos de acessibilidade detectados foram desativados e o resultado foi verificado.");
            PaviseDialog.Info(this, title, message);
        }
    }
}
