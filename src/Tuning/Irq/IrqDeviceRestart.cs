using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace PaviseApp
{
    internal enum IrqRestartResult
    {
        Restarted,
        RebootRequired,
        Failed
    }

    // 中断分配只在设备驱动启动时读取 写入后重启这一台设备即可生效 不必重启电脑
    // 做法和设备管理器改完属性后一样 用 DIF_PROPERTYCHANGE 加 DICS_PROPCHANGE 停下再启动设备
    // Windows 要求重启电脑 或设备没能重新启动时 交给用户手动重启
    internal static class IrqDeviceRestart
    {
        private const string MarkerPrefix = "IrqDeviceRestartV1_";
        private const uint DifPropertyChange = 0x12u, DicsPropChange = 3u, DicsFlagGlobal = 1u;
        private const uint DiNeedRestart = 0x80u, DiNeedReboot = 0x100u;
        private const uint DnStarted = 0x8u, CrSuccess = 0u;
        private const int StartTimeoutMs = 20000;

#if PAVISE_SELFTEST
        // 自检构建不碰真实设备 没有替身就直接报失败
        internal static Func<string, IrqRestartResult> RestartForTest;
#endif

        internal static IrqRestartResult Restart(string instanceId, out string detail)
        {
            detail = "";
#if PAVISE_SELFTEST
            if (RestartForTest == null) { detail = "Device restart disabled in tests"; return IrqRestartResult.Failed; }
            return RestartForTest(instanceId);
#else
            if (!IrqPolicy.ValidId(instanceId)) { detail = "Invalid PCI instance"; return IrqRestartResult.Failed; }
            IntPtr set = SetupDiCreateDeviceInfoList(IntPtr.Zero, IntPtr.Zero);
            if (set == IntPtr.Zero || set == new IntPtr(-1))
            {
                detail = "SetupDiCreateDeviceInfoList " + Marshal.GetLastWin32Error();
                return IrqRestartResult.Failed;
            }
            try
            {
                var data = new SpDevinfoData { Size = (uint)Marshal.SizeOf(typeof(SpDevinfoData)) };
                if (!SetupDiOpenDeviceInfoW(set, instanceId, IntPtr.Zero, 0u, ref data))
                {
                    detail = "SetupDiOpenDeviceInfo " + Marshal.GetLastWin32Error();
                    return IrqRestartResult.Failed;
                }
                var change = new PropChangeParams { HeaderSize = 8u, InstallFunction = DifPropertyChange, StateChange = DicsPropChange, Scope = DicsFlagGlobal };
                if (!SetupDiSetClassInstallParamsW(set, ref data, ref change, (uint)Marshal.SizeOf(typeof(PropChangeParams))))
                {
                    detail = "SetupDiSetClassInstallParams " + Marshal.GetLastWin32Error();
                    return IrqRestartResult.Failed;
                }
                if (!SetupDiCallClassInstaller(DifPropertyChange, set, ref data))
                {
                    detail = "SetupDiCallClassInstaller " + Marshal.GetLastWin32Error();
                    return IrqRestartResult.Failed;
                }
                var install = new DevInstallParams { Size = (uint)Marshal.SizeOf(typeof(DevInstallParams)) };
                if (SetupDiGetDeviceInstallParamsW(set, ref data, ref install) && (install.Flags & (DiNeedRestart | DiNeedReboot)) != 0)
                    return IrqRestartResult.RebootRequired;
                // 等设备重新启动完成 驱动起来后才会按新策略分配中断
                var clock = Stopwatch.StartNew();
                uint status = 0, problem = 0;
                while (clock.ElapsedMilliseconds < StartTimeoutMs)
                {
                    if (CM_Get_DevNode_Status(out status, out problem, data.DevInst, 0u) == CrSuccess && (status & DnStarted) != 0 && problem == 0)
                        return IrqRestartResult.Restarted;
                    Thread.Sleep(250);
                }
                detail = "Device did not start, problem " + problem;
                return IrqRestartResult.Failed;
            }
            finally { SetupDiDestroyDeviceInfoList(set); }
#endif
        }

        // 记下这次开机已为这份备份重启过设备 落点核验据此不再等待重启电脑
        internal static void MarkApplied(IrqBackup backup, string boot)
        {
            if (backup == null || !BootSessionIdentity.Valid(boot)) return;
            Settings.SaveStr(MarkerKey(backup.Id), Marker(backup, boot));
        }

        internal static void Forget(string id)
        {
            if (!string.IsNullOrEmpty(id)) Settings.Remove(MarkerKey(id));
        }

        internal static bool Applied(IrqBackup backup, string boot)
        {
            return backup != null && BootSessionIdentity.Valid(boot)
                && Settings.LoadStr(MarkerKey(backup.Id), "") == Marker(backup, boot);
        }

        private static string Marker(IrqBackup backup, string boot)
        {
            return boot + "|" + backup.Target.ToString("X") + "|" + backup.Service + "|" + backup.Version;
        }

        private static string MarkerKey(string id)
        {
            using (var sha = SHA256.Create())
            {
                byte[] hash = sha.ComputeHash(Encoding.UTF8.GetBytes(id.ToUpperInvariant()));
                var text = new StringBuilder(MarkerPrefix);
                for (int i = 0; i < 8; i++) text.Append(hash[i].ToString("x2"));
                return text.ToString();
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct SpDevinfoData
        {
            public uint Size;
            public Guid ClassGuid;
            public uint DevInst;
            public IntPtr Reserved;
        }

        // SP_PROPCHANGE_PARAMS 开头是 SP_CLASSINSTALL_HEADER
        [StructLayout(LayoutKind.Sequential)]
        private struct PropChangeParams
        {
            public uint HeaderSize;
            public uint InstallFunction;
            public uint StateChange;
            public uint Scope;
            public uint HwProfile;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct DevInstallParams
        {
            public uint Size;
            public uint Flags;
            public uint FlagsEx;
            public IntPtr Parent;
            public IntPtr InstallMsgHandler;
            public IntPtr InstallMsgHandlerContext;
            public IntPtr FileQueue;
            public UIntPtr ClassInstallReserved;
            public uint Reserved;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
            public string DriverPath;
        }

        [DllImport("setupapi.dll", SetLastError = true)]
        private static extern IntPtr SetupDiCreateDeviceInfoList(IntPtr classGuid, IntPtr parent);

        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool SetupDiOpenDeviceInfoW(IntPtr set, string instanceId, IntPtr parent, uint flags, ref SpDevinfoData data);

        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool SetupDiSetClassInstallParamsW(IntPtr set, ref SpDevinfoData data, ref PropChangeParams parameters, uint size);

        [DllImport("setupapi.dll", SetLastError = true)]
        private static extern bool SetupDiCallClassInstaller(uint function, IntPtr set, ref SpDevinfoData data);

        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool SetupDiGetDeviceInstallParamsW(IntPtr set, ref SpDevinfoData data, ref DevInstallParams parameters);

        [DllImport("setupapi.dll", SetLastError = true)]
        private static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);

        [DllImport("cfgmgr32.dll")]
        private static extern uint CM_Get_DevNode_Status(out uint status, out uint problem, uint devInst, uint flags);
    }
}
