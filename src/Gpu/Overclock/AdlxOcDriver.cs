using System;
using System.Collections.Generic;

namespace PaviseApp
{
    internal sealed class AdlxOcDriver : IGpuOcDriver, IGpuNativeTuning
    {
        public GpuOcVendor Vendor { get { return GpuOcVendor.Amd; } }

        private static bool WithGpu(GpuOcCaps caps, Func<IntPtr, bool> call)
        {
            if (caps == null || string.IsNullOrEmpty(caps.DeviceId) || !AdlxApi.Available) return false;
            IntPtr[] gpus = AdlxApi.GetGpus();
            if (gpus == null) return false;
            try
            {
                foreach (IntPtr gpu in gpus)
                    if (string.Equals(AdlxApi.GpuPnpString(gpu), caps.DeviceId, StringComparison.OrdinalIgnoreCase)) return call(gpu);
                return false;
            }
            catch { return false; }
            finally { AdlxApi.ReleaseAll(gpus); }
        }

        public bool Probe(out GpuOcCaps caps, out string reason)
        {
            caps = null;
            reason = PerformancePolicy.Text("没有找到 AMD 独立显卡或 ADLX 驱动接口", "No discrete AMD GPU or ADLX driver interface found");
            if (!AdlxApi.Available) return false;
            IntPtr[] gpus = AdlxApi.GetGpus();
            if (gpus == null) return false;
            try
            {
                IntPtr found = IntPtr.Zero;
                string id = null;
                foreach (IntPtr gpu in gpus)
                {
                    if (AdlxApi.GpuType(gpu) != AdlxApi.GpuTypeDiscrete) continue;
                    string pnp = AdlxApi.GpuPnpString(gpu);
                    if (string.IsNullOrEmpty(pnp)) continue;
                    found = gpu;
                    id = pnp;
                    break;
                }
                if (found == IntPtr.Zero) return false;
                var c = new GpuOcCaps { Vendor = GpuOcVendor.Amd, DeviceId = id, Name = AdlxApi.GpuName(found) ?? "AMD GPU", ClockKind = GpuClockKind.Absolute };

                bool supported;
                bool absolute = LaboratoryGpu.AmdClockMaximumIsAbsolute(AdlxApi.GpuMicroArchitecture(found));
                AdlxIntRange minRange, maxRange;
                int min, minDefault, max, maxDefault;
                if (absolute && AdlxApi.GfxClockGet(found, out supported, out minRange, out min, out minDefault, out maxRange, out max, out maxDefault)
                    && supported && maxRange.Min > 0 && maxRange.Max > maxRange.Min && maxRange.Contains(max))
                {
                    c.CoreSupported = true;
                    c.CoreMin = maxRange.Min; c.CoreMax = maxRange.Max;
                    c.CoreDefaultUnknown = !maxRange.Contains(maxDefault);
                    c.CoreDefault = c.CoreDefaultUnknown ? max : maxDefault;
                    int lo = Math.Max(minRange.Min, maxRange.Min), hi = Math.Min(minRange.Max, maxRange.Max);
                    if (minRange.Max > minRange.Min && hi > lo)
                    {
                        c.LockSupported = true;
                        c.LockMin = lo; c.LockMax = hi;
                    }
                }

                AdlxIntRange range;
                int current, defaultValue;
                if (absolute && AdlxApi.GfxVoltageGet(found, out supported, out range, out current, out defaultValue) && supported
                    && range.Min > 0 && range.Max > range.Min && range.Contains(current))
                {
                    c.VoltageSupported = true;
                    c.VoltageKind = GpuVoltageKind.Millivolt;
                    c.VoltageMin = range.Min; c.VoltageMax = range.Max;
                    c.VoltageDefaultUnknown = !range.Contains(defaultValue);
                    c.VoltageDefault = c.VoltageDefaultUnknown ? current : defaultValue;
                }

                if (AdlxApi.VramMaxGet(found, out supported, out range, out current, out defaultValue) && supported
                    && range.Min > 0 && range.Max > range.Min && range.Contains(current))
                {
                    c.MemSupported = true;
                    c.MemMin = range.Min; c.MemMax = range.Max;
                    c.MemDefaultUnknown = !range.Contains(defaultValue);
                    c.MemDefault = c.MemDefaultUnknown ? current : defaultValue;
                }

                if (AdlxApi.PowerLimitRangeGet(found, out supported, out current, out range) && supported && range.Max > range.Min)
                {
                    c.PowerSupported = true;
                    c.PowerDefaultRaw = 0; c.PowerRawMin = range.Min; c.PowerRawMax = range.Max;
                    c.PowerPercentMin = range.Min + 100; c.PowerPercentMax = range.Max + 100;
                }

                AdlxIntRange speedRange, tempRange;
                int[] speeds, temps;
                if (AdlxApi.FanStatesGet(found, false, out supported, out speedRange, out tempRange, out speeds, out temps) && supported
                    && speeds != null && speeds.Length >= 2 && speedRange.Max > speedRange.Min && tempRange.Max > tempRange.Min)
                {
                    c.FanSupported = true;
                    c.FanCount = 1;
                    c.FanMin = Math.Max(0, speedRange.Min); c.FanMax = Math.Min(100, speedRange.Max);
                    c.NativeFanCurvePoints = speeds.Length;
                }

                if (!c.CoreSupported && !c.MemSupported && !c.PowerSupported && !c.FanSupported)
                {
                    reason = PerformancePolicy.Text("驱动没有开放手动调节，请更新 Adrenalin 驱动", "The driver exposes no manual tuning; update the Adrenalin driver");
                    return false;
                }
                caps = c;
                reason = "";
                return true;
            }
            catch { return false; }
            finally { AdlxApi.ReleaseAll(gpus); }
        }

