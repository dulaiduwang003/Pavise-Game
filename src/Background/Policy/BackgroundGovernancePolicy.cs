namespace PaviseApp
{
    internal static class BackgroundGovernancePolicy
    {
        // Windows Job 的 CpuRate 以整机 CPU 的 0.01% 为单位
        internal const uint FocusCpuRate = 1;
        internal const long FocusIoBandwidth = 10L * 1024 * 1024;
    }
}
