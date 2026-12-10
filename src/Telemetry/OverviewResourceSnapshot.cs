namespace PaviseApp
{
    internal sealed class OverviewResourceSnapshot
    {
        internal double? CpuPercent;

        internal double? GpuPercent;

        internal ulong TotalMemoryBytes;

        internal ulong UsedMemoryBytes;

        internal string GpuUsageDescription;

        internal string GpuUsageStatus;

        internal OverviewThermalSnapshot Thermal;
    }
}
