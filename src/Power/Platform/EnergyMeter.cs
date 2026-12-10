using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

namespace PaviseApp
{
    internal static class EnergyMeter
    {
        private struct DeviceInterfaceData
        {
            public int Size;

            public Guid InterfaceClassGuid;

            public int Flags;

            public IntPtr Reserved;
        }

        public sealed class Sample
        {
            internal readonly byte[] Raw;

            public int Channels
            {
                get
                {
                    if (Raw != null)
                    {
                        return Raw.Length / 16;
                    }
                    return 0;
                }
            }

            internal Sample(byte[] raw)
            {
                Raw = raw;
            }
        }

        private const uint DigcfPresent = 2u;

        private const uint DigcfDeviceInterface = 16u;

        private const uint GenericRead = 2147483648u;

        private const uint ShareReadWrite = 3u;

        private const uint OpenExisting = 3u;

        private const uint IoctlVersion = 2244608u;

        private const uint IoctlMetadataSize = 2244612u;

        private const uint IoctlMetadata = 2244616u;

        private const uint IoctlMeasurement = 2244620u;

        internal const int ChannelStride = 16;

        internal const double PicoWattHoursPerHundredNsToWatts = 0.036;

        private static readonly Guid DeviceEnergyMeter = new Guid("45BD8344-7ED6-49CF-A440-C276C933B053");

        private static readonly object sync = new object();

        private static bool probed;

        private static string devicePath;

        private static bool unreadable;

        private static string[] channelNames = new string[0];

        private static string[] rawChannelNames = new string[0];

        private static int[] railIndex = new int[4] { -1, -1, -1, -1 };

        public static bool Available
        {
            get
            {
                lock (sync)
                {
                    EnsureProbedLocked();
                    return devicePath != null && !unreadable && railIndex[0] >= 0;
                }
            }
        }

        internal static bool HasNamedPackageRail
        {
            get
            {
                lock (sync)
                {
                    EnsureProbedLocked();
                    int index = railIndex[(int)EnergyRail.Package];
                    if (devicePath == null || unreadable || index < 0 || index >= rawChannelNames.Length) return false;
                    return IsCpuPackageChannel(rawChannelNames[index]);
                }
            }
        }

        internal static bool IsCpuPackageChannel(string name)
        {
            // 只认可明确的处理器封装通道 裸 Package、SoC 及图形封装都不能代替 CPU
            string upper = (name ?? "").ToUpperInvariant();
            return (Has(upper, "PACKAGE") || Has(upper, "PKG"))
                && (Has(upper, "CPU") || Has(upper, "PROCESSOR") || Has(upper, "RAPL"))
                && !Has(upper, "GPU") && !Has(upper, "GRAPHIC") && !Has(upper, "SOC")
                && !Has(upper, "DRAM") && !Has(upper, "UNCORE");
        }

        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr SetupDiGetClassDevsW(ref Guid guid, IntPtr enumerator, IntPtr window, uint flags);

        [DllImport("setupapi.dll", SetLastError = true)]
        private static extern bool SetupDiEnumDeviceInterfaces(IntPtr set, IntPtr devInfo, ref Guid guid, uint index, ref DeviceInterfaceData data);

        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool SetupDiGetDeviceInterfaceDetailW(IntPtr set, ref DeviceInterfaceData data, IntPtr detail, int detailSize, out int required, IntPtr devInfoData);