        public bool Read(GpuOcCaps caps, out GpuOcState state)
        {
            state = null;
            if (caps == null) return false;
            var s = new GpuOcState { FanManual = new bool[caps.FanCount], FanTarget = new int[caps.FanCount] };
            bool ok = WithGpu(caps, gpu =>
            {
                bool supported;
                AdlxIntRange minRange, maxRange, range;
                int min, minDefault, max, maxDefault, current, defaultValue;
                if (caps.CoreSupported && AdlxApi.GfxClockGet(gpu, out supported, out minRange, out min, out minDefault, out maxRange, out max, out maxDefault)
                    && supported)
                {
                    s.Core = max;
                    s.HasCore = maxRange.Contains(max);
                    if (minRange.Contains(min)) s.MinimumCore = min;
                }
                if (caps.MemSupported && AdlxApi.VramMaxGet(gpu, out supported, out range, out current, out defaultValue)
                    && supported) { s.Mem = current; s.HasMem = range.Contains(current); }
                if (caps.PowerSupported && AdlxApi.PowerLimitRangeGet(gpu, out supported, out current, out range)
                    && supported) { s.PowerRaw = current; s.HasPower = range.Contains(current); }
                if (caps.VoltageSupported && AdlxApi.GfxVoltageGet(gpu, out supported, out range, out current, out defaultValue)
                    && supported) { s.Voltage = current; s.HasVoltage = range.Contains(current); }
                int[] speeds, temps;
                if (caps.FanSupported && AdlxApi.FanStatesGet(gpu, false, out supported, out s.NativeFanSpeedRange,
                    out s.NativeFanTempRange, out speeds, out temps) && supported && speeds != null && temps != null
                    && speeds.Length == caps.NativeFanCurvePoints && temps.Length == speeds.Length)
                    s.NativeFans = PackFanStates(speeds, temps);
                return true;
            });
            if (!ok) return false;
            state = s;
            return true;
        }

        public bool ReadTelemetry(GpuOcCaps caps, GpuTelemetry t)
        {
            if (t == null) return false;
            return WithGpu(caps, gpu =>
            {
                int clock, vramClock, fanRpm, vramMb, voltage;
                double temp, power, usage;
                if (!AdlxApi.GpuMetricsGet(gpu, out clock, out vramClock, out temp, out power, out usage, out fanRpm, out vramMb, out voltage)) return false;
                if (clock >= 0) t.CoreMHz = clock;
                if (vramClock >= 0) t.MemMHz = vramClock;
                if (temp >= 0) t.TempC = (int)Math.Round(temp, MidpointRounding.AwayFromZero);
                if (power >= 0) t.PowerW = power;
                if (usage >= 0) t.LoadPercent = (int)Math.Round(usage, MidpointRounding.AwayFromZero);
                if (fanRpm >= 0) t.FanRpm = fanRpm;
                if (vramMb >= 0) t.VramUsedMb = vramMb;
                if (voltage > 0) t.VoltageMv = voltage;
                int total = AdlxApi.GpuTotalVramMb(gpu);
                if (total > 0) t.VramTotalMb = total;
                return true;
            });
        }

