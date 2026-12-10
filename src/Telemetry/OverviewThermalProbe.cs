using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;

namespace PaviseApp
{
    internal sealed class OverviewGpuSensors
    {
        internal string Id;
        internal string Vendor;
        internal int Index;
        internal string Name;
        internal double? TemperatureCelsius;
        internal double? DevicePowerWatts;
    }

    internal sealed class OverviewThermalSnapshot
    {
        internal double? CpuPackagePowerWatts;
        internal readonly List<OverviewGpuSensors> Gpus = new List<OverviewGpuSensors>();
    }

    // 只由概览和按需读取调用 每张卡的温度与功耗使用同一个驱动句柄
    internal sealed class OverviewThermalProbe : IDisposable
    {
        private EnergyMeter.Sample previousEnergy;
        private bool nvmlAttempted;
        private bool nvmlOpen;

        internal OverviewThermalSnapshot Sample()
        {
            var result = new OverviewThermalSnapshot();
            result.CpuPackagePowerWatts = SampleCpuPower();
            ReadNvidia(result.Gpus);
            return result;
        }

        internal void Reset() { previousEnergy = null; }

        public void Dispose()
        {
            Reset();
            if (!nvmlOpen) return;
            nvmlOpen = false;
            try { Nvml.Shutdown(); }
            catch { }
        }

        private double? SampleCpuPower()
        {
            EnergyMeter.Sample previous = previousEnergy;
            previousEnergy = null;
            try
            {
                if (!EnergyMeter.HasNamedPackageRail) return null;
                previousEnergy = EnergyMeter.Take();
                double watts = EnergyMeter.Watts(previous, previousEnergy, EnergyRail.Package);
                if (watts >= 0 && watts <= 1000) return watts;
            }
            catch { }
            return null;
        }

        private void ReadNvidia(List<OverviewGpuSensors> sensors)
        {
            try
            {
                if (!nvmlAttempted)
                {
                    nvmlAttempted = true;
                    nvmlOpen = Nvml.Init() == 0;
                }
                uint count;
                if (!nvmlOpen || Nvml.DeviceCount(out count) != 0 || count > 16) return;
                for (uint i = 0; i < count; i++)
                {
                    IntPtr gpu;
                    if (Nvml.DeviceByIndex(i, out gpu) != 0 || gpu == IntPtr.Zero) continue;
                    var reading = new OverviewGpuSensors { Id = "nvml:" + i.ToString(CultureInfo.InvariantCulture), Vendor = "NVIDIA", Index = (int)i };
                    uint value;
                    if (Nvml.DeviceTemperature(gpu, 0, out value) == 0 && value <= 150) reading.TemperatureCelsius = value;
                    // NVML 返回 GPU 及关联电路功耗 统一按设备功耗展示
                    if (Nvml.DevicePowerUsage(gpu, out value) == 0 && value <= 2000000) reading.DevicePowerWatts = value / 1000.0;
                    if (!reading.TemperatureCelsius.HasValue && !reading.DevicePowerWatts.HasValue) continue;
                    var name = new StringBuilder(96);
                    if (Nvml.DeviceName(gpu, name, (uint)name.Capacity) == 0) reading.Name = name.ToString().Trim();
                    sensors.Add(reading);
                }
            }
            catch { }
        }

        private static class Nvml
        {
            // 从系统目录加载驱动组件 不使用应用目录或 PATH
            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            [DllImport("nvml.dll", EntryPoint = "nvmlInit_v2", CallingConvention = CallingConvention.Cdecl)]
            internal static extern int Init();

            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            [DllImport("nvml.dll", EntryPoint = "nvmlShutdown", CallingConvention = CallingConvention.Cdecl)]
            internal static extern int Shutdown();

            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetCount_v2", CallingConvention = CallingConvention.Cdecl)]
            internal static extern int DeviceCount(out uint count);

            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetHandleByIndex_v2", CallingConvention = CallingConvention.Cdecl)]
            internal static extern int DeviceByIndex(uint index, out IntPtr gpu);

            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetTemperature", CallingConvention = CallingConvention.Cdecl)]
            internal static extern int DeviceTemperature(IntPtr gpu, uint sensor, out uint temperature);

            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetPowerUsage", CallingConvention = CallingConvention.Cdecl)]
            internal static extern int DevicePowerUsage(IntPtr gpu, out uint milliwatts);

            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetName", CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Ansi)]
            internal static extern int DeviceName(IntPtr gpu, StringBuilder name, uint capacity);
        }
    }
}