        [DllImport("setupapi.dll")]
        private static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr CreateFileW(string path, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool DeviceIoControl(IntPtr handle, uint code, IntPtr inBuf, int inSize, IntPtr outBuf, int outSize, out int returned, IntPtr overlapped);

        [DllImport("kernel32.dll")]
        private static extern bool CloseHandle(IntPtr handle);

        public static string Describe()
        {
            lock (sync)
            {
                EnsureProbedLocked();
                return DescribeLocked();
            }
        }

        private static bool Has(string n, string token)
        {
            return n.IndexOf(token, StringComparison.Ordinal) >= 0;
        }

        internal static bool IsPerCore(string upper)
        {
            for (int iterationIndex = upper.IndexOf("CORE", StringComparison.Ordinal); iterationIndex >= 0; iterationIndex = upper.IndexOf("CORE", iterationIndex + 1, StringComparison.Ordinal))
            {
                int iterationIndexOffset = iterationIndex + 4;
                if (iterationIndexOffset < upper.Length && upper[iterationIndexOffset] >= '0' && upper[iterationIndexOffset] <= '9')
                {
                    return true;
                }
            }
            return false;
        }

        internal static int ClassifyRail(string name)
        {
            if (string.IsNullOrEmpty(name))
            {
                return -1;
            }
            string toUpperInvariantResult = name.ToUpperInvariant();
            if (Has(toUpperInvariantResult, "DRAM") || Has(toUpperInvariantResult, "MEMORY"))
            {
                return 1;
            }
            if (IsPerCore(toUpperInvariantResult))
            {
                return -1;
            }
            if (Has(toUpperInvariantResult, "PP0") || Has(toUpperInvariantResult, "CORE"))
            {
                return 2;
            }
            if (Has(toUpperInvariantResult, "PP1") || Has(toUpperInvariantResult, "_GT") || Has(toUpperInvariantResult, "IGPU"))
            {
                return 3;
            }
            if (Has(toUpperInvariantResult, "PKG") || Has(toUpperInvariantResult, "PACKAGE") || toUpperInvariantResult == "CPU" || toUpperInvariantResult.StartsWith("CPU_") || Has(toUpperInvariantResult, "SOC"))
            {
                return 0;
            }
            return -1;
        }

        internal static double WattsFrom(ulong energyBefore, ulong energyAfter, ulong timeBefore, ulong timeAfter)
        {
            if (energyAfter <= energyBefore || timeAfter <= timeBefore)
            {
                return -1.0;
            }
            return 0.036 * (double)(energyAfter - energyBefore) / (double)(timeAfter - timeBefore);
        }

        public static Sample Take()
        {
            lock (sync)
            {
                EnsureProbedLocked();
                if (devicePath == null || unreadable)
                {
                    return null;
                }
                IntPtr intPtr = CreateFileW(devicePath, GenericRead, ShareReadWrite, IntPtr.Zero, 3u, 0u, IntPtr.Zero);
                if (intPtr == new IntPtr(-1))
                {
                    return null;
                }
                try
                {
                    byte[] ioctlResult = Ioctl(intPtr, IoctlMeasurement, 4096);
                    return (ioctlResult == null || ioctlResult.Length < 16) ? null : new Sample(ioctlResult);
                }
                finally
                {
                    CloseHandle(intPtr);
                }
            }
        }

        public static double Watts(Sample before, Sample after, EnergyRail rail)
        {
            if (before == null || after == null)
            {
                return -1.0;
            }
            int wattsValue;
            lock (sync)
            {
                EnsureProbedLocked();
                wattsValue = railIndex[(int)rail];
            }
            if (wattsValue < 0)
            {
                return -1.0;
            }
            int scaledWattsValue = wattsValue * 16;
            if (scaledWattsValue + 16 > before.Raw.Length || scaledWattsValue + 16 > after.Raw.Length)
            {
                return -1.0;
            }
            return WattsFrom(BitConverter.ToUInt64(before.Raw, scaledWattsValue), BitConverter.ToUInt64(after.Raw, scaledWattsValue), BitConverter.ToUInt64(before.Raw, scaledWattsValue + 8), BitConverter.ToUInt64(after.Raw, scaledWattsValue + 8));
        }

        private static void EnsureProbedLocked()
        {
            if (probed)
            {
                return;
            }
            probed = true;
            try
            {
                ProbeLocked();
            }
            catch
            {
                unreadable = true;
                channelNames = new string[0];
            }
            try
            {
                Logger.Info(() => Lang.T("log.energymeter.1") + DescribeLocked());
            }
            catch
            {
            }
        }

        private static string DescribeLocked()
        {
            if (devicePath == null)
            {
                return Lang.T("t.energymeter.1");
            }
            if (unreadable)
            {
                return Lang.T("t.energymeter.3");
            }
            if (channelNames.Length == 0)
            {
                return Lang.T("t.energymeter.2") + ((rawChannelNames.Length > 0) ? (" [" + string.Join(", ", rawChannelNames) + "]") : "");
            }
            return string.Join(", ", channelNames);
        }

        private static void ProbeLocked()
        {
            Guid guid = DeviceEnergyMeter;
            IntPtr intPtr = SetupDiGetClassDevsW(ref guid, IntPtr.Zero, IntPtr.Zero, DigcfPresent | DigcfDeviceInterface);
            if (intPtr == IntPtr.Zero || intPtr == new IntPtr(-1))
            {
                return;
            }
            List<string> list = new List<string>();
            try
            {
                for (uint iterationIndex = 0u; iterationIndex < 256; iterationIndex++)
                {
                    DeviceInterfaceData data = default(DeviceInterfaceData);
                    data.Size = Marshal.SizeOf(typeof(DeviceInterfaceData));
                    if (!SetupDiEnumDeviceInterfaces(intPtr, IntPtr.Zero, ref guid, iterationIndex, ref data))
                    {
                        break;
                    }
                    int required;
                    SetupDiGetDeviceInterfaceDetailW(intPtr, ref data, IntPtr.Zero, 0, out required, IntPtr.Zero);
                    if (required <= 0)
                    {
                        continue;
                    }
                    IntPtr intPtr2 = Marshal.AllocHGlobal(required);
                    string ptrToStringUniResult = null;
                    try
                    {
                        Marshal.WriteInt32(intPtr2, (IntPtr.Size == 8) ? 8 : 6);
                        int required2;
                        if (SetupDiGetDeviceInterfaceDetailW(intPtr, ref data, intPtr2, required, out required2, IntPtr.Zero))
                        {
                            ptrToStringUniResult = Marshal.PtrToStringUni(new IntPtr(intPtr2.ToInt64() + 4));
                        }
                    }
                    finally
                    {
                        Marshal.FreeHGlobal(intPtr2);
                    }
                    if (ptrToStringUniResult == null)
                    {
                        continue;
                    }
                    devicePath = ptrToStringUniResult;
                    unreadable = false;
                    ReadChannelsLocked();
                    string[] rawChannelNamesSnapshot = rawChannelNames;
                    foreach (string item in rawChannelNamesSnapshot)
                    {
                        if (!list.Contains(item))
                        {
                            list.Add(item);
                        }
                    }
                    if (!unreadable && railIndex[0] >= 0)
                    {
                        return;
                    }
                }
            }
            finally
            {
                SetupDiDestroyDeviceInfoList(intPtr);
            }
            devicePath = null;
            channelNames = new string[0];
            rawChannelNames = list.ToArray();
            for (int j = 0; j < railIndex.Length; j++)
            {
                railIndex[j] = -1;
            }
        }

        private static void ReadChannelsLocked()
        {
            IntPtr intPtr = CreateFileW(devicePath, GenericRead, ShareReadWrite, IntPtr.Zero, 3u, 0u, IntPtr.Zero);
            if (intPtr == new IntPtr(-1))
            {
                unreadable = true;
                return;
            }
            try
            {
                byte[] ioctlResult = Ioctl(intPtr, IoctlVersion, 2);
                if (ioctlResult == null || ioctlResult.Length < 2)
                {
                    unreadable = true;
                    return;
                }
                byte[] ioctlResult2 = Ioctl(intPtr, IoctlMetadataSize, 8);
                if (ioctlResult2 == null || ioctlResult2.Length < 4)
                {
                    unreadable = true;
                    return;
                }
                long toInt64Result = ((ioctlResult2.Length >= 8) ? BitConverter.ToInt64(ioctlResult2, 0) : BitConverter.ToUInt32(ioctlResult2, 0));
                if (toInt64Result <= 0 || toInt64Result > 65536)
                {
                    unreadable = true;
                    return;
                }
                byte[] ioctlResult3 = Ioctl(intPtr, IoctlMetadata, (int)toInt64Result);
                if (ioctlResult3 == null)
                {
                    unreadable = true;
                    return;
                }
                ushort emiVersion = BitConverter.ToUInt16(ioctlResult, 0);
                List<string> orderedChannels = ParseMetadataChannels(emiVersion, ioctlResult3);
                List<string> recognizedChannels = new List<string>();
                for (int i = 0; i < railIndex.Length; i++)
                {
                    railIndex[i] = -1;
                }
                for (int channelIdx = 0; channelIdx < orderedChannels.Count; channelIdx++)
                {
                    string item = orderedChannels[channelIdx];
                    int classifyRailResult = ClassifyRail(item);
                    if (classifyRailResult >= 0)
                    {
                        recognizedChannels.Add(item);
                        if (railIndex[classifyRailResult] < 0)
                        {
                            // 使用未过滤的真实 EMI 通道序号索引测量数组
                            railIndex[classifyRailResult] = channelIdx;
                        }
                    }
                }
                rawChannelNames = orderedChannels.ToArray();
                channelNames = recognizedChannels.ToArray();
            }
            finally
            {
                CloseHandle(intPtr);
            }
        }

        internal static List<string> ParseMetadataChannels(ushort emiVersion, byte[] metadata)
        {
            List<string> channels = new List<string>();
            if (metadata == null || metadata.Length < 4)
            {
                return channels;
            }
            if (emiVersion == 1)
            {
                // EMI_METADATA_V1: MeasurementUnit(4) + HardwareOEM(32) + HardwareModel(32) + HardwareRevision(2) + MeteredHardwareNameSize(2) + MeteredHardwareName[]
                if (metadata.Length >= 72)
                {
                    int nameBytes = BitConverter.ToUInt16(metadata, 70);
                    int avail = Math.Min(nameBytes, metadata.Length - 72);
                    if (avail >= 2)
                    {
                        string name = System.Text.Encoding.Unicode.GetString(metadata, 72, avail - (avail % 2)).TrimEnd('\0').Trim();
                        if (name.Length > 0)
                        {
                            channels.Add(name);
                            return channels;
                        }
                    }
                }
                foreach (string fallback in Utf16Strings(metadata, 3))
                {
                    channels.Add(fallback);
                    break;
                }
                return channels;
            }
            if (emiVersion == 2 && metadata.Length >= 68)
            {
                // EMI_METADATA_V2: HardwareOEM(32) + HardwareModel(32) + HardwareRevision(2) + ChannelCount(2) + EMI_CHANNEL_V2[]
                int channelCount = BitConverter.ToUInt16(metadata, 66);
                int offset = 68;
                bool structuredValid = channelCount > 0;
                for (int i = 0; i < channelCount && structuredValid; i++)
                {
                    if (offset + 6 > metadata.Length)
                    {
                        structuredValid = false;
                        break;
                    }
                    int nameSize = BitConverter.ToUInt16(metadata, offset + 4);
                    if (nameSize <= 0 || offset + 6 + nameSize > metadata.Length)
                    {
                        structuredValid = false;
                        break;
                    }
                    int decodeLen = nameSize - (nameSize % 2);
                    string name = decodeLen > 0
                        ? System.Text.Encoding.Unicode.GetString(metadata, offset + 6, decodeLen).TrimEnd('\0').Trim()
                        : "";
                    channels.Add(name);
                    offset += 6 + nameSize;
                }
                if (structuredValid && channels.Count == channelCount)
                {
                    return channels;
                }
                channels.Clear();
            }
            // 未知版本回退 保留未过滤列表顺序
            foreach (string item in Utf16Strings(metadata, 3))
            {
                channels.Add(item);
            }
            return channels;
        }

        private static byte[] Ioctl(IntPtr handle, uint code, int outSize)
        {
            if (outSize <= 0 || outSize > 65536)
            {
                return null;
            }
            IntPtr intPtr = Marshal.AllocHGlobal(outSize);
            try
            {
                for (int i = 0; i < outSize; i++)
                {
                    Marshal.WriteByte(intPtr, i, 0);
                }
                int returned;
                if (!DeviceIoControl(handle, code, IntPtr.Zero, 0, intPtr, outSize, out returned, IntPtr.Zero))
                {
                    return null;
                }
                if (returned <= 0 || returned > outSize)
                {
                    returned = outSize;
                }
                byte[] rawBytes = new byte[returned];
                Marshal.Copy(intPtr, rawBytes, 0, returned);
                return rawBytes;
            }
            finally
            {
                Marshal.FreeHGlobal(intPtr);
            }
        }

        internal static List<string> Utf16Strings(byte[] blob, int minLength)
        {
            List<string> list = new List<string>();
            if (blob == null)
            {
                return list;
            }
            StringBuilder stringBuilder = new StringBuilder();
            for (int i = 0; i + 1 < blob.Length; i += 2)
            {
                char c = (char)(blob[i] | (blob[i + 1] << 8));
                if (c >= ' ' && c < '\u007f')
                {
                    stringBuilder.Append(c);
                    continue;
                }
                if (stringBuilder.Length >= minLength)
                {
                    list.Add(stringBuilder.ToString());
                }
                stringBuilder.Length = 0;
            }
            if (stringBuilder.Length >= minLength)
            {
                list.Add(stringBuilder.ToString());
            }
            return list;
        }
    }
}
