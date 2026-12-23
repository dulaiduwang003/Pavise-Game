using System;

namespace PaviseApp
{
    internal enum IrqDeviceKind { Unsupported, Display, Network, UsbHost, Audio, Video, Port }

    internal sealed class IrqDevice
    {
        public string InstanceId = "";

        public string Name = "";

        public string Service = "";

        public string Bus = "";

        public string ClassGuid = "";

        public string DriverVersion = "";
        internal string DriverDescription = "";

        public int Policy;

        public ulong Mask;

        internal bool ConfigurationKnown;

        internal int MessageLimit;
        internal int PciClassCode = -1;

        private bool InClass(string guid)
        {
            return string.Equals(ClassGuid, guid, StringComparison.OrdinalIgnoreCase);
        }

        internal IrqDeviceKind Kind
        {
            get
            {
                int category = PciClassCode >> 16, subclass = PciClassCode >> 8;
                if (category == 0x03 && InClass("{4d36e968-e325-11ce-bfc1-08002be10318}")) return IrqDeviceKind.Display;
                if ((category == 0x02 || category == 0x0d) && InClass("{4d36e972-e325-11ce-bfc1-08002be10318}"))
                    return IrqDeviceKind.Network;
                if ((PciClassCode == 0x0c0300 || PciClassCode == 0x0c0310 || PciClassCode == 0x0c0320 || PciClassCode == 0x0c0330)
                    && InClass("{36fc9e60-c465-11cf-8056-444553540000}")) return IrqDeviceKind.UsbHost;
                if (subclass == 0x0403 && InClass("{4d36e97d-e325-11ce-bfc1-08002be10318}") &&
                    string.Equals(Service, "HDAudBus", StringComparison.OrdinalIgnoreCase)) return IrqDeviceKind.Audio;
                if (InClass("{4d36e96c-e325-11ce-bfc1-08002be10318}"))
                {
                    if (subclass == 0x0401 || subclass == 0x0403) return IrqDeviceKind.Audio;
                    if (subclass == 0x0400) return IrqDeviceKind.Video;
                }
                if ((subclass == 0x0700 || subclass == 0x0701) && InClass("{4d36e978-e325-11ce-bfc1-08002be10318}"))
                    return IrqDeviceKind.Port;
                return IrqDeviceKind.Unsupported;
            }
        }

        public bool IsPinned
        {
            get
            {
                if (Policy == 4)
                {
                    return Mask != 0;
                }
                return false;
            }
        }
    }
}