        public bool SetCore(GpuOcCaps caps, int value)
        {
            if (caps == null || !caps.CoreSupported) return false;
            return WithGpu(caps, gpu => AdlxApi.GfxMaxSet(gpu, value));
        }

        public bool SetMem(GpuOcCaps caps, int value)
        {
            if (caps == null || !caps.MemSupported) return false;
            return WithGpu(caps, gpu => AdlxApi.VramMaxSet(gpu, value));
        }

        public bool SetPowerRaw(GpuOcCaps caps, long raw)
        {
            if (caps == null || !caps.PowerSupported || raw < caps.PowerRawMin || raw > caps.PowerRawMax) return false;
            return WithGpu(caps, gpu => AdlxApi.PowerLimitWrite(gpu, (int)raw));
        }

        public bool SetTempLimit(GpuOcCaps caps, int celsius)
        {
            return false;
        }

        public bool SetLockedCore(GpuOcCaps caps, int mhz)
        {
            if (caps == null || !caps.LockSupported || mhz < caps.LockMin || mhz > caps.LockMax) return false;
            return WithGpu(caps, gpu => AdlxApi.GfxLockSet(gpu, mhz));
        }

        public bool SetMinimumCore(GpuOcCaps caps, int mhz)
        {
            return caps != null && caps.LockSupported && WithGpu(caps, gpu => AdlxApi.GfxMinSet(gpu, mhz));
        }

        public bool ResetLockedCore(GpuOcCaps caps)
        {
            if (caps == null || !caps.LockSupported) return false;
            return WithGpu(caps, gpu =>
            {
                bool supported;
                AdlxIntRange minRange, maxRange;
                int min, minDefault, max, maxDefault;
                if (!AdlxApi.GfxClockGet(gpu, out supported, out minRange, out min, out minDefault, out maxRange, out max, out maxDefault) || !supported) return false;
                int target = minDefault > 0 && minRange.Contains(minDefault) ? minDefault : minRange.Min;
                return AdlxApi.GfxMinSet(gpu, target);
            });
        }

        public bool SetFanPercent(GpuOcCaps caps, int fan, int percent)
        {
            if (caps == null || !caps.FanSupported || fan != 0) return false;
            return WithGpu(caps, gpu =>
            {
                bool supported;
                AdlxIntRange speedRange, tempRange;
                int[] speeds, temps;
                if (!AdlxApi.FanStatesGet(gpu, false, out supported, out speedRange, out tempRange, out speeds, out temps) || !supported) return false;
                int speed = Snap(speedRange, percent);
                for (int i = 0; i < speeds.Length; i++) speeds[i] = speed;
                return AdlxApi.FanStatesSet(gpu, speeds, temps);
            });
        }

        public bool SetFanAuto(GpuOcCaps caps, int fan)
        {
            if (caps == null || !caps.FanSupported || fan != 0) return false;
            return WithGpu(caps, gpu =>
            {
                bool supported;
                AdlxIntRange speedRange, tempRange;
                int[] speeds, temps;
                if (!AdlxApi.FanStatesGet(gpu, true, out supported, out speedRange, out tempRange, out speeds, out temps) || !supported) return false;
                return AdlxApi.FanStatesSet(gpu, speeds, temps);
            });
        }

        public bool SetVoltage(GpuOcCaps caps, int value)
        {
            if (caps == null || !caps.VoltageSupported || value < caps.VoltageMin || value > caps.VoltageMax) return false;
            return WithGpu(caps, gpu => AdlxApi.GfxVoltageSet(gpu, value));
        }

        public bool SetCurveOffsets(GpuOcCaps caps, int[] offsetsMHz)
        {
            return false;
        }

