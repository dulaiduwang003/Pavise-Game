using System;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace PaviseApp
{
    internal sealed class FrameGenerationAvailability
    {
        internal readonly bool Available;

        internal readonly string ReasonKey;

        internal readonly string DetailKey;

        internal readonly string IntegratedGpuName;

        internal readonly string CpuName;

        internal FrameGenerationAvailability(bool available, string reasonKey, string detailKey, string integratedGpuName, string cpuName)
        {
            Available = available;
            ReasonKey = reasonKey ?? "";
            DetailKey = detailKey ?? "";
            IntegratedGpuName = integratedGpuName ?? "";
            CpuName = cpuName ?? "";
        }
    }

    internal static class FrameGenerationProbe
    {
        private const int MinSupportedOsBuild = 18362;

        // Intel F / KF / KS-F (含 Core i 和 Core Ultra) 以及常见无核显 HEDT/工作站系列
        private static readonly Regex IntelNoIgpuPattern = new Regex(
            @"(?:^|\b)(?:i[3579]-\d{4,5}K?F|Ultra\s+[3579]\s+\d{3}K?F|i[79]-\d{4,5}XE?)(?:\b|$)",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        // AMD Ryzen 7000/8000/9000 无核显 F 系列（如 7500F / 8400F / 8700F）
        private static readonly Regex AmdRyzenFPattern = new Regex(
            @"\bRyzen\s+[3579]\s+\d{4}F\b",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        // AMD Ryzen 1000/2000/3000/5000 桌面非 APU 型号（不含 G/GE/H/HS/HX/U 等带核显后缀）
        private static readonly Regex AmdLegacyDesktopNoIgpuPattern = new Regex(
            @"\bRyzen\s+[3579]\s+(?:1[2-9]\d{2}|2[3-7]\d{2}|3[1-9]\d{2}|5[5-9]\d{2})(?:X|XT|X3D)?\b",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static readonly object Sync = new object();

        private static volatile FrameGenerationAvailability cached;

#if PAVISE_SELFTEST
        internal static FrameGenerationAvailability AvailabilityOverrideForTest;
#endif

        internal static FrameGenerationAvailability Current()
        {
#if PAVISE_SELFTEST
            if (AvailabilityOverrideForTest != null)
            {
                return AvailabilityOverrideForTest;
            }
#endif
            FrameGenerationAvailability current = cached;
            if (current != null)
            {
                return current;
            }
            lock (Sync)
            {
                if (cached == null)
                {
                    cached = ProbeNow();
                }
                return cached;
            }
        }

        internal static FrameGenerationAvailability Refresh()
        {
            lock (Sync)
            {
                GpuInventory.Refresh();
                cached = ProbeNow();
                return cached;
            }
        }

        private static FrameGenerationAvailability ProbeNow()
        {
            GpuAdapter[] adapters = GpuInventory.Adapters();
            bool readFailed = GpuInventory.CachedReadFailed;
            string cpuName = ReadCpuName();
            int osBuild = Native.OsBuild();
            return Evaluate(adapters, readFailed, cpuName, osBuild);
        }

        internal static FrameGenerationAvailability Evaluate(GpuAdapter[] adapters, bool readFailed, string cpuName, int osBuild)
        {
            string normalizedCpu = (cpuName ?? "").Trim();
            if (osBuild > 0 && osBuild < MinSupportedOsBuild)
            {
                return new FrameGenerationAvailability(false, "lib.framegen.unavailable.os", "lib.framegen.unavailable.os.tip", "", normalizedCpu);
            }
            if (!readFailed && adapters != null)
            {
                foreach (GpuAdapter adapter in adapters)
                {
                    if (adapter != null && adapter.Integrated)
                    {
                        return new FrameGenerationAvailability(true, "", "", adapter.Name ?? "", normalizedCpu);
                    }
                }
            }
            if (CpuKnownWithoutIntegratedGpu(normalizedCpu))
            {
                return new FrameGenerationAvailability(false, "lib.framegen.unavailable.cpu", "lib.framegen.unavailable.cpu.tip", "", normalizedCpu);
            }
            return new FrameGenerationAvailability(false, "lib.framegen.unavailable.disabled", "lib.framegen.unavailable.disabled.tip", "", normalizedCpu);
        }

        internal static bool CpuKnownWithoutIntegratedGpu(string cpuName)
        {
            if (string.IsNullOrWhiteSpace(cpuName))
            {
                return false;
            }
            string upper = cpuName.ToUpperInvariant();
            if (upper.IndexOf("INTEL", StringComparison.Ordinal) >= 0)
            {
                if (upper.IndexOf("XEON", StringComparison.Ordinal) >= 0 && upper.IndexOf(" E-", StringComparison.Ordinal) < 0)
                {
                    return true;
                }
                if (IntelNoIgpuPattern.IsMatch(cpuName))
                {
                    return true;
                }
            }
            if (upper.IndexOf("AMD", StringComparison.Ordinal) >= 0 || upper.IndexOf("RYZEN", StringComparison.Ordinal) >= 0)
            {
                if (upper.IndexOf("THREADRIPPER", StringComparison.Ordinal) >= 0
                    || upper.IndexOf("EPYC", StringComparison.Ordinal) >= 0
                    || upper.IndexOf("FX-", StringComparison.Ordinal) >= 0)
                {
                    return true;
                }
                if (AmdRyzenFPattern.IsMatch(cpuName))
                {
                    return true;
                }
                if (upper.IndexOf("WITH RADEON", StringComparison.Ordinal) < 0
                    && AmdLegacyDesktopNoIgpuPattern.IsMatch(cpuName))
                {
                    return true;
                }
            }
            return false;
        }

        private static string ReadCpuName()
        {
            try
            {
                using (RegistryKey key = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0"))
                {
                    return key == null ? "" : ((key.GetValue("ProcessorNameString") as string) ?? "").Trim();
                }
            }
            catch
            {
                return "";
            }
        }
    }
}
