using System;
using System.Collections.Generic;
using System.Threading;

namespace PaviseApp
{
    // 体检 启动 进度 取消 结果 单项修复或还原 一键修复
    internal partial class PanelForm
    {
        private const int McpFixWaitMs = 20000;

        // 最近一次由 MCP 发起的修复 只在界面线程读写
        private sealed class McpAuditFixJob
        {
            internal string Kind;
            internal DateTime StartedUtc;
            internal bool Done;
            internal readonly List<object> Items = new List<object>();
            internal readonly ManualResetEvent Finished = new ManualResetEvent(false);
        }

        private McpAuditFixJob mcpAuditFixJob;

        private IEnumerable<McpTool> McpCheckupTools()
        {
            yield return new McpTool("start_checkup",
                "Start a Pavise checkup (read-only sampling, about 120 seconds; it is cancelled automatically if a game starts). Returns immediately: poll get_checkup_status, "
                + "then read get_checkup_results.",
                null, false, args => OnUi(() => McpStartCheckup()));

            yield return new McpTool("get_checkup_status",
                "Checkup state: idle, running (sampling with progress 0-1), refreshing (results updating after a fix) or fixing, the status text, whether results exist, "
                + "and the outcome of the last fix started through MCP.",
                null, true, args => OnUi(() => McpCheckupStatus()));

            yield return new McpTool("cancel_checkup",
                "Cancel the running checkup. While a fix is running only the GPU interrupt sampling can be cancelled.",
                null, false, args => OnUi(() => McpCancelCheckup()));

            yield return new McpTool("get_checkup_results",
                "Latest checkup results grouped by section (capability, machine, persistent, verdicts): each row has name, value, note, evidence level, warning flag "
                + "and, when available, fixKey with the action Pavise offers (fix or restore). Also lists every fix key with canFix/canRestore and the fix-all count.",
                null, true, args => OnUi(() => McpCheckupResults()));

            yield return new McpTool("run_checkup_fix",
                "Run one checkup repair or restore. Keys: memcompress (enable memory compression, AuditMemoryCompression), gpuirq (sample GPU interrupts about 120 s and "
                + "move them off the game's reserved cores, or verify after reboot, AuditGpuIrq; not while a game runs), gpuirqrestore (restore Pavise's GPU IRQ placement, "
                + "AuditGpuIrqRestore), msi (set GPU MSISupported back to 1, needs reboot, AuditMsi), net (repair NetworkThrottlingIndex, AuditNetworkThrottle), "
                + "linkmetric (prefer wired route, AuditLinkMetric), fth (Fault Tolerant Heap exclusions, AuditFth). action fix or restore; omitted means fix when available, "
                + "otherwise restore. Needs administrator rights and checkup results. Waits up to 20 s; longer runs continue in the background (see get_checkup_status).",
                new McpSchema().Str("key", "Fix key.", true, new[] { "memcompress", "gpuirq", "gpuirqrestore", "msi", "net", "linkmetric", "fth" })
                    .Str("action", "fix or restore.", false, new[] { "fix", "restore" }), false,
                args => McpRunCheckupFix(args.Str("key"), args.StrOr("action", null)));

            yield return new McpTool("run_checkup_fix_all",
                "Run every checkup repair that currently applies (same as the Fix all button, without confirmation prompts). Restores are not included. "
                + "Waits up to 20 s; longer runs continue in the background (see get_checkup_status).",
                null, false, args => McpRunCheckupFixAll());
        }

        private Dictionary<string, object> McpStartCheckup()
        {
            if (runtimeShutdownBusy) throw new McpToolException("Pavise is closing");
            if (Volatile.Read(ref auditBusy) != 0) throw new McpToolException("A checkup or checkup fix is already running");
            StartAudit();
            if (Volatile.Read(ref auditBusy) == 0) throw new McpToolException("The checkup could not start");
            return McpMap("ok", true, "expectedSeconds", 120, "message", "Checkup started; poll get_checkup_status");
        }

        private string McpCheckupState()
        {
            int busy = Volatile.Read(ref auditBusy);
            if (busy == 0) return "idle";
            if (busy == AuditFixInProgress) return "fixing";
            return auditSamplingVersion == Volatile.Read(ref auditRunVersion) ? "running" : "refreshing";
        }