        public bool SetFanCurve(GpuOcCaps caps, GpuFanPoint[] points)
        {
            if (caps == null || !caps.FanSupported || caps.NativeFanCurvePoints <= 0 || points == null || points.Length < 2) return false;
            return WithGpu(caps, gpu =>
            {
                bool supported;
                AdlxIntRange speedRange, tempRange;
                int[] current, currentTemps, speeds, temps;
                if (!AdlxApi.FanStatesGet(gpu, false, out supported, out speedRange, out tempRange, out current, out currentTemps) || !supported) return false;
                if (!BuildFanStates(points, current.Length, speedRange, tempRange, out speeds, out temps)) return false;
                return AdlxApi.FanStatesSet(gpu, speeds, temps);
            });
        }

        private static int[] PackFanStates(int[] speeds, int[] temps)
        {
            var states = new int[speeds.Length * 2];
            for (int i = 0; i < speeds.Length; i++)
            {
                states[i * 2] = temps[i];
                states[i * 2 + 1] = speeds[i];
            }
            return states;
        }

        internal static int[] PlanFans(GpuOcProfile profile, GpuOcState state, int count)
        {
            if (state.NativeFans == null || state.NativeFans.Length != count * 2 || count < 2 || count > 16) return null;
            for (int i = 0; i < count; i++)
                if (!state.NativeFanTempRange.Contains(state.NativeFans[2 * i]) || !state.NativeFanSpeedRange.Contains(state.NativeFans[2 * i + 1]))
                    return null;
            if (profile.FanMode == GpuFanMode.Fixed)
            {
                var fixedStates = (int[])state.NativeFans.Clone();
                int speed = Snap(state.NativeFanSpeedRange, profile.FanFixed);
                for (int i = 1; i < fixedStates.Length; i += 2) fixedStates[i] = speed;
                return fixedStates;
            }
            int[] speeds, temps;
            return BuildFanStates(GpuOverclock.NativeCurve(profile.FanCurve, count), count,
                state.NativeFanSpeedRange, state.NativeFanTempRange, out speeds, out temps) ? PackFanStates(speeds, temps) : null;
        }

        public bool SetNativeFans(GpuOcCaps caps, int[] states)
        {
            if (caps == null || !caps.FanSupported || states == null || states.Length != caps.NativeFanCurvePoints * 2) return false;
            int[] temps = new int[caps.NativeFanCurvePoints], speeds = new int[temps.Length];
            for (int i = 0; i < temps.Length; i++)
            {
                temps[i] = states[i * 2];
                speeds[i] = states[i * 2 + 1];
            }
            return WithGpu(caps, gpu => AdlxApi.FanStatesSet(gpu, speeds, temps));
        }

        internal static int Snap(AdlxIntRange range, int value)
        {
            int v = Math.Max(range.Min, Math.Min(range.Max, value));
            if (range.Step > 1) v = range.Min + (v - range.Min) / range.Step * range.Step;
            return v;
        }

        internal static bool BuildFanStates(GpuFanPoint[] points, int count, AdlxIntRange speedRange, AdlxIntRange tempRange,
            out int[] speeds, out int[] temps)
        {
            speeds = null;
            temps = null;
            if (points == null || count < 2) return false;
            List<GpuFanPoint> curve = GpuOcProfile.NormalizeCurve(points, speedRange.Min, speedRange.Max);
            if (curve.Count < 2) return false;
            var s = new int[count];
            var t = new int[count];
            bool direct = curve.Count == count;
            if (direct)
            {
                for (int i = 0; i < count; i++)
                {
                    t[i] = Snap(tempRange, curve[i].TempC);
                    if (i > 0 && t[i] <= t[i - 1]) { direct = false; break; }
                    s[i] = Snap(speedRange, curve[i].Percent);
                }
            }
            if (!direct)
            {
                int lo = Snap(tempRange, curve[0].TempC), hi = Snap(tempRange, curve[curve.Count - 1].TempC);
                for (int i = 0; i < count; i++)
                {
                    t[i] = Snap(tempRange, lo + (int)Math.Round((hi - lo) * i / (double)(count - 1), MidpointRounding.AwayFromZero));
                    if (i > 0 && t[i] <= t[i - 1]) return false;
                    s[i] = Snap(speedRange, GpuOcProfile.CurveSpeed(curve, t[i]));
                }
            }
            for (int i = 1; i < count; i++)
                if (s[i] < s[i - 1]) s[i] = s[i - 1];
            speeds = s;
            temps = t;
            return true;
        }
    }
}
