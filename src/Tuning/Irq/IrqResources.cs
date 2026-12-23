using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace PaviseApp
{
    // A translated vector is local to a processor. A vector alone or a service basename
    // cannot identify an interrupt source. Include resource owners outside the UI inventory.
    internal sealed class IrqResources
    {
        private const string Pnp = @"HARDWARE\RESOURCEMAP\PnP Manager\PnpManager";
        private const byte DeviceExclusive = 1;
        private const ushort InterruptMessage = 2;
        private readonly Dictionary<int, string> owners = new Dictionary<int, string>();
        private readonly Dictionary<string, int> lines = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, ulong> assigned = new Dictionary<string, ulong>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, bool> exclusiveInterruptIsMsi = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, int> msiCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        internal bool Known;
        internal string Error;

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
        private static extern int RegQueryValueEx(SafeRegistryHandle key, string name, IntPtr reserved,
            out uint type, [Out] byte[] data, ref int length);

        internal static IrqResources Read()
        {
            var map = new IrqResources();
            try
            {
                if (IntPtr.Size != 8 || CpuTopology.MultiGroup) throw new NotSupportedException("processor groups");
                using (var key = Registry.LocalMachine.OpenSubKey(Pnp))
                {
                    if (key == null) throw new IOException("PnP Manager");
                    // The ACPI HAL bus reserves vector ranges for its children. It is
                    // not itself a competing endpoint. Never skip an unidentified PDO.
                    string acpiBus = PresentDevices.PhysicalDeviceObject(@"ACPI_HAL\PNP0C08\0");
                    var bytes = new byte[65536];
                    foreach (string name in key.GetValueNames())
                    {
                        const string suffix = ".Translated";
                        if (!name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)) continue;
                        if (acpiBus != null && string.Equals(name, acpiBus + suffix, StringComparison.OrdinalIgnoreCase)) continue;
                        int length = bytes.Length;
                        uint type;
                        if (RegQueryValueEx(key.Handle, name, IntPtr.Zero, out type, bytes, ref length) != 0 ||
                            type != 8 || !map.Parse(name.Substring(0, name.Length - suffix.Length), bytes, length))
                            throw new InvalidDataException("CM_RESOURCE_LIST");
                    }
                    foreach (string pdo in map.exclusiveInterruptIsMsi.Keys)
                    {
                        if (map.lines[pdo] != 1) continue;
                        int length = bytes.Length;
                        uint type;
                        if (RegQueryValueEx(key.Handle, pdo + ".Raw", IntPtr.Zero, out type, bytes, ref length) != 0 || type != 8)
                            continue;
                        var count = map.ParseMsiMessages(pdo, bytes, length);
                        if (count.HasValue) map.msiCounts[pdo] = count.Value;
                    }
                }
                map.Known = map.owners.Count != 0;
                if (!map.Known) map.Error = "No translated interrupt resources";
            }
            catch (Exception error) { map.Error = error.GetType().Name + " " + error.Message; }
            return map;
        }

        // Windows x64, pack(4). Reject unfamiliar or truncated records, including
        // variable-length device-specific data outside the final descriptor.
        private static bool VisitInterrupts(byte[] bytes, int length, Func<int, bool> visit)
        {
            if (bytes == null || length > bytes.Length || length < 4) return false;
            uint lists = BitConverter.ToUInt32(bytes, 0);
            int offset = 4;
            for (uint list = 0; list < lists; list++)
            {
                if (length - offset < 16) return false;
                uint count = BitConverter.ToUInt32(bytes, offset + 12);
                offset += 16;
                if (count > (length - offset) / 20) return false;
                for (uint i = 0; i < count; i++, offset += 20)
                {
                    if (bytes[offset] == 5)
                    {
                        uint extra = BitConverter.ToUInt32(bytes, offset + 4);
                        if (i + 1 != count || extra > length - offset - 20) return false;
                        offset += (int)extra;
                        continue;
                    }
                    if (bytes[offset] == 2 && !visit(offset)) return false;
                }
            }
            return offset == length;
        }

        internal bool Parse(string pdo, byte[] bytes, int length)
        {
            if (string.IsNullOrEmpty(pdo)) return false;
            return VisitInterrupts(bytes, length, offset =>
            {
                int vector = BitConverter.ToInt32(bytes, offset + 8);
                ulong mask = BitConverter.ToUInt64(bytes, offset + 12);
                if (vector <= 0 || vector > ushort.MaxValue || mask == 0 || BitConverter.ToUInt16(bytes, offset + 6) != 0)
                    return false;
                int n;
                lines.TryGetValue(pdo, out n);
                lines[pdo] = n + 1;
                if (n == 0 && bytes[offset + 1] == DeviceExclusive)
                    exclusiveInterruptIsMsi[pdo] = (BitConverter.ToUInt16(bytes, offset + 2) & InterruptMessage) != 0;
                ulong prior;
                assigned.TryGetValue(pdo, out prior);
                assigned[pdo] = prior | mask;
                for (int cpu = 0; cpu < 64; cpu++)
                {
                    if ((mask & (1UL << cpu)) == 0) continue;
                    int key = (cpu << 16) | vector;
                    string previous;
                    owners[key] = owners.TryGetValue(key, out previous) && previous != pdo ? null : pdo;
                }
                return true;
            });
        }

        internal int? MsiMessages(string pdo)
        {
            int count;
            return Known && pdo != null && msiCounts.TryGetValue(pdo, out count) ? (int?)count : null;
        }

        internal int? ParseMsiMessages(string pdo, byte[] raw, int length)
        {
            bool msi;
            if (pdo == null || !exclusiveInterruptIsMsi.TryGetValue(pdo, out msi) || lines[pdo] != 1) return null;
            int? count = null;
            bool valid = VisitInterrupts(raw, length, offset =>
            {
                if (count.HasValue || raw[offset + 1] != DeviceExclusive ||
                    ((BitConverter.ToUInt16(raw, offset + 2) & InterruptMessage) != 0) != msi) return false;
                count = msi ? BitConverter.ToUInt16(raw, offset + 6) : 0;
                return !msi || count > 0;
            });
            return valid ? count : null;
        }

        internal string Owner(int key)
        {
            string id;
            return Known && owners.TryGetValue(key, out id) ? id : null;
        }

        internal int Lines(string pdo)
        {
            int n;
            return Known && pdo != null && lines.TryGetValue(pdo, out n) ? n : 0;
        }

        internal bool Exclusive(string pdo)
        {
            if (Lines(pdo) != 1) return false;
            ulong unclaimed = Assigned(pdo);
            foreach (var pair in owners)
                if (pair.Value == pdo) unclaimed &= ~(1UL << (pair.Key >> 16));
            return unclaimed == 0;
        }

        internal ulong Assigned(string pdo)
        {
            ulong value;
            return Known && pdo != null && assigned.TryGetValue(pdo, out value) ? value : 0;
        }
    }

    internal sealed class IrqEndpoint
    {
        internal IrqDevice Device;
        internal string Pdo, Image;
        internal bool UniqueService;
        internal bool Exclusive;
        internal int Lines;
        internal ulong Assigned;
        internal int? MsiMessages;
        internal bool MultiMessageRisk
        {
            get { return Lines > 1 || !MsiMessages.HasValue || MsiMessages > 1; }
        }
        internal string Id { get { return Device.InstanceId; } }
        internal bool DifferentDisplayName
        {
            get
            {
                return string.Equals(Device.ClassGuid, "{4d36e968-e325-11ce-bfc1-08002be10318}", StringComparison.OrdinalIgnoreCase)
                    && !string.IsNullOrWhiteSpace(Device.DriverDescription)
                    && !string.Equals(Device.Name, Device.DriverDescription, StringComparison.OrdinalIgnoreCase);
            }
        }
        internal string Description
        {
            get
            {
                return DifferentDisplayName
                    ? "PnP " + Device.Name + Lang.Text("  ·  驱动 ", "  ·  Driver ") + Device.DriverDescription
                    : Device.Name;
            }
        }

        internal bool Same(IrqEndpoint other)
        {
            return other != null && other.Id == Id && !string.IsNullOrEmpty(Pdo) && other.Pdo == Pdo
                && other.Device.Service == Device.Service && other.Image == Image && other.Device.Name == Device.Name
                && other.Device.DriverDescription == Device.DriverDescription && other.UniqueService == UniqueService
                && other.Device.ClassGuid == Device.ClassGuid && other.Device.DriverVersion == Device.DriverVersion
                && other.Lines == Lines && other.Assigned == Assigned && other.Exclusive == Exclusive
                && other.Device.PciClassCode == Device.PciClassCode && other.Device.MessageLimit == Device.MessageLimit
                && other.MsiMessages == MsiMessages
                && other.Device.ConfigurationKnown == Device.ConfigurationKnown && other.Device.Policy == Device.Policy
                && other.Device.Mask == Device.Mask;
        }
    }

    internal sealed class IrqInventory
    {
        internal readonly IrqResources Map;
        internal readonly List<IrqEndpoint> Devices = new List<IrqEndpoint>();
#if PAVISE_IRQ_CHECKS
        internal static Func<IrqInventory> ReadForChecks;
#endif

        internal IrqInventory(IrqResources map) { Map = map; }

        internal IrqEndpoint Find(string id)
        {
            return Devices.Find(x => string.Equals(x.Id, id, StringComparison.OrdinalIgnoreCase));
        }

        internal static IrqInventory Read()
        {
#if PAVISE_IRQ_CHECKS
            if (ReadForChecks != null) return ReadForChecks();
#endif
            var result = new IrqInventory(IrqResources.Read());
            foreach (var device in IrqDeviceInventory.Enumerate())
            {
                string pdo = PresentDevices.PhysicalDeviceObject(device.InstanceId);
                device.Name = PresentDevices.FriendlyName(device.InstanceId) ?? PresentDevices.DeviceDescription(device.InstanceId) ?? device.Name;
                var item = new IrqEndpoint { Device = device, Pdo = pdo, Lines = result.Map.Lines(pdo),
                    Assigned = result.Map.Assigned(pdo), Exclusive = result.Map.Exclusive(pdo),
                    MsiMessages = result.Map.MsiMessages(pdo), Image = "" };
                result.Devices.Add(item);
                if (string.IsNullOrWhiteSpace(device.Service) || device.Service.IndexOf('\\') >= 0) continue;
                try
                {
                    using (var service = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\" + device.Service))
                    {
                        if (service == null) continue;
                        string path = (service.GetValue("ImagePath") as string ?? "").Trim().Trim('"');
                        if (!path.EndsWith(".sys", StringComparison.OrdinalIgnoreCase)) continue;
                        item.Image = Path.GetFileName(path);
                        using (var instances = service.OpenSubKey("Enum"))
                            item.UniqueService = instances != null && object.Equals(instances.GetValue("Count"), 1)
                                && string.Equals(instances.GetValue("0") as string, item.Id, StringComparison.OrdinalIgnoreCase);
                    }
                }
                catch (Exception) { item.UniqueService = false; }
            }
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var duplicates = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var device in result.Devices)
                if (!string.IsNullOrEmpty(device.Pdo) && !seen.Add(device.Pdo)) duplicates.Add(device.Pdo);
            foreach (var device in result.Devices)
            {
                if (duplicates.Contains(device.Pdo))
                {
                    device.Exclusive = false;
                    device.Pdo = null;
                }
                if (device.UniqueService && (DriverDeviceResolver.IsFramework(device.Image) ||
                    result.Devices.Exists(d => d != device && string.Equals(d.Image, device.Image, StringComparison.OrdinalIgnoreCase))))
                    device.UniqueService = false;
            }
            return result;
        }
    }
}
