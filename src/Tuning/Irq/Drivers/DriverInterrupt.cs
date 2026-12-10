using System;
using System.Text;

namespace PaviseApp
{
    internal sealed class DriverInterrupt
    {
        public string Driver;

        public long Dpc;

        public long Isr;

        public double DpcTotalUs;

        public double DpcMaxUs;

        public long DpcOver500Us;

        public long DpcOver1Ms;

        internal readonly InterruptCpuSet Processors = new InterruptCpuSet();

        public ulong CpuMask { get { return Processors.LowMask; } }

        public long BadDuration;

        public long[] DpcBuckets;
    }

    internal sealed class InterruptCpuSet
    {
        internal ulong LowMask { get; private set; }

        private ulong[] higherMasks;

        internal bool HasHigherProcessors { get { return higherMasks != null; } }

        internal void Record(int processorIndex)
        {
            int word = processorIndex >> 6;
            ulong bit = 1UL << (processorIndex & 63);
            if (word == 0)
            {
                LowMask |= bit;
                return;
            }

            if (higherMasks == null || higherMasks.Length < word)
            {
                Array.Resize(ref higherMasks, word);
            }
            higherMasks[word - 1] |= bit;
        }

        internal void Merge(InterruptCpuSet source)
        {
            LowMask |= source.LowMask;
            if (!source.HasHigherProcessors) return;

            if (higherMasks == null || higherMasks.Length < source.higherMasks.Length)
            {
                Array.Resize(ref higherMasks, source.higherMasks.Length);
            }
            for (int i = 0; i < source.higherMasks.Length; i++)
            {
                higherMasks[i] |= source.higherMasks[i];
            }
        }

        internal string Format()
        {
            return FormatMask(LowMask, higherMasks);
        }

        internal static string FormatMask(ulong lowMask, ulong[] higherMasks = null)
        {
            if (lowMask == 0 && higherMasks == null) return "?";

            var text = new StringBuilder();
            int processorCount = 64 + (higherMasks == null ? 0 : higherMasks.Length * 64);
            int rangeStart = -1;
            for (int index = 0; index <= processorCount; index++)
            {
                int word = index >> 6;
                ulong mask = word == 0 ? lowMask : (index < processorCount ? higherMasks[word - 1] : 0UL);
                bool selected = (mask & (1UL << (index & 63))) != 0;
                if (selected)
                {
                    if (rangeStart < 0) rangeStart = index;
                }
                else if (rangeStart >= 0)
                {
                    if (text.Length > 0) text.Append(',');
                    text.Append(rangeStart);
                    if (index - 1 > rangeStart) text.Append('-').Append(index - 1);
                    rangeStart = -1;
                }
            }
            return text.ToString();
        }
    }
}
