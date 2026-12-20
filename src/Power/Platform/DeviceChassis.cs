using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Management;
using System.Threading;

namespace PaviseApp
{
    internal enum DeviceChassisKind { Checking, Unknown, Laptop, Desktop }

    // 在界面线程之外读取一次机箱类型 电池 UPS 或 EPP 支持不能证明它是笔记本
    internal static class DeviceChassis
    {
        internal sealed class ChassisCache
        {
            private readonly object gate = new object();
            private readonly Func<int[]> probe;
            private readonly Func<long> now;
            private DeviceChassisKind? cached;
            private long retryAfter;

            internal ChassisCache(Func<int[]> probe, Func<long> now)
            {
                this.probe = probe;
                this.now = now;
            }

            internal DeviceChassisKind Read()
            {
                lock (gate)
                {
                    if (cached.HasValue) return cached.Value;
                    if (now() < retryAfter) return DeviceChassisKind.Unknown;
                    try
                    {
                        DeviceChassisKind kind = Classify(probe());
                        cached = kind;
                        return kind;
                    }
                    catch
                    {
                        retryAfter = now() + Stopwatch.Frequency * 5;
                        return DeviceChassisKind.Unknown;
                    }
                }
            }
        }

        private static readonly ChassisCache chassis = new ChassisCache(ReadChassisTypes, Stopwatch.GetTimestamp);
        private static int started;
        private static int deviceKind = (int)DeviceChassisKind.Checking;

        internal static DeviceChassisKind Kind
        {
#if PAVISE_SIMCPU
            get { return DeviceChassisKind.Laptop; }
        }
        private static DeviceChassisKind RealKind
        {
#endif
            get
            {
                if (Interlocked.CompareExchange(ref started, 1, 0) == 0)
                {
                    try { if (!ThreadPool.QueueUserWorkItem(delegate { ProbeDevice(); })) Volatile.Write(ref deviceKind, (int)DeviceChassisKind.Unknown); }
                    catch { Volatile.Write(ref deviceKind, (int)DeviceChassisKind.Unknown); }
                }
                return (DeviceChassisKind)Volatile.Read(ref deviceKind);
            }
        }

        internal static bool VerifiedLaptop
        {
            get { return Kind == DeviceChassisKind.Laptop; }
        }

        internal static DeviceChassisKind Classify(int[] chassisTypes)
        {
            if (chassisTypes == null || chassisTypes.Length == 0 || chassisTypes.Length > 32) return DeviceChassisKind.Unknown;
            bool portable = false, desktop = false;
            foreach (int type in chassisTypes)
            {
                if (type == 8 || type == 9 || type == 10 || type == 11 || type == 14 || type == 30 || type == 31 || type == 32) portable = true;
                else if ((type >= 3 && type <= 7) || type == 13 || (type >= 15 && type <= 29) || type == 33 || type == 34 || type == 35 || type == 36) desktop = true;
                // Other Unknown 和 Docking Station 不能确定设备类型
            }
            if (portable && !desktop) return DeviceChassisKind.Laptop;
            if (desktop && !portable) return DeviceChassisKind.Desktop;
            return DeviceChassisKind.Unknown;
        }

        private static int[] ReadChassisTypes()
        {
            var values = new List<int>();
            var options = new EnumerationOptions { Timeout = TimeSpan.FromSeconds(3), ReturnImmediately = false };
            using (var query = new ManagementObjectSearcher(new ManagementScope("root\\CIMV2"),
                new ObjectQuery("SELECT ChassisTypes FROM Win32_SystemEnclosure"), options))
            using (ManagementObjectCollection rows = query.Get())
                foreach (ManagementObject row in rows)
                {
                    using (row)
                    {
                        Array types = row["ChassisTypes"] as Array;
                        if (types == null || types.Length > 32) continue;
                        foreach (object type in types) values.Add(Convert.ToInt32(type));
                    }
                }
            return values.ToArray();
        }

        internal static DeviceChassisKind ReadChassisKind()
        {
            return chassis.Read();
        }

        private static void ProbeDevice()
        {
            Volatile.Write(ref deviceKind, (int)ReadChassisKind());
        }
    }
}
