namespace PaviseApp
{
    internal sealed class UninstallReport
    {
        public bool Cleared;

        public int Files;

        public string Failure;

        public int Leftovers;

        public bool RuntimeStopped;

        public int Warnings;

        public bool StartupRemoved;

        // 系统改动没还原完或开机启动没删掉 程序要留着 下次打开才能按保留的回执重试
        public bool KeepExecutable;
    }
}
