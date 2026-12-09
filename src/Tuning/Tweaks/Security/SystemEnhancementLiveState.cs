using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace PaviseApp
{
    internal enum EnhancementLiveEffect { Unknown, Active, Inactive }

    // 内存完整性 VBS Hypervisor 和 CPU 缓解读内核当前状态；音频与多媒体调度核验目标注册表与驱动/服务状态
    // 快速启动或还原软件会让启动标识停在旧值 结合 BootTimeBias / LastWakeTime 识别唤醒过渡并重判全部 11 项
    internal static class SystemEnhancementLiveState
    {
        private const int TimeOfDayClass = 3, CodeIntegrityClass = 103, IsolatedUserModeClass = 165, HypervisorClass = 91;
        private const int KernelVaShadowClass = 196, SpeculationControlClass = 201;
        private const int LastWakeTimeLevel = 15;
        private const uint HvciKmciEnabled = 0x400, BpbEnabled = 0x1, KvaShadowEnabled = 0x1, SsbdSystemWide = 0x400;
        private const string ZeroDwordBinary = "b:AAAAAA==";

#if PAVISE_SELFTEST
        internal static Func<SystemEnhancementPart, EnhancementLiveEffect> ReadForTest;
        internal static Func<string> TransitionStampForTest;
#endif

        [DllImport("ntdll.dll")]
        private static extern int NtQuerySystemInformation(int infoClass, byte[] buffer, int length, out int returned);

        [DllImport("powrprof.dll", ExactSpelling = true)]
        private static extern int CallNtPowerInformation(int informationLevel, IntPtr inputBuffer, int inputBufferLength, byte[] outputBuffer, int outputBufferLength);

        internal static EnhancementLiveEffect Read(SystemEnhancementPart part)
        {
#if PAVISE_SELFTEST
            return ReadForTest == null ? EnhancementLiveEffect.Unknown : ReadForTest(part);
#else
            return ProbePart(part);
#endif
        }

        internal static string ReadTransitionStamp()
        {
#if PAVISE_SELFTEST
            return TransitionStampForTest == null ? null : TransitionStampForTest();
#else
            ulong bootTimeBias;
            ulong lastWakeTime;
            if (!TryReadTransitionCounters(out bootTimeBias, out lastWakeTime)) return null;
            return FormatTransitionStamp(bootTimeBias, lastWakeTime);
#endif
        }

        internal static string FormatTransitionStamp(ulong bootTimeBias, ulong lastWakeTime)
        {
            return bootTimeBias.ToString(CultureInfo.InvariantCulture) + ":" + lastWakeTime.ToString(CultureInfo.InvariantCulture);
        }

        internal static bool HasWakeTransition(string savedStamp, string currentStamp)
        {
            if (string.IsNullOrEmpty(currentStamp)) return false;
            if (!string.IsNullOrEmpty(savedStamp))
                return !string.Equals(savedStamp, currentStamp, StringComparison.Ordinal);
            string[] parts = currentStamp.Split(':');
            if (parts.Length != 2) return false;
            ulong bias;
            ulong wake;
            return (ulong.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out bias) && bias > 0)
                || (ulong.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out wake) && wake > 0);
        }

        private static bool TryReadTransitionCounters(out ulong bootTimeBias, out ulong lastWakeTime)
        {
            bootTimeBias = 0uL;
            lastWakeTime = 0uL;
            bool ok = false;
            byte[] tod = Query(TimeOfDayClass, 48, 40);
            if (tod != null)
            {
                bootTimeBias = BitConverter.ToUInt64(tod, 32);
                ok = true;
            }
            try
            {
                byte[] wakeBuf = new byte[8];
                if (CallNtPowerInformation(LastWakeTimeLevel, IntPtr.Zero, 0, wakeBuf, wakeBuf.Length) == 0)
                {
                    lastWakeTime = BitConverter.ToUInt64(wakeBuf, 0);
                    ok = true;
                }
            }
            catch
            {
            }
            return ok;
        }

        private static EnhancementLiveEffect ProbePart(SystemEnhancementPart part)
        {
            switch (part)
            {
            case SystemEnhancementPart.MemoryIntegrity:
            {
                uint value;
                if (!QueryCodeIntegrity(out value)) return EnhancementLiveEffect.Unknown;
                return (value & HvciKmciEnabled) != 0 ? EnhancementLiveEffect.Inactive : EnhancementLiveEffect.Active;
            }
            case SystemEnhancementPart.VirtualizationSecurity:
            {
                byte[] isolated = Query(IsolatedUserModeClass, 16, 1);
                if (isolated == null) return EnhancementLiveEffect.Unknown;
                return (isolated[0] & 1) != 0 ? EnhancementLiveEffect.Inactive : EnhancementLiveEffect.Active;
            }
            case SystemEnhancementPart.Hypervisor:
                return ProbeHypervisor();
            case SystemEnhancementPart.CpuBasic:
            case SystemEnhancementPart.CpuExpanded:
            {
                byte[] speculation = Query(SpeculationControlClass, 8, 4) ?? Query(SpeculationControlClass, 4, 4);
                byte[] shadow = Query(KernelVaShadowClass, 4, 4);
                if (speculation == null || shadow == null) return EnhancementLiveEffect.Unknown;
                uint flags = BitConverter.ToUInt32(speculation, 0);
                bool basic = (flags & BpbEnabled) == 0 && (BitConverter.ToUInt32(shadow, 0) & KvaShadowEnabled) == 0;
                if (part == SystemEnhancementPart.CpuBasic)
                    return basic ? EnhancementLiveEffect.Active : EnhancementLiveEffect.Inactive;
                return basic && (flags & SsbdSystemWide) == 0 ? EnhancementLiveEffect.Active : EnhancementLiveEffect.Inactive;
            }
            case SystemEnhancementPart.AudioIdle:
                return ProbeAudioIdle();
            case SystemEnhancementPart.NetworkThrottling:
            case SystemEnhancementPart.BackgroundCpuReserve:
            case SystemEnhancementPart.GamesScheduling:
            case SystemEnhancementPart.GamesGpuPriority:
            case SystemEnhancementPart.GamesIoPriority:
                return ProbeMultimedia(part);
            default:
                return EnhancementLiveEffect.Unknown;
            }
        }

        private static EnhancementLiveEffect ProbeHypervisor()
        {
            byte[] hypervisor = Query(HypervisorClass, 16, 3);
            if (hypervisor == null) return EnhancementLiveEffect.Unknown;
            if (hypervisor[2] == 0) return EnhancementLiveEffect.Active;
            bool bcdOk;
            string bcdLaunch = VbsTweak.ReadHvLaunch(out bcdOk);
            bool isVm = IsVirtualMachineHost();
            return ResolveHypervisorEffect(hypervisor, bcdOk, bcdLaunch, isVm);
        }

        internal static EnhancementLiveEffect ResolveHypervisorEffect(byte[] hypervisor, bool bcdOk, string bcdLaunch, bool isVm)
        {
            if (hypervisor == null || hypervisor.Length < 3) return EnhancementLiveEffect.Unknown;
            if (hypervisor[2] == 0) return EnhancementLiveEffect.Active;
            if (bcdOk && !string.Equals(bcdLaunch, "off", StringComparison.OrdinalIgnoreCase))
                return EnhancementLiveEffect.Inactive;
            // 物理主机上没有外层虚拟机，hypervisor[2] != 0 直接说明系统 Hypervisor 仍在运行
            if (!isVm) return EnhancementLiveEffect.Inactive;
            // 虚拟机里当 BCD 已为 off 或无法读取时，无法区分外层与内层 Hypervisor，保持 Unknown
            return EnhancementLiveEffect.Unknown;
        }

        private static bool IsVirtualMachineHost()
        {
            try
            {
                using (RegistryKey bios = Registry.LocalMachine.OpenSubKey("HARDWARE\\DESCRIPTION\\System\\BIOS"))
                {
                    if (bios != null)
                    {
                        string combined = ((bios.GetValue("SystemManufacturer") as string) ?? "") + " "
                            + ((bios.GetValue("SystemProductName") as string) ?? "") + " "
                            + ((bios.GetValue("BIOSVendor") as string) ?? "") + " "
                            + ((bios.GetValue("BaseBoardManufacturer") as string) ?? "");
                        if (MatchesVmSignature(combined)) return true;
                    }
                }
            }
            catch
            {
            }
            return false;
        }

        internal static bool MatchesVmSignature(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            return Regex.IsMatch(text, @"VMware|VirtualBox|Virtual Machine|QEMU|KVM|Parallels|Xen|Bochs|SeaBIOS|BHYVE|Nutanix|innotek", RegexOptions.IgnoreCase);
        }

        private static EnhancementLiveEffect ProbeAudioIdle()
        {
            string[] targets = PerformanceActionBackend.EnvironmentTargets(PerformanceActionCatalog.AudioIdle);
            string[] values = ReadRegistryTargets(targets);
            int audioServiceState = SvcState.Query("Audiosrv");
            return EvaluateAudioIdle(values, audioServiceState);
        }

        internal static EnhancementLiveEffect EvaluateAudioIdle(string[] values, int audioServiceState)
        {
            if (values == null || values.Length == 0) return EnhancementLiveEffect.Inactive;
            if (audioServiceState != 0 && audioServiceState != 4) return EnhancementLiveEffect.Inactive;
            foreach (string value in values)
            {
                if (!string.Equals(value, ZeroDwordBinary, StringComparison.Ordinal))
                    return EnhancementLiveEffect.Inactive;
            }
            return EnhancementLiveEffect.Active;
        }

        private static EnhancementLiveEffect ProbeMultimedia(SystemEnhancementPart part)
        {
            MultimediaParts flag = MultimediaPartFlag(part);
            if (flag == MultimediaParts.None) return EnhancementLiveEffect.Unknown;
            var targets = new List<string>();
            var wanted = new List<string>();
            foreach (string target in MultimediaProfile.Targets(true, true))
            {
                if (MultimediaProfile.Part(target) == flag)
                {
                    targets.Add(target);
                    wanted.Add(MultimediaProfile.Wanted(target));
                }
            }
            string[] actual = ReadRegistryTargets(targets.ToArray());
            int mmcssServiceState = SvcState.Query("MMCSS");
            return EvaluateMultimediaTargets(actual, wanted.ToArray(), mmcssServiceState);
        }

        internal static EnhancementLiveEffect EvaluateMultimediaTargets(string[] actualValues, string[] wantedValues, int mmcssServiceState)
        {
            if (actualValues == null || wantedValues == null || actualValues.Length == 0 || actualValues.Length != wantedValues.Length)
                return EnhancementLiveEffect.Inactive;
            if (mmcssServiceState != 0 && mmcssServiceState != 4)
                return EnhancementLiveEffect.Inactive;
            for (int i = 0; i < actualValues.Length; i++)
            {
                if (!string.Equals(actualValues[i], wantedValues[i], StringComparison.Ordinal))
                    return EnhancementLiveEffect.Inactive;
            }
            return EnhancementLiveEffect.Active;
        }

        private static MultimediaParts MultimediaPartFlag(SystemEnhancementPart part)
        {
            switch (part)
            {
            case SystemEnhancementPart.NetworkThrottling:
                return MultimediaParts.NetworkThrottling;
            case SystemEnhancementPart.BackgroundCpuReserve:
                return MultimediaParts.SystemResponsiveness;
            case SystemEnhancementPart.GamesScheduling:
                return MultimediaParts.GamesScheduling;
            case SystemEnhancementPart.GamesGpuPriority:
                return MultimediaParts.GamesGpu;
            case SystemEnhancementPart.GamesIoPriority:
                return MultimediaParts.GamesDisk;
            default:
                return MultimediaParts.None;
            }
        }

        private static string[] ReadRegistryTargets(string[] targets)
        {
            if (targets == null || targets.Length == 0) return new string[0];
            string[] values = new string[targets.Length];
            for (int i = 0; i < targets.Length; i++)
            {
                try
                {
                    values[i] = PerformanceActionBackend.ReadRegistry(targets[i]);
                }
                catch
                {
                    values[i] = null;
                }
            }
            return values;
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
