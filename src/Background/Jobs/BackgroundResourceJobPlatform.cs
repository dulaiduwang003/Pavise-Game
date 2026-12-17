using System;
using System.Runtime.InteropServices;

namespace PaviseApp
{
    // 后台资源 Job 的系统调用 收核和限磁盘带宽
    // 目标进程保留只读锚点 崩溃后按名称解除限额
    // 子进程静默脱离 启动器拉起的游戏不会继承资源限制
    internal sealed class BackgroundResourceJobPlatform : IResourceJobPlatform
    {
        private const uint SilentBreakaway = 0x1000;
        private const uint AffinityLimit = 0x10;
        private const uint IoRateEnable = 0x1;
        private const int ExtendedLimitInformation = 9;
        private const int CpuRateControlInformation = 15;
        private const uint CpuRateEnable = 0x1;
        private const uint JobAssignProcess = 0x0001;
        private const uint JobSetAttributes = 0x0002;
        private const uint JobQuery = 0x0004;
        // 还原进程亲和性需要 SET_INFORMATION
        private const uint TargetAccess = 0x100000 | 0x1000 | 0x0200 | 0x0100 | 0x0040 | 0x0001;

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

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct IoRate
        {
            internal long MaxIops, MaxBandwidth, ReservationIops;
            [MarshalAs(UnmanagedType.LPWStr)] internal string VolumeName;
            internal uint BaseIoSize, ControlFlags;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct CpuRateControl
        {
            internal uint ControlFlags, CpuRate;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr CreateJobObject(IntPtr security, string name);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr OpenJobObject(uint access, bool inherit, string name);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool SetInformationJobObject(IntPtr job, int info, ref ExtendedLimits value, uint size);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool QueryInformationJobObject(IntPtr job, int info, out ExtendedLimits value, uint size, IntPtr returned);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool SetInformationJobObject(IntPtr job, int info, ref CpuRateControl value, uint size);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool QueryInformationJobObject(IntPtr job, int info, out CpuRateControl value, uint size, IntPtr returned);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern uint SetIoRateControlInformationJobObject(IntPtr job, ref IoRate info);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool IsProcessInJob(IntPtr process, IntPtr job, out bool inside);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool DuplicateHandle(IntPtr sourceProcess, IntPtr source, IntPtr targetProcess, out IntPtr target, uint access, bool inherit, uint options);
        [DllImport("kernel32.dll")]
        private static extern IntPtr GetCurrentProcess();
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern uint GetProcessId(IntPtr process);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool ProcessIdToSessionId(uint pid, out uint session);
        [DllImport("kernel32.dll")]
        private static extern uint GetCurrentProcessId();

        public IntPtr OpenTarget(int pid, long creation)
        {
            IntPtr process = Native.OpenProcess((int)TargetAccess, false, pid);
            if (process == IntPtr.Zero) return IntPtr.Zero;
            long actual, cpu; ulong io;
            if (Native.WaitForSingleObject(process, 0) == 258 && Native.QueryProcessSample(process, out actual, out cpu, out io) && actual == creation)
                return process;
            Native.CloseHandle(process);
            return IntPtr.Zero;
        }

        public bool SameSession(IntPtr process)
        {
            uint target, self;
            uint pid = GetProcessId(process);
            return pid != 0 && ProcessIdToSessionId(pid, out target) && ProcessIdToSessionId(GetCurrentProcessId(), out self) && target == self;
        }

        public IntPtr CreateAnchored(string name, IntPtr process, out string reason)
        {
            reason = null;
            IntPtr job = CreateJobObject(IntPtr.Zero, name);
            int error = Marshal.GetLastWin32Error();
            if (job == IntPtr.Zero) { reason = "create:" + error; return IntPtr.Zero; }
            if (error == 183) { Native.CloseHandle(job); reason = "name-collision"; return IntPtr.Zero; }
            var limits = new ExtendedLimits();
            limits.Basic.Flags = SilentBreakaway;
            if (!SetInformationJobObject(job, ExtendedLimitInformation, ref limits, (uint)Marshal.SizeOf(typeof(ExtendedLimits))))
            {
                reason = "initialize:" + Marshal.GetLastWin32Error();
                Native.CloseHandle(job);
                return IntPtr.Zero;
            }
            if (Anchor(job, process, out reason)) return job;
            Native.CloseHandle(job);
            return IntPtr.Zero;
        }

        public bool Anchor(IntPtr job, IntPtr process, out string reason)
        {
            reason = null;
            IntPtr remote;
            if (DuplicateHandle(GetCurrentProcess(), job, process, out remote, JobQuery, false, 0))
                return true;
            reason = "anchor:" + Marshal.GetLastWin32Error();
            return false;
        }

        public IntPtr Open(string name, out int error)
        {
            IntPtr job = OpenJobObject(JobQuery | JobSetAttributes | JobAssignProcess, false, name);
            error = job == IntPtr.Zero ? Marshal.GetLastWin32Error() : 0;
            return job;
        }

        public bool Apply(IntPtr job, IntPtr process, ResourceJobLimits limits, out string reason)
        {
            reason = null;
            if (limits == null) { reason = "limits"; return false; }
            // 旧版留下的 Job 不能把 CPU 周期限制带入新一局。
            if (!ClearLegacyCpuRate(job, out reason)) return false;
            var basic = new ExtendedLimits();
            basic.Basic.Flags = FlagsFor(limits.Affinity);
            basic.Basic.Affinity = (UIntPtr)limits.Affinity;
            if (!SetInformationJobObject(job, ExtendedLimitInformation, ref basic, (uint)Marshal.SizeOf(typeof(ExtendedLimits))))
            { reason = "job-flags:" + Marshal.GetLastWin32Error(); return false; }
            bool member;
            if (!IsProcessInJob(process, job, out member)) { reason = "membership:" + Marshal.GetLastWin32Error(); return false; }
            if (!member && !AssignProcessToJobObject(job, process)) { reason = "assign:" + Marshal.GetLastWin32Error(); return false; }
            return Verify(job, process, limits, out reason);
        }

        // 仅清除本方旧版命名 Job 的 3% 限额，不能用这个入口设置配额。
        // 读取或解除失败时仍保留恢复回执，外部写入的其他额度不覆盖。
        internal static bool ClearLegacyCpuRate(IntPtr job, out string reason)
        {
            reason = null;
            uint size = (uint)Marshal.SizeOf(typeof(CpuRateControl));
            CpuRateControl current;
            if (!QueryInformationJobObject(job, CpuRateControlInformation, out current, size, IntPtr.Zero))
            { reason = "query-cpu-rate:" + Marshal.GetLastWin32Error(); return false; }
            if (current.ControlFlags != 0x5u || current.CpuRate != 300u) return true;
            var desired = new CpuRateControl();
            if (!SetInformationJobObject(job, CpuRateControlInformation, ref desired, size))
            { reason = "clear-cpu-rate:" + Marshal.GetLastWin32Error(); return false; }
            CpuRateControl verify;
            if (!QueryInformationJobObject(job, CpuRateControlInformation, out verify, size, IntPtr.Zero))
            { reason = "verify-cpu-rate:" + Marshal.GetLastWin32Error(); return false; }
            if ((verify.ControlFlags & CpuRateEnable) != 0)
            { reason = "clear-cpu-rate-unconfirmed"; return false; }
            return true;
        }

        private static bool Verify(IntPtr job, IntPtr process, ResourceJobLimits limits, out string reason)
        {
            reason = null;
            ExtendedLimits basic;
            if (!QueryInformationJobObject(job, ExtendedLimitInformation, out basic, (uint)Marshal.SizeOf(typeof(ExtendedLimits)), IntPtr.Zero))
            { reason = "verify-read:" + Marshal.GetLastWin32Error(); return false; }
            if (basic.Basic.Flags != FlagsFor(limits.Affinity)
                || (limits.Affinity != 0 && (ulong)basic.Basic.Affinity != limits.Affinity))
            { reason = "verify-job-flags"; return false; }
            bool member;
            if (!IsProcessInJob(process, job, out member) || !member) { reason = "verify-membership"; return false; }
            // 加入后进程亲和性随 Job 收到同一组核
            if (limits.Affinity != 0 && Native.QueryAffinity(process) != limits.Affinity)
            { reason = "verify-process-affinity"; return false; }
            return true;
        }

        private static uint FlagsFor(ulong affinity)
        {
            return affinity == 0 ? SilentBreakaway : SilentBreakaway | AffinityLimit;
        }

        public bool Clear(IntPtr job, out string reason)
        {
            reason = null;
            // 先解除旧配额，即使后面的亲和性恢复失败也不会继续阻塞输入线程。
            bool cleared = ClearLegacyCpuRate(job, out reason);
            var basic = new ExtendedLimits();
            basic.Basic.Flags = SilentBreakaway;
            if (!SetInformationJobObject(job, ExtendedLimitInformation, ref basic, (uint)Marshal.SizeOf(typeof(ExtendedLimits))))
            { reason = "clear-flags:" + Marshal.GetLastWin32Error(); return false; }
            ExtendedLimits check;
            if (!QueryInformationJobObject(job, ExtendedLimitInformation, out check, (uint)Marshal.SizeOf(typeof(ExtendedLimits)), IntPtr.Zero)
                || check.Basic.Flags != SilentBreakaway)
            { reason = "clear-unconfirmed"; return false; }
            return cleared;
        }

        public bool SetIoBandwidth(IntPtr job, long bandwidth, out string reason)
        {
            // 空卷名把同一限额用于各卷 返回值只说明系统接受了请求
            var io = new IoRate { MaxBandwidth = bandwidth, ControlFlags = bandwidth > 0 ? IoRateEnable : 0 };
            reason = null;
            try
            {
                if (SetIoRateControlInformationJobObject(job, ref io) != 0) return true;
                reason = "io:" + Marshal.GetLastWin32Error();
            }
            catch (EntryPointNotFoundException) { reason = "io:entry-point"; }
            return false;
        }

        public int Probe(int pid, long creation)
        {
            return GameAffinityJobNative.Probe(pid, creation);
        }

        public void Close(IntPtr handle)
        {
            if (handle != IntPtr.Zero) Native.CloseHandle(handle);
        }
    }
}
