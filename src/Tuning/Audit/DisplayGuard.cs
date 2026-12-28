using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace PaviseApp
{
    internal static class DisplayGuard
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct DEVMODE
        {
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
            public string dmDeviceName;

            public ushort dmSpecVersion;

            public ushort dmDriverVersion;

            public ushort dmSize;

            public ushort dmDriverExtra;

            public int dmFields;

            public int dmPositionX;

            public int dmPositionY;

            public int dmDisplayOrientation;

            public int dmDisplayFixedOutput;

            public short dmColor;

            public short dmDuplex;

            public short dmYResolution;

            public short dmTTOption;

            public short dmCollate;

            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
            public string dmFormName;

            public ushort dmLogPixels;

            public int dmBitsPerPel;

            public int dmPelsWidth;

            public int dmPelsHeight;

            public int dmDisplayFlags;

            public int dmDisplayFrequency;

            public int dmICMMethod;

            public int dmICMIntent;

            public int dmMediaType;

            public int dmDitherType;

            public int dmReserved1;

            public int dmReserved2;

            public int dmPanningWidth;

            public int dmPanningHeight;
        }

        private const string Slot = "PrevRefreshHz";

        private const int ENUM_CURRENT_SETTINGS = -1;
        private const int DM_BITSPERPEL = 0x00040000;
        private const int DM_PELSWIDTH = 0x00080000;
        private const int DM_PELSHEIGHT = 0x00100000;
        private const int DM_DISPLAYFLAGS = 0x00200000;
        private const int DM_DISPLAYFREQUENCY = 0x00400000;
        private const int DM_INTERLACED = 0x00000002;
        private const int ModeFields = DM_BITSPERPEL | DM_PELSWIDTH | DM_PELSHEIGHT | DM_DISPLAYFLAGS | DM_DISPLAYFREQUENCY;
        private const uint CDS_UPDATEREGISTRY = 0x00000001;
        private const uint CDS_TEST = 0x00000002;
        private const int DISP_CHANGE_SUCCESSFUL = 0;

        private static readonly object lk = new object();

        internal delegate bool TryApplyModeDelegate(string device, int targetHz, bool testOnly);
        internal delegate void QueryRatesDelegate(out int current, out int best);
        internal static TryApplyModeDelegate ApplyModeForTest;
        internal static QueryRatesDelegate QueryRatesForTest;
        internal static string PrimaryDeviceForTest;

        private static string CleanDeviceName(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return null;
            int nul = raw.IndexOf('\0');
            string cleaned = (nul >= 0 ? raw.Substring(0, nul) : raw).Trim();
            return cleaned.Length == 0 ? null : cleaned;
        }

        internal static List<int> AllRefreshRates()
        {
            List<int> list = new List<int>();
            try
            {
                Screen[] allScreens = Screen.AllScreens;
                foreach (Screen screen in allScreens)
                {
                    string dev = CleanDeviceName(screen.DeviceName);
                    if (dev == null) continue;
                    DEVMODE dm = NewDm();
                    if (EnumDisplaySettingsW(dev, ENUM_CURRENT_SETTINGS, ref dm) && dm.dmDisplayFrequency > 1)
                    {
                        list.Add(dm.dmDisplayFrequency);
                    }
                }
            }
            catch
            {
            }
            return list;
        }

        internal static void QueryRefreshRates(out int current, out int best)
        {
            if (QueryRatesForTest != null)
            {
                QueryRatesForTest(out current, out best);
                return;
            }
            int width, height;
            TryReadMode(SafePrimaryDevice(), out width, out height, out current, out best);
        }

        internal static bool TryReadMode(string device, out int width, out int height, out int current, out int best)
        {
            width = 0;
            height = 0;
            current = 0;
            best = 0;
            try
            {
                string deviceName = CleanDeviceName(device);
                if (deviceName == null) return false;
                DEVMODE dm = NewDm();
                if (!EnumDisplaySettingsW(deviceName, ENUM_CURRENT_SETTINGS, ref dm))
                {
                    return false;
                }
                width = dm.dmPelsWidth;
                height = dm.dmPelsHeight;
                current = dm.dmDisplayFrequency;
                best = current;
                DEVMODE dm2 = NewDm();
                for (int i = 0; EnumDisplaySettingsW(deviceName, i, ref dm2); i++)
                {
                    if (dm2.dmPelsWidth == dm.dmPelsWidth && dm2.dmPelsHeight == dm.dmPelsHeight
                        && dm2.dmBitsPerPel == dm.dmBitsPerPel
                        && dm2.dmDisplayOrientation == dm.dmDisplayOrientation
                        && (dm2.dmDisplayFlags & DM_INTERLACED) == (dm.dmDisplayFlags & DM_INTERLACED)
                        && dm2.dmDisplayFrequency > best)
                    {
                        best = dm2.dmDisplayFrequency;
                    }
                    dm2 = NewDm();
                }
                return true;
            }
            catch
            {
                return false;
            }
        }

        public static bool CanApplyBest()
        {
            int cur, best;
            QueryRefreshRates(out cur, out best);
            return cur > 1 && best > 1 && !SystemAudit.RefreshRateIsBest(cur, best);
        }

        public static bool ApplyBest()
        {
            lock (lk)
            {
                int cur, best;
                QueryRefreshRates(out cur, out best);
                if (cur <= 1 || best <= 1) return false;
                if (SystemAudit.RefreshRateIsBest(cur, best)) return true;
                string device = PrimaryDeviceForTest ?? SafePrimaryDevice();
                if (string.IsNullOrEmpty(device)) return false;
                int initialHz;
                if (!TryQueryDeviceHz(device, out initialHz) || initialHz != cur) return false;
                if (!ApplyRate(device, best, true)) return false;
                string previousReceipt = Settings.LoadStr(Slot, "");
                if (previousReceipt.Length != 0 && !previousReceipt.StartsWith(device + "|", StringComparison.OrdinalIgnoreCase))
                    return false;
                string receipt = device + "|"
                    + OriginalHz(previousReceipt, cur).ToString(System.Globalization.CultureInfo.InvariantCulture) + "|"
                    + best.ToString(System.Globalization.CultureInfo.InvariantCulture);
                if (!Settings.SaveStrDurable(Slot, receipt)) return false;
                bool applied = ApplyRate(device, best, false);
                int verifyCur;
                if (!TryQueryDeviceHz(device, out verifyCur)) return false;
                if (applied && Math.Abs(verifyCur - best) <= 1) return true;
                if (verifyCur == cur) Settings.SaveStrDurable(Slot, previousReceipt);
                return false;
            }
        }

        private static int OriginalHz(string previousReceipt, int current)
        {
            string[] parts = previousReceipt.Split('|');
            int original, applied;
            return parts.Length == 3
                && int.TryParse(parts[1], System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out original)
                && int.TryParse(parts[2], System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out applied)
                && original > 1 && Math.Abs(applied - current) <= 1 ? original : current;
        }

        private static string SafePrimaryDevice()
        {
            try { return Screen.PrimaryScreen == null ? null : CleanDeviceName(Screen.PrimaryScreen.DeviceName); }
            catch { return null; }
        }

        private static bool TryQueryDeviceHz(string device, out int hz)
        {
            hz = 0;
            if (QueryRatesForTest != null)
            {
                int best;
                QueryRatesForTest(out hz, out best);
                return hz > 1;
            }
            try
            {
                DEVMODE dm = NewDm();
                if (!EnumDisplaySettingsW(device, ENUM_CURRENT_SETTINGS, ref dm) || dm.dmDisplayFrequency <= 1)
                    return false;
                hz = dm.dmDisplayFrequency;
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static bool ApplyRate(string device, int targetHz, bool testOnly)
        {
            if (ApplyModeForTest != null) return ApplyModeForTest(device, targetHz, testOnly);
            try
            {
                DEVMODE dm = NewDm();
                if (!EnumDisplaySettingsW(device, ENUM_CURRENT_SETTINGS, ref dm)) return false;
                dm.dmDisplayFrequency = targetHz;
                dm.dmFields = ModeFields;
                return ChangeDisplaySettingsExW(device, ref dm, System.IntPtr.Zero, testOnly ? CDS_TEST : CDS_UPDATEREGISTRY, System.IntPtr.Zero) == DISP_CHANGE_SUCCESSFUL;
            }
            catch
            {
                return false;
            }
        }

        public static bool HasResidue()
        {
            return Settings.LoadStr(Slot, "").Length > 0;
        }

        public static bool Restore()
        {
            lock (lk)
            {
                string prevRefreshHzValue = Settings.LoadStr(Slot, "");
                if (prevRefreshHzValue.Length == 0)
                {
                    return true;
                }
                string[] parts = prevRefreshHzValue.Split('|');
                if ((parts.Length != 2 && parts.Length != 3) || parts[0].Length == 0) return false;
                string device = parts[0];
                int oldHz, liveHz, appliedHz = 0;
                if (!int.TryParse(parts[1], System.Globalization.NumberStyles.Integer,
                    System.Globalization.CultureInfo.InvariantCulture, out oldHz) || oldHz <= 1) return false;
                if (parts.Length == 3 && (!int.TryParse(parts[2], System.Globalization.NumberStyles.Integer,
                    System.Globalization.CultureInfo.InvariantCulture, out appliedHz) || appliedHz <= 1)) return false;
                // A disconnected display or transient query failure is not a confirmed external change.
                if (!TryQueryDeviceHz(device, out liveHz)) return false;
                if ((parts.Length == 2 || Math.Abs(liveHz - appliedHz) <= 1) && Math.Abs(liveHz - oldHz) > 1)
                {
                    if (!ApplyRate(device, oldHz, true) || !ApplyRate(device, oldHz, false)
                        || !TryQueryDeviceHz(device, out liveHz) || Math.Abs(liveHz - oldHz) > 1) return false;
                }
                if (!Settings.SaveStrDurable(Slot, "")) return false;
                Logger.Log(() => Lang.T("log.displayguard.7"));
                return Settings.LoadStr(Slot, "").Length == 0;
            }
        }

        private static DEVMODE NewDm()
        {
            DEVMODE result = default(DEVMODE);
            result.dmSize = (ushort)Marshal.SizeOf(typeof(DEVMODE));
            return result;
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern bool EnumDisplaySettingsW(string device, int mode, ref DEVMODE dm);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int ChangeDisplaySettingsExW(string lpszDeviceName, ref DEVMODE lpDevMode, System.IntPtr hwnd, uint dwFlags, System.IntPtr lParam);
    }
}
