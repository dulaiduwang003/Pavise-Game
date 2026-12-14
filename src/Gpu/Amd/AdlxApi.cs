using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace PaviseApp
{
    internal static class AdlxApi
    {
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int FnInitialize(ulong version, out IntPtr system);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int FnTerminate();

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int FnIntProp(IntPtr self);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate uint FnUIntProp(IntPtr self);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int FnOutPtr(IntPtr self, out IntPtr value);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int FnGpuOutPtr(IntPtr self, IntPtr gpu, out IntPtr value);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int FnAtList(IntPtr self, uint location, out IntPtr item);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int FnOutByte(IntPtr self, out byte value);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int FnInByte(IntPtr self, byte value);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int FnOutInt(IntPtr self, out int value);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int FnInInt(IntPtr self, int value);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int FnOutRange(IntPtr self, out AdlxIntRange range);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int FnQueryIface(IntPtr self, [MarshalAs(UnmanagedType.LPWStr)] string interfaceId, out IntPtr value);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int FnGpuOutByte(IntPtr self, IntPtr gpu, out byte value);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int FnOutUInt(IntPtr self, out uint value);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int FnOutDouble(IntPtr self, out double value);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int FnOutTwoRanges(IntPtr self, out AdlxIntRange first, out AdlxIntRange second);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int FnInPtr(IntPtr self, IntPtr value);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int FnInPtrOutInt(IntPtr self, IntPtr value, out int result);

        private const ulong FullVersion = 281496451547260uL;

        // 只搜 System32 驱动把 amdadlx64.dll 装在那里 程序目录可能被普通权限进程写入
        private const uint LoadSearchFlags = 0x800u;

        public const int GpuTypeIntegrated = 1;

        public const int GpuTypeDiscrete = 2;

        private const int SysSlotGetGpus = 1;

        private const int SysSlotGet3DServices = 7;

        private const int IfaceSlotRelease = 1;

        private const int IfaceSlotQuery = 2;

        private const int ListSlotBegin = 5;

        private const int ListSlotEnd = 6;

        private const int GpuListSlotAt = 11;

        private const int GpuSlotVendorId = 3;

        private const int GpuSlotType = 5;

        private const int GpuSlotName = 7;

        private const int GpuSlotPnp = 9;

        private const int Gpu3SlotMicroArchitecture = 35;

        private const int SysSlotGetTuningServices = 8;

        private const int SvcSlotRsr = 14;


        private const int Svc1SlotAfmf = 17;

        private const int RsrSlotSetEnabled = 5;

        private const int RsrSlotGetSharpness = 7;

        private const int RsrSlotSetSharpness = 8;

        private const int TuneSlotIsSupportedManualPower = 11;

        private const int TuneSlotGetManualPower = 17;

        private const string ManualPowerIid = "IADLXManualPowerTuning";

        private const int TuneSlotIsSupportedManualGfx = 8;

        private const int TuneSlotGetManualGfx = 14;

        private const string ManualGfx2Iid = "IADLXManualGraphicsTuning2";

        private const int Gfx2SlotGetMinRange = 3;

        private const int Gfx2SlotGetMin = 4;

        private const int Gfx2SlotSetMin = 5;

        private const int Gfx2SlotGetMax = 7;

        private const int PowerSlotGetRange = 3;

        private const int PowerSlotGetLimit = 4;

        private const int PowerSlotSetLimit = 5;

        private const string Services1Iid = "IADLX3DSettingsServices1";

        private const int FeatSlotIsSupported = 3;

        private const int FeatSlotIsEnabled = 4;

        private const int ToggleSlotSetEnabled = 5;

        private const int SysSlotGetPerformanceMonitoring = 9;

        private const int GpuSlotTotalVram = 11;

        private const int TuneSlotIsSupportedManualVram = 9;
        private const int TuneSlotIsSupportedManualFan = 10;
        private const int TuneSlotGetManualVram = 15;
        private const int TuneSlotGetManualFan = 16;

        private const string ManualGfx21Iid = "IADLXManualGraphicsTuning2_1";
        private const int Gfx2SlotGetMaxRange = 6;
        private const int Gfx2SlotSetMax = 8;
        private const int Gfx21SlotGetMinDefault = 12;
        private const int Gfx21SlotGetMaxDefault = 13;
        private const int Gfx2SlotGetVoltageRange = 9;
        private const int Gfx2SlotGetVoltage = 10;
        private const int Gfx2SlotSetVoltage = 11;
        private const int Gfx21SlotGetVoltageDefault = 14;

        private const string ManualVram2Iid = "IADLXManualVRAMTuning2";
        private const string ManualVram21Iid = "IADLXManualVRAMTuning2_1";
        private const int Vram2SlotGetMaxRange = 7;
        private const int Vram2SlotGetMax = 8;
        private const int Vram2SlotSetMax = 9;
        private const int Vram21SlotGetMaxDefault = 10;

        private const string ManualFanIid = "IADLXManualFanTuning";
        private const string ManualFan1Iid = "IADLXManualFanTuning1";
        private const int FanSlotGetRanges = 3;
        private const int FanSlotGetStates = 4;
        private const int FanSlotGetEmptyStates = 5;
        private const int FanSlotIsValidStates = 6;
        private const int FanSlotSetStates = 7;
        private const int Fan1SlotGetDefaultStates = 23;

        private const int FanListSlotAt = 11;

        private const int FanStateSlotGetSpeed = 3;
        private const int FanStateSlotSetSpeed = 4;
        private const int FanStateSlotGetTemp = 5;
        private const int FanStateSlotSetTemp = 6;

        private const int PerfSlotGetCurrentGpuMetrics = 18;

        private const int MetricSlotUsage = 4;
        private const int MetricSlotClock = 5;
        private const int MetricSlotVramClock = 6;
        private const int MetricSlotTemp = 7;
        private const int MetricSlotPower = 9;
        private const int MetricSlotBoardPower = 10;
        private const int MetricSlotFanRpm = 11;
        private const int MetricSlotVram = 12;
        private const int MetricSlotVoltage = 13;




        private static readonly object lk = new object();

        private static int state;

        private static IntPtr system;

        private static FnTerminate terminate;

        public static bool Available
        {
            get
            {
                lock (lk)
                {
                    if (state != 0)
                    {
                        return state > 0;
                    }
                    state = (Probe() ? 1 : (-1));
                    return state > 0;
                }
            }
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr LoadLibraryExW(string name, IntPtr reserved, uint flags);

        [DllImport("kernel32.dll", CharSet = CharSet.Ansi, SetLastError = true)]
        private static extern IntPtr GetProcAddress(IntPtr module, string name);

        public static bool Succeeded(int result)
        {
            if (result >= 0)
            {
                return result <= 2;
            }
            return false;
        }

        private static bool Probe()
        {
            try
            {
                IntPtr intPtr = LoadLibraryExW("amdadlx64.dll", IntPtr.Zero, LoadSearchFlags);
                if (intPtr == IntPtr.Zero)
                {
                    return false;
                }
                IntPtr procAddress = GetProcAddress(intPtr, "ADLXInitialize");
                IntPtr procAddress2 = GetProcAddress(intPtr, "ADLXTerminate");
                if (procAddress == IntPtr.Zero || procAddress2 == IntPtr.Zero)
                {
                    return false;
                }
                FnInitialize fnInitialize = (FnInitialize)Marshal.GetDelegateForFunctionPointer(procAddress, typeof(FnInitialize));
                terminate = (FnTerminate)Marshal.GetDelegateForFunctionPointer(procAddress2, typeof(FnTerminate));
                IntPtr intPtr2;
                int fnInitializeResult = fnInitialize(FullVersion, out intPtr2);
                if (!Succeeded(fnInitializeResult) || intPtr2 == IntPtr.Zero)
                {
                    Logger.Info(() => Lang.T("log.adlxapi.1") + fnInitializeResult + Lang.T("log.adlxapi.2"));
                    return false;
                }
                system = intPtr2;
                AppDomain.CurrentDomain.ProcessExit += OnProcessExit;
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static void OnProcessExit(object sender, EventArgs e)
        {
            try
            {
                if (terminate != null)
                {
                    terminate();
                }
            }
            catch
            {
            }
        }

        private static T VMethod<T>(IntPtr obj, int slot) where T : class
        {
            IntPtr ptr = Marshal.ReadIntPtr(obj);
            IntPtr ptr2 = Marshal.ReadIntPtr(ptr, slot * IntPtr.Size);
            return (T)(object)Marshal.GetDelegateForFunctionPointer(ptr2, typeof(T));
        }

        public static void Release(IntPtr iface)
        {
            if (iface == IntPtr.Zero)
            {
                return;
            }
            try
            {
                VMethod<FnIntProp>(iface, IfaceSlotRelease)(iface);
            }
            catch
            {
            }
        }

        public static IntPtr[] GetGpus()
        {
            if (!Available)
            {
                return null;
            }
            try
            {
                IntPtr value;
                if (!Succeeded(VMethod<FnOutPtr>(system, SysSlotGetGpus)(system, out value)) || value == IntPtr.Zero)
                {
                    return null;
                }
                try
                {
                    uint numericValue = VMethod<FnUIntProp>(value, ListSlotBegin)(value);
                    uint numericValue2 = VMethod<FnUIntProp>(value, ListSlotEnd)(value);
                    if (numericValue2 <= numericValue || numericValue2 - numericValue > 16)
                    {
                        return new IntPtr[0];
                    }
                    FnAtList fnAtList = VMethod<FnAtList>(value, GpuListSlotAt);
                    List<IntPtr> list = new List<IntPtr>();
                    for (uint iterationIndex = numericValue; iterationIndex < numericValue2; iterationIndex++)
                    {
                        IntPtr item;
                        if (Succeeded(fnAtList(value, iterationIndex, out item)) && item != IntPtr.Zero)
                        {
                            list.Add(item);
                        }
                    }
                    return list.ToArray();
                }
                finally
                {
                    Release(value);
                }
            }
            catch
            {
                return null;
            }
        }

        public static void ReleaseAll(IntPtr[] interfaces)
        {
            if (interfaces != null)
            {
                foreach (IntPtr iface in interfaces)
                {
                    Release(iface);
                }
            }
        }

        public static string GpuName(IntPtr gpu)
        {
            try
            {
                IntPtr value;
                if (!Succeeded(VMethod<FnOutPtr>(gpu, GpuSlotName)(gpu, out value)) || value == IntPtr.Zero)
                {
                    return null;
                }
                return Marshal.PtrToStringAnsi(value);
            }
            catch
            {
                return null;
            }
        }

        public static int GpuType(IntPtr gpu)
        {
            try
            {
                int value;
                return Succeeded(VMethod<FnOutInt>(gpu, GpuSlotType)(gpu, out value)) ? value : 0;
            }
            catch
            {
                return 0;
            }
        }

        internal static string GpuMicroArchitecture(IntPtr gpu)
        {
            IntPtr extended = IntPtr.Zero;
            try
            {
                if (!Succeeded(VMethod<FnQueryIface>(gpu, IfaceSlotQuery)(gpu, "IADLXGPU3", out extended))
                    || extended == IntPtr.Zero) return null;
                IntPtr name;
                if (!Succeeded(VMethod<FnOutPtr>(extended, Gpu3SlotMicroArchitecture)(extended, out name))
                    || name == IntPtr.Zero) return null;
                return Marshal.PtrToStringAnsi(name);
            }
            catch { return null; }
            finally { Release(extended); }
        }

        public static string GpuPnpString(IntPtr gpu)
        {
            try
            {
                IntPtr value;
                if (!Succeeded(VMethod<FnOutPtr>(gpu, GpuSlotPnp)(gpu, out value)) || value == IntPtr.Zero)
                {
                    return null;
                }
                return Marshal.PtrToStringAnsi(value);
            }
            catch
            {
                return null;
            }
        }

        public static string GpuVendor(IntPtr gpu)
        {
            try
            {
                IntPtr value;
                if (!Succeeded(VMethod<FnOutPtr>(gpu, GpuSlotVendorId)(gpu, out value)) || value == IntPtr.Zero)
                {
                    return null;
                }
                return Marshal.PtrToStringAnsi(value);
            }
            catch
            {
                return null;
            }
        }

        private static IntPtr Get3DServices()
        {
            try
            {
                IntPtr value;
                if (!Succeeded(VMethod<FnOutPtr>(system, SysSlotGet3DServices)(system, out value)))
                {
                    return IntPtr.Zero;
                }
                return value;
            }
            catch
            {
                return IntPtr.Zero;
            }
        }

        private static bool FeatureFlags(IntPtr feature, out bool supported, out bool enabled)
        {
            supported = false;
            enabled = false;
            try
            {
                byte value;
                if (!Succeeded(VMethod<FnOutByte>(feature, FeatSlotIsSupported)(feature, out value)))
                {
                    return false;
                }
                supported = value != 0;
                if (!supported)
                {
                    return true;
                }
                byte value2;
                if (!Succeeded(VMethod<FnOutByte>(feature, FeatSlotIsEnabled)(feature, out value2)))
                {
                    return false;
                }
                enabled = value2 != 0;
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static IntPtr GetAfmf()
        {
            if (!Available)
            {
                return IntPtr.Zero;
            }
            IntPtr intPtr = Get3DServices();
            if (intPtr == IntPtr.Zero)
            {
                return IntPtr.Zero;
            }
            try
            {
                IntPtr value;
                if (!Succeeded(VMethod<FnQueryIface>(intPtr, IfaceSlotQuery)(intPtr, Services1Iid, out value)) || value == IntPtr.Zero)
                {
                    return IntPtr.Zero;
                }
                try
                {
                    IntPtr value2;
                    if (!Succeeded(VMethod<FnOutPtr>(value, Svc1SlotAfmf)(value, out value2)))
                    {
                        return IntPtr.Zero;
                    }
                    return value2;
                }
                finally
                {
                    Release(value);
                }
            }
            catch
            {
                return IntPtr.Zero;
            }
            finally
            {
                Release(intPtr);
            }
        }

        public static bool AfmfGet(out bool supported, out bool enabled)
        {
            supported = false;
            enabled = false;
            IntPtr afmf = GetAfmf();
            if (afmf == IntPtr.Zero)
            {
                return false;
            }
            try
            {
                return FeatureFlags(afmf, out supported, out enabled);
            }
            finally
            {
                Release(afmf);
            }
        }

        public static bool AfmfSet(bool on)
        {
            IntPtr afmf = GetAfmf();
            if (afmf == IntPtr.Zero)
            {
                return false;
            }
            try
            {
                return Succeeded(VMethod<FnInByte>(afmf, ToggleSlotSetEnabled)(afmf, (byte)(on ? 1 : 0)));
            }
            catch
            {
                return false;
            }
            finally
            {
                Release(afmf);
            }
        }

        private static IntPtr GetRsr()
        {
            if (!Available)
            {
                return IntPtr.Zero;
            }
            IntPtr intPtr = Get3DServices();
            if (intPtr == IntPtr.Zero)
            {
                return IntPtr.Zero;
            }
            try
            {
                IntPtr value;
                if (!Succeeded(VMethod<FnOutPtr>(intPtr, SvcSlotRsr)(intPtr, out value)))
                {
                    return IntPtr.Zero;
                }
                return value;
            }
            catch
            {
                return IntPtr.Zero;
            }
            finally
            {
                Release(intPtr);
            }
        }

        public static bool RsrGet(out bool supported, out bool enabled, out int sharpness)
        {
            supported = false;
            enabled = false;
            sharpness = 0;
            IntPtr rsr = GetRsr();
            if (rsr == IntPtr.Zero)
            {
                return false;
            }
            try
            {
                if (!FeatureFlags(rsr, out supported, out enabled))
                {
                    return false;
                }
                if (!supported)
                {
                    return true;
                }
                int value;
                if (Succeeded(VMethod<FnOutInt>(rsr, RsrSlotGetSharpness)(rsr, out value)))
                {
                    sharpness = value;
                }
                return true;
            }
            catch
            {
                return false;
            }
            finally
            {
                Release(rsr);
            }
        }

        public static bool RsrSet(bool on, int sharpness)
        {
            IntPtr rsr = GetRsr();
            if (rsr == IntPtr.Zero)
            {
                return false;
            }
            try
            {
                if (on && sharpness >= 0 && !Succeeded(VMethod<FnInInt>(rsr, RsrSlotSetSharpness)(rsr, sharpness)))
                {
                    return false;
                }
                return Succeeded(VMethod<FnInByte>(rsr, RsrSlotSetEnabled)(rsr, (byte)(on ? 1 : 0)));
            }
            catch
            {
                return false;
            }
            finally
            {
                Release(rsr);
            }
        }

        private static IntPtr GetTuningServices()
        {
            if (!Available)
            {
                return IntPtr.Zero;
            }
            try
            {
                IntPtr value;
                if (!Succeeded(VMethod<FnOutPtr>(system, SysSlotGetTuningServices)(system, out value)) || value == IntPtr.Zero)
                {
                    return IntPtr.Zero;
                }
                return value;
            }
            catch
            {
                return IntPtr.Zero;
            }
        }

        private static bool TryGetManualTuning(IntPtr gpu, int supportSlot, int getSlot, string iid,
            out bool supported, out IntPtr tuning)
        {
            supported = false;
            tuning = IntPtr.Zero;
            IntPtr tuningServices = GetTuningServices();
            if (tuningServices == IntPtr.Zero)
            {
                return false;
            }
            try
            {
                byte available;
                if (!Succeeded(VMethod<FnGpuOutByte>(tuningServices, supportSlot)(tuningServices, gpu, out available))) return false;
                if (available == 0) return true;
                IntPtr baseInterface;
                if (!Succeeded(VMethod<FnGpuOutPtr>(tuningServices, getSlot)(tuningServices, gpu, out baseInterface))
                    || baseInterface == IntPtr.Zero) return false;
                try
                {
                    if (!Succeeded(VMethod<FnQueryIface>(baseInterface, IfaceSlotQuery)(baseInterface, iid, out tuning))
                        || tuning == IntPtr.Zero) return false;
                    supported = true;
                    return true;
                }
                finally
                {
                    Release(baseInterface);
                }
            }
            catch
            {
                return false;
            }
            finally
            {
                Release(tuningServices);
            }
        }

        public static bool GfxMinGet(IntPtr gpu, out bool supported, out int min, out int max, out AdlxIntRange minRange)
        {
            min = 0;
            max = 0;
            minRange = default(AdlxIntRange);
            IntPtr manualGfxTuning;
            if (!TryGetManualTuning(gpu, TuneSlotIsSupportedManualGfx, TuneSlotGetManualGfx, ManualGfx2Iid,
                out supported, out manualGfxTuning)) return false;
            if (!supported) return true;
            try
            {
                if (!Succeeded(VMethod<FnOutRange>(manualGfxTuning, Gfx2SlotGetMinRange)(manualGfxTuning, out minRange)))
                {
                    return false;
                }
                if (!Succeeded(VMethod<FnOutInt>(manualGfxTuning, Gfx2SlotGetMin)(manualGfxTuning, out min)))
                {
                    return false;
                }
                if (!Succeeded(VMethod<FnOutInt>(manualGfxTuning, Gfx2SlotGetMax)(manualGfxTuning, out max)))
                {
                    return false;
                }
                return true;
            }
            catch
            {
                return false;
            }
            finally
            {
                Release(manualGfxTuning);
            }
        }

        public static bool GfxMinSet(IntPtr gpu, int min)
        {
            bool supported;
            IntPtr manualGfxTuning;
            if (!TryGetManualTuning(gpu, TuneSlotIsSupportedManualGfx, TuneSlotGetManualGfx, ManualGfx2Iid,
                out supported, out manualGfxTuning) || !supported) return false;
            try
            {
                AdlxIntRange range;
                if (!Succeeded(VMethod<FnOutRange>(manualGfxTuning, Gfx2SlotGetMinRange)(manualGfxTuning, out range))
                    || !range.Contains(min)) return false;
                return Succeeded(VMethod<FnInInt>(manualGfxTuning, Gfx2SlotSetMin)(manualGfxTuning, min));
            }
            catch
            {
                return false;
            }
            finally
            {
                Release(manualGfxTuning);
            }
        }

        private static bool ReadPowerLimit(IntPtr tuning, out int current, out AdlxIntRange range)
        {
            current = 0;
            return Succeeded(VMethod<FnOutRange>(tuning, PowerSlotGetRange)(tuning, out range))
                && Succeeded(VMethod<FnOutInt>(tuning, PowerSlotGetLimit)(tuning, out current))
                && range.Contains(current) && range.Contains(range.Max);
        }

        public static bool PowerLimitGet(IntPtr gpu, out bool supported, out int current, out int max)
        {
            current = 0;
            max = 0;
            IntPtr manualPowerTuning;
            if (!TryGetManualTuning(gpu, TuneSlotIsSupportedManualPower, TuneSlotGetManualPower, ManualPowerIid,
                out supported, out manualPowerTuning)) return false;
            if (!supported) return true;
            try
            {
                AdlxIntRange range;
                if (!ReadPowerLimit(manualPowerTuning, out current, out range)) return false;
                max = range.Max;
                return true;
            }
            catch
            {
                return false;
            }
            finally
            {
                Release(manualPowerTuning);
            }
        }

        public static bool PowerLimitSet(IntPtr gpu, long expectedCurrent, long expectedMaximum, int value)
        {
            bool supported;
            IntPtr manualPowerTuning;
            if (!TryGetManualTuning(gpu, TuneSlotIsSupportedManualPower, TuneSlotGetManualPower, ManualPowerIid,
                out supported, out manualPowerTuning) || !supported) return false;
            try
            {
                int current;
                AdlxIntRange range;
                if (!ReadPowerLimit(manualPowerTuning, out current, out range) || current != expectedCurrent
                    || range.Max != expectedMaximum || !range.Contains(value)) return false;
                return Succeeded(VMethod<FnInInt>(manualPowerTuning, PowerSlotSetLimit)(manualPowerTuning, value));
            }
            catch
            {
                return false;
            }
            finally
            {
                Release(manualPowerTuning);
            }
        }

        private static IntPtr QueryOptional(IntPtr iface, string iid)
        {
            try
            {
                IntPtr value;
                if (!Succeeded(VMethod<FnQueryIface>(iface, IfaceSlotQuery)(iface, iid, out value))) return IntPtr.Zero;
                return value;
            }
            catch
            {
                return IntPtr.Zero;
            }
        }

        public static int GpuTotalVramMb(IntPtr gpu)
        {
            try
            {
                uint value;
                return Succeeded(VMethod<FnOutUInt>(gpu, GpuSlotTotalVram)(gpu, out value)) && value <= int.MaxValue ? (int)value : -1;
            }
            catch
            {
                return -1;
            }
        }

        public static bool GfxClockGet(IntPtr gpu, out bool supported, out AdlxIntRange minRange, out int min, out int minDefault,
            out AdlxIntRange maxRange, out int max, out int maxDefault)
        {
            minRange = default(AdlxIntRange);
            maxRange = default(AdlxIntRange);
            min = 0; minDefault = 0; max = 0; maxDefault = 0;
            IntPtr tuning;
            if (!TryGetManualTuning(gpu, TuneSlotIsSupportedManualGfx, TuneSlotGetManualGfx, ManualGfx2Iid,
                out supported, out tuning)) return false;
            if (!supported) return true;
            IntPtr extended = IntPtr.Zero;
            try
            {
                if (!Succeeded(VMethod<FnOutRange>(tuning, Gfx2SlotGetMinRange)(tuning, out minRange))
                    || !Succeeded(VMethod<FnOutInt>(tuning, Gfx2SlotGetMin)(tuning, out min))
                    || !Succeeded(VMethod<FnOutRange>(tuning, Gfx2SlotGetMaxRange)(tuning, out maxRange))
                    || !Succeeded(VMethod<FnOutInt>(tuning, Gfx2SlotGetMax)(tuning, out max))) return false;
                extended = QueryOptional(tuning, ManualGfx21Iid);
                if (extended != IntPtr.Zero)
                {
                    int value;
                    if (Succeeded(VMethod<FnOutInt>(extended, Gfx21SlotGetMinDefault)(extended, out value))) minDefault = value;
                    if (Succeeded(VMethod<FnOutInt>(extended, Gfx21SlotGetMaxDefault)(extended, out value))) maxDefault = value;
                }
                return true;
            }
            catch
            {
                return false;
            }
            finally
            {
                Release(extended);
                Release(tuning);
            }
        }

        public static bool GfxMaxSet(IntPtr gpu, int max)
        {
            bool supported;
            IntPtr tuning;
            if (!TryGetManualTuning(gpu, TuneSlotIsSupportedManualGfx, TuneSlotGetManualGfx, ManualGfx2Iid,
                out supported, out tuning) || !supported) return false;
            try
            {
                AdlxIntRange range;
                if (!Succeeded(VMethod<FnOutRange>(tuning, Gfx2SlotGetMaxRange)(tuning, out range)) || !range.Contains(max)) return false;
                return Succeeded(VMethod<FnInInt>(tuning, Gfx2SlotSetMax)(tuning, max));
            }
            catch
            {
                return false;
            }
            finally
            {
                Release(tuning);
            }
        }

        public static bool GfxLockSet(IntPtr gpu, int value)
        {
            bool supported;
            IntPtr tuning;
            if (!TryGetManualTuning(gpu, TuneSlotIsSupportedManualGfx, TuneSlotGetManualGfx, ManualGfx2Iid,
                out supported, out tuning) || !supported) return false;
            try
            {
                AdlxIntRange minRange, maxRange;
                int max;
                if (!Succeeded(VMethod<FnOutRange>(tuning, Gfx2SlotGetMinRange)(tuning, out minRange))
                    || !Succeeded(VMethod<FnOutRange>(tuning, Gfx2SlotGetMaxRange)(tuning, out maxRange))
                    || !Succeeded(VMethod<FnOutInt>(tuning, Gfx2SlotGetMax)(tuning, out max))
                    || !minRange.Contains(value) || !maxRange.Contains(value)) return false;
                FnInInt setMin = VMethod<FnInInt>(tuning, Gfx2SlotSetMin), setMax = VMethod<FnInInt>(tuning, Gfx2SlotSetMax);
                if (value > max)
                    return Succeeded(setMax(tuning, value)) && Succeeded(setMin(tuning, value));
                return Succeeded(setMin(tuning, value)) && Succeeded(setMax(tuning, value));
            }
            catch
            {
                return false;
            }
            finally
            {
                Release(tuning);
            }
        }

        public static bool VramMaxGet(IntPtr gpu, out bool supported, out AdlxIntRange range, out int current, out int defaultValue)
        {
            range = default(AdlxIntRange);
            current = 0;
            defaultValue = 0;
            IntPtr tuning;
            if (!TryGetManualTuning(gpu, TuneSlotIsSupportedManualVram, TuneSlotGetManualVram, ManualVram2Iid,
                out supported, out tuning))
            {
                supported = false;
                return true;
            }
            if (!supported) return true;
            IntPtr extended = IntPtr.Zero;
            try
            {
                if (!Succeeded(VMethod<FnOutRange>(tuning, Vram2SlotGetMaxRange)(tuning, out range))
                    || !Succeeded(VMethod<FnOutInt>(tuning, Vram2SlotGetMax)(tuning, out current))) return false;
                extended = QueryOptional(tuning, ManualVram21Iid);
                int value;
                if (extended != IntPtr.Zero && Succeeded(VMethod<FnOutInt>(extended, Vram21SlotGetMaxDefault)(extended, out value))) defaultValue = value;
                return true;
            }
            catch
            {
                return false;
            }
            finally
            {
                Release(extended);
                Release(tuning);
            }
        }

        public static bool GfxVoltageGet(IntPtr gpu, out bool supported, out AdlxIntRange range, out int current, out int defaultValue)
        {
            range = default(AdlxIntRange);
            current = 0;
            defaultValue = 0;
            IntPtr tuning;
            if (!TryGetManualTuning(gpu, TuneSlotIsSupportedManualGfx, TuneSlotGetManualGfx, ManualGfx2Iid,
                out supported, out tuning)) return false;
            if (!supported) return true;
            IntPtr extended = IntPtr.Zero;
            try
            {
                if (!Succeeded(VMethod<FnOutRange>(tuning, Gfx2SlotGetVoltageRange)(tuning, out range))
                    || !Succeeded(VMethod<FnOutInt>(tuning, Gfx2SlotGetVoltage)(tuning, out current))) return false;
                extended = QueryOptional(tuning, ManualGfx21Iid);
                int value;
                if (extended != IntPtr.Zero && Succeeded(VMethod<FnOutInt>(extended, Gfx21SlotGetVoltageDefault)(extended, out value))) defaultValue = value;
                return true;
            }
            catch
            {
                return false;
            }
            finally
            {
                Release(extended);
                Release(tuning);
            }
        }

        public static bool GfxVoltageSet(IntPtr gpu, int value)
        {
            bool supported;
            IntPtr tuning;
            if (!TryGetManualTuning(gpu, TuneSlotIsSupportedManualGfx, TuneSlotGetManualGfx, ManualGfx2Iid,
                out supported, out tuning) || !supported) return false;
            try
            {
                AdlxIntRange range;
                if (!Succeeded(VMethod<FnOutRange>(tuning, Gfx2SlotGetVoltageRange)(tuning, out range)) || !range.Contains(value)) return false;
                return Succeeded(VMethod<FnInInt>(tuning, Gfx2SlotSetVoltage)(tuning, value));
            }
            catch
            {
                return false;
            }
            finally
            {
                Release(tuning);
            }
        }

        public static bool VramMaxSet(IntPtr gpu, int value)
        {
            bool supported;
            IntPtr tuning;
            if (!TryGetManualTuning(gpu, TuneSlotIsSupportedManualVram, TuneSlotGetManualVram, ManualVram2Iid,
                out supported, out tuning) || !supported) return false;
            try
            {
                AdlxIntRange range;
                if (!Succeeded(VMethod<FnOutRange>(tuning, Vram2SlotGetMaxRange)(tuning, out range)) || !range.Contains(value)) return false;
                return Succeeded(VMethod<FnInInt>(tuning, Vram2SlotSetMax)(tuning, value));
            }
            catch
            {
                return false;
            }
            finally
            {
                Release(tuning);
            }
        }

        public static bool PowerLimitRangeGet(IntPtr gpu, out bool supported, out int current, out AdlxIntRange range)
        {
            current = 0;
            range = default(AdlxIntRange);
            IntPtr tuning;
            if (!TryGetManualTuning(gpu, TuneSlotIsSupportedManualPower, TuneSlotGetManualPower, ManualPowerIid,
                out supported, out tuning)) return false;
            if (!supported) return true;
            try
            {
                return ReadPowerLimit(tuning, out current, out range);
            }
            catch
            {
                return false;
            }
            finally
            {
                Release(tuning);
            }
        }

        public static bool PowerLimitWrite(IntPtr gpu, int value)
        {
            bool supported;
            IntPtr tuning;
            if (!TryGetManualTuning(gpu, TuneSlotIsSupportedManualPower, TuneSlotGetManualPower, ManualPowerIid,
                out supported, out tuning) || !supported) return false;
            try
            {
                AdlxIntRange range;
                if (!Succeeded(VMethod<FnOutRange>(tuning, PowerSlotGetRange)(tuning, out range)) || !range.Contains(value)) return false;
                return Succeeded(VMethod<FnInInt>(tuning, PowerSlotSetLimit)(tuning, value));
            }
            catch
            {
                return false;
            }
            finally
            {
                Release(tuning);
            }
        }

        private static bool ReadFanStates(IntPtr list, out int[] speeds, out int[] temps)
        {
            speeds = null;
            temps = null;
            uint begin = VMethod<FnUIntProp>(list, ListSlotBegin)(list);
            uint end = VMethod<FnUIntProp>(list, ListSlotEnd)(list);
            if (end <= begin || end - begin > 16) return false;
            FnAtList at = VMethod<FnAtList>(list, FanListSlotAt);
            var s = new int[end - begin];
            var t = new int[end - begin];
            for (uint i = begin; i < end; i++)
            {
                IntPtr item;
                if (!Succeeded(at(list, i, out item)) || item == IntPtr.Zero) return false;
                try
                {
                    if (!Succeeded(VMethod<FnOutInt>(item, FanStateSlotGetSpeed)(item, out s[i - begin]))
                        || !Succeeded(VMethod<FnOutInt>(item, FanStateSlotGetTemp)(item, out t[i - begin]))) return false;
                }
                finally
                {
                    Release(item);
                }
            }
            speeds = s;
            temps = t;
            return true;
        }

        public static bool FanStatesGet(IntPtr gpu, bool defaults, out bool supported, out AdlxIntRange speedRange, out AdlxIntRange tempRange,
            out int[] speeds, out int[] temps)
        {
            speedRange = default(AdlxIntRange);
            tempRange = default(AdlxIntRange);
            speeds = null;
            temps = null;
            IntPtr tuning;
            if (!TryGetManualTuning(gpu, TuneSlotIsSupportedManualFan, TuneSlotGetManualFan, ManualFanIid,
                out supported, out tuning)) return false;
            if (!supported) return true;
            IntPtr extended = IntPtr.Zero, list = IntPtr.Zero;
            try
            {
                if (!Succeeded(VMethod<FnOutTwoRanges>(tuning, FanSlotGetRanges)(tuning, out speedRange, out tempRange))) return false;
                if (defaults)
                {
                    extended = QueryOptional(tuning, ManualFan1Iid);
                    if (extended == IntPtr.Zero
                        || !Succeeded(VMethod<FnOutPtr>(extended, Fan1SlotGetDefaultStates)(extended, out list))) return false;
                }
                else if (!Succeeded(VMethod<FnOutPtr>(tuning, FanSlotGetStates)(tuning, out list))) return false;
                return list != IntPtr.Zero && ReadFanStates(list, out speeds, out temps);
            }
            catch
            {
                return false;
            }
            finally
            {
                Release(list);
                Release(extended);
                Release(tuning);
            }
        }

        public static bool FanStatesSet(IntPtr gpu, int[] speeds, int[] temps)
        {
            if (speeds == null || temps == null || speeds.Length != temps.Length || speeds.Length == 0) return false;
            bool supported;
            IntPtr tuning;
            if (!TryGetManualTuning(gpu, TuneSlotIsSupportedManualFan, TuneSlotGetManualFan, ManualFanIid,
                out supported, out tuning) || !supported) return false;
            IntPtr list = IntPtr.Zero;
            try
            {
                AdlxIntRange speedRange, tempRange;
                if (!Succeeded(VMethod<FnOutTwoRanges>(tuning, FanSlotGetRanges)(tuning, out speedRange, out tempRange))) return false;
                for (int i = 0; i < speeds.Length; i++)
                    if (!speedRange.Contains(speeds[i]) || !tempRange.Contains(temps[i])) return false;
                if (!Succeeded(VMethod<FnOutPtr>(tuning, FanSlotGetEmptyStates)(tuning, out list)) || list == IntPtr.Zero) return false;
                uint begin = VMethod<FnUIntProp>(list, ListSlotBegin)(list);
                uint end = VMethod<FnUIntProp>(list, ListSlotEnd)(list);
                if (end < begin || end - begin != speeds.Length) return false;
                FnAtList at = VMethod<FnAtList>(list, FanListSlotAt);
                for (uint i = begin; i < end; i++)
                {
                    IntPtr item;
                    if (!Succeeded(at(list, i, out item)) || item == IntPtr.Zero) return false;
                    try
                    {
                        if (!Succeeded(VMethod<FnInInt>(item, FanStateSlotSetSpeed)(item, speeds[i - begin]))
                            || !Succeeded(VMethod<FnInInt>(item, FanStateSlotSetTemp)(item, temps[i - begin]))) return false;
                    }
                    finally
                    {
                        Release(item);
                    }
                }
                int errorIndex;
                if (!Succeeded(VMethod<FnInPtrOutInt>(tuning, FanSlotIsValidStates)(tuning, list, out errorIndex)) || errorIndex != -1) return false;
                return Succeeded(VMethod<FnInPtr>(tuning, FanSlotSetStates)(tuning, list));
            }
            catch
            {
                return false;
            }
            finally
            {
                Release(list);
                Release(tuning);
            }
        }

        public static bool GpuMetricsGet(IntPtr gpu, out int clockMHz, out int vramClockMHz, out double tempC, out double powerW,
            out double usage, out int fanRpm, out int vramMb, out int voltageMv)
        {
            clockMHz = -1; vramClockMHz = -1; tempC = -1; powerW = -1; usage = -1; fanRpm = -1; vramMb = -1; voltageMv = -1;
            if (!Available) return false;
            IntPtr services = IntPtr.Zero, metrics = IntPtr.Zero;
            try
            {
                if (!Succeeded(VMethod<FnOutPtr>(system, SysSlotGetPerformanceMonitoring)(system, out services)) || services == IntPtr.Zero) return false;
                if (!Succeeded(VMethod<FnGpuOutPtr>(services, PerfSlotGetCurrentGpuMetrics)(services, gpu, out metrics)) || metrics == IntPtr.Zero) return false;
                bool any = false;
                int i;
                double d;
                if (Succeeded(VMethod<FnOutInt>(metrics, MetricSlotClock)(metrics, out i))) { clockMHz = i; any = true; }
                if (Succeeded(VMethod<FnOutInt>(metrics, MetricSlotVramClock)(metrics, out i))) { vramClockMHz = i; any = true; }
                if (Succeeded(VMethod<FnOutDouble>(metrics, MetricSlotTemp)(metrics, out d))) { tempC = d; any = true; }
                if (Succeeded(VMethod<FnOutDouble>(metrics, MetricSlotBoardPower)(metrics, out d)) && d > 0) { powerW = d; any = true; }
                else if (Succeeded(VMethod<FnOutDouble>(metrics, MetricSlotPower)(metrics, out d))) { powerW = d; any = true; }
                if (Succeeded(VMethod<FnOutDouble>(metrics, MetricSlotUsage)(metrics, out d))) { usage = d; any = true; }
                if (Succeeded(VMethod<FnOutInt>(metrics, MetricSlotFanRpm)(metrics, out i))) { fanRpm = i; any = true; }
                if (Succeeded(VMethod<FnOutInt>(metrics, MetricSlotVram)(metrics, out i))) { vramMb = i; any = true; }
                if (Succeeded(VMethod<FnOutInt>(metrics, MetricSlotVoltage)(metrics, out i))) { voltageMv = i; any = true; }
                return any;
            }
            catch
            {
                return false;
            }
            finally
            {
                Release(metrics);
                Release(services);
            }
        }

    }
}
