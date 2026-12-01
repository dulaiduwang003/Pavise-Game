using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace PaviseApp
{
    internal static class SvcQuery
    {
#pragma warning disable 0649
        private struct SERVICE_STATUS_PROCESS
        {
            public uint ServiceType;

            public uint CurrentState;

            public uint ControlsAccepted;

            public uint Win32ExitCode;

            public uint ServiceSpecificExitCode;

            public uint CheckPoint;

            public uint WaitHint;

            public uint ProcessId;

            public uint ServiceFlags;
        }

        private struct ENUM_SERVICE_STATUS_PROCESS
        {
            public IntPtr ServiceName;

            public IntPtr DisplayName;

            public SERVICE_STATUS_PROCESS Status;
        }
#pragma warning restore 0649

        private const uint SC_MANAGER_ENUMERATE_SERVICE = 4u;

        private const int SC_ENUM_PROCESS_INFO = 0;

        private const uint SERVICE_WIN32 = 48u;

        private const uint SERVICE_ACTIVE = 1u;

        private const int ERROR_MORE_DATA = 234;

        public static List<KeyValuePair<string, int>> RunningServices()
        {
            IntPtr intPtr = OpenSCManagerW(null, null, SC_MANAGER_ENUMERATE_SERVICE);
            if (intPtr == IntPtr.Zero)
            {
                return null;
            }
            try
            {
                uint resumeHandle = 0u;
                uint bytesNeeded;
                uint servicesReturned;
                EnumServicesStatusExW(intPtr, SC_ENUM_PROCESS_INFO, SERVICE_WIN32, SERVICE_ACTIVE, IntPtr.Zero, 0u, out bytesNeeded, out servicesReturned, ref resumeHandle, null);
                if (Marshal.GetLastWin32Error() != ERROR_MORE_DATA || bytesNeeded == 0)
                {
                    return null;
                }
                // 测量和读取之间可能有服务启动 结果也可能分页 按续读位置收齐 留余量减少续读
                uint size = bytesNeeded + 16384u;
                IntPtr intPtr2 = Marshal.AllocHGlobal((int)size);
                try
                {
                    resumeHandle = 0u;
                    List<KeyValuePair<string, int>> list = new List<KeyValuePair<string, int>>();
                    int sizeOfResult = Marshal.SizeOf(typeof(ENUM_SERVICE_STATUS_PROCESS));
                    for (int page = 0; page < 32; page++)
                    {
                        bool done = EnumServicesStatusExW(intPtr, SC_ENUM_PROCESS_INFO, SERVICE_WIN32, SERVICE_ACTIVE, intPtr2, size, out bytesNeeded, out servicesReturned, ref resumeHandle, null);
                        if (!done && Marshal.GetLastWin32Error() != ERROR_MORE_DATA)
                        {
                            return null;
                        }
                        for (uint iterationIndex = 0u; iterationIndex < servicesReturned; iterationIndex++)
                        {
                            ENUM_SERVICE_STATUS_PROCESS eNUM_SERVICE_STATUS_PROCESS = (ENUM_SERVICE_STATUS_PROCESS)Marshal.PtrToStructure(new IntPtr(intPtr2.ToInt64() + iterationIndex * sizeOfResult), typeof(ENUM_SERVICE_STATUS_PROCESS));
                            string ptrToStringUniResult = Marshal.PtrToStringUni(eNUM_SERVICE_STATUS_PROCESS.ServiceName);
                            if (!string.IsNullOrEmpty(ptrToStringUniResult))
                            {
                                list.Add(new KeyValuePair<string, int>(ptrToStringUniResult, (int)eNUM_SERVICE_STATUS_PROCESS.Status.ProcessId));
                            }
                        }
                        if (done)
                        {
                            return list;
                        }
                        if (servicesReturned == 0u && bytesNeeded > size)
                        {
                            // 单条都放不下 换更大的缓冲区再续读
                            Marshal.FreeHGlobal(intPtr2);
                            intPtr2 = IntPtr.Zero;
                            size = bytesNeeded + 16384u;
                            intPtr2 = Marshal.AllocHGlobal((int)size);
                        }
                    }
                    return null;
                }
                finally
                {
                    if (intPtr2 != IntPtr.Zero) Marshal.FreeHGlobal(intPtr2);
                }
            }
            catch
            {
                return null;
            }
            finally
            {
                CloseServiceHandle(intPtr);
            }
        }

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr OpenSCManagerW(string machine, string db, uint access);

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool EnumServicesStatusExW(IntPtr scm, int infoLevel, uint type, uint state, IntPtr buffer, uint bufSize, out uint bytesNeeded, out uint servicesReturned, ref uint resumeHandle, string groupName);

        [DllImport("advapi32.dll", SetLastError = true)]
        private static extern bool CloseServiceHandle(IntPtr handle);
    }
}
