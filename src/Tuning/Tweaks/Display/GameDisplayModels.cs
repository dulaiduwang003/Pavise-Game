using System;
using System.Globalization;
using System.Text;

namespace PaviseApp
{
    internal enum GameDisplayHdrMode
    {
        Unchanged = 0,
        On = 1,
        Off = 2
    }

    internal sealed class GameDisplayPolicy
    {
        internal const int MinRefreshHz = 24;
        internal const int MaxRefreshHz = 1000;
        internal const int MinDimension = 320;
        internal const int MaxDimension = 16384;

        internal static readonly GameDisplayPolicy Unchanged = new GameDisplayPolicy(0, 0, 0, GameDisplayHdrMode.Unchanged);

        internal readonly int RefreshHz;
        internal readonly int Width;
        internal readonly int Height;
        internal readonly GameDisplayHdrMode Hdr;

        internal GameDisplayPolicy(int refreshHz, int width, int height, GameDisplayHdrMode hdr)
        {
            RefreshHz = refreshHz;
            Width = width;
            Height = height;
            Hdr = hdr;
        }

        internal bool HasResolution
        {
            get { return Width > 0 && Height > 0; }
        }

        internal bool IsUnchanged
        {
            get { return RefreshHz <= 0 && !HasResolution && Hdr == GameDisplayHdrMode.Unchanged; }
        }

        internal string RefreshHzString
        {
            get { return RefreshHz > 0 ? RefreshHz.ToString(CultureInfo.InvariantCulture) : "0"; }
        }

        internal string ResolutionString
        {
            get
            {
                if (!HasResolution) return "unchanged";
                return Width.ToString(CultureInfo.InvariantCulture) + "x" + Height.ToString(CultureInfo.InvariantCulture);
            }
        }

        internal string HdrString
        {
            get
            {
                switch (Hdr)
                {
                    case GameDisplayHdrMode.On: return "on";
                    case GameDisplayHdrMode.Off: return "off";
                    default: return "unchanged";
                }
            }
        }

        internal string IdentityKey
        {
            get { return RefreshHzString + "|" + ResolutionString + "|" + HdrString; }
        }

        internal bool EqualsPolicy(GameDisplayPolicy other)
        {
            if (other == null) return false;
            return RefreshHz == other.RefreshHz && Width == other.Width && Height == other.Height && Hdr == other.Hdr;
        }

        internal static string CanonicalRefreshHz(string raw)
        {
            string trimmed = (raw ?? "").Trim();
            if (trimmed.Length == 0
                || string.Equals(trimmed, "0", StringComparison.Ordinal)
                || string.Equals(trimmed, "unchanged", StringComparison.OrdinalIgnoreCase)
                || string.Equals(trimmed, "off", StringComparison.OrdinalIgnoreCase)
                || string.Equals(trimmed, "default", StringComparison.OrdinalIgnoreCase)
                || string.Equals(trimmed, "auto", StringComparison.OrdinalIgnoreCase))
            {
                return "0";
            }
            if (trimmed.EndsWith("hz", StringComparison.OrdinalIgnoreCase))
            {
                trimmed = trimmed.Substring(0, trimmed.Length - 2).Trim();
            }
            int hz;
            if (!int.TryParse(trimmed, NumberStyles.Integer, CultureInfo.InvariantCulture, out hz)
                || hz < MinRefreshHz || hz > MaxRefreshHz)
            {
                return null;
            }
            return hz.ToString(CultureInfo.InvariantCulture);
        }

