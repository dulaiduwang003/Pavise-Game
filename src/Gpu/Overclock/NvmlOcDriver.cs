using System;
using System.Runtime.InteropServices;
using System.Text;

namespace PaviseApp
{
    internal sealed class NvmlOcDriver : IGpuOcDriver, IGpuFanSampler, IGpuCurveBase
    {
        private const int Success = 0, NotSupported = 3, FunctionNotFound = 13, NoDevice = -1;
        private const uint ArchVolta = 5;
        private const int ClockGraphics = 0, ClockMem = 2;
        private const int TempGpu = 0;
        private const int AcousticMin = 4, AcousticCurr = 5, AcousticMax = 6;
        private const int LockFloorMHz = 300;
        private const int MemScale = 2;


        [StructLayout(LayoutKind.Sequential)]
        private struct ClockOffset
        {
            internal uint Version;
            internal int Type;
            internal int PState;
            internal int ClockOffsetMHz;
            internal int MinClockOffsetMHz;
            internal int MaxClockOffsetMHz;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct Utilization { internal uint Gpu, Memory; }

        [StructLayout(LayoutKind.Sequential)]
        private struct Memory { internal ulong Total, Free, Used; }

        [DllImport("nvml.dll", EntryPoint = "nvmlInit_v2")] private static extern int Init();
        [DllImport("nvml.dll", EntryPoint = "nvmlShutdown")] private static extern int Shutdown();
        [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetCount_v2")] private static extern int Count(out uint count);
        [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetHandleByIndex_v2")] private static extern int ByIndex(uint index, out IntPtr gpu);
        [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetHandleByUUID", CharSet = CharSet.Ansi)] private static extern int ByUuid(string uuid, out IntPtr gpu);
        [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetUUID", CharSet = CharSet.Ansi)] private static extern int Uuid(IntPtr gpu, StringBuilder uuid, uint length);
        [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetName", CharSet = CharSet.Ansi)] private static extern int Name(IntPtr gpu, StringBuilder name, uint length);
        [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetClockOffsets")] private static extern int GetOffsets(IntPtr gpu, ref ClockOffset info);
        [DllImport("nvml.dll", EntryPoint = "nvmlDeviceSetClockOffsets")] private static extern int SetOffsets(IntPtr gpu, ref ClockOffset info);
        [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetPowerManagementLimit")] private static extern int Power(IntPtr gpu, out uint milliwatts);
        [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetEnforcedPowerLimit")] private static extern int EnforcedPower(IntPtr gpu, out uint milliwatts);
        [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetPowerManagementDefaultLimit")] private static extern int PowerDefault(IntPtr gpu, out uint milliwatts);
        [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetPowerManagementLimitConstraints")] private static extern int PowerRange(IntPtr gpu, out uint min, out uint max);
        [DllImport("nvml.dll", EntryPoint = "nvmlDeviceSetPowerManagementLimit")] private static extern int SetPower(IntPtr gpu, uint milliwatts);
        [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetTemperatureThreshold")] private static extern int Threshold(IntPtr gpu, int type, out uint celsius);
        [DllImport("nvml.dll", EntryPoint = "nvmlDeviceSetTemperatureThreshold")] private static extern int SetThreshold(IntPtr gpu, int type, ref int celsius);
        [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetMaxClockInfo")] private static extern int MaxClock(IntPtr gpu, int type, out uint mhz);
        [DllImport("nvml.dll", EntryPoint = "nvmlDeviceSetGpuLockedClocks")] private static extern int Lock(IntPtr gpu, uint min, uint max);
        [DllImport("nvml.dll", EntryPoint = "nvmlDeviceResetGpuLockedClocks")] private static extern int Unlock(IntPtr gpu);
        [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetArchitecture")] private static extern int Architecture(IntPtr gpu, out uint architecture);
        [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetNumFans")] private static extern int Fans(IntPtr gpu, out uint count);
        [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetMinMaxFanSpeed")] private static extern int FanRange(IntPtr gpu, out uint min, out uint max);
        [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetFanControlPolicy_v2")] private static extern int FanPolicy(IntPtr gpu, uint fan, out uint policy);
        [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetTargetFanSpeed")] private static extern int FanTarget(IntPtr gpu, uint fan, out uint percent);
        [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetFanSpeed_v2")] private static extern int FanSpeed(IntPtr gpu, uint fan, out uint percent);
        [DllImport("nvml.dll", EntryPoint = "nvmlDeviceSetFanSpeed_v2")] private static extern int SetFan(IntPtr gpu, uint fan, uint percent);
        [DllImport("nvml.dll", EntryPoint = "nvmlDeviceSetDefaultFanSpeed_v2")] private static extern int SetFanDefault(IntPtr gpu, uint fan);
        [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetClockInfo")] private static extern int Clock(IntPtr gpu, int type, out uint mhz);
        [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetTemperature")] private static extern int Temperature(IntPtr gpu, int sensor, out uint celsius);
        [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetPowerUsage")] private static extern int PowerUsage(IntPtr gpu, out uint milliwatts);
        [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetUtilizationRates")] private static extern int Usage(IntPtr gpu, out Utilization rates);
        [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetMemoryInfo")] private static extern int MemoryInfo(IntPtr gpu, out Memory info);

        public GpuOcVendor Vendor { get { return GpuOcVendor.Nvidia; } }

        private static ClockOffset Offset(int type, int value)
        {
            return new ClockOffset { Version = (uint)(Marshal.SizeOf(typeof(ClockOffset)) | (1 << 24)), Type = type, PState = 0, ClockOffsetMHz = value };
        }

        private sealed class Session : IDisposable
        {
            internal readonly bool Ok;

            internal Session()
            {
                try { Ok = Init() == Success; }
                catch (DllNotFoundException) { Ok = false; }
                catch (EntryPointNotFoundException) { Ok = false; }
            }

            public void Dispose()
            {
                if (!Ok) return;
                try { Shutdown(); } catch { }
            }
        }

        private static bool Device(GpuOcCaps caps, out IntPtr gpu)
        {
            gpu = IntPtr.Zero;
            try { return caps != null && ByUuid(caps.DeviceId, out gpu) == Success && gpu != IntPtr.Zero; }
            catch (EntryPointNotFoundException) { return false; }
        }

        public bool Probe(out GpuOcCaps caps, out string reason)
        {
            using (var session = new Session())
            {
                if (session.Ok) return ProbeCore(out caps, out reason);
                caps = null;
                reason = PerformancePolicy.Text("没有找到 NVIDIA 显卡或驱动", "No NVIDIA GPU or driver found");
                return false;
            }
        }

        internal static void ConfigurePowerLimits(GpuOcCaps c, uint min, uint max, uint baseline, int requestedStatus)
        {
            c.PowerDefaultRaw = baseline;
            c.PowerRawMin = min;
            c.PowerRawMax = max;
            // 部分驱动只报告范围和生效上限。无法读回软件请求值时不能接管或恢复功耗设置。
            // 临时读取失败仍在应用时重试。
            c.PowerLimitReadOnly = requestedStatus == NotSupported;
            c.PowerPercentMin = Math.Max(1, (int)Math.Ceiling(min * 100.0 / baseline));
            c.PowerPercentMax = (int)Math.Floor(max * 100.0 / baseline);
            c.PowerSupported = !c.PowerLimitReadOnly && c.PowerPercentMin <= c.PowerPercentMax;
        }

        private bool ProbeCore(out GpuOcCaps caps, out string reason)
        {
            caps = null;
            reason = PerformancePolicy.Text("没有找到 NVIDIA 显卡或驱动", "No NVIDIA GPU or driver found");
            try
            {
                uint count;
                IntPtr gpu;
                if (Count(out count) != Success || count == 0 || ByIndex(0, out gpu) != Success) return false;
                var id = new StringBuilder(96);
                var name = new StringBuilder(96);
                if (Uuid(gpu, id, 96) != Success || id.Length == 0) return false;
                Name(gpu, name, 96);
                var c = new GpuOcCaps { Vendor = GpuOcVendor.Nvidia, DeviceId = id.ToString(), Name = name.ToString(), ClockKind = GpuClockKind.Offset };
                ClockOffset core = Offset(ClockGraphics, 0), mem = Offset(ClockMem, 0);
                try
                {
                    c.CoreSupported = GetOffsets(gpu, ref core) == Success && core.MaxClockOffsetMHz > core.MinClockOffsetMHz;
                    c.MemSupported = GetOffsets(gpu, ref mem) == Success && mem.MaxClockOffsetMHz > mem.MinClockOffsetMHz;
                }
                catch (EntryPointNotFoundException) { }
                if (c.CoreSupported) { c.CoreMin = core.MinClockOffsetMHz; c.CoreMax = core.MaxClockOffsetMHz; }
                if (c.MemSupported) { c.MemMin = mem.MinClockOffsetMHz / MemScale; c.MemMax = mem.MaxClockOffsetMHz / MemScale; }
                try
                {
                    uint pmin, pmax, pdef, requested;
                    if (PowerRange(gpu, out pmin, out pmax) == Success && PowerDefault(gpu, out pdef) == Success
                        && pdef > 0 && pdef < uint.MaxValue && pmax > pmin && pmax < uint.MaxValue)
                    {
                        ConfigurePowerLimits(c, pmin, pmax, pdef, Power(gpu, out requested));
                    }
                }
                catch (EntryPointNotFoundException) { }
                uint tmin, tcur, tmax;
                if (Threshold(gpu, AcousticMin, out tmin) == Success && Threshold(gpu, AcousticCurr, out tcur) == Success
                    && Threshold(gpu, AcousticMax, out tmax) == Success && tmax > tmin && tmin > 0)
                {
                    c.TempSupported = true;
                    c.TempMin = (int)tmin; c.TempMax = (int)tmax; c.TempDefault = (int)tcur;
                }
                uint maxClock;
                if (MaxClock(gpu, ClockGraphics, out maxClock) == Success && maxClock > LockFloorMHz)
                {
                    c.LockSupported = true;
                    c.LockMin = LockFloorMHz; c.LockMax = (int)maxClock;
                }
                if (LacksClockLock(gpu)) c.RefuseLock();
                uint fans, fmin, fmax;
                if (Fans(gpu, out fans) == Success && fans > 0 && fans <= 8)
                {
                    c.FanSupported = true;
                    c.FanCount = (int)fans;
                    if (FanRange(gpu, out fmin, out fmax) == Success && fmax > fmin) { c.FanMin = (int)fmin; c.FanMax = (int)fmax; }
                    else { c.FanMin = 30; c.FanMax = 100; }
                }
                int boost;
                if (NvapiOc.ReadVoltageBoost(out boost))
                {
                    c.VoltageSupported = true;
                    c.VoltageKind = GpuVoltageKind.Percent;
                    c.VoltageMin = 0; c.VoltageMax = 100; c.VoltageDefault = 0;
                }
                int[] indexes, offsets;
                GpuVfPoint[] points;
                if (c.CoreSupported && NvapiOc.ReadCurve(out indexes, out points, out offsets))
                {
                    c.CurveSupported = true;
                    c.Curve = points;
                    c.CurveDriverIndexes = indexes;
                    c.CurveOffsetMin = c.CoreMin; c.CurveOffsetMax = c.CoreMax;
                    c.CurveBaseUncertain = Array.Exists(offsets, offset => offset != 0);
                }
                if (!c.CoreSupported && !c.MemSupported && !c.PowerSupported && !c.TempSupported && !c.FanSupported)
                {
                    reason = PerformancePolicy.Text("驱动不支持超频接口，需要 555 以上版本驱动", "The driver has no overclocking interface; driver 555 or newer is required");
                    return false;
                }
                caps = c;
                reason = "";
                return true;
            }
            catch (DllNotFoundException) { return false; }
            catch (EntryPointNotFoundException)
            {
                reason = PerformancePolicy.Text("驱动版本过旧", "The driver is too old");
                return false;
            }
        }

        private static bool LacksClockLock(IntPtr gpu)
        {
            uint architecture;
            try { return Architecture(gpu, out architecture) == Success && BeforeVolta(architecture); }
            catch (EntryPointNotFoundException) { return false; }
        }

        internal static bool BeforeVolta(uint architecture)
        {
            return architecture > 0 && architecture < ArchVolta;
        }

        internal static bool SettleLock(GpuOcCaps caps, int code)
        {
            if (code == NotSupported || code == FunctionNotFound) caps.RefuseLock();
            return code == Success;
        }

        public bool Read(GpuOcCaps caps, out GpuOcState state)
        {
            using (var session = new Session())
            {
                state = null;
                return session.Ok && ReadCore(caps, out state);
            }
        }

        private bool ReadCore(GpuOcCaps caps, out GpuOcState state)
        {
            state = null;
            IntPtr gpu;
            if (!Device(caps, out gpu)) return false;
            try
            {
                var s = new GpuOcState();
                ClockOffset core = Offset(ClockGraphics, 0), mem = Offset(ClockMem, 0);
                if (caps.CoreSupported && GetOffsets(gpu, ref core) == Success) { s.Core = core.ClockOffsetMHz; s.HasCore = true; }
                if (caps.MemSupported && GetOffsets(gpu, ref mem) == Success) { s.Mem = mem.ClockOffsetMHz / MemScale; s.HasMem = true; }
                uint value;
                try
                {
                    if (caps.PowerSupported && Power(gpu, out value) == Success && caps.ValidPowerRaw(value))
                    { s.PowerRaw = value; s.HasPower = true; }
                }
                catch (EntryPointNotFoundException) { }
                if (caps.TempSupported && Threshold(gpu, AcousticCurr, out value) == Success) { s.TempLimit = (int)value; s.HasTemp = true; }
                int boost;
                if (caps.VoltageSupported && NvapiOc.ReadVoltageBoost(out boost)) { s.Voltage = boost; s.HasVoltage = true; }
                int[] indexes, offsets;
                GpuVfPoint[] points;
                if (caps.CurveSupported)
                {
                    if (!NvapiOc.ReadCurve(out indexes, out points, out offsets))
                        Logger.RepeatedInfo("gpu-oc-curve-read", "V/F curve read failed");
                    else if (!SameIndexes(indexes, caps.CurveDriverIndexes))
                        Logger.RepeatedInfo("gpu-oc-curve-read", "V/F point set changed: " + caps.CurveDriverIndexes.Length + " -> " + indexes.Length);
                    else s.CurveOffsets = offsets;
                }
                ReadFanState(gpu, caps, s);
                state = s;
                return true;
            }
            catch (EntryPointNotFoundException) { return false; }
        }

        private static bool ReadFanState(IntPtr gpu, GpuOcCaps caps, GpuOcState state)
        {
            if (caps.FanCount == 0) return true;
            var manual = new bool[caps.FanCount];
            var targets = new int[caps.FanCount];
            try
            {
                for (int i = 0; i < caps.FanCount; i++)
                {
                    uint policy, target;
                    if (FanPolicy(gpu, (uint)i, out policy) != Success || policy > 1
                        || FanTarget(gpu, (uint)i, out target) != Success || target > 100) return false;
                    manual[i] = policy != 0;
                    targets[i] = (int)target;
                }
            }
            catch (EntryPointNotFoundException) { return false; }
            state.FanManual = manual;
            state.FanTarget = targets;
            return true;
        }

        public bool ReadFans(GpuOcCaps caps, out GpuOcState state, out int temperature)
        {
            state = new GpuOcState();
            temperature = -1;
            using (var session = new Session())
            {
                IntPtr gpu;
                uint value;
                if (!session.Ok || !Device(caps, out gpu) || !ReadFanState(gpu, caps, state)) return false;
                if (Temperature(gpu, TempGpu, out value) == Success) temperature = (int)value;
                return true;
            }
        }

        public bool ReadTelemetry(GpuOcCaps caps, GpuTelemetry t)
        {
            using (var session = new Session()) return session.Ok && ReadTelemetryCore(caps, t);
        }

        private bool ReadTelemetryCore(GpuOcCaps caps, GpuTelemetry t)
        {
            IntPtr gpu;
            if (t == null || !Device(caps, out gpu)) return false;
            try
            {
                uint value;
                if (Clock(gpu, ClockGraphics, out value) == Success) t.CoreMHz = (int)value;
                if (Clock(gpu, ClockMem, out value) == Success) t.MemMHz = (int)value;
                NvapiOc.ReadSensors(t);
                if (Temperature(gpu, TempGpu, out value) == Success) t.TempC = (int)value;
                if (PowerUsage(gpu, out value) == Success && value != uint.MaxValue) t.PowerW = value / 1000.0;
                // 生效上限只用于显示，不作为写入核验或退出恢复的原值。
                if (caps.PowerLimitReadOnly)
                {
                    try
                    {
                        if (EnforcedPower(gpu, out value) == Success && value > 0 && value != uint.MaxValue)
                            t.EnforcedPowerLimitW = value / 1000.0;
                    }
                    catch (EntryPointNotFoundException) { }
                }
                Utilization rates;
                if (Usage(gpu, out rates) == Success) t.LoadPercent = (int)rates.Gpu;
                if (caps.FanCount > 0 && FanSpeed(gpu, 0, out value) == Success) t.FanPercent = (int)value;
                Memory memory;
                if (MemoryInfo(gpu, out memory) == Success) { t.VramUsedMb = (long)(memory.Used >> 20); t.VramTotalMb = (long)(memory.Total >> 20); }
                return true;
            }
            catch (EntryPointNotFoundException) { return false; }
        }

        private static bool Write(GpuOcCaps caps, string name, Func<IntPtr, int> call)
        {
            return WriteCode(caps, name, call) == Success;
        }

        private static int WriteCode(GpuOcCaps caps, string name, Func<IntPtr, int> call)
        {
            int code = NoDevice;
            using (var session = new Session())
            {
                IntPtr gpu;
                if (session.Ok && Device(caps, out gpu))
                {
                    try { code = call(gpu); }
                    catch (EntryPointNotFoundException) { code = FunctionNotFound; }
                }
            }
            if (code != Success) Logger.RepeatedInfo("gpu-oc-write-" + name, "NVML write failed item=" + name + " code=" + code);
            return code;
        }

        public bool SetCore(GpuOcCaps caps, int value)
        {
            return Write(caps, "core", gpu => { ClockOffset o = Offset(ClockGraphics, value); return SetOffsets(gpu, ref o); });
        }

        public bool SetMem(GpuOcCaps caps, int value)
        {
            return Write(caps, "memory", gpu => { ClockOffset o = Offset(ClockMem, value * MemScale); return SetOffsets(gpu, ref o); });
        }

        public bool SetPowerRaw(GpuOcCaps caps, long raw)
        {
            if (caps == null || !caps.ValidPowerRaw(raw)) return false;
            return Write(caps, "power", gpu => SetPower(gpu, (uint)raw));
        }

        public bool SetTempLimit(GpuOcCaps caps, int celsius)
        {
            return Write(caps, "temperature", gpu => { int value = celsius; return SetThreshold(gpu, AcousticCurr, ref value); });
        }

        public bool SetLockedCore(GpuOcCaps caps, int mhz)
        {
            return SettleLock(caps, WriteCode(caps, "lock", gpu => Lock(gpu, (uint)mhz, (uint)mhz)));
        }

        public bool ResetLockedCore(GpuOcCaps caps)
        {
            return SettleLock(caps, WriteCode(caps, "unlock", gpu => Unlock(gpu)));
        }

        public bool SetFanPercent(GpuOcCaps caps, int fan, int percent)
        {
            return Write(caps, "fan", gpu => SetFan(gpu, (uint)fan, (uint)percent));
        }

        public bool SetFanAuto(GpuOcCaps caps, int fan)
        {
            return Write(caps, "fan-auto", gpu => SetFanDefault(gpu, (uint)fan));
        }

        public bool SetFanCurve(GpuOcCaps caps, GpuFanPoint[] points)
        {
            return false;
        }

        public bool SetVoltage(GpuOcCaps caps, int value)
        {
            return caps.VoltageSupported && NvapiOc.WriteVoltageBoost(value);
        }

        // Also writes back originals that another tool left beyond the editor range.
        // GpuOverclock keeps its own targets within CurveOffsetMin..CurveOffsetMax.
        public bool SetCurveOffsets(GpuOcCaps caps, int[] offsetsMHz)
        {
            if (!caps.CurveSupported || offsetsMHz == null || offsetsMHz.Length != caps.CurveDriverIndexes.Length
                || !caps.CurveFits(offsetsMHz, true)) return false;
            return NvapiOc.WriteCurve(caps.CurveDriverIndexes, offsetsMHz);
        }

        public bool ReadCurveBase(GpuOcCaps caps, out GpuVfPoint[] points, out int[] offsets)
        {
            int[] indexes;
            if (caps != null && caps.CurveSupported && NvapiOc.ReadCurve(out indexes, out points, out offsets)
                && SameIndexes(indexes, caps.CurveDriverIndexes)) return true;
            points = null; offsets = null;
            return false;
        }

        private static bool SameIndexes(int[] a, int[] b)
        {
            if (a == null || b == null || a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) return false;
            return true;
        }
    }
}
