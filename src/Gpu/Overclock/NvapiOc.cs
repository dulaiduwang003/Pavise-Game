using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace PaviseApp
{
    internal static class NvapiOc
    {
        private const uint IdInitialize = 0x0150E828, IdUnload = 0xD22BDD7E, IdEnumGpus = 0xE5AC921F;
        private const uint IdBoostMask = 0x507B4B59, IdVfpCurve = 0x21537AD4, IdBoostTableGet = 0x23F1B133, IdBoostTableSet = 0x0733E009;
        private const uint IdVoltageBoostGet = 0x9DF23CA1, IdVoltageBoostSet = 0xB9306D9B, IdCurrentVoltage = 0x465F9BCF;
        private const int MaskSize = 0x182C, VfpSize = 0x1C28, TableSize = 0x2420, VoltageBoostSize = 0x28, CurrentVoltageSize = 0x4C;
        private const int EntriesOffset = 0x44, MaskOffset = 4, MaskBytes = 16;
        private const int VfpStride = 0x1C, VfpFreq = 4, VfpVoltage = 8;
        private const int TableStride = 0x24, TableDelta = 0x14;
        private const int VoltageBoostPercent = 4, CurrentVoltageValue = 0x28;
        private const int MaxPoints = 128;

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int Fn0();
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int FnEnum([Out] IntPtr[] handles, out int count);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int FnGpuBuf(IntPtr gpu, IntPtr buffer);

        [DllImport("nvapi64.dll", EntryPoint = "nvapi_QueryInterface", CallingConvention = CallingConvention.Cdecl)]
        private static extern IntPtr QueryInterface(uint id);

        private static readonly object sync = new object();
        private static IntPtr gpu;

        private static FnGpuBuf Fn(uint id)
        {
            IntPtr p = QueryInterface(id);
            return p == IntPtr.Zero ? null : (FnGpuBuf)Marshal.GetDelegateForFunctionPointer(p, typeof(FnGpuBuf));
        }

        private static bool Ready()
        {
            gpu = IntPtr.Zero;
            try
            {
                IntPtr init = QueryInterface(IdInitialize), en = QueryInterface(IdEnumGpus);
                if (init == IntPtr.Zero || en == IntPtr.Zero) return false;
                if (((Fn0)Marshal.GetDelegateForFunctionPointer(init, typeof(Fn0)))() != 0) return false;
                var handles = new IntPtr[64];
                int count;
                if (((FnEnum)Marshal.GetDelegateForFunctionPointer(en, typeof(FnEnum)))(handles, out count) != 0 || count != 1)
                {
                    Release();
                    return false;
                }
                gpu = handles[0];
                return true;
            }
            catch (DllNotFoundException) { return false; }
            catch (EntryPointNotFoundException) { return false; }
        }

        private static void Release()
        {
            gpu = IntPtr.Zero;
            try
            {
                IntPtr unload = QueryInterface(IdUnload);
                if (unload != IntPtr.Zero) ((Fn0)Marshal.GetDelegateForFunctionPointer(unload, typeof(Fn0)))();
            }
            catch { }
        }

        private static IntPtr Alloc(int size)
        {
            IntPtr buffer = Marshal.AllocHGlobal(size);
            for (int i = 0; i < size; i += 4) Marshal.WriteInt32(buffer, i, 0);
            Marshal.WriteInt32(buffer, 0, size | (1 << 16));
            return buffer;
        }

        private static int Call(uint id, IntPtr buffer)
        {
            FnGpuBuf fn = Fn(id);
            return fn == null ? int.MinValue : fn(gpu, buffer);
        }

        internal static bool ReadVoltageBoost(out int percent)
        {
            percent = 0;
            lock (sync)
            {
                if (!Ready()) return false;
                try
                {
                    IntPtr b = Alloc(VoltageBoostSize);
                    try
                    {
                        if (Call(IdVoltageBoostGet, b) != 0) return false;
                        percent = Marshal.ReadInt32(b, VoltageBoostPercent);
                        return percent >= 0 && percent <= 100;
                    }
                    finally { Marshal.FreeHGlobal(b); }
                }
                finally { Release(); }
            }
        }

        internal static bool WriteVoltageBoost(int percent)
        {
            if (percent < 0 || percent > 100) return false;
            lock (sync)
            {
                if (!Ready()) return false;
                try
                {
                    IntPtr b = Alloc(VoltageBoostSize);
                    try
                    {
                        Marshal.WriteInt32(b, VoltageBoostPercent, percent);
                        return Call(IdVoltageBoostSet, b) == 0;
                    }
                    finally { Marshal.FreeHGlobal(b); }
                }
                finally { Release(); }
            }
        }

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int FnTach(IntPtr handle, out uint rpm);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int FnThermal(IntPtr handle, uint sensor, ref ThermalSettings settings);

        [StructLayout(LayoutKind.Sequential)]
        private struct ThermalSensor
        {
            internal int Controller, Minimum, Maximum, Current, Target;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct ThermalSettings
        {
            internal uint Version, Count;
            internal ThermalSensor First, Second, Third;
        }

        // Share the single-GPU session with the existing voltage read. Only the
        // visible dashboard requests these optional sensors, never the fan worker.
        internal static void ReadSensors(GpuTelemetry sample)
        {
            lock (sync)
            {
                if (!Ready()) return;
                try
                {
                    IntPtr b = Alloc(CurrentVoltageSize);
                    try
                    {
                        if (Call(IdCurrentVoltage, b) == 0)
                        {
                            int mv = Marshal.ReadInt32(b, CurrentVoltageValue) / 1000;
                            if (mv > 0) sample.VoltageMv = mv;
                        }
                    }
                    finally { Marshal.FreeHGlobal(b); }
                    if (!sample.IncludeDashboardSensors) return;
                    IntPtr tach = QueryInterface(0x5f608315); // NvAPI_GPU_GetTachReading
                    uint rpm;
                    if (tach != IntPtr.Zero && ((FnTach)Marshal.GetDelegateForFunctionPointer(tach, typeof(FnTach)))(gpu, out rpm) == 0
                        && rpm <= 30000) sample.FanRpm = (int)rpm;

                    IntPtr thermal = QueryInterface(0xe3640a56); // NvAPI_GPU_GetThermalSettings
                    if (thermal != IntPtr.Zero)
                    {
                        var settings = new ThermalSettings { Version = (uint)Marshal.SizeOf(typeof(ThermalSettings)) | (2u << 16) };
                        const uint allTargets = 15;
                        const int memoryTarget = 2;
                        if (((FnThermal)Marshal.GetDelegateForFunctionPointer(thermal, typeof(FnThermal)))(gpu, allTargets, ref settings) == 0
                            && settings.Count <= 3)
                        {
                            for (int i = 0; i < settings.Count; i++)
                            {
                                var t = i == 0 ? settings.First : i == 1 ? settings.Second : settings.Third;
                                if (t.Target == memoryTarget && t.Current > 0 && t.Current < 160)
                                    sample.MemoryC = Math.Max(sample.MemoryC, t.Current);
                            }
                        }
                    }
                    // GeForce cards report only the core sensor publicly; GDDR6X junction
                    // temperature comes from the private sensor table instead.
                    if (sample.MemoryC <= 0)
                    {
                        int junction = ReadMemoryJunction();
                        if (junction > 0) sample.MemoryC = junction;
                    }
                }
                finally { Release(); }
            }
        }

        // NvAPI_GPU_ThermalGetSensors (private). Layout: version, mask, 8 reserved
        // ints, then 32 sensor slots in 1/256 °C; slot 9 is memory junction.
        private const uint IdThermalSensors = 0x65FE3AAD;
        private const int ThermalSensorsSize = 8 + 8 * 4 + 32 * 4, ThermalSensorsMask = 4, ThermalSensorsValues = 8 + 8 * 4;
        private const int MemoryJunctionSlot = 9;
        private static uint thermalSensorsMask; // 0 = not probed yet
        private static bool thermalSensorsUnsupported;

        private static int QueryThermalSensors(uint mask, int slot)
        {
            IntPtr b = Marshal.AllocHGlobal(ThermalSensorsSize);
            try
            {
                for (int i = 0; i < ThermalSensorsSize; i += 4) Marshal.WriteInt32(b, i, 0);
                Marshal.WriteInt32(b, 0, ThermalSensorsSize | (2 << 16));
                Marshal.WriteInt32(b, ThermalSensorsMask, unchecked((int)mask));
                if (Call(IdThermalSensors, b) != 0) return int.MinValue;
                return slot < 0 ? 0 : Marshal.ReadInt32(b, ThermalSensorsValues + slot * 4);
            }
            finally { Marshal.FreeHGlobal(b); }
        }

        // Caller holds sync and an initialized session.
        private static int ReadMemoryJunction()
        {
            if (thermalSensorsUnsupported) return -1;
            try
            {
                if (thermalSensorsMask == 0)
                {
                    // The driver rejects masks naming sensors the card lacks, so
                    // widen bit by bit and keep every bit it accepted.
                    uint accepted = 0;
                    for (int bit = 0; bit < 32; bit++)
                    {
                        if (QueryThermalSensors(1u << bit, -1) == int.MinValue) break;
                        accepted |= 1u << bit;
                    }
                    if ((accepted & (1u << MemoryJunctionSlot)) == 0)
                    {
                        thermalSensorsUnsupported = true;
                        return -1;
                    }
                    thermalSensorsMask = accepted;
                }
                int raw = QueryThermalSensors(thermalSensorsMask, MemoryJunctionSlot);
                if (raw == int.MinValue || raw <= 0) return -1;
                int celsius = (raw + 128) / 256;
                return celsius > 0 && celsius < 160 ? celsius : -1;
            }
            catch (EntryPointNotFoundException) { thermalSensorsUnsupported = true; return -1; }
        }

        private static bool ReadMask(byte[] mask)
        {
            IntPtr b = Alloc(MaskSize);
            try
            {
                if (Call(IdBoostMask, b) != 0) return false;
                Marshal.Copy(IntPtr.Add(b, MaskOffset), mask, 0, MaskBytes);
                return true;
            }
            finally { Marshal.FreeHGlobal(b); }
        }

        private static bool MaskBit(byte[] mask, int index) { return (mask[index / 8] & (1 << (index % 8))) != 0; }

        internal static bool ReadCurve(out int[] indexes, out GpuVfPoint[] points, out int[] offsetsMHz)
        {
            indexes = null; points = null; offsetsMHz = null;
            lock (sync)
            {
                if (!Ready()) return false;
                try
                {
                    var mask = new byte[MaskBytes];
                    if (!ReadMask(mask)) return false;
                    IntPtr vfp = Alloc(VfpSize), table = Alloc(TableSize);
                    try
                    {
                        Marshal.Copy(mask, 0, IntPtr.Add(vfp, MaskOffset), MaskBytes);
                        Marshal.Copy(mask, 0, IntPtr.Add(table, MaskOffset), MaskBytes);
                        if (Call(IdVfpCurve, vfp) != 0 || Call(IdBoostTableGet, table) != 0) return false;
                        var idx = new List<int>();
                        var pts = new List<GpuVfPoint>();
                        var offs = new List<int>();
                        int lastVoltage = 0;
                        for (int i = 0; i < MaxPoints; i++)
                        {
                            if (!MaskBit(mask, i)) continue;
                            int type = Marshal.ReadInt32(vfp, EntriesOffset + i * VfpStride);
                            int freq = Marshal.ReadInt32(vfp, EntriesOffset + i * VfpStride + VfpFreq);
                            int volt = Marshal.ReadInt32(vfp, EntriesOffset + i * VfpStride + VfpVoltage);
                            if (type != 0 || freq <= 0 || volt <= 0 || volt < lastVoltage) continue;
                            int delta = Marshal.ReadInt32(table, EntriesOffset + i * TableStride + TableDelta);
                            lastVoltage = volt;
                            idx.Add(i);
                            pts.Add(new GpuVfPoint((int)Math.Round(volt / 1000.0), (freq - delta) / 1000));
                            offs.Add(delta / 1000);
                        }
                        if (pts.Count < 8) return false;
                        indexes = idx.ToArray(); points = pts.ToArray(); offsetsMHz = offs.ToArray();
                        return true;
                    }
                    finally { Marshal.FreeHGlobal(vfp); Marshal.FreeHGlobal(table); }
                }
                finally { Release(); }
            }
        }

        internal static bool WriteCurve(int[] indexes, int[] offsetsMHz)
        {
            if (indexes == null || offsetsMHz == null || indexes.Length != offsetsMHz.Length) return false;
            lock (sync)
            {
                if (!Ready()) return false;
                try
                {
                    var mask = new byte[MaskBytes];
                    if (!ReadMask(mask)) return false;
                    IntPtr table = Alloc(TableSize);
                    try
                    {
                        Marshal.Copy(mask, 0, IntPtr.Add(table, MaskOffset), MaskBytes);
                        if (Call(IdBoostTableGet, table) != 0) return false;
                        for (int i = 0; i < indexes.Length; i++)
                        {
                            if (indexes[i] < 0 || indexes[i] >= MaxPoints || !MaskBit(mask, indexes[i])) return false;
                            Marshal.WriteInt32(table, EntriesOffset + indexes[i] * TableStride + TableDelta, offsetsMHz[i] * 1000);
                        }
                        return Call(IdBoostTableSet, table) == 0;
                    }
                    finally { Marshal.FreeHGlobal(table); }
                }
                finally { Release(); }
            }
        }
    }
}
