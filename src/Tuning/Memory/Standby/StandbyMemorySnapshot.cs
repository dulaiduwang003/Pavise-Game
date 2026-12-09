namespace PaviseApp
{
    internal sealed class StandbyMemorySnapshot
    {
        public ulong TotalBytes;

        public ulong AvailableBytes;

        public ulong FreeBytes;

        public ulong StandbyBytes;

        public ulong LowPriorityStandbyBytes;

        public ulong ListBytes;
    }
}
