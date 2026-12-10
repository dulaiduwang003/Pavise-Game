namespace PaviseApp
{
    internal sealed class GpuIrqSample
    {
        public string DeviceId = "";

        public string Name = "";

        public string Driver = "";

        public string DriverVersion = "";

        internal InterruptCpuSet ObservedProcessors;

        internal ulong Seen { get { return ObservedProcessors == null ? 0UL : ObservedProcessors.LowMask; } }

        internal bool SeenBeyondMask { get { return ObservedProcessors != null && ObservedProcessors.HasHigherProcessors; } }

        internal bool HasProcessorEvidence { get { return Seen != 0 || SeenBeyondMask; } }

        internal string ObservedProcessorText()
        {
            return ObservedProcessors == null ? "?" : ObservedProcessors.Format();
        }

        public long Events;

        public double P99Us;

        public double MaxUs;

        public bool MultiMessage;

        public bool ExternalPin;

        public bool ConfigurationKnown = true;
    }
}
