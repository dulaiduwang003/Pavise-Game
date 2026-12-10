using System;
using System.Collections.Generic;
using System.Globalization;

namespace PaviseApp
{
    internal sealed class GameDisplayPolicy
    {
        internal const string Unchanged = "unchanged";
        internal const string RefreshKey = "GameDisplayRefreshHzV1";
        internal const string ResolutionKey = "GameDisplayResolutionV1";
        internal const string HdrKey = "GameDisplayHdrV1";

        internal readonly string Refresh;
        internal readonly string Resolution;
        internal readonly string Hdr;

        internal bool HasMode { get { return Refresh != Unchanged || Resolution != Unchanged; } }
        internal bool Enabled { get { return HasMode || Hdr != Unchanged; } }
        internal string Signature { get { return Refresh + "|" + Resolution + "|" + Hdr; } }

        internal GameDisplayPolicy(GameProfile profile)
        {
            Refresh = Read(profile, RefreshKey);
            Resolution = Read(profile, ResolutionKey);
            Hdr = Read(profile, HdrKey);
        }

        internal static bool IsKey(string key)
        {
            return key == RefreshKey || key == ResolutionKey || key == HdrKey;
        }

        private static string Read(GameProfile profile, string key)
        {
            string value;
            return profile != null && profile.Overrides.TryGetValue(key, out value)
                ? Canonical(key, value) ?? Unchanged : Unchanged;
        }

        internal static string Canonical(string key, string value)
        {
            string text = (value ?? "").Trim().ToLowerInvariant();
            if (text.Length == 0 || text == Unchanged || text == "default" || text == "auto")
                return Unchanged;
            if (key == HdrKey) return text == "on" || text == "off" ? text : null;
            if (key == RefreshKey)
            {
                if (text.EndsWith("hz", StringComparison.Ordinal)) text = text.Substring(0, text.Length - 2).TrimEnd();
                int hz;
                return TryPositive(text, out hz) && hz >= 20 && hz <= 1000
                    ? hz.ToString(CultureInfo.InvariantCulture) : null;
            }
            if (text == "native") return Unchanged;
            string[] parts = text.Replace('×', 'x').Replace('*', 'x').Split('x');
            int width, height;
            return parts.Length == 2 && TryPositive(parts[0].Trim(), out width) && TryPositive(parts[1].Trim(), out height)
                && width >= 320 && width <= 16384 && height >= 200 && height <= 16384
                ? Dimensions(width, height) : null;
        }

        private static bool TryPositive(string text, out int number)
        {
            return int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out number) && number > 0;
        }

        internal static string Dimensions(int width, int height)
        {
            return width.ToString(CultureInfo.InvariantCulture) + "x" + height.ToString(CultureInfo.InvariantCulture);
        }

        // 驱动会把常见分数刷新率报告为低 1 Hz 优先精确值
        internal static int RefreshLabel(int hz)
        {
            switch (hz)
            {
                case 23: case 29: case 47: case 59: case 71: case 89: case 119: case 143: case 164:
                case 179: case 239: case 299: case 359: case 479: case 539:
                    return hz + 1;
                default:
                    return hz;
            }
        }

        internal bool MatchMode(DisplayMode current, DisplayMode[] modes, out DisplayMode desired)
        {
            desired = current;
            if (!HasMode) return true;
            int hz = Refresh == Unchanged ? 0 : int.Parse(Refresh, CultureInfo.InvariantCulture);
            string size = Resolution == Unchanged ? current.Dimensions : Resolution;
            int best = int.MaxValue;
            foreach (DisplayMode mode in modes)
            {
                if (!mode.Compatible(current) || mode.Dimensions != size) continue;
                if (hz != 0 && mode.Refresh != hz && RefreshLabel(mode.Refresh) != hz) continue;

                int score = hz != 0 ? (mode.Refresh == hz ? 0 : 1)
                    : (mode.Refresh <= current.Refresh ? current.Refresh - mode.Refresh : 10000 + mode.Refresh - current.Refresh);
                if (score >= best) continue;
                best = score;
                desired = mode;
            }
            return best != int.MaxValue;
        }
    }

    internal struct DisplayMode : IEquatable<DisplayMode>
    {
        internal int Width, Height, Refresh, Bits, Orientation, FixedOutput, Flags;

        internal string Dimensions { get { return GameDisplayPolicy.Dimensions(Width, Height); } }

        internal bool Valid
        {
            get
            {
                return Width > 0 && Width <= 65535 && Height > 0 && Height <= 65535 && Refresh > 1 && Refresh <= 10000
                    && Bits > 0 && Bits <= 128 && Orientation >= 0 && Orientation <= 3 && FixedOutput >= 0;
            }
        }

        internal bool Compatible(DisplayMode other)
        {
            return Valid && Bits == other.Bits && Orientation == other.Orientation && FixedOutput == other.FixedOutput
                && Flags == other.Flags;
        }

        public bool Equals(DisplayMode other)
        {
            return Width == other.Width && Height == other.Height && Refresh == other.Refresh && Compatible(other);
        }

        internal string Encode()
        {
            return string.Join(",", Array.ConvertAll(new[] { Width, Height, Refresh, Bits, Orientation, FixedOutput, Flags },
                value => value.ToString(CultureInfo.InvariantCulture)));
        }

        internal static bool TryDecode(string text, out DisplayMode mode)
        {
            mode = new DisplayMode();
            string[] fields = text.Split(',');
            return fields.Length == 7 && Integer(fields[0], out mode.Width) && Integer(fields[1], out mode.Height)
                && Integer(fields[2], out mode.Refresh) && Integer(fields[3], out mode.Bits)
                && Integer(fields[4], out mode.Orientation) && Integer(fields[5], out mode.FixedOutput)
                && Integer(fields[6], out mode.Flags) && mode.Valid;
        }

        private static bool Integer(string text, out int value)
        {
            return int.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out value);
        }
    }

    internal sealed class GameDisplayCapabilities
    {
        internal string State = "no-window";
        internal string Monitor;
        internal string CurrentResolution;
        internal int CurrentRefresh;
        internal bool? HdrEnabled;
        internal bool? HdrSupported;
        internal readonly SortedSet<string> Resolutions = new SortedSet<string>(StringComparer.Ordinal);
        internal readonly SortedDictionary<string, SortedSet<int>> RatesByResolution =
            new SortedDictionary<string, SortedSet<int>>(StringComparer.Ordinal);

        internal void Include(DisplayMode mode)
        {
            string size = mode.Dimensions;
            Resolutions.Add(size);
            SortedSet<int> rates;
            if (!RatesByResolution.TryGetValue(size, out rates)) RatesByResolution.Add(size, rates = new SortedSet<int>());
            rates.Add(GameDisplayPolicy.RefreshLabel(mode.Refresh));
        }
    }
}
