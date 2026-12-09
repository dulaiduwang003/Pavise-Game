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

        public ulong CpuMask;

        public bool CpuMaskTruncated;

        public ulong[] CpuMasks;

        public long BadDuration;

        public long[] DpcBuckets;

        public bool HasProcessor(int processorIndex)
        {
            if (processorIndex < 0)
            {
                return false;
            }
            int word = processorIndex >> 6;
            int bit = processorIndex & 63;
            if (CpuMasks != null && word < CpuMasks.Length)
            {
                return (CpuMasks[word] & (1UL << bit)) != 0;
            }
            if (word == 0)
            {
                return (CpuMask & (1UL << bit)) != 0;
            }
            return false;
        }

        public string CpuMaskText()
        {
            int wordCount = CpuMasks != null && CpuMasks.Length > 0 ? CpuMasks.Length : (CpuMask != 0 ? 1 : 0);
            if (wordCount == 0)
            {
                return "?";
            }
            int totalBits = wordCount * 64;
            StringBuilder sb = new StringBuilder();
            int rangeStart = -1;
            for (int i = 0; i <= totalBits; i++)
            {
                bool selected = i < totalBits && HasProcessor(i);
                if (selected && rangeStart < 0)
                {
                    rangeStart = i;
                }
                else if (!selected && rangeStart >= 0)
                {
                    if (sb.Length > 0)
                    {
                        sb.Append(',');
                    }
                    if (i - 1 == rangeStart)
                    {
                        sb.Append(rangeStart);
                    }
                    else
                    {
                        sb.Append(rangeStart).Append('-').Append(i - 1);
                    }
                    rangeStart = -1;
                }
            }
            return sb.Length > 0 ? sb.ToString() : "?";
        }
    }
}
