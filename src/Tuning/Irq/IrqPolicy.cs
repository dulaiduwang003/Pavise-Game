using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;

namespace PaviseApp
{
    internal enum IrqAssignmentBlock
    {
        None, InvalidDevice, MissingClass, UnsupportedType, ProcessorGroups, UnconfirmedTopology,
        MissingPdo, MissingResources, MultipleResources, SharedInterrupt,
        UnconfirmedInterrupt, MultipleMessages,
        MissingDriver, UnreadablePolicy, InvalidPolicy, ExternalPolicy, GpuPolicy
    }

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
                + "\r\n\r\n" + Lang.Format("修改中断策略可能影响输入延迟或设备性能。Pavise 会重启这台设备。{0}。",
                    "Changing interrupts may affect latency or performance. Pavise will restart this device. {0}.",
                    IrqPolicy.RestartEffect(Endpoint.Device.Kind, Restore))
                + (Restore ? "" : Lang.Text("无法立即重启时会自动恢复原值。", " Original settings are restored if the device cannot restart immediately."));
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
            return DeviceBlock(endpoint) == IrqAssignmentBlock.None && endpoint.Device.Kind == IrqDeviceKind.Display &&
                endpoint.Device.MessageLimit <= 1 && !string.IsNullOrWhiteSpace(endpoint.Image);
        }

        // Manual selection uses the present PCI instance and its exclusive PnP resource.
        // Resolving a .sys module is only needed for GPU interrupt automation.
        internal static bool CanManuallyAssign(IrqEndpoint endpoint)
        {
            return DeviceBlock(endpoint) == IrqAssignmentBlock.None && !endpoint.Device.IsPinned;
        }

        internal static IrqAssignmentBlock ManualBlock(IrqEndpoint endpoint)
        {
            if (endpoint != null && endpoint.Device != null && endpoint.Device.IsPinned) return IrqAssignmentBlock.ExternalPolicy;
            var block = DeviceBlock(endpoint);
            if (block == IrqAssignmentBlock.None && GpuIrqCheck.OwnsOrUnknown(endpoint.Id)) return IrqAssignmentBlock.GpuPolicy;
            return block;
        }

        private static IrqAssignmentBlock DeviceBlock(IrqEndpoint endpoint)
        {
            if (endpoint == null || endpoint.Device == null || !ValidId(endpoint.Id)) return IrqAssignmentBlock.InvalidDevice;
            var d = endpoint.Device;
            if (d.PciClassCode < 0 || string.IsNullOrWhiteSpace(d.ClassGuid)) return IrqAssignmentBlock.MissingClass;
            if (d.Kind == IrqDeviceKind.Unsupported) return IrqAssignmentBlock.UnsupportedType;
            if (CpuTopology.MultiGroup) return IrqAssignmentBlock.ProcessorGroups;
            if (string.IsNullOrEmpty(endpoint.Pdo)) return IrqAssignmentBlock.MissingPdo;
            if (endpoint.Lines > 1) return IrqAssignmentBlock.MultipleResources;
            if (endpoint.Lines != 1 || endpoint.Assigned == 0) return IrqAssignmentBlock.MissingResources;
            if (!endpoint.Exclusive) return IrqAssignmentBlock.SharedInterrupt;
            if (!endpoint.MsiMessages.HasValue) return IrqAssignmentBlock.UnconfirmedInterrupt;
            if (endpoint.MsiMessages > 1) return IrqAssignmentBlock.MultipleMessages;
            if (string.IsNullOrWhiteSpace(d.Service) || d.Service.IndexOf('\\') >= 0 || string.IsNullOrWhiteSpace(d.DriverVersion))
                return IrqAssignmentBlock.MissingDriver;
            if (!d.ConfigurationKnown) return IrqAssignmentBlock.UnreadablePolicy;
            if (d.Policy < 0 || d.Policy > 5 || (d.Policy == 4 && d.Mask == 0)) return IrqAssignmentBlock.InvalidPolicy;
            if (CpuTopology.AllMaskReconciled || !CpuTopology.TopologySourcesAgree) return IrqAssignmentBlock.UnconfirmedTopology;
            return IrqAssignmentBlock.None;
        }

        internal static string BlockText(IrqAssignmentBlock block, IrqEndpoint endpoint)
        {
            switch (block)
            {
                case IrqAssignmentBlock.None: return null;
                case IrqAssignmentBlock.InvalidDevice:
                    return Lang.Text("只读 · 仅支持能识别的 PCI 设备。", "Read-only · A valid PCI device is required.");
                case IrqAssignmentBlock.MissingClass:
                    return Lang.Text("只读 · 无法确认 PCI 设备类别。", "Read-only · Could not verify the PCI device class.");
                case IrqAssignmentBlock.UnsupportedType:
                    switch (endpoint.Device.PciClassCode >> 16)
                    {
                        case 0x01: return Lang.Text("只读 · 保护存储控制器，避免中断磁盘访问。", "Read-only · Storage controllers are protected to keep disks accessible.");
                        case 0x06: return Lang.Text("只读 · 保护 PCI 桥和根端口，避免断开下游设备。", "Read-only · PCI bridges and root ports are protected to keep devices connected.");
                    }
                    if (string.Equals(endpoint.Device.ClassGuid, "{4d36e97d-e325-11ce-bfc1-08002be10318}", StringComparison.OrdinalIgnoreCase))
                        return Lang.Text("只读 · 系统控制器的中断由 Windows 管理。", "Read-only · Windows manages this system controller’s interrupts.");
                    return Lang.Text("只读 · 此类设备不支持手动选核。", "Read-only · Manual selection is unavailable for this device type.");
                case IrqAssignmentBlock.ProcessorGroups:
                    return Lang.Text("只读 · 暂不支持多个处理器组。", "Read-only · Multiple processor groups are unsupported.");
                case IrqAssignmentBlock.UnconfirmedTopology:
                    return Lang.Text("只读 · 无法确认 CPU 核心布局。", "Read-only · Could not verify the CPU topology.");
                case IrqAssignmentBlock.MissingPdo:
                    return Lang.Text("只读 · 无法唯一识别设备的中断资源。", "Read-only · Could not identify the device’s interrupt resources.");
                case IrqAssignmentBlock.MissingResources:
                    return Lang.Text("只读 · 未读取到有效的中断资源。", "Read-only · No valid interrupt resource was found.");
                case IrqAssignmentBlock.MultipleResources:
                    return Lang.Format("只读 · 已分配 {0} 条中断资源，仅支持单条独占中断。", "Read-only · Found {0} interrupts. One exclusive interrupt is required.", endpoint.Lines);
                case IrqAssignmentBlock.SharedInterrupt:
                    return Lang.Text("只读 · 这条中断与其他设备共享。", "Read-only · Another device shares this interrupt.");
                case IrqAssignmentBlock.UnconfirmedInterrupt:
                    return Lang.Text("只读 · 无法确认该设备独占单条中断。", "Read-only · Could not verify a single exclusive interrupt.");
                case IrqAssignmentBlock.MultipleMessages:
                    return Lang.Format("只读 · 该设备已分配 {0} 条 MSI 消息，仅支持单条。", "Read-only · The device has {0} MSI messages. Only one is supported.", endpoint.MsiMessages);
                case IrqAssignmentBlock.MissingDriver:
                    return Lang.Text("只读 · 驱动服务或版本信息不完整。", "Read-only · The driver service or version is missing.");
                case IrqAssignmentBlock.UnreadablePolicy:
                    return Lang.Text("只读 · 无法完整读取当前中断策略。", "Read-only · Could not read the current interrupt policy.");
                case IrqAssignmentBlock.InvalidPolicy:
                    return Lang.Text("只读 · 当前中断策略或选核配置无效。", "Read-only · Invalid interrupt policy or CPU selection.");
                case IrqAssignmentBlock.ExternalPolicy:
                    return Lang.Text("只读 · 设备已有外部分配策略。", "Read-only · A policy is already configured outside Pavise.");
                case IrqAssignmentBlock.GpuPolicy:
                    return Lang.Text("只读 · GPU 中断策略已接管该设备，或策略状态未知。", "Read-only · GPU interrupt policy controls this device or its status is unknown.");
                default: throw new ArgumentOutOfRangeException("block");
            }
        }

        internal static string RestartEffect(IrqDeviceKind kind, bool restore)
        {
            switch (kind)
            {
                case IrqDeviceKind.Network:
                    return restore ? Lang.Text("恢复时会短暂断网", "Restore interrupts the connection")
                        : Lang.Text("应用时会短暂断网", "Apply interrupts the connection");
                case IrqDeviceKind.Display: return Lang.Text("屏幕可能短暂黑屏", "The screen may go blank briefly");
                case IrqDeviceKind.UsbHost: return Lang.Text("键鼠等 USB 设备会短暂断开", "USB devices may disconnect briefly");
                case IrqDeviceKind.Audio: return Lang.Text("声音和录音可能短暂中断", "Playback and recording may pause");
                case IrqDeviceKind.Video: return Lang.Text("视频采集可能短暂中断", "Video capture may pause briefly");
                case IrqDeviceKind.Port: return Lang.Text("端口通信可能短暂中断", "Port communication may pause");
                default: return Lang.Text("设备会短暂断开", "The device will disconnect briefly");
            }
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
            var block = ManualBlock(selected);
            if (block != IrqAssignmentBlock.None) throw new InvalidOperationException(BlockText(block, selected));
            if (!IrqAffinityEngine.SupportsExactMask(CpuTopology.MultiGroup, target, CpuTopology.AllMask)
                || target == CpuTopology.AllMask || IrqProcessorTimes.Count() != Environment.ProcessorCount)
                throw new InvalidOperationException(Lang.Text("设备或处理器拓扑不支持安全分配", "Unsafe device or processor topology"));
            if (backup != null || current.Policy == 4 || current.Policy < 0 || current.Policy > 5 ||
                current.Policy.GetValueOrDefault() != selected.Device.Policy || current.Mask.GetValueOrDefault() != selected.Device.Mask)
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
