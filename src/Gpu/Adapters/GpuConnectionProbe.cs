using System;
using System.Runtime.InteropServices;

namespace PaviseApp
{
    internal enum GpuDisplayRoute { Unknown, Discrete, Integrated, PortableIntegrated }

    internal sealed class GpuConnectionState
    {
        internal GpuDisplayRoute Route;
        internal string DisplayGpu = "";
        internal string DiscreteGpu = "";
    }

    internal static class GpuConnectionProbe
    {
        private const uint DisplayAttached = 1;
        private const uint DisplayPrimary = 4;
        private const uint DisplayMirroring = 8;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct DisplayDevice
        {
            internal uint Size;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
            internal string DeviceName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
            internal string DeviceString;
            internal uint StateFlags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
            internal string DeviceId;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
            internal string DeviceKey;
        }

        internal static GpuConnectionState Read(GpuAdapter[] adapters)
        {
            DeviceChassisKind chassis = DeviceChassis.Kind;
            bool portable = chassis == DeviceChassisKind.Laptop
                || (chassis != DeviceChassisKind.Desktop && Native.HasSystemBattery());
            return Build(adapters, PrimaryDisplayDevice(), portable);
        }

        internal static GpuConnectionState Build(GpuAdapter[] adapters, string primaryDevice, bool portable)
        {
            var state = new GpuConnectionState();
            if (adapters == null) return state;
            GpuAdapter display = null, discrete = null;
            foreach (GpuAdapter adapter in adapters)
            {
                if (adapter == null || !adapter.IntegratedKnown) continue;
                if (!adapter.Integrated && discrete == null) discrete = adapter;
                if (display == null && SameDevice(adapter.InstanceId, primaryDevice)) display = adapter;
            }
            if (discrete != null) state.DiscreteGpu = discrete.Name ?? "";
            if (display != null && discrete != null)
            {
                state.DisplayGpu = display.Name ?? "";
                state.Route = !display.Integrated ? GpuDisplayRoute.Discrete
                    : portable ? GpuDisplayRoute.PortableIntegrated : GpuDisplayRoute.Integrated;
            }
            return state;
        }

        internal static bool SameDevice(string instanceId, string displayDevice)
        {
            if (string.IsNullOrEmpty(instanceId) || string.IsNullOrEmpty(displayDevice)
                || !displayDevice.StartsWith("PCI\\", StringComparison.OrdinalIgnoreCase)) return false;
            int end = instanceId.LastIndexOf('\\');
            string hardware = end > 0 ? instanceId.Substring(0, end) : instanceId;
            return string.Equals(hardware, displayDevice.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
        }

        private static string PrimaryDisplayDevice()
        {
            for (uint index = 0; index < 256; index++)
            {
                DisplayDevice device = default(DisplayDevice);
                device.Size = (uint)Marshal.SizeOf(typeof(DisplayDevice));
                if (!EnumDisplayDevicesW(null, index, ref device, 0)) return null;
                if ((device.StateFlags & (DisplayAttached | DisplayPrimary)) == (DisplayAttached | DisplayPrimary)
                    && (device.StateFlags & DisplayMirroring) == 0) return device.DeviceId;
            }
            return null;
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool EnumDisplayDevicesW(string device, uint index, ref DisplayDevice displayDevice, uint flags);
    }
}
