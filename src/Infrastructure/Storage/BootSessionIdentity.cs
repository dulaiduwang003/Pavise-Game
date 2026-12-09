using System;
using System.Globalization;
using System.Runtime.InteropServices;

namespace PaviseApp
{
    internal static class BootSessionIdentity
    {
        private const int KernelUserSharedNtMajorOffset = 0x7FFE026C;
        private const int KernelUserSharedBootIdOffset = 0x7FFE02C4;

        internal static string Read()
        {
            try
            {
                if ((uint)Marshal.ReadInt32(new IntPtr(KernelUserSharedNtMajorOffset)) != 10u)
                {
                    return null;
                }
                Guid result;
                if (!Guid.TryParse(new CoreIsolationNative().BootIdentity(), out result))
                {
                    return null;
                }
                return Create(result, (uint)Marshal.ReadInt32(new IntPtr(KernelUserSharedBootIdOffset)));
            }
            catch
            {
                return null;
            }
        }

        internal static string Create(Guid loader, uint sequence)
        {
            if (loader != Guid.Empty && sequence != 0)
            {
                return "boot2:" + loader.ToString("N") + ":" + sequence.ToString(CultureInfo.InvariantCulture);
            }
            return null;
        }

        internal static bool Valid(string identity)
        {
            if (string.IsNullOrEmpty(identity))
            {
                return false;
            }
            string[] identityParts = identity.Split(':');
            Guid result;
            uint result2;
            if (identityParts.Length == 3 && identityParts[0] == "boot2" && Guid.TryParseExact(identityParts[1], "N", out result) && result != Guid.Empty && uint.TryParse(identityParts[2], NumberStyles.None, CultureInfo.InvariantCulture, out result2))
            {
                return result2 != 0;
            }
            return false;
        }

        internal static IrqRebootState Compare(string saved, string current)
        {
            if (!Valid(saved) || !Valid(current))
            {
                return IrqRebootState.Unknown;
            }
            if (!string.Equals(saved, current, StringComparison.OrdinalIgnoreCase))
            {
                return IrqRebootState.Rebooted;
            }
            return IrqRebootState.AwaitingReboot;
        }
    }
}
