using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace PaviseApp
{
    internal enum GpuOcVendor
    {
        None,
        Nvidia,
        Amd
    }

    internal enum GpuClockKind
    {
        Offset,
        Absolute
    }

    internal enum GpuVoltageKind
    {
        Percent,
        Millivolt
    }

    internal struct GpuVfPoint
    {
        internal int VoltageMv, FreqMHz;

        internal GpuVfPoint(int voltageMv, int freqMHz) { VoltageMv = voltageMv; FreqMHz = freqMHz; }
    }

    internal struct GpuVfOffset
    {
        internal int VoltageMv, OffsetMHz, TargetMHz;

        internal GpuVfOffset(int voltageMv, int offsetMHz, int targetMHz = 0) { VoltageMv = voltageMv; OffsetMHz = offsetMHz; TargetMHz = targetMHz; }

        internal bool SameAs(GpuVfOffset other)
        {
            if (VoltageMv != other.VoltageMv) return false;
            if (TargetMHz > 0 && other.TargetMHz > 0) return TargetMHz == other.TargetMHz;
            return OffsetMHz == other.OffsetMHz;
        }
    }

    internal enum GpuFanMode
    {
        Auto,
        Fixed,
        Curve
    }

    internal struct GpuFanPoint
    {
        internal int TempC, Percent;

        internal GpuFanPoint(int tempC, int percent) { TempC = tempC; Percent = percent; }
    }

    internal sealed class GpuOcCaps
    {
        internal GpuOcVendor Vendor;
        internal string DeviceId = "", Name = "";
        internal GpuClockKind ClockKind;
        internal bool CoreSupported, MemSupported, PowerSupported, TempSupported, LockSupported, FanSupported;
        internal int CoreMin, CoreMax, CoreDefault, MemMin, MemMax, MemDefault;
        internal bool CoreDefaultUnknown, MemDefaultUnknown, VoltageDefaultUnknown;
        internal int PowerPercentMin, PowerPercentMax;
        internal long PowerDefaultRaw, PowerRawMin, PowerRawMax;
        internal bool PowerLimitReadOnly;
        internal int TempMin, TempMax, TempDefault;
        internal int LockMin, LockMax;
        internal bool LockUnavailable;
        internal int FanCount, FanMin, FanMax;
        internal int NativeFanCurvePoints;
        internal bool VoltageSupported;
        internal GpuVoltageKind VoltageKind;
        internal int VoltageMin, VoltageMax, VoltageDefault;
        internal bool CurveSupported;
        internal GpuVfPoint[] Curve = new GpuVfPoint[0];
        internal int CurveOffsetMin, CurveOffsetMax;
        internal int[] CurveDriverIndexes = new int[0];
        // The probe saw non-zero offsets. Points another tool pulled below a lower point
        // are reported flat, so Curve is only an upper bound until CalibrateCurve runs.
        internal bool CurveBaseUncertain;

        // Other tools can leave per-point offsets beyond the editor range, for example
        // under a flattened undervolt. Such values may be kept and written back as
        // originals. Pavise's own targets stay within CurveOffsetMin..CurveOffsetMax.
        internal const int CurveOriginalLimitMHz = 5000;

        internal bool CurveFits(int[] offsets, bool original)
        {
            if (Curve == null || offsets == null || offsets.Length != Curve.Length || offsets.Length == 0 || offsets.Length > 255) return false;
            int min = original ? Math.Min(CurveOffsetMin, -CurveOriginalLimitMHz) : CurveOffsetMin;
            int max = original ? Math.Max(CurveOffsetMax, CurveOriginalLimitMHz) : CurveOffsetMax;
            foreach (int offset in offsets)
                if (offset < min || offset > max) return false;
            return true;
        }

        internal void RefuseLock()
        {
            LockSupported = false;
            LockUnavailable = true;
        }

        internal bool ValidPowerRaw(long raw)
        {
            // ADLX reports a signed offset from 100%. NVML reports an absolute limit in mW.
            return PowerSupported && PowerRawMin <= raw && raw <= PowerRawMax
                && (Vendor == GpuOcVendor.Amd || raw > 0 && raw < uint.MaxValue);
        }

        internal bool AcceptsPower(int? percent)
        {
            if (!percent.HasValue) return true;
            if (!PowerSupported || percent.Value < PowerPercentMin || percent.Value > PowerPercentMax) return false;
            long raw = PowerRawFromPercent(percent.Value);
            return ValidPowerRaw(raw) && PowerPercentFromRaw(raw) == percent.Value;
        }

        internal long PowerRawFromPercent(int percent)
        {
            if (Vendor == GpuOcVendor.Amd) return percent - 100;
            long raw = PowerDefaultRaw * percent / 100;
            return Math.Max(PowerRawMin, Math.Min(PowerRawMax, raw));
        }

        internal int PowerPercentFromRaw(long raw)
        {
            if (Vendor == GpuOcVendor.Amd) return (int)raw + 100;
            return PowerDefaultRaw <= 0 ? 100 : (int)Math.Round(raw * 100.0 / PowerDefaultRaw, MidpointRounding.AwayFromZero);
        }
    }

    internal sealed class GpuOcState
    {
        internal int Core, Mem;
        internal int? MinimumCore;
        // Native fan states are alternating temperature and speed, in driver order.
        internal int[] NativeFans;
        internal AdlxIntRange NativeFanSpeedRange, NativeFanTempRange;
        internal long PowerRaw;
        internal int TempLimit;
        internal bool[] FanManual = new bool[0];
        internal int[] FanTarget = new int[0];
        internal bool HasCore, HasMem, HasPower, HasTemp;
        internal int Voltage;
        internal bool HasVoltage;
        internal int[] CurveOffsets;
    }

    internal sealed class GpuTelemetry
    {
        internal int CoreMHz = -1, MemMHz = -1, TempC = -1, LoadPercent = -1, FanPercent = -1, FanRpm = -1, VoltageMv = -1;
        internal bool IncludeDashboardSensors;
        internal int MemoryC = -1;
        internal double PowerW = -1, EnforcedPowerLimitW = -1;
        internal long VramUsedMb = -1, VramTotalMb = -1;
    }

    internal sealed class GpuOcProfile
    {
        internal const int FanCurveMaxPoints = 8;

        private GpuOcVendor vendor;
        private string deviceId;

        internal bool Bound { get { return !string.IsNullOrEmpty(deviceId); } }

        internal bool Matches(GpuOcCaps caps)
        {
            return Bound && caps != null && vendor == caps.Vendor
                && string.Equals(deviceId, caps.DeviceId, StringComparison.OrdinalIgnoreCase);
        }

        internal void BindTo(GpuOcCaps caps)
        {
            vendor = caps.Vendor;
            deviceId = caps.DeviceId;
        }

        internal int? Core, Mem, PowerPercent, TempLimit, LockedCore, Voltage;
        internal List<GpuVfOffset> VfCurve;
        internal GpuFanMode FanMode = GpuFanMode.Auto;
        internal int FanFixed = 50;
        internal List<GpuFanPoint> FanCurve = DefaultCurve();

        internal static List<GpuFanPoint> DefaultCurve()
        {
            return new List<GpuFanPoint> { new GpuFanPoint(30, 30), new GpuFanPoint(50, 40), new GpuFanPoint(65, 55), new GpuFanPoint(75, 75), new GpuFanPoint(85, 100) };
        }

        internal bool IsEmpty
        {
            get
            {
                return !Core.HasValue && !Mem.HasValue && !PowerPercent.HasValue && !TempLimit.HasValue && !LockedCore.HasValue && !Voltage.HasValue
                    && VfCurve == null && FanMode == GpuFanMode.Auto;
            }
        }

        internal GpuOcProfile Clone()
        {
            var copy = (GpuOcProfile)MemberwiseClone();
            copy.FanCurve = new List<GpuFanPoint>(FanCurve);
            copy.VfCurve = VfCurve == null ? null : new List<GpuVfOffset>(VfCurve);
            return copy;
        }

        internal bool SameAs(GpuOcProfile other)
        {
            if (other == null || Core != other.Core || Mem != other.Mem || PowerPercent != other.PowerPercent
                || TempLimit != other.TempLimit || LockedCore != other.LockedCore || Voltage != other.Voltage
                || FanMode != other.FanMode || FanFixed != other.FanFixed || FanCurve.Count != other.FanCurve.Count
                || (VfCurve == null) != (other.VfCurve == null)) return false;
            for (int i = 0; i < FanCurve.Count; i++)
                if (FanCurve[i].TempC != other.FanCurve[i].TempC || FanCurve[i].Percent != other.FanCurve[i].Percent) return false;
            if (VfCurve == null) return true;
            if (VfCurve.Count != other.VfCurve.Count) return false;
            for (int i = 0; i < VfCurve.Count; i++)
                if (!VfCurve[i].SameAs(other.VfCurve[i])) return false;
            return true;
        }

        private static string N(int? value) { return value.HasValue ? value.Value.ToString(CultureInfo.InvariantCulture) : ""; }

        internal string Encode()
        {
            var curve = new StringBuilder();
            foreach (GpuFanPoint point in FanCurve)
            {
                if (curve.Length > 0) curve.Append(',');
                curve.Append(point.TempC.ToString(CultureInfo.InvariantCulture)).Append(':').Append(point.Percent.ToString(CultureInfo.InvariantCulture));
            }
            var vf = new StringBuilder();
            if (VfCurve != null)
            {
                vf.Append('c');
                for (int i = 0; i < VfCurve.Count; i++)
                {
                    vf.Append(i == 0 ? "" : ",").Append(VfCurve[i].VoltageMv.ToString(CultureInfo.InvariantCulture)).Append(':').Append(VfCurve[i].OffsetMHz.ToString(CultureInfo.InvariantCulture));
                    if (VfCurve[i].TargetMHz > 0) vf.Append(':').Append(VfCurve[i].TargetMHz.ToString(CultureInfo.InvariantCulture));
                }
            }
            string values = N(Core) + ";" + N(Mem) + ";" + N(PowerPercent) + ";" + N(TempLimit) + ";" + N(LockedCore) + ";"
                + ((int)FanMode).ToString(CultureInfo.InvariantCulture) + ";" + FanFixed.ToString(CultureInfo.InvariantCulture) + ";" + curve
                + ";" + N(Voltage) + ";" + vf;
            if (!Bound) return "v2;" + values;
            return "v3;" + values + ";" + ((int)vendor).ToString(CultureInfo.InvariantCulture) + ";"
                + Convert.ToBase64String(Encoding.UTF8.GetBytes(deviceId));
        }

        private static bool TryN(string raw, out int? value)
        {
            value = null;
            if (raw.Length == 0) return true;
            int parsed;
            if (!int.TryParse(raw, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out parsed)) return false;
            value = parsed;
            return true;
        }

        internal static bool TryDecode(string raw, out GpuOcProfile profile)
        {
            profile = null;
            if (string.IsNullOrEmpty(raw)) return false;
            string[] p = raw.Split(';');
            bool bound = p.Length == 13 && p[0] == "v3";
            if (!bound && !(p.Length == 9 && p[0] == "v1") && !(p.Length == 11 && p[0] == "v2")) return false;
            var result = new GpuOcProfile();
            if (bound)
            {
                int vendor;
                if (!int.TryParse(p[11], NumberStyles.None, CultureInfo.InvariantCulture, out vendor)
                    || vendor < (int)GpuOcVendor.Nvidia || vendor > (int)GpuOcVendor.Amd) return false;
                result.vendor = (GpuOcVendor)vendor;
                try { result.deviceId = new UTF8Encoding(false, true).GetString(Convert.FromBase64String(p[12])); }
                catch (FormatException) { return false; }
                catch (ArgumentException) { return false; }
                if (!result.Bound || result.deviceId.Length > 512) return false;
            }
            int fan, fixedSpeed;
            if (!TryN(p[1], out result.Core) || !TryN(p[2], out result.Mem) || !TryN(p[3], out result.PowerPercent)
                || !TryN(p[4], out result.TempLimit) || !TryN(p[5], out result.LockedCore)
                || !int.TryParse(p[6], NumberStyles.None, CultureInfo.InvariantCulture, out fan) || fan > (int)GpuFanMode.Curve
                || !int.TryParse(p[7], NumberStyles.None, CultureInfo.InvariantCulture, out fixedSpeed) || fixedSpeed > 100) return false;
            result.FanMode = (GpuFanMode)fan;
            result.FanFixed = fixedSpeed;
            result.FanCurve = new List<GpuFanPoint>();
            if (p[8].Length > 0)
            {
                foreach (string item in p[8].Split(','))
                {
                    string[] pair = item.Split(':');
                    int t, s;
                    if (pair.Length != 2 || !int.TryParse(pair[0], NumberStyles.None, CultureInfo.InvariantCulture, out t)
                        || !int.TryParse(pair[1], NumberStyles.None, CultureInfo.InvariantCulture, out s) || t > 120 || s > 100) return false;
                    result.FanCurve.Add(new GpuFanPoint(t, s));
                }
            }
            if (result.FanCurve.Count > FanCurveMaxPoints) return false;
            if (p.Length >= 11)
            {
                if (!TryN(p[9], out result.Voltage)) return false;
                if (p[10].Length > 0)
                {
                    if (p[10][0] != 'c') return false;
                    result.VfCurve = new List<GpuVfOffset>();
                    string body = p[10].Substring(1);
                    if (body.Length > 0)
                    {
                        foreach (string item in body.Split(','))
                        {
                            string[] pair = item.Split(':');
                            int mv, off, target = 0;
                            if (pair.Length != 2 && pair.Length != 3 || !int.TryParse(pair[0], NumberStyles.None, CultureInfo.InvariantCulture, out mv)
                                || !int.TryParse(pair[1], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out off) || mv > 2000
                                || pair.Length == 3 && (!int.TryParse(pair[2], NumberStyles.None, CultureInfo.InvariantCulture, out target) || target == 0 || target > 10000)) return false;
                            result.VfCurve.Add(new GpuVfOffset(mv, off, target));
                        }
                    }
                    if (result.VfCurve.Count > 255) return false;
                }
            }
            if (result.FanCurve.Count < 2) result.FanCurve = DefaultCurve();
            profile = result;
            return true;
        }

        internal static List<GpuFanPoint> NormalizeCurve(IEnumerable<GpuFanPoint> points, int min, int max)
        {
            var sorted = new List<GpuFanPoint>(points);
            sorted.Sort((a, b) => a.TempC.CompareTo(b.TempC));
            var result = new List<GpuFanPoint>();
            int floor = min;
            foreach (GpuFanPoint point in sorted)
            {
                if (result.Count > 0 && result[result.Count - 1].TempC == point.TempC) continue;
                int speed = Math.Max(floor, Math.Min(max, point.Percent));
                floor = speed;
                result.Add(new GpuFanPoint(Math.Max(0, Math.Min(110, point.TempC)), speed));
                if (result.Count == FanCurveMaxPoints) break;
            }
            return result;
        }

        internal static int CurveSpeed(IList<GpuFanPoint> curve, int tempC)
        {
            if (curve == null || curve.Count == 0) return -1;
            if (tempC <= curve[0].TempC) return curve[0].Percent;
            for (int i = 1; i < curve.Count; i++)
            {
                GpuFanPoint a = curve[i - 1], b = curve[i];
                if (tempC > b.TempC) continue;
                if (b.TempC == a.TempC) return b.Percent;
                return a.Percent + (int)Math.Round((b.Percent - a.Percent) * (tempC - a.TempC) / (double)(b.TempC - a.TempC), MidpointRounding.AwayFromZero);
            }
            return curve[curve.Count - 1].Percent;
        }

        internal GpuOcProfile ClampTo(GpuOcCaps caps)
        {
            GpuOcProfile c = Clone();
            c.Core = Clamp(c.Core, caps.CoreSupported, caps.CoreMin, caps.CoreMax);
            c.Mem = Clamp(c.Mem, caps.MemSupported, caps.MemMin, caps.MemMax);
            c.PowerPercent = Clamp(c.PowerPercent, caps.PowerSupported, caps.PowerPercentMin, caps.PowerPercentMax);
            c.TempLimit = Clamp(c.TempLimit, caps.TempSupported, caps.TempMin, caps.TempMax);
            c.LockedCore = Clamp(c.LockedCore, caps.LockSupported, caps.LockMin, caps.LockMax);
            c.Voltage = Clamp(c.Voltage, caps.VoltageSupported, caps.VoltageMin, caps.VoltageMax);
            if (!caps.CurveSupported) c.VfCurve = null;
            if (c.VfCurve != null)
            {
                c.Core = null;
                var clamped = new List<GpuVfOffset>();
                foreach (GpuVfOffset point in c.VfCurve)
                    clamped.Add(new GpuVfOffset(point.VoltageMv, Math.Max(caps.CurveOffsetMin, Math.Min(caps.CurveOffsetMax, point.OffsetMHz)), point.TargetMHz));
                c.VfCurve = clamped;
            }
            if (!caps.FanSupported) c.FanMode = GpuFanMode.Auto;
            c.FanFixed = Math.Max(caps.FanMin, Math.Min(caps.FanMax <= 0 ? 100 : caps.FanMax, c.FanFixed));
            c.FanCurve = NormalizeCurve(c.FanCurve, caps.FanMin, caps.FanMax <= 0 ? 100 : caps.FanMax);
            if (c.FanCurve.Count < 2) c.FanCurve = NormalizeCurve(DefaultCurve(), caps.FanMin, caps.FanMax <= 0 ? 100 : caps.FanMax);
            return c;
        }

        internal static int[] ExpandCurve(List<GpuVfOffset> offsets, GpuVfPoint[] curve)
        {
            var result = new int[curve.Length];
            if (offsets == null || offsets.Count == 0) return result;
            var sorted = new List<GpuVfOffset>(offsets);
            sorted.Sort((a, b) => a.VoltageMv.CompareTo(b.VoltageMv));
            for (int i = 0; i < curve.Length; i++)
            {
                int value = 0;
                bool found = false;
                foreach (GpuVfOffset point in sorted)
                {
                    if (point.VoltageMv > curve[i].VoltageMv) break;
                    value = point.OffsetMHz;
                    found = true;
                }
                result[i] = found ? value : 0;
            }
            return result;
        }

        internal static List<GpuVfOffset> FromOffsets(GpuVfPoint[] curve, int[] offsets, List<GpuVfOffset> previous)
        {
            var result = new List<GpuVfOffset>();
            for (int start = 0; start < curve.Length;)
            {
                int freq = curve[start].FreqMHz + offsets[start], end = start + 1;
                bool flattened = false;
                for (; end < curve.Length && curve[end].FreqMHz + offsets[end] == freq; end++)
                    flattened |= offsets[end] != offsets[start];
                int target = flattened && end - start >= FlatRunMinPoints ? freq : 0;
                for (int i = start; i < end; i++)
                {
                    bool kept = target == 0 && previous != null && i < previous.Count
                        && previous[i].VoltageMv == curve[i].VoltageMv && previous[i].OffsetMHz == offsets[i];
                    result.Add(new GpuVfOffset(curve[i].VoltageMv, offsets[i], kept ? previous[i].TargetMHz : target));
                }
                start = end;
            }
            return result;
        }

        internal static List<GpuVfOffset> Rebase(List<GpuVfOffset> offsets, GpuOcCaps caps)
        {
            if (offsets == null || caps == null || caps.CurveBaseUncertain) return offsets;
            var stock = new Dictionary<int, int>();
            foreach (GpuVfPoint point in caps.Curve) stock[point.VoltageMv] = point.FreqMHz;
            var result = new List<GpuVfOffset>();
            foreach (GpuVfOffset point in offsets)
            {
                int freq;
                int offset = point.TargetMHz > 0 && stock.TryGetValue(point.VoltageMv, out freq)
                    ? Math.Max(caps.CurveOffsetMin, Math.Min(caps.CurveOffsetMax, point.TargetMHz - freq)) : point.OffsetMHz;
                result.Add(new GpuVfOffset(point.VoltageMv, offset, point.TargetMHz));
            }
            return result;
        }

        private const int FlatRunMinPoints = 3;

        internal static List<GpuVfOffset> Undervolt(GpuVfPoint[] curve, int voltageMv, int freqMHz, int lowerOffsetMHz)
        {
            var result = new List<GpuVfOffset>();
            foreach (GpuVfPoint point in curve)
            {
                int target = point.VoltageMv >= voltageMv ? freqMHz : Math.Min(freqMHz, point.FreqMHz + lowerOffsetMHz);
                result.Add(new GpuVfOffset(point.VoltageMv, target - point.FreqMHz, target == freqMHz ? target : 0));
            }
            return result;
        }

        private static int? Clamp(int? value, bool supported, int min, int max)
        {
            if (!supported || !value.HasValue) return null;
            return Math.Max(min, Math.Min(max, value.Value));
        }
    }
}
