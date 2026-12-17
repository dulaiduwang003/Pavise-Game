using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

namespace PaviseApp
{
    internal static class PresentDevices
    {
        private struct DEVPROPKEY
        {
            public Guid fmtid;

            public uint pid;
        }

        private struct SP_DEVINFO_DATA
        {
            public uint cbSize;

            public Guid ClassGuid;

            public uint DevInst;

            public IntPtr Reserved;
        }

        private const uint DIGCF_PRESENT = 2u;

        private const int ERROR_INSUFFICIENT_BUFFER = 122;

        private const int CR_BUFFER_SMALL = 26;

        private const uint DEVPROP_TYPE_STRING = 18u;

        private static readonly DEVPROPKEY ServiceKey = new DEVPROPKEY
        {
            fmtid = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"),
            pid = 6u
        };

        private static readonly DEVPROPKEY FriendlyNameKey = new DEVPROPKEY
        {
            fmtid = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"),
            pid = 14u
        };

        public static List<string> ByClass(Guid classGuid)
        {
            return Enumerate(classGuid, null, DIGCF_PRESENT);
        }

        public static List<string> ParentChain(string instanceId)
        {
            List<string> list = new List<string>();
            if (string.IsNullOrEmpty(instanceId))
            {
                return list;
            }
            try
            {
                uint devInst;
                if (CM_Locate_DevNodeW(out devInst, instanceId, 0u) != 0)
                {
                    return list;
                }
                for (int i = 0; i < 16; i++)
                {
                    uint parent;
                    if (CM_Get_Parent(out parent, devInst, 0u) != 0)
                    {
                        break;
                    }
                    StringBuilder stringBuilder = new StringBuilder(260);
                    if (CM_Get_Device_IDW(parent, stringBuilder, 260u, 0u) == 0)
                    {
                        string stringBuilderText = stringBuilder.ToString();
                        if (stringBuilderText.Length != 0 && !stringBuilderText.StartsWith("HTREE", StringComparison.OrdinalIgnoreCase))
                        {
                            list.Add(stringBuilderText);
                            devInst = parent;
                            continue;
                        }
                        break;
                    }
                    break;
                }
            }
            catch (Exception ex)
            {
                Logger.Info(Lang.T("log.presentdevices.1") + ex.Message);
            }
            return list;
        }

        internal static string ServiceName(string instanceId)
        {
            return StringProperty(instanceId, ServiceKey);
        }

        internal static string PhysicalDeviceObject(string instanceId)
        {
            return StringProperty(instanceId, new DEVPROPKEY { fmtid = ServiceKey.fmtid, pid = 16u });
        }

        internal static string DeviceDescription(string instanceId)
        {
            return StringProperty(instanceId, new DEVPROPKEY { fmtid = ServiceKey.fmtid, pid = 2u });
        }

        private static readonly Guid DriverProperties = new Guid("a8b865dd-2e3d-4094-ad97-e593a70c75d6");

        internal static string DriverKey(string instanceId)
        {
            return StringProperty(instanceId, new DEVPROPKEY { fmtid = ServiceKey.fmtid, pid = 11u });
        }

        internal static string DriverDescription(string instanceId)
        {
            return StringProperty(instanceId, new DEVPROPKEY { fmtid = DriverProperties, pid = 4u });
        }

        internal static string DriverMatchingId(string instanceId)
        {
            return StringProperty(instanceId, new DEVPROPKEY { fmtid = DriverProperties, pid = 8u });
        }

        internal static string FriendlyName(string instanceId)
        {
            return StringProperty(instanceId, FriendlyNameKey);
        }

        private static string StringProperty(string instanceId, DEVPROPKEY key)
        {
            byte[] raw = ReadProperty(instanceId, key, DEVPROP_TYPE_STRING);
            if (raw == null || raw.Length % 2 != 0)
            {
                return null;
            }
            string value = Encoding.Unicode.GetString(raw).TrimEnd('\0').Trim();
            return value.Length == 0 ? null : value;
        }

