using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;

namespace PaviseApp
{
    internal sealed class IrqPlan
    {
        internal IrqEndpoint Endpoint;
        internal IrqBackup Backup;
        internal IrqPolicyValues Current;
        internal bool Restore;
        internal long Created;
        internal string Token = Guid.NewGuid().ToString("N");

        internal string Describe()
        {
            var target = Restore ? Backup.Original : IrqPolicyValues.Pin(Backup.Target);
            return Endpoint.Description + "\r\n" + Backup.Id + "\r\n" + Endpoint.Device.Service + "  " + Endpoint.Device.DriverVersion
                + "\r\n" + Describe(Current) + "  →  " + Describe(target)
                + "\r\n\r\n" + Lang.Text("将修改这台设备的中断策略，可能影响输入延迟或设备性能。应用后会重启这台设备让分配立即生效：设备会短暂断开，显卡黑屏几秒，网卡短暂断网，USB 控制器可能短暂失去键鼠。无法立即生效时会自动恢复原值。",
                    "Changes this device's interrupt policy. Input latency or device performance may be affected. When applied, Pavise restarts this device so the change takes effect at once. The device disconnects briefly: a GPU blacks out the screen for a few seconds, a network adapter drops the connection, and a USB controller can drop the keyboard and mouse for a moment. If the change cannot apply right away, the original settings are restored automatically.");
        }

        private static string Describe(IrqPolicyValues values)
        {
            string absent = Lang.Text("缺省", "absent");
            return "Policy " + (values.Policy.HasValue ? values.Policy.Value.ToString() : absent)
                + " / CPU " + (values.Mask.HasValue ? InterruptCpuSet.FormatMask(values.Mask.Value) : absent);
        }
    }

    internal static class IrqPolicy
    {
#if PAVISE_IRQ_CHECKS
        internal static IrqPolicyStore Store = new IrqPolicyStore();
#else
        internal static readonly IrqPolicyStore Store = new IrqPolicyStore();
#endif
        private const string GateName = @"Global\Pavise_DeviceInterruptPolicy_V1";

        internal static bool ValidId(string id)
        {
            if (string.IsNullOrEmpty(id) || id.Length > 256 || id.IndexOfAny(new[] { '/', '\0', ':', '.', '\r', '\n' }) >= 0) return false;
            string[] parts = id.Split('\\');
            return parts.Length == 3 && string.Equals(parts[0], "PCI", StringComparison.OrdinalIgnoreCase)
                && parts[1].StartsWith("VEN_", StringComparison.OrdinalIgnoreCase) && parts[2].Length > 0;
        }

        internal static bool CanAssign(IrqEndpoint endpoint)
        {
            return CanManuallyAssign(endpoint) && !string.IsNullOrWhiteSpace(endpoint.Image);
        }

        // Manual selection uses the present PCI instance and its exclusive PnP resource.
        // Resolving a .sys module is only needed for GPU interrupt automation.
        internal static bool CanManuallyAssign(IrqEndpoint endpoint)
        {
            if (endpoint == null || endpoint.Device == null || !endpoint.Exclusive || endpoint.Lines != 1 || endpoint.Assigned == 0 || string.IsNullOrEmpty(endpoint.Pdo)
                || !endpoint.Device.ConfigurationKnown || !ValidId(endpoint.Id) || endpoint.Device.MultiMessageRisk
                || string.IsNullOrWhiteSpace(endpoint.Device.Service) || endpoint.Device.Service.IndexOf('\\') >= 0
                || string.IsNullOrWhiteSpace(endpoint.Device.DriverVersion)
                || CpuTopology.MultiGroup || CpuTopology.AllMaskReconciled || !CpuTopology.TopologySourcesAgree) return false;
            var d = endpoint.Device;
            // A specified-CPU policy without a mask is not an unconfigured device.
            // Reject malformed policy values before offering a selection or recommendation.
            if (d.Policy < 0 || d.Policy > 5 || (d.Policy == 4 && d.Mask == 0)) return false;
            // Storage, bridges, virtual devices, unclassified controllers and multi-queue adapters are read-only.
            return string.Equals(d.ClassGuid, "{4d36e968-e325-11ce-bfc1-08002be10318}", StringComparison.OrdinalIgnoreCase)
                || string.Equals(d.ClassGuid, "{4d36e972-e325-11ce-bfc1-08002be10318}", StringComparison.OrdinalIgnoreCase)
                || (string.Equals(d.ClassGuid, "{36fc9e60-c465-11cf-8056-444553540000}", StringComparison.OrdinalIgnoreCase)
                    && string.Equals(d.Service, "USBXHCI", StringComparison.OrdinalIgnoreCase))
                || string.Equals(d.Service, "HDAudBus", StringComparison.OrdinalIgnoreCase);
        }