        private Dictionary<string, object> McpCheckupStatus()
        {
            string state = McpCheckupState();
            var status = McpMap("state", state, "cancelRequested", auditCancelRequested,
                "statusText", lblAuditStatus == null || lblAuditStatus.Text.Length == 0 ? null : lblAuditStatus.Text,
                "hasResults", auditReport != null);
            if (state == "running" && auditScan != null)
            {
                status["progress"] = Math.Round(auditScan.Progress, 3);
                status["caption"] = auditScan.Caption;
            }
            else if (state == "fixing" && auditFixProgress >= 0f)
            {
                status["progress"] = Math.Round(auditFixProgress, 3);
            }
            if (auditReport != null) status["measureOk"] = auditReport.MeasureOk;
            if (mcpAuditFixJob != null) status["lastFix"] = McpFixJobState(mcpAuditFixJob);
            return status;
        }

        private Dictionary<string, object> McpFixJobState(McpAuditFixJob job)
        {
            string state = job.Done ? "done" : Volatile.Read(ref auditBusy) == AuditFixInProgress ? "running" : "interrupted";
            return McpMap("kind", job.Kind, "state", state, "startedUtc", job.StartedUtc.ToString("o"), "items", new List<object>(job.Items));
        }

        private Dictionary<string, object> McpCancelCheckup()
        {
            string state = McpCheckupState();
            if (state == "running")
            {
                if (!auditCancelRequested) CancelAudit();
                return McpOk("Cancellation requested");
            }
            if (state == "fixing")
            {
                auditCancelRequested = true;
                return McpOk("Cancellation requested; only GPU interrupt sampling stops early");
            }
            throw new McpToolException("No checkup is running");
        }

        private Dictionary<string, object> McpCheckupResults()
        {
            AuditReport report = auditReport;
            if (report == null) throw new McpToolException("No checkup results yet; call start_checkup");
            Dictionary<string, AuditFix> fixes = CreateAuditFixes(false);
            var canFix = new Dictionary<string, bool>(StringComparer.Ordinal);
            var canRestore = new Dictionary<string, bool>(StringComparer.Ordinal);
            var actions = new List<object>();
            int fixAll = 0;
            foreach (KeyValuePair<string, AuditFix> pair in fixes)
            {
                bool fix = false, restore = false;
                try
                {
                    fix = pair.Value.CanFix();
                    restore = pair.Value.CanRevert();
                }
                catch
                {
                }
                canFix[pair.Key] = fix;
                canRestore[pair.Key] = restore;
                if (fix) fixAll++;
                actions.Add(McpMap("key", pair.Key, "canFix", fix, "canRestore", restore));
            }
            return McpMap(
                "state", McpCheckupState(),
                "measureOk", report.MeasureOk,
                "sections", McpMap(
                    "capability", McpAuditRows(report.Capability, canFix, canRestore),
                    "machine", McpAuditRows(report.Machine, canFix, canRestore),
                    "persistent", McpAuditRows(report.Persistent, canFix, canRestore),
                    "verdicts", McpAuditRows(report.Verdicts, canFix, canRestore)),
                "fixes", actions,
                "fixAllCount", fixAll);
        }

        // 行上的操作和界面一致 能修复时给修复 否则能还原时给还原
        private static List<object> McpAuditRows(List<AuditRow> rows, Dictionary<string, bool> canFix, Dictionary<string, bool> canRestore)
        {
            var list = new List<object>();
            foreach (AuditRow row in rows)
            {
                var item = McpMap("name", row.Name, "value", row.Value, "note", string.IsNullOrEmpty(row.Note) ? null : row.Note,
                    "evidence", SystemAudit.EvidenceText(row.Evidence), "warning", row.Warn);
                bool fix;
                if (row.FixKey != null && canFix.TryGetValue(row.FixKey, out fix))
                {
                    item["fixKey"] = row.FixKey;
                    item["action"] = fix ? "fix" : canRestore[row.FixKey] ? "restore" : null;
                }
                list.Add(item);
            }
            return list;
        }

        private string McpFixBlocked()
        {
            if (runtimeShutdownBusy || AuditFixUiClosing()) return "Pavise is closing";
            if (Volatile.Read(ref auditBusy) != 0) return "A checkup or checkup fix is already running";
            if (wipeBusy != 0) return "A data operation is running";
            if (!elevated) return "Pavise is not running as administrator";
            if (auditReport == null) return "No checkup results yet; call start_checkup first";
            return null;
        }

