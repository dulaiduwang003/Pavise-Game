namespace PaviseApp
{
    internal sealed class FrameThreadReceipt
    {
        internal int Pid;

        internal int Tid;

        internal int Original;

        internal int Applied = 1;

        internal long ProcessBirth;

        internal long ThreadBirth;

        // 只在本局租约检查中使用，不写入恢复记录。
        internal long CpuTime = -1;
        internal int InactiveChecks;
        // 优先级写入和读回是两次调用。原值已变化时不能将外部写入当成自己的。
        internal bool PriorityWritten;

        internal string Encode()
        {
            return Pid + "|" + ProcessBirth + "|" + Tid + "|" + ThreadBirth + "|" + Original;
        }
    }
}
