using System;
using System.Collections.Generic;
using System.Management;
using System.Runtime.InteropServices;

namespace PaviseApp
{
    internal sealed class ThermalPowerSnapshot
    {
        internal double? CpuPackagePowerWatts;
        internal double? CpuTemperatureCelsius;
        internal double? GpuTemperatureCelsius;
        internal double? GpuBoardPowerWatts;
        internal bool GpuThrottled;
        internal bool GpuThermalThrottled;
        internal string GpuThrottleReasons;
    }

    internal sealed class OverviewThermalProbe : IDisposable
    {
        private const uint NvmlSensorGpu = 0u;
        private const ulong NvmlThrottleGpuIdle = 0x1uL;
        private const ulong NvmlThrottleApplicationsPerfSet = 0x2uL;
        private const ulong NvmlThrottleSwPowerCap = 0x4uL;
        private const ulong NvmlThrottleHwSlowdown = 0x8uL;
        private const ulong NvmlThrottleSyncBoost = 0x10uL;
        private const ulong NvmlThrottleSwThermSlowdown = 0x20uL;
        private const ulong NvmlThrottleHwThermSlowdown = 0x40uL;
        private const ulong NvmlThrottleHwPowerBrakeSlowdown = 0x80uL;
        private const ulong NvmlThrottleDisplayClockSet = 0x100uL;

        private EnergyMeter.Sample previousEnergy;
        private bool nvmlAttempted;
        private bool nvmlOpened;
        private bool acpiUnsupported;
        private bool vendorsResolved;
        private bool hasNvidiaAdapter;
        private bool hasAmdAdapter;
        private IntPtr[] nvGpuHandles;
        private bool nvGpuHandlesResolved;
        private bool disposed;

        private static class NvmlNative
        {
            [DllImport("nvml.dll", EntryPoint = "nvmlInit_v2")]
            internal static extern int Init();

            [DllImport("nvml.dll", EntryPoint = "nvmlShutdown")]
            internal static extern int Shutdown();