        internal static bool TryParseResolution(string raw, out int width, out int height)
        {
            width = 0;
            height = 0;
            string trimmed = (raw ?? "").Trim();
            if (trimmed.Length == 0
                || string.Equals(trimmed, "0", StringComparison.Ordinal)
                || string.Equals(trimmed, "unchanged", StringComparison.OrdinalIgnoreCase)
                || string.Equals(trimmed, "off", StringComparison.OrdinalIgnoreCase)
                || string.Equals(trimmed, "default", StringComparison.OrdinalIgnoreCase)
                || string.Equals(trimmed, "native", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
            string normalized = trimmed.Replace('\u00d7', 'x').Replace('*', 'x').Replace('X', 'x');
            string[] parts = normalized.Split('x');
            if (parts.Length != 2) return false;
            int w, h;
            if (!int.TryParse(parts[0].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out w)
                || !int.TryParse(parts[1].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out h))
            {
                return false;
            }
            if (w < MinDimension || w > MaxDimension || h < MinDimension || h > MaxDimension)
            {
                return false;
            }
            width = w;
            height = h;
            return true;
        }

        internal static string CanonicalResolution(string raw)
        {
            int width, height;
            if (!TryParseResolution(raw, out width, out height)) return null;
            if (width <= 0 || height <= 0) return "unchanged";
            return width.ToString(CultureInfo.InvariantCulture) + "x" + height.ToString(CultureInfo.InvariantCulture);
        }

        internal static string CanonicalHdr(string raw)
        {
            string trimmed = (raw ?? "").Trim();
            if (trimmed.Length == 0
                || string.Equals(trimmed, "unchanged", StringComparison.OrdinalIgnoreCase)
                || string.Equals(trimmed, "default", StringComparison.OrdinalIgnoreCase)
                || string.Equals(trimmed, "auto", StringComparison.OrdinalIgnoreCase))
            {
                return "unchanged";
            }
            if (string.Equals(trimmed, "on", StringComparison.OrdinalIgnoreCase)
                || string.Equals(trimmed, "true", StringComparison.OrdinalIgnoreCase)
                || string.Equals(trimmed, "1", StringComparison.Ordinal))
            {
                return "on";
            }
            if (string.Equals(trimmed, "off", StringComparison.OrdinalIgnoreCase)
                || string.Equals(trimmed, "false", StringComparison.OrdinalIgnoreCase)
                || string.Equals(trimmed, "0", StringComparison.Ordinal))
            {
                return "off";
            }
            return null;
        }

        internal static GameDisplayHdrMode ParseHdr(string raw)
        {
            string canonical = CanonicalHdr(raw);
            if (canonical == "on") return GameDisplayHdrMode.On;
            if (canonical == "off") return GameDisplayHdrMode.Off;
            return GameDisplayHdrMode.Unchanged;
        }

        internal static GameDisplayPolicy FromValues(string refreshRaw, string resolutionRaw, string hdrRaw)
        {
            int hz = 0;
            string canonicalHz = CanonicalRefreshHz(refreshRaw);
            if (canonicalHz != null && canonicalHz != "0")
            {
                int.TryParse(canonicalHz, NumberStyles.Integer, CultureInfo.InvariantCulture, out hz);
            }
            int width, height;
            if (!TryParseResolution(resolutionRaw, out width, out height))
            {
                width = 0;
                height = 0;
            }
            GameDisplayHdrMode hdr = ParseHdr(hdrRaw);
            return new GameDisplayPolicy(hz, width, height, hdr);
        }

        internal static GameDisplayPolicy FromProfile(GameProfile profile)
        {
            if (profile == null) return Unchanged;
            string hz = null, res = null, hdr = null;
            profile.Overrides.TryGetValue(PolicyCatalog.KeyGameDisplayRefreshHz, out hz);
            profile.Overrides.TryGetValue(PolicyCatalog.KeyGameDisplayResolution, out res);
            profile.Overrides.TryGetValue(PolicyCatalog.KeyGameDisplayHdr, out hdr);
            return FromValues(hz, res, hdr);
        }

        internal static GameDisplayPolicy FromSnapshot(PolicySnapshot snapshot)
        {
            if (snapshot == null) return Unchanged;
            return FromValues(
                snapshot.ValueOf(PolicyCatalog.KeyGameDisplayRefreshHz),
                snapshot.ValueOf(PolicyCatalog.KeyGameDisplayResolution),
                snapshot.ValueOf(PolicyCatalog.KeyGameDisplayHdr));
        }
    }

    internal struct GameDisplayMode
    {
        public int Width;
        public int Height;
        public int RefreshHz;
        public int BitsPerPel;
        public int DisplayOrientation;
        public int DisplayFixedOutput;
        public int DisplayFlags;

        public bool SameGeometryAndRate(GameDisplayMode other)
        {
            return Width == other.Width && Height == other.Height && RefreshHz == other.RefreshHz;
        }
    }

    internal sealed class GameDisplayJournal
    {
        private const string VersionTag = "V1";

        public string DeviceName;
        public int Width;
        public int Height;
        public int RefreshHz;
        public int BitsPerPel;
        public int DisplayOrientation;
        public int DisplayFixedOutput;
        public bool HdrSupported;
        public bool OriginalHdrEnabled;
        public string BootSession;
        public bool TouchedMode;
        public bool TouchedHdr;
        public int AppliedWidth;
        public int AppliedHeight;
        public int AppliedRefreshHz;
        public bool AppliedHdrEnabled;

        internal string Serialize()
        {
            return string.Join("|", new[]
            {
                VersionTag,
                B64(DeviceName),
                Width.ToString(CultureInfo.InvariantCulture),
                Height.ToString(CultureInfo.InvariantCulture),
                RefreshHz.ToString(CultureInfo.InvariantCulture),
                BitsPerPel.ToString(CultureInfo.InvariantCulture),
                DisplayOrientation.ToString(CultureInfo.InvariantCulture),
                DisplayFixedOutput.ToString(CultureInfo.InvariantCulture),
                HdrSupported ? "1" : "0",
                OriginalHdrEnabled ? "1" : "0",
                B64(BootSession),
                TouchedMode ? "1" : "0",
                TouchedHdr ? "1" : "0",
                AppliedWidth.ToString(CultureInfo.InvariantCulture),
                AppliedHeight.ToString(CultureInfo.InvariantCulture),
                AppliedRefreshHz.ToString(CultureInfo.InvariantCulture),
                AppliedHdrEnabled ? "1" : "0"
            });
        }

        internal static bool TryParse(string raw, out GameDisplayJournal journal)
        {
            journal = null;
            if (string.IsNullOrEmpty(raw)) return false;
            string[] parts = raw.Split('|');
            if (parts.Length != 17 || parts[0] != VersionTag) return false;
            string device, boot;
            if (!TryDecodeB64(parts[1], out device) || string.IsNullOrWhiteSpace(device)) return false;
            if (!TryDecodeB64(parts[10], out boot)) return false;
            int w, h, hz, bpp, orient, fixedOut, aw, ah, ahz;
            if (!TryInt(parts[2], out w) || !TryInt(parts[3], out h) || !TryInt(parts[4], out hz)
                || !TryInt(parts[5], out bpp) || !TryInt(parts[6], out orient) || !TryInt(parts[7], out fixedOut)
                || !TryInt(parts[13], out aw) || !TryInt(parts[14], out ah) || !TryInt(parts[15], out ahz))
            {
                return false;
            }
            if (w <= 0 || h <= 0 || hz <= 0) return false;
            bool hdrSupported, origHdr, touchedMode, touchedHdr, appliedHdr;
            if (!TryBool(parts[8], out hdrSupported) || !TryBool(parts[9], out origHdr)
                || !TryBool(parts[11], out touchedMode) || !TryBool(parts[12], out touchedHdr)
                || !TryBool(parts[16], out appliedHdr))
            {
                return false;
            }
            if (touchedMode && (aw <= 0 || ah <= 0 || ahz <= 0)) return false;
            journal = new GameDisplayJournal
            {
                DeviceName = device,
                Width = w,
                Height = h,
                RefreshHz = hz,
                BitsPerPel = bpp > 0 ? bpp : 32,
                DisplayOrientation = orient,
                DisplayFixedOutput = fixedOut,
                HdrSupported = hdrSupported,
                OriginalHdrEnabled = origHdr,
                BootSession = boot,
                TouchedMode = touchedMode,
                TouchedHdr = touchedHdr,
                AppliedWidth = aw,
                AppliedHeight = ah,
                AppliedRefreshHz = ahz,
                AppliedHdrEnabled = appliedHdr
            };
            return true;
        }

        private static string B64(string value)
        {
            return Convert.ToBase64String(Encoding.UTF8.GetBytes(value ?? ""));
        }

        private static bool TryDecodeB64(string encoded, out string value)
        {
            value = null;
            if (encoded == null) return false;
            try
            {
                byte[] bytes = Convert.FromBase64String(encoded);
                value = Encoding.UTF8.GetString(bytes);
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static bool TryInt(string s, out int value)
        {
            return int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out value);
        }

        private static bool TryBool(string s, out bool value)
        {
            if (s == "1") { value = true; return true; }
            if (s == "0") { value = false; return true; }
            value = false;
            return false;
        }
    }

    internal interface IDisplayPlatform
    {
        bool TryGetMonitorDeviceForWindow(IntPtr hwnd, out string deviceName);
        bool TryReadCurrentMode(string deviceName, out GameDisplayMode mode);
        GameDisplayMode[] EnumerateModes(string deviceName);
        bool TryApplyMode(string deviceName, GameDisplayMode mode, bool transientFullscreen);
        bool TryQueryHdr(string deviceName, out bool supported, out bool enabled);
        bool TrySetHdr(string deviceName, bool enabled);
        bool IsDeviceAttached(string deviceName);
        string[] GetActiveDisplayDevices();
    }
}