        internal static ulong Mask(IEnumerable<int> cpus, ulong all)
        {
            ulong mask = 0;
            foreach (int cpu in cpus)
            {
                if (cpu < 0 || cpu > 63 || (mask & (1UL << cpu)) != 0) throw new ArgumentException("Invalid or duplicate CPU");
                mask |= 1UL << cpu;
            }
            if (mask == all || !IrqAffinityEngine.SupportsExactMask(false, mask, all))
                throw new ArgumentException(Lang.Text("请选择有效的部分逻辑核", "Choose a nonempty subset of CPUs"));
            return mask;
        }

        internal static IrqPlan Preview(IrqEndpoint selected, ulong target, bool restore)
        {
            return BuildPreview(selected, target, restore, Store);
        }

        internal static IrqPlan BuildPreview(IrqEndpoint selected, ulong target, bool restore, IrqPolicyStore store)
        {
            if (selected == null || !ValidId(selected.Id)) throw new ArgumentException("Invalid PCI instance");
            var current = store.Read(selected.Id);
            var backup = store.Backup(selected.Id);
            var plan = new IrqPlan { Endpoint = selected, Current = current, Restore = restore, Created = Stopwatch.GetTimestamp() };
            if (restore)
            {
                if (backup == null || selected.Device.Service != backup.Service ||
                    (!current.Same(backup.Original) && !current.Same(IrqPolicyValues.Pin(backup.Target))))
                    throw new IOException(Lang.Text("没有匹配的备份，或配置已被外部更改", "No matching backup or an external change was detected"));
                plan.Backup = backup;
                return plan;
            }
            if (!CanManuallyAssign(selected) || !IrqAffinityEngine.SupportsExactMask(CpuTopology.MultiGroup, target, CpuTopology.AllMask)
                || target == CpuTopology.AllMask || IrqProcessorTimes.Count() != Environment.ProcessorCount)
                throw new InvalidOperationException(Lang.Text("设备或处理器拓扑不支持安全分配", "Unsafe device or processor topology"));
            if (backup != null || current.Policy == 4 || current.Policy < 0 || current.Policy > 5 ||
                current.Policy.GetValueOrDefault() != selected.Device.Policy || current.Mask.GetValueOrDefault() != selected.Device.Mask ||
                GpuIrqCheck.OwnsOrUnknown(selected.Id))
                throw new InvalidOperationException(Lang.Text("存在原有分配、备份或配置变化，请先核对", "Existing pin, receipt or configuration change"));
            string boot = BootSessionIdentity.Read();
            if (!BootSessionIdentity.Valid(boot)) throw new InvalidOperationException("Boot identity unavailable");
            plan.Backup = new IrqBackup { Id = selected.Id, Original = current, Boot = boot, Target = target,
                Service = selected.Device.Service, Version = selected.Device.DriverVersion };
            return plan;
        }

        internal static T Exclusive<T>(Func<T> work)
        {
            using (var mutex = new Mutex(false, GateName))
            {
                bool held;
                try { held = mutex.WaitOne(0); } catch (AbandonedMutexException) { held = true; }
                if (!held) throw new InvalidOperationException(Lang.Text("另一项中断操作正在进行", "Another interrupt change is in progress"));
                try { return work(); }
                finally { mutex.ReleaseMutex(); }
            }
        }

        internal static void Execute(IrqPlan plan, Func<bool> safe, Func<string, bool> confirm)
        {
            if (plan == null || !Native.IsElevated() || !safe()) throw new InvalidOperationException(Lang.Text(
                "请以管理员权限在对局和观测结束后操作", "Administrator required. Finish the game and observation first."));
            if (confirm == null || !confirm(plan.Describe())) throw new OperationCanceledException();
            Exclusive(delegate
            {
                var fresh = IrqInventory.Read().Find(plan.Endpoint.Id);
                if (fresh == null || !fresh.Same(plan.Endpoint)) throw new IOException(Lang.Text("设备已变化，请刷新", "Device changed. Refresh first."));
                var next = Preview(fresh, plan.Backup.Target, plan.Restore);
                if (!next.Current.Same(plan.Current) || next.Backup.Encode() != plan.Backup.Encode() ||
                    Stopwatch.GetTimestamp() - plan.Created > 90 * Stopwatch.Frequency || !safe())
                    throw new InvalidOperationException(Lang.Text("预览已失效，请重新确认", "Expired preview. Confirm again."));
                Store.Change(next.Backup, next.Restore);
                return true;
            });
        }
    }
}
