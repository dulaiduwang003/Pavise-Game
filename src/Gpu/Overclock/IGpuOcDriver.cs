namespace PaviseApp
{
    internal interface IGpuFanSampler
    {
        bool ReadFans(GpuOcCaps caps, out GpuOcState state, out int temperature);
    }

    internal interface IGpuNativeTuning
    {
        bool SetMinimumCore(GpuOcCaps caps, int mhz);
        bool SetNativeFans(GpuOcCaps caps, int[] states);
    }

    internal interface IGpuOcDriver
    {
        GpuOcVendor Vendor { get; }

        bool Probe(out GpuOcCaps caps, out string reason);

        bool Read(GpuOcCaps caps, out GpuOcState state);

        bool ReadTelemetry(GpuOcCaps caps, GpuTelemetry telemetry);

        bool SetCore(GpuOcCaps caps, int value);

        bool SetMem(GpuOcCaps caps, int value);

        bool SetPowerRaw(GpuOcCaps caps, long raw);

        bool SetTempLimit(GpuOcCaps caps, int celsius);

        bool SetLockedCore(GpuOcCaps caps, int mhz);

        bool ResetLockedCore(GpuOcCaps caps);

        bool SetFanPercent(GpuOcCaps caps, int fan, int percent);

        bool SetFanAuto(GpuOcCaps caps, int fan);

        bool SetVoltage(GpuOcCaps caps, int value);

        bool SetCurveOffsets(GpuOcCaps caps, int[] offsetsMHz);

        bool SetFanCurve(GpuOcCaps caps, GpuFanPoint[] points);
    }
}
