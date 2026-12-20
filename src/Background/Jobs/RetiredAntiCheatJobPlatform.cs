using System;
using System.Runtime.InteropServices;

namespace PaviseApp
{
    // 解除老版本留下的反作弊 Job 限制
    // 只按 Pavise.AntiCheat.V1 名字打开老 Job 新的逐游戏 ACE 压制不用 Job
    internal sealed class AntiCheatJobPlatform : IAntiCheatJobPlatform
    {
        internal const uint AffinityLimit = 0x10;
        internal const uint PriorityLimit = 0x20;
        internal const uint SilentBreakaway = 0x1000;
        private const uint AllowedFlags = AffinityLimit | PriorityLimit | SilentBreakaway;
        private const int ExtendedLimitInformation = 9;

        [StructLayout(LayoutKind.Sequential)]
        private struct BasicLimits
        {
            internal long ProcessTime, JobTime;
            internal uint Flags;
            internal UIntPtr MinimumWorkingSet, MaximumWorkingSet;
            internal uint ActiveProcesses;
            internal UIntPtr Affinity;
            internal uint Priority, Scheduling;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct ExtendedLimits
        {
            internal BasicLimits Basic;
            internal ulong ReadOperations, WriteOperations, OtherOperations, ReadBytes, WriteBytes, OtherBytes;
            internal UIntPtr ProcessMemory, JobMemory, PeakProcessMemory, PeakJobMemory;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool SetInformationJobObject(IntPtr job, int info, ref ExtendedLimits value, uint size);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool QueryInformationJobObject(IntPtr job, int info, out ExtendedLimits value, uint size, IntPtr returned);

        public IntPtr Open(string name, out int error)
        {
            IntPtr job = GameAffinityJobNative.Open(name);
            error = job == IntPtr.Zero ? Marshal.GetLastWin32Error() : 0;
            return job;
        }
        public int Probe(int pid, long birth) { return GameAffinityJobNative.Probe(pid, birth); }
        public void Close(IntPtr handle) { if (handle != IntPtr.Zero) Native.CloseHandle(handle); }

        private static bool Inspect(IntPtr job, out ExtendedLimits limits, out string reason)
        {
            reason = null;
            if (!QueryInformationJobObject(job, ExtendedLimitInformation, out limits, (uint)Marshal.SizeOf(typeof(ExtendedLimits)), IntPtr.Zero))
            { reason = "job-read:" + Marshal.GetLastWin32Error(); return false; }
            if ((limits.Basic.Flags & ~AllowedFlags) != 0 || (limits.Basic.Flags & SilentBreakaway) == 0)
            { reason = "job-limit-conflict"; return false; }
            return true;
        }

        public bool Clear(IntPtr job, out string reason)
        {
            ExtendedLimits previous;
            if (!Inspect(job, out previous, out reason)) return false;
            var limits = new ExtendedLimits();
            limits.Basic.Flags = SilentBreakaway;
            if (previous.Basic.Flags != SilentBreakaway
                && !SetInformationJobObject(job, ExtendedLimitInformation, ref limits, (uint)Marshal.SizeOf(typeof(ExtendedLimits))))
            { reason = "job-clear:" + Marshal.GetLastWin32Error(); return false; }
            if (!Inspect(job, out limits, out reason)) return false;
            if (limits.Basic.Flags != SilentBreakaway) { reason = "job-clear-unconfirmed"; return false; }
            return true;
        }
    }
}
