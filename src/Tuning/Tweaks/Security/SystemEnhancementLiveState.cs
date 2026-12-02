using System;
using System.Runtime.InteropServices;

namespace PaviseApp
{
    internal enum EnhancementLiveEffect { Unknown, Active, Inactive }

    // 内存完整性 VBS Hypervisor 和 CPU 缓解在开机时定型 直接读内核报告的当前状态
    // 快速启动或还原软件会让启动标识停在旧值 能读到实际状态的项以实际状态为准 其余项仍按启动标识判断
    internal static class SystemEnhancementLiveState
    {
        private const int CodeIntegrityClass = 103, IsolatedUserModeClass = 165, HypervisorClass = 91;
        private const int KernelVaShadowClass = 196, SpeculationControlClass = 201;
        private const uint HvciKmciEnabled = 0x400, BpbEnabled = 0x1, KvaShadowEnabled = 0x1, SsbdSystemWide = 0x400;

        private static readonly object gate = new object();
        private static EnhancementLiveEffect[] cached;

#if PAVISE_SELFTEST
        internal static Func<SystemEnhancementPart, EnhancementLiveEffect> ReadForTest;
#endif

        [DllImport("ntdll.dll")]
        private static extern int NtQuerySystemInformation(int infoClass, byte[] buffer, int length, out int returned);

        // 这几项在本次开机内不会变 读一次缓存到进程退出
        internal static EnhancementLiveEffect Read(SystemEnhancementPart part)
        {
#if PAVISE_SELFTEST
            return ReadForTest == null ? EnhancementLiveEffect.Unknown : ReadForTest(part);
#else
            lock (gate)
            {
                if (cached == null) cached = Probe();
                int index = (int)part;
                return index >= 0 && index < cached.Length ? cached[index] : EnhancementLiveEffect.Unknown;
            }
#endif
        }

        private static EnhancementLiveEffect[] Probe()
        {
            var result = new EnhancementLiveEffect[Enum.GetValues(typeof(SystemEnhancementPart)).Length];
            uint value;
            if (QueryCodeIntegrity(out value))
                result[(int)SystemEnhancementPart.MemoryIntegrity] = (value & HvciKmciEnabled) != 0 ? EnhancementLiveEffect.Inactive : EnhancementLiveEffect.Active;
            byte[] isolated = Query(IsolatedUserModeClass, 16, 1);
            if (isolated != null)
                result[(int)SystemEnhancementPart.VirtualizationSecurity] = (isolated[0] & 1) != 0 ? EnhancementLiveEffect.Inactive : EnhancementLiveEffect.Active;
            // 虚拟机里外层 Hypervisor 一直在 读到存在时无法区分 只认不存在
            byte[] hypervisor = Query(HypervisorClass, 16, 3);
            if (hypervisor != null && hypervisor[2] == 0)
                result[(int)SystemEnhancementPart.Hypervisor] = EnhancementLiveEffect.Active;
            byte[] speculation = Query(SpeculationControlClass, 8, 4) ?? Query(SpeculationControlClass, 4, 4);
            byte[] shadow = Query(KernelVaShadowClass, 4, 4);
            if (speculation != null && shadow != null)
            {
                uint flags = BitConverter.ToUInt32(speculation, 0);
                bool basic = (flags & BpbEnabled) == 0 && (BitConverter.ToUInt32(shadow, 0) & KvaShadowEnabled) == 0;
                result[(int)SystemEnhancementPart.CpuBasic] = basic ? EnhancementLiveEffect.Active : EnhancementLiveEffect.Inactive;
                result[(int)SystemEnhancementPart.CpuExpanded] = basic && (flags & SsbdSystemWide) == 0 ? EnhancementLiveEffect.Active : EnhancementLiveEffect.Inactive;
            }
            return result;
        }

        private static bool QueryCodeIntegrity(out uint options)
        {
            options = 0;
            try
            {
                byte[] buffer = new byte[8];
                BitConverter.GetBytes(buffer.Length).CopyTo(buffer, 0);
                int returned;
                if (NtQuerySystemInformation(CodeIntegrityClass, buffer, buffer.Length, out returned) < 0 || returned < 8) return false;
                options = BitConverter.ToUInt32(buffer, 4);
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static byte[] Query(int infoClass, int length, int minimum)
        {
            try
            {
                byte[] buffer = new byte[length];
                int returned;
                return NtQuerySystemInformation(infoClass, buffer, buffer.Length, out returned) >= 0 && returned >= minimum ? buffer : null;
            }
            catch
            {
                return null;
            }
        }
    }
}