            [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetCount_v2")]
            internal static extern int DeviceCount(out uint count);

            [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetHandleByIndex_v2")]
            internal static extern int DeviceByIndex(uint index, out IntPtr device);

            [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetTemperature")]
            internal static extern int DeviceTemperature(IntPtr device, uint sensorType, out uint tempC);

            [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetPowerUsage")]
            internal static extern int DevicePowerUsage(IntPtr device, out uint milliwatts);

            [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetCurrentClocksThrottleReasons")]
            internal static extern int DeviceThrottleReasons(IntPtr device, out ulong reasons);
        }

        internal ThermalPowerSnapshot Sample()
        {
            if (disposed)
            {
                return new ThermalPowerSnapshot();
            }
            ThermalPowerSnapshot snapshot = new ThermalPowerSnapshot();
            SampleCpuPower(snapshot);
            SampleCpuAcpiTemperature(snapshot);
            SampleGpu(snapshot);
            return snapshot;
        }

        internal void Reset()
        {
            previousEnergy = null;
        }

        public void Dispose()
        {
            if (disposed)
            {
                return;
            }
            disposed = true;
            previousEnergy = null;
            if (nvmlOpened)
            {
                nvmlOpened = false;
                try { NvmlNative.Shutdown(); }
                catch { }
            }
        }

        private void EnsureVendors()
        {
            if (vendorsResolved)
            {
                return;
            }
            vendorsResolved = true;
            try
            {
                GpuAdapter[] adapters = GpuInventory.Adapters();
                if (adapters != null && adapters.Length > 0)
                {
                    foreach (GpuAdapter adapter in adapters)
                    {
                        if (adapter == null) continue;
                        if (adapter.Vendor == GpuVendor.Nvidia) hasNvidiaAdapter = true;
                        else if (adapter.Vendor == GpuVendor.Amd) hasAmdAdapter = true;
                    }
                    return;
                }
            }
            catch
            {
            }
            // 回退路径 仅在无法读取适配器列表时允许按需探测
            hasNvidiaAdapter = true;
            hasAmdAdapter = true;
        }

        private void SampleCpuPower(ThermalPowerSnapshot snapshot)
        {
            try
            {
                if (!EnergyMeter.Available)
                {
                    return;
                }
                EnergyMeter.Sample current = EnergyMeter.Take();
                if (current == null)
                {
                    return;
                }
                if (previousEnergy != null)
                {
                    double watts = EnergyMeter.Watts(previousEnergy, current, EnergyRail.Package);
                    if (watts >= 0.0 && watts <= 1000.0 && !double.IsNaN(watts) && !double.IsInfinity(watts))
                    {
                        snapshot.CpuPackagePowerWatts = watts;
                    }
                }
                previousEnergy = current;
            }
            catch
            {
            }
        }

        private void SampleCpuAcpiTemperature(ThermalPowerSnapshot snapshot)
        {
            if (acpiUnsupported)
            {
                return;
            }
            try
            {
                EnumerationOptions options = new EnumerationOptions();
                options.Timeout = TimeSpan.FromMilliseconds(500);
                options.ReturnImmediately = true;
                options.Rewindable = false;
                double best = double.NaN;
                using (ManagementObjectSearcher searcher = new ManagementObjectSearcher(
                    new ManagementScope("root\\WMI"),
                    new ObjectQuery("SELECT CurrentTemperature FROM MSAcpi_ThermalZoneTemperature"),
                    options))
                using (ManagementObjectCollection results = searcher.Get())
                {
                    foreach (ManagementBaseObject item in results)
                    {
                        using (item)
                        {
                            object raw = item["CurrentTemperature"];
                            if (raw == null) continue;
                            uint tenthsKelvin;
                            if (!uint.TryParse(raw.ToString(), out tenthsKelvin) || tenthsKelvin <= 2732u)
                            {
                                continue;
                            }
                            double celsius = ((double)tenthsKelvin - 2732.0) / 10.0;
                            if (celsius >= 5.0 && celsius <= 130.0 && (double.IsNaN(best) || celsius > best))
                            {
                                best = celsius;
                            }
                        }
                    }
                }
                if (!double.IsNaN(best))
                {
                    snapshot.CpuTemperatureCelsius = best;
                }
                else
                {
                    acpiUnsupported = true;
                }
            }
            catch (ManagementException ex)
            {
                if (ex.ErrorCode == ManagementStatus.NotSupported
                    || ex.ErrorCode == ManagementStatus.InvalidClass
                    || ex.ErrorCode == ManagementStatus.InvalidNamespace
                    || ex.ErrorCode == ManagementStatus.AccessDenied)
                {
                    acpiUnsupported = true;
                }
            }
            catch (UnauthorizedAccessException)
            {
                acpiUnsupported = true;
            }
            catch
            {
            }
        }

        private void SampleGpu(ThermalPowerSnapshot snapshot)
        {
            EnsureVendors();
            uint nvMask = 0u;
            ulong nvmlMask = 0uL;
            if (hasNvidiaAdapter)
            {
                SampleNvidiaNvApi(snapshot, out nvMask);
                SampleNvidiaNvml(snapshot, out nvmlMask);
            }
            if (hasAmdAdapter && (!snapshot.GpuTemperatureCelsius.HasValue || !snapshot.GpuBoardPowerWatts.HasValue))
            {
                double? adlxTemp;
                double? adlxPower;
                if (AdlxApi.TryGetGpuMetrics(out adlxTemp, out adlxPower))
                {
                    if (!snapshot.GpuTemperatureCelsius.HasValue && adlxTemp.HasValue)
                    {
                        snapshot.GpuTemperatureCelsius = adlxTemp.Value;
                    }
                    if (!snapshot.GpuBoardPowerWatts.HasValue && adlxPower.HasValue)
                    {
                        snapshot.GpuBoardPowerWatts = adlxPower.Value;
                    }
                }
            }
            bool thermalThrottled;
            string reasons = DecodeThrottleReasons(nvMask, nvmlMask, out thermalThrottled);
            snapshot.GpuThermalThrottled = thermalThrottled;
            if (!string.IsNullOrEmpty(reasons))
            {
                snapshot.GpuThrottled = true;
                snapshot.GpuThrottleReasons = reasons;
            }
        }

        private void SampleNvidiaNvApi(ThermalPowerSnapshot snapshot, out uint combinedMask)
        {
            combinedMask = 0u;
            if (!NvApi.Available)
            {
                return;
            }
            if (!nvGpuHandlesResolved)
            {
                nvGpuHandles = NvApi.EnumGpuHandles();
                nvGpuHandlesResolved = true;
            }
            if (nvGpuHandles == null || nvGpuHandles.Length == 0)
            {
                return;
            }
            bool anySuccess = false;
            double bestTemp = double.NaN;
            foreach (IntPtr gpu in nvGpuHandles)
            {
                if (gpu == IntPtr.Zero) continue;
                int celsius;
                if (NvApi.TryGetGpuTemperature(gpu, out celsius))
                {
                    anySuccess = true;
                    if (double.IsNaN(bestTemp) || celsius > bestTemp) bestTemp = celsius;
                }
                uint mask;
                if (NvApi.TryGetPerfDecrease(gpu, out mask))
                {
                    anySuccess = true;
                    combinedMask |= mask;
                }
            }
            if (!anySuccess)
            {
                nvGpuHandlesResolved = false;
                nvGpuHandles = null;
            }
            if (!double.IsNaN(bestTemp))
            {
                snapshot.GpuTemperatureCelsius = bestTemp;
            }
        }

        private void SampleNvidiaNvml(ThermalPowerSnapshot snapshot, out ulong combinedReasons)
        {
            combinedReasons = 0uL;
            if (!nvmlAttempted)
            {
                nvmlAttempted = true;
                try
                {
                    if (NvmlNative.Init() == 0)
                    {
                        nvmlOpened = true;
                    }
                }
                catch
                {
                    nvmlOpened = false;
                }
            }
            if (!nvmlOpened)
            {
                return;
            }
            try
            {
                uint count;
                if (NvmlNative.DeviceCount(out count) != 0 || count == 0u || count > 16u)
                {
                    return;
                }
                double maxTemp = double.NaN;
                double maxPower = double.NaN;
                for (uint i = 0u; i < count; i++)
                {
                    IntPtr device;
                    if (NvmlNative.DeviceByIndex(i, out device) != 0 || device == IntPtr.Zero)
                    {
                        continue;
                    }
                    uint temp;
                    if (NvmlNative.DeviceTemperature(device, NvmlSensorGpu, out temp) == 0 && temp <= 150u)
                    {
                        if (double.IsNaN(maxTemp) || temp > maxTemp) maxTemp = temp;
                    }
                    uint milliwatts;
                    if (NvmlNative.DevicePowerUsage(device, out milliwatts) == 0 && milliwatts <= 2000000u)
                    {
                        double watts = milliwatts / 1000.0;
                        if (double.IsNaN(maxPower) || watts > maxPower) maxPower = watts;
                    }
                    ulong reasons;
                    if (NvmlNative.DeviceThrottleReasons(device, out reasons) == 0)
                    {
                        combinedReasons |= reasons;
                    }
                }
                if (!double.IsNaN(maxTemp) && (!snapshot.GpuTemperatureCelsius.HasValue || maxTemp > snapshot.GpuTemperatureCelsius.Value))
                {
                    snapshot.GpuTemperatureCelsius = maxTemp;
                }
                if (!double.IsNaN(maxPower))
                {
                    snapshot.GpuBoardPowerWatts = maxPower;
                }
            }
            catch
            {
            }
        }

        internal static string DecodeThrottleReasons(uint nvMask, ulong nvmlReasons, out bool thermalThrottled)
        {
            thermalThrottled = false;
            List<string> list = new List<string>();
            if ((nvMask & NvApi.PerfDecreaseThermal) != 0u)
            {
                thermalThrottled = true;
                list.Add("thermal");
            }
            if ((nvMask & NvApi.PerfDecreasePower) != 0u) list.Add("power");
            if ((nvMask & NvApi.PerfDecreaseAcBatt) != 0u) list.Add("ac_battery");
            if ((nvMask & NvApi.PerfDecreaseApi) != 0u) list.Add("api");
            if ((nvMask & NvApi.PerfDecreaseInsufficientPower) != 0u) list.Add("insufficient_power");

            ulong activeNvml = nvmlReasons & ~(NvmlThrottleGpuIdle | NvmlThrottleApplicationsPerfSet | NvmlThrottleDisplayClockSet | NvmlThrottleSyncBoost);
            if ((activeNvml & NvmlThrottleHwThermSlowdown) != 0uL)
            {
                thermalThrottled = true;
                list.Add("hw_thermal");
            }
            if ((activeNvml & NvmlThrottleSwThermSlowdown) != 0uL)
            {
                thermalThrottled = true;
                list.Add("sw_thermal");
            }
            if ((activeNvml & NvmlThrottleHwSlowdown) != 0uL) list.Add("hw_slowdown");
            if ((activeNvml & NvmlThrottleHwPowerBrakeSlowdown) != 0uL) list.Add("hw_power_brake");
            if ((activeNvml & NvmlThrottleSwPowerCap) != 0uL) list.Add("sw_power_cap");
            return list.Count == 0 ? null : string.Join(",", list.ToArray());
        }
    }
}
