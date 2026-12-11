namespace PaviseApp
{
    internal sealed class OverviewResourceSnapshot
    {
        internal double? CpuPercent;

        internal double? GpuPercent;
        internal double? GpuLastKnownPercent;

        internal ulong TotalMemoryBytes;

        internal ulong UsedMemoryBytes;

        internal string GpuUsageDescription;

        internal OverviewThermalSnapshot Thermal;
    }
}