        private static byte[] ReadProperty(string instanceId, DEVPROPKEY key, uint propertyType)
        {
            if (string.IsNullOrEmpty(instanceId))
            {
                return null;
            }
            try
            {
                uint devInst;
                if (CM_Locate_DevNodeW(out devInst, instanceId, 0u) != 0)
                {
                    return null;
                }
                uint size = 0u;
                uint type;
                int cMGetDevNodePropertyWResult = CM_Get_DevNode_PropertyW(devInst, ref key, out type, null, ref size, 0u);
                if (cMGetDevNodePropertyWResult != CR_BUFFER_SMALL || size == 0 || size > 4096)
                {
                    return null;
                }
                byte[] rawBytes = new byte[size];
                if (CM_Get_DevNode_PropertyW(devInst, ref key, out type, rawBytes, ref size, 0u) != 0 || type != propertyType
                    || size == 0 || size > rawBytes.Length)
                {
                    return null;
                }
                if (size != rawBytes.Length)
                {
                    Array.Resize(ref rawBytes, (int)size);
                }
                return rawBytes;
            }
            catch
            {
                return null;
            }
        }

        private static List<string> Enumerate(Guid classGuid, string enumerator, uint flags)
        {
            List<string> list = new List<string>();
            IntPtr intPtr = IntPtr.Zero;
            try
            {
                if (classGuid == Guid.Empty)
                {
                    intPtr = SetupDiGetClassDevsW(IntPtr.Zero, enumerator, IntPtr.Zero, flags);
                }
                else
                {
                    Guid classGuid2 = classGuid;
                    intPtr = SetupDiGetClassDevsW(ref classGuid2, enumerator, IntPtr.Zero, flags);
                }
                if (intPtr == IntPtr.Zero || intPtr == new IntPtr(-1))
                {
                    return list;
                }
                SP_DEVINFO_DATA data = default(SP_DEVINFO_DATA);
                data.cbSize = (uint)Marshal.SizeOf(typeof(SP_DEVINFO_DATA));
                for (uint iterationIndex = 0u; SetupDiEnumDeviceInfo(intPtr, iterationIndex, ref data); iterationIndex++)
                {
                    string instanceIdOfResult = InstanceIdOf(intPtr, ref data);
                    if (!string.IsNullOrEmpty(instanceIdOfResult))
                    {
                        list.Add(instanceIdOfResult);
                    }
                    data.cbSize = (uint)Marshal.SizeOf(typeof(SP_DEVINFO_DATA));
                }
            }
            catch (Exception ex)
            {
                Logger.Warn(Lang.T("log.presentdevices.2") + ex.Message);
            }
            finally
            {
                if (intPtr != IntPtr.Zero && intPtr != new IntPtr(-1))
                {
                    try
                    {
                        SetupDiDestroyDeviceInfoList(intPtr);
                    }
                    catch
                    {
                    }
                }
            }
            return list;
        }

        private static string InstanceIdOf(IntPtr set, ref SP_DEVINFO_DATA data)
        {
            uint needed = 0u;
            if (!SetupDiGetDeviceInstanceIdW(set, ref data, null, 0u, out needed) && Marshal.GetLastWin32Error() != ERROR_INSUFFICIENT_BUFFER)
            {
                return null;
            }
            if (needed == 0 || needed > 4096)
            {
                return null;
            }
            StringBuilder stringBuilder = new StringBuilder((int)(needed + 1));
            if (!SetupDiGetDeviceInstanceIdW(set, ref data, stringBuilder, needed + 1, out needed))
            {
                return null;
            }
            return stringBuilder.ToString();
        }

        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr SetupDiGetClassDevsW(ref Guid classGuid, string enumerator, IntPtr parent, uint flags);

        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr SetupDiGetClassDevsW(IntPtr classGuid, string enumerator, IntPtr parent, uint flags);

        [DllImport("setupapi.dll", SetLastError = true)]
        private static extern bool SetupDiEnumDeviceInfo(IntPtr set, uint index, ref SP_DEVINFO_DATA data);

        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool SetupDiGetDeviceInstanceIdW(IntPtr set, ref SP_DEVINFO_DATA data, StringBuilder buffer, uint size, out uint needed);

        [DllImport("setupapi.dll", SetLastError = true)]
        private static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);

        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
        private static extern int CM_Locate_DevNodeW(out uint devInst, string deviceId, uint flags);

        [DllImport("cfgmgr32.dll")]
        private static extern int CM_Get_Parent(out uint parent, uint devInst, uint flags);

        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
        private static extern int CM_Get_Device_IDW(uint devInst, StringBuilder buffer, uint bufferLen, uint flags);

        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
        private static extern int CM_Get_DevNode_PropertyW(uint devInst, ref DEVPROPKEY key, out uint type, byte[] buffer, ref uint size, uint flags);
    }
}