        private McpAuditFixJob McpBeginFixJob(string kind)
        {
            if (!TryBeginAuditFix(false)) throw new McpToolException(McpFixBlocked() ?? "The fix could not start");
            var job = new McpAuditFixJob { Kind = kind, StartedUtc = DateTime.UtcNow };
            mcpAuditFixJob = job;
            return job;
        }

        private void McpRecordFix(McpAuditFixJob job, string key, AuditFixOutcome outcome, bool restoring)
        {
            var item = McpMap("key", key, "action", restoring ? "restore" : "fix", "outcome", outcome.ToString().ToLowerInvariant());
            GpuIrqResult irq = auditIrqFix;
            if (key == "gpuirq" && irq != null)
            {
                DlgKind kind;
                item["detail"] = IrqResultText(irq, out kind);
            }
            job.Items.Add(item);
        }

        private static void McpFinishFix(McpAuditFixJob job)
        {
            job.Done = true;
            job.Finished.Set();
        }

        private Dictionary<string, object> McpRunCheckupFix(string key, string action)
        {
            McpAuditFixJob job = OnUi(() =>
            {
                string blocked = McpFixBlocked();
                if (blocked != null) throw new McpToolException(blocked);
                AuditFix fix;
                if (!CreateAuditFixes(false).TryGetValue(key, out fix)) throw new McpToolException("Unknown fix key");
                if ((key == "gpuirq" || key == "gpuirqrestore") && gameMode.IsActive) throw new McpToolException("Not allowed while a game is running");
                bool fixable = false, restorable = false;
                try
                {
                    fixable = fix.CanFix();
                    restorable = fix.CanRevert();
                }
                catch
                {
                }
                bool restoring;
                if (action == "fix")
                {
                    if (!fixable) throw new McpToolException("Nothing to fix for " + key);
                    restoring = false;
                }
                else if (action == "restore")
                {
                    if (!restorable) throw new McpToolException("Nothing to restore for " + key);
                    restoring = true;
                }
                else
                {
                    if (!fixable && !restorable) throw new McpToolException("No fix or restore is available for " + key);
                    restoring = !fixable;
                }
                if (!restoring && key == "gpuirq")
                {
                    string irqBlocked = IrqCheckBlockedKey();
                    if (irqBlocked != null) throw new McpToolException(Lang.T(irqBlocked));
                }
                McpAuditFixJob started = McpBeginFixJob("fix:" + key);
                RunAuditFixDirected(fix, restoring, AuditFixCompletion(delegate(AuditFixOutcome outcome, bool restored)
                {
                    McpRecordFix(started, key, outcome, restored);
                    McpFinishFix(started);
                }));
                return started;
            });
            return McpAwaitFix(job);
        }

        private Dictionary<string, object> McpRunCheckupFixAll()
        {
            McpAuditFixJob job = OnUi(() =>
            {
                string blocked = McpFixBlocked();
                if (blocked != null) throw new McpToolException(blocked);
                Dictionary<string, AuditFix> fixes = CreateAuditFixes(false);
                int count = 0;
                foreach (AuditFix fix in fixes.Values)
                {
                    try { if (fix.CanFix()) count++; }
                    catch { }
                }
                if (count == 0) throw new McpToolException("No checkup fix currently applies");
                McpAuditFixJob started = McpBeginFixJob("fix_all");
                RunAuditFixQueue(new Queue<KeyValuePair<string, AuditFix>>(fixes), 0, 0,
                    delegate(string key, AuditFixOutcome outcome, bool restoring)
                    {
                        if (outcome != AuditFixOutcome.Skipped) McpRecordFix(started, key, outcome, restoring);
                    },
                    delegate { McpFinishFix(started); });
                return started;
            });
            return McpAwaitFix(job);
        }

        private Dictionary<string, object> McpAwaitFix(McpAuditFixJob job)
        {
            bool finished = job.Finished.WaitOne(McpFixWaitMs);
            Dictionary<string, object> state = OnUi(() => McpFixJobState(job));
            state["message"] = finished
                ? "Done; results are refreshing, call get_checkup_results once get_checkup_status is idle"
                : "Still running in the background (GPU interrupt sampling takes about 120 s); poll get_checkup_status";
            return state;
        }
    }
}
