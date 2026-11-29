using System;

namespace PaviseApp
{
    internal static class BackgroundGovernancePolicy
    {
        internal const long FocusIoBandwidth = 10L * 1024 * 1024;

        internal static uint FocusCpuRate(int logicalProcessors)
        {
            return logicalProcessors <= 2 ? 0 : (uint)Math.Round(10000.0 / logicalProcessors, MidpointRounding.AwayFromZero);
        }
    }
}
