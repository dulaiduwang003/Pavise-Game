using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;

namespace PaviseApp
{
    internal partial class PanelForm
    {
        private IEnumerable<McpTool> McpInterruptTools()
        {
            yield return new McpTool("list_interrupt_devices",
                "Query local interrupt devices, PnP instances, policies and restore receipts. No trace or hardware changes.",
                null, true, args => McpInterruptDevices());
            yield return new McpTool("observe_interrupts",
                "Start a system ETW capture outside a game. Stops if a game starts. Poll get_interrupt_analysis.",
                new McpSchema().Int("seconds", "Window, 3 to 30 seconds.", false, 3, 30), false, args => OnUi(() =>
                {
                    StartIrqObservation(args.IntOr("seconds", 10), null, true);
                    return McpMap("job", irqJob, "running", true);
                }));
            yield return new McpTool("start_interrupt_benchmark",
                "Start an automatic fullscreen interrupt benchmark in the foreground outside a game. Compares ETW capture off and on under high CPU/GPU load for about two minutes. Esc cancels. Switching away invalidates results. Poll get_interrupt_analysis by job. No device changes.",
                new McpSchema().Bool("confirmed", "True only after the user consents to this foreground test.")
                    .Str("mode", "Optional. Defaults to comparison.", false, new[] { IrqBench.Mode }),
                false, args =>
                {
                    if (!args.Bool("confirmed")) throw new McpToolException("Foreground benchmark requires user confirmation");
                    return OnUi(() =>
                    {
                        StartIrqObservation(20, new IrqBench(), true);
                        return McpIrqResults(null);
                    });
                });
            yield return new McpTool("cancel_interrupt_observation", "Cancel a pending or running observation or benchmark and discard its data.",
                new McpSchema().Int("job", "Only cancel this job in the current Pavise session.", false, 1), false, args => OnUi(() =>
                {
                    CheckIrqJob(args);
                    if (irqObserving) irqCancel = true;
                    return McpMap("job", irqJob, "cancelling", irqObserving);
                }));
            yield return new McpTool("get_interrupt_analysis",
                "Latest CPU load and ETW ISR/DPC results by CPU, driver and device. For an interrupt benchmark, benchmark shows progress, dpc_bench contains the completed runs and the CPU distribution reflects the last ETW capture. A DPC module link does not prove hardware placement.",
                new McpSchema().Str("device_id", "Exact instance from list_interrupt_devices.", false)
                    .Int("job", "Only read this job in the current Pavise session.", false, 1),
                true, args => OnUi(() =>
                {
                    CheckIrqJob(args);
                    return McpIrqResults(args.StrOr("device_id", null));
                }));
            yield return new McpTool("preview_interrupt_assignment",
                "Read-only preview. Manual selection requires no observation. For restore pass restore=true without CPUs. Show the exact device, change and restart warning to the user.",
                new McpSchema().Str("device_id", "Exact PCI instance.").IntList("cpus", "Distinct zero-based logical CPUs.", false)
                    .Bool("restore", "Preview recovery of this device's original values.", false), true, McpIrqPreview);
            foreach (string verb in new[] { "apply", "restore" })
            {
                bool restoring = verb == "restore";
                yield return new McpTool(verb + "_interrupt_assignment",
                    "Request local interactive approval for this exact " + verb + " preview. Never reboots. Verify with another capture after restart.",
                    new McpSchema().Str("preview_token", "Single-use token, expires after 90 seconds.")
                        .Bool("confirmed", "True only after explicit user approval."), false, args => McpIrqCommit(args, restoring));
            }
        }

        private object McpInterruptDevices()
        {
            var inventory = IrqInventory.Read();
            var items = new List<object>();
            foreach (var d in inventory.Devices)
            {
                var backup = IrqPolicy.Store.Backup(d.Id);
                items.Add(McpMap("device_id", d.Id, "name", d.Device.Name, "driver", d.Image, "service", d.Device.Service,
                    "driver_description", d.Device.DriverDescription, "display_name_mismatch", d.DifferentDisplayName,
                    "driver_version", d.Device.DriverVersion, "configuration_known", d.Device.ConfigurationKnown,
                    "policy", d.Device.ConfigurationKnown ? (int?)d.Device.Policy : null,
                    "policy_cpus", d.Device.IsPinned ? InterruptCpuSet.FormatMask(d.Device.Mask) : null,
                    "interrupt_resources", inventory.Map.Known ? (int?)d.Lines : null,
                    "multi_queue_risk", d.Device.MultiMessageRisk || d.Lines > 1, "backup", backup != null,
                    "eligible_for_preview", backup == null && d.Device.Policy != 4 && IrqPolicy.CanManuallyAssign(d) &&
                        !GpuIrqCheck.OwnsOrUnknown(d.Id)));
            }
            return McpMap("devices", items, "observation_required_for_manual_assignment", false, "pending_ids", IrqPolicy.Store.PendingIds(), "resource_error", inventory.Map.Error);
        }

