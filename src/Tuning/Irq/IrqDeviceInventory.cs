using System;
using System.Collections.Generic;
using System.Globalization;
using Microsoft.Win32;

namespace PaviseApp
{
    internal static class IrqDeviceInventory
    {
        private const string EnumRoot = "SYSTEM\\CurrentControlSet\\Enum\\";

        private const string AffSuffix = "\\Device Parameters\\Interrupt Management\\Affinity Policy";

        private const string IntrSuffix = "\\Device Parameters\\Interrupt Management";

        private const string MsiSuffix = "\\Device Parameters\\Interrupt Management\\MessageSignaledInterruptProperties";

        private const int MaxPerBus = 512;

        private static readonly string[] Buses = new string[4] { "PCI", "USB", "HDAUDIO", "ACPI" };

        public static List<IrqDevice> Enumerate()
        {
            List<IrqDevice> list = new List<IrqDevice>();
            string[] buses = Buses;
            foreach (string bus in buses)
            {
                try
                {
                    Walk(bus, list);
                }
                catch
                {
                }
            }
            return list;
        }

        private static void Walk(string bus, List<IrqDevice> list)
        {
            using (RegistryKey registryKey = Registry.LocalMachine.OpenSubKey(EnumRoot + bus))
            {
                if (registryKey == null)
                {
                    return;
                }
                int walkValue = 0;
                string[] subKeyNames = registryKey.GetSubKeyNames();
                foreach (string entryKey in subKeyNames)
                {
                    try
                    {
                        using (RegistryKey registryKey2 = registryKey.OpenSubKey(entryKey))
                        {
                            if (registryKey2 == null)
                            {
                                continue;
                            }
                            string[] subKeyNames2 = registryKey2.GetSubKeyNames();
                            foreach (string entryKey2 in subKeyNames2)
                            {
                                if (++walkValue > MaxPerBus)
                                {
                                    return;
                                }
                                AddDevice(bus + "\\" + entryKey + "\\" + entryKey2, bus, list, Read);
                            }
                        }
                    }
                    catch
                    {
                    }
                }
            }
        }

        internal static void AddDevice(string id, string bus, List<IrqDevice> list, Func<string, string, IrqDevice> read)
        {
            try
            {
                IrqDevice irqDevice = read(id, bus);
                if (irqDevice != null)
                {
                    list.Add(irqDevice);
                }
            }
            catch
            {
            }
        }

