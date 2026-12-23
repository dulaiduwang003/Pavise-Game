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
                "Query local interrupt devices, PnP instances, policies, Pavise assignments read back from the registry and the last device restart. No hardware changes.",
                null, true, args => McpInterruptDevices());
            yield return new McpTool("preview_interrupt_assignment",
                "Read-only preview of a manual CPU selection. For restore pass restore=true without CPUs. Show the exact device, change and device restart warning to the user before applying.",
                new McpSchema().Str("device_id", "Exact PCI instance.").IntList("cpus", "Distinct zero-based logical CPUs.", false)
                    .Bool("restore", "Preview recovery of this device's original values.", false), true, McpIrqPreview);
            foreach (string verb in new[] { "apply", "restore" })
            {
                bool restoring = verb == "restore";
                yield return new McpTool(verb + "_interrupt_assignment",
                    "Apply this exact " + verb + " preview after the user approved it in chat. Pavise writes and reads back the registry, then restarts only this device (brief disconnect) and never restarts the PC. "
                    + "Poll list_interrupt_devices for device_restart and assignment_state. A successful restart alone does not verify the interrupt allocation. Check for mismatch or unverified states.",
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
                var block = backup == null ? IrqPolicy.ManualBlock(d) : IrqAssignmentBlock.None;
                string state;
                try { state = PanelForm.IrqAssignmentState(d, backup); }
                catch (Exception) { state = "unreadable"; }
                items.Add(McpMap("device_id", d.Id, "name", d.Device.Name, "driver", d.Image, "service", d.Device.Service,
                    "driver_description", d.Device.DriverDescription, "display_name_mismatch", d.DifferentDisplayName,
                    "driver_version", d.Device.DriverVersion, "configuration_known", d.Device.ConfigurationKnown,
                    "policy", d.Device.ConfigurationKnown ? (int?)d.Device.Policy : null,
                    "policy_cpus", d.Device.IsPinned ? InterruptCpuSet.FormatMask(d.Device.Mask) : null,
                    "interrupt_resources", inventory.Map.Known ? (int?)d.Lines : null,
                    "msi_messages", d.MsiMessages, "interrupt_cpus", d.Assigned == 0 ? null : InterruptCpuSet.FormatMask(d.Assigned),
                    "multi_queue_risk", d.MultiMessageRisk, "backup", backup != null,
                    "read_only_reason", IrqPolicy.BlockText(block, d),
                    "assigned_cpus", backup != null ? InterruptCpuSet.FormatMask(backup.Target) : null, "assignment_state", state,
                    "eligible_for_preview", backup == null && block == IrqAssignmentBlock.None));
            }
            return McpMap("devices", items, "pending_ids", IrqPolicy.Store.PendingIds(), "resource_error", inventory.Map.Error,
                "device_restart", irqRestartState, "restarting", irqRestarting);
        }

        private object McpIrqPreview(McpArgs args)
        {
            bool restore = args.Has("restore") && args.Bool("restore");
            if (restore == args.Has("cpus")) throw new McpToolException("Provide either cpus or restore=true");
            var endpoint = IrqInventory.Read().Find(args.Str("device_id"));
            var plan = IrqPolicy.Preview(endpoint, restore ? 0 : IrqPolicy.Mask(args.IntList("cpus"), CpuTopology.AllMask), restore);
            return OnUi(() =>
            {
                if (irqConfirming || irqRestarting) throw new McpToolException("Device restart pending");
                irqPreview = plan;
                return McpMap("preview_token", plan.Token, "restore", restore, "device_id", endpoint.Id, "preview", plan.Describe(),
                    "device_restart", true);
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
                {
                    // 令牌只用一次 失败也作废
                    irqPreview = null;
                    throw new McpToolException("Preview missing, mismatched or expired");
                }
                ApplyIrqPlan(plan, () => generation == Volatile.Read(ref mcpGeneration));
                return McpMap("registry_verified", true, "device_restart", irqRestartState);
            });
        }
    }
}