        private static object McpIrqCounts(IrqCounts counts, bool isr, bool dpc)
        {
            return McpMap("isr", isr ? (long?)counts.Isr : null, "dpc", dpc ? (long?)counts.Dpc : null,
                "isr_ms", isr ? (double?)IrqCounts.Milliseconds(counts.IsrTicks) : null,
                "dpc_ms", dpc ? (double?)IrqCounts.Milliseconds(counts.DpcTicks) : null,
                "max_dpc_us", dpc ? (double?)IrqCounts.Milliseconds(counts.MaxDpcTicks) * 1000 : null,
                "dpc_500us_or_more", dpc ? (long?)counts.LongDpc : null);
        }

        private void CheckIrqJob(McpArgs args)
        {
            if (args.Has("job") && args.Int("job") != irqJob)
                throw new McpToolException("Interrupt job is no longer current");
        }

        private object McpIrqResults(string id)
        {
            var report = irqObservation;
            var result = McpMap("job", irqJob, "running", irqObserving, "status", irqMessage, "complete", report != null && report.Complete);
            if (irqBenchState != null)
                result["benchmark"] = McpMap("name", IrqBench.Title, "foreground_required", true,
                    "state", irqObserving && irqCancel ? "cancelling" : irqBenchState,
                    "mode", IrqBench.Mode, "segment", irqBenchSegment, "segments", irqBenchSegments);
            if (report == null) return result;
            if (irqBench != null) result["dpc_bench"] = irqBench.Runs;
            result["source"] = irqBench == null ? "system" : IrqBench.Mode;
            result["seconds"] = report.Seconds;
            result["end_utc"] = report.FinishedUtc.ToString("o");
            result["events_lost"] = report.Trace.EventsLost;
            result["buffers_lost"] = report.Trace.BuffersLost;
            result["invalid_events"] = report.Grid.Invalid;
            result["invalid_durations"] = report.Grid.BadTimes;
            result["problem"] = report.Problem;
            result["resource_error"] = report.Inventory.Map.Error;
            var cores = new List<object>();
            var drivers = new List<object>();
            var devices = new List<object>();
            foreach (var pair in report.Grid.Drivers)
                drivers.Add(McpMap("driver", pair.Key, "counts", McpIrqCounts(IrqCounts.Sum(pair.Value), true, true)));
            IrqEvidence selected = null;
            foreach (var entry in report.Results)
            {
                var endpoint = entry.Endpoint;
                if (id != null && !string.Equals(endpoint.Id, id, StringComparison.OrdinalIgnoreCase)) continue;
                if (id != null) selected = entry;
                int recommendation = report.Suggest(entry);
                devices.Add(McpMap("device_id", endpoint.Id, "name", endpoint.Device.Name, "vectors", entry.Vectors,
                    "driver_description", endpoint.Device.DriverDescription, "display_name_mismatch", endpoint.DifferentDisplayName,
                    "isr_handlers", entry.Handlers, "dpc_driver_link", entry.DpcLinked ? endpoint.Image : null,
                    "counts", McpIrqCounts(entry.Totals, entry.Seen != 0, entry.DpcLinked), "limitation", entry.Limitation,
                    "suggested_cpu", recommendation < 0 ? null : (int?)recommendation,
                    "verification", report.Verify(endpoint, IrqPolicy.Store.Backup(endpoint.Id))));
            }
            if (id != null && selected == null) throw new McpToolException("Device was not in this observation");
            for (int i = 0; i < report.Load.Length; i++)
                cores.Add(McpMap("cpu", i, "load_percent", report.Load[i], "system", McpIrqCounts(report.Grid.Total[i], true, true),
                    "selection", selected == null ? null : McpIrqCounts(selected.Cores[i], selected.Seen != 0, selected.DpcLinked)));
            result["cores"] = cores;
            result["drivers"] = drivers;
            result["devices"] = devices;
            return result;
        }

        private object McpIrqPreview(McpArgs args)
        {
            bool restore = args.Has("restore") && args.Bool("restore");
            if (restore == args.Has("cpus")) throw new McpToolException("Provide either cpus or restore=true");
            var endpoint = IrqInventory.Read().Find(args.Str("device_id"));
            var plan = IrqPolicy.Preview(endpoint, restore ? 0 : IrqPolicy.Mask(args.IntList("cpus"), CpuTopology.AllMask), restore);
            return OnUi(() =>
            {
                if (irqConfirming) throw new McpToolException("Approval pending");
                irqPreview = plan;
                return McpMap("preview_token", plan.Token, "restore", restore, "device_id", endpoint.Id, "preview", plan.Describe(),
                    "restart_required", true, "local_confirmation_required", true);
            });
        }

        private object McpIrqCommit(McpArgs args, bool restoring)
        {
            if (!args.Bool("confirmed")) throw new McpToolException("Explicit user confirmation required");
            int generation = mcpInvokingGeneration ?? Volatile.Read(ref mcpGeneration);
            return OnUi(() =>
            {
                var plan = irqPreview;
                if (plan == null || plan.Restore != restoring || plan.Token != args.Str("preview_token") ||
                    Stopwatch.GetTimestamp() - plan.Created > 90 * Stopwatch.Frequency)
                    throw new McpToolException("Preview missing, mismatched or expired");
                ConfirmIrqPlan(plan, () => generation == Volatile.Read(ref mcpGeneration));
                return McpMap("registry_verified", true, "restart_required", true, "placement_verified", false);
            });
        }
    }
}