        private static IrqDevice Read(string instanceId, string bus)
        {
            using (RegistryKey registryKey = Registry.LocalMachine.OpenSubKey(EnumRoot + instanceId + IntrSuffix))
            {
                if (registryKey == null)
                {
                    return null;
                }
            }
            using (RegistryKey registryKey2 = Registry.LocalMachine.OpenSubKey(EnumRoot + instanceId + "\\Control"))
            {
                if (registryKey2 == null)
                {
                    return null;
                }
            }
            IrqDevice irqDevice = new IrqDevice();
            irqDevice.InstanceId = instanceId;
            irqDevice.Bus = bus;
            irqDevice.ClassGuid = ReadStr(instanceId, "ClassGUID");
            try
            {
                using (RegistryKey registryKey3 = Registry.LocalMachine.OpenSubKey(EnumRoot + instanceId))
                {
                    if (registryKey3 != null)
                    {
                        irqDevice.Name = (registryKey3.GetValue("FriendlyName") as string) ?? (registryKey3.GetValue("DeviceDesc") as string) ?? "";
                        int matchIndex = irqDevice.Name.LastIndexOf(';');
                        if (matchIndex >= 0 && matchIndex + 1 < irqDevice.Name.Length)
                        {
                            irqDevice.Name = irqDevice.Name.Substring(matchIndex + 1);
                        }
                        irqDevice.Service = (registryKey3.GetValue("Service") as string) ?? "";
                        if (bus == "PCI") irqDevice.PciClassCode = PciClassCode(registryKey3.GetValue("CompatibleIDs") as string[]);
                    }
                }
            }
            catch
            {
            }
            if (irqDevice.Name.Length == 0)
            {
                irqDevice.Name = DriverDeviceResolver.ShortId(instanceId);
            }
            try
            {
                string str = ReadStr(instanceId, "Driver");
                if (str.Length > 0)
                {
                    using (RegistryKey registryKey4 = Registry.LocalMachine.OpenSubKey("SYSTEM\\CurrentControlSet\\Control\\Class\\" + str))
                    {
                        if (registryKey4 != null)
                        {
                            irqDevice.DriverVersion = (registryKey4.GetValue("DriverVersion") as string) ?? "";
                            irqDevice.DriverDescription = (registryKey4.GetValue("DriverDesc") as string) ?? "";
                        }
                    }
                }
            }
            catch
            {
            }
            irqDevice.MessageLimit = ReadMessageLimit(instanceId);
            try
            {
                using (RegistryKey registryKey5 = Registry.LocalMachine.OpenSubKey(EnumRoot + instanceId + AffSuffix))
                {
                    irqDevice.ConfigurationKnown = true;
                    if (registryKey5 != null)
                    {
                        object value = registryKey5.GetValue("DevicePolicy");
                        if (value != null)
                        {
                            if (!(value is int))
                            {
                                irqDevice.ConfigurationKnown = false;
                            }
                            else
                            {
                                irqDevice.Policy = (int)value;
                            }
                        }
                        object value2 = registryKey5.GetValue("AssignmentSetOverride");
                        byte[] value2Offset = value2 as byte[];
                        if (value2 != null && (value2Offset == null || value2Offset.Length != 8))
                        {
                            irqDevice.ConfigurationKnown = false;
                        }
                        if (value2Offset != null)
                        {
                            irqDevice.Mask = IrqAffinityEngine.BytesToMask(value2Offset);
                        }
                        object value3 = registryKey5.GetValue("DevicePriority");
                        if (value3 != null && !(value3 is int))
                        {
                            irqDevice.ConfigurationKnown = false;
                        }
                    }
                }
            }
            catch
            {
                irqDevice.ConfigurationKnown = false;
            }
            return irqDevice;
        }

        private static string ReadStr(string instanceId, string name)
        {
            try
            {
                using (RegistryKey registryKey = Registry.LocalMachine.OpenSubKey(EnumRoot + instanceId))
                {
                    return (registryKey == null) ? "" : ((registryKey.GetValue(name) as string) ?? "");
                }
            }
            catch
            {
                return "";
            }
        }

        internal static int PciClassCode(string[] ids)
        {
            const string prefix = @"PCI\CC_";
            int code = -1, subclass = -1;
            if (ids == null) return -1;
            foreach (string id in ids)
            {
                if (id == null || !id.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;
                string value = id.Substring(prefix.Length);
                if (value.Length != 6 && value.Length != 4) continue;
                int parsed;
                if (!int.TryParse(value, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out parsed)) return -1;
                int current = value.Length == 6 ? parsed >> 8 : parsed;
                if (subclass >= 0 && current != subclass) return -1;
                subclass = current;
                if (value.Length == 4) continue;
                if (code >= 0 && code != parsed) return -1;
                code = parsed;
            }
            return code;
        }

        private static int ReadMessageLimit(string instanceId)
        {
            try
            {
                using (RegistryKey registryKey = Registry.LocalMachine.OpenSubKey(EnumRoot + instanceId + MsiSuffix))
                {
                    if (registryKey == null)
                    {
                        return 0;
                    }
                    object value = registryKey.GetValue("MessageNumberLimit");
                    if (value == null)
                    {
                        return 0;
                    }
                    return Convert.ToInt32(value);
                }
            }
            catch
            {
                return 0;
            }
        }
    }
}
