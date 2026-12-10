using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace PaviseApp
{
    internal sealed class DisplayEndpoint
    {
        internal string Identity, Source, Name;
    }

    internal interface IGameDisplayPlatform
    {
        bool TryWindowTarget(IntPtr window, out DisplayEndpoint endpoint);
        bool TryFindTarget(string identity, out DisplayEndpoint endpoint);
        bool TryReadMode(DisplayEndpoint endpoint, out DisplayMode mode);
        DisplayMode[] Modes(DisplayEndpoint endpoint);
        bool TrySwitchMode(DisplayEndpoint endpoint, DisplayMode expected, DisplayMode desired, Func<bool> prepare);
        bool TryReadHdr(DisplayEndpoint endpoint, out bool supported, out bool enabled);
        bool TrySwitchHdr(DisplayEndpoint endpoint, bool expected, bool desired, Func<bool> prepare);
    }

    internal sealed class WindowsGameDisplayPlatform : IGameDisplayPlatform
    {
        private const uint QueryActiveVirtualPaths = 0x12;
        private const uint PathActive = 1, PathVirtualMode = 8, NoCloneGroup = 0xffff;
        private const uint GetSourceName = 1, GetTargetName = 2, GetAdvancedColor = 9, SetAdvancedColor = 10,
            GetAdvancedColor2 = 15, SetHdr = 16;
        private const uint ModeFields = 0x00080000u | 0x00100000u | 0x00400000u;
        private const uint CdsFullscreen = 4;

        private sealed class DisplayPath
        {
            internal DisplayEndpoint Endpoint;
            internal PathTarget Target;
            internal uint CloneGroup;
        }

        public bool TryWindowTarget(IntPtr window, out DisplayEndpoint endpoint)
        {
            endpoint = null;
            if (window == IntPtr.Zero) return false;
            try
            {
                IntPtr monitor = MonitorFromWindow(window, 0);
                var info = new MonitorInfo { Size = SizeOf<MonitorInfo>() };
                DisplayPath target;
                if (monitor == IntPtr.Zero || !GetMonitorInfoW(monitor, ref info)
                    || !TryPath(info.Source, null, out target)) return false;
                endpoint = target.Endpoint;
                return true;
            }
            catch { return false; }
        }

        public bool TryFindTarget(string identity, out DisplayEndpoint endpoint)
        {
            DisplayPath path;
            bool found = TryPath(null, identity, out path);
            endpoint = found ? path.Endpoint : null;
            return found;
        }

        public bool TryReadMode(DisplayEndpoint endpoint, out DisplayMode mode)
        {
            mode = default(DisplayMode);
            return endpoint != null && ReadMode(endpoint.Source, -1, out mode);
        }

        public DisplayMode[] Modes(DisplayEndpoint endpoint)
        {
            var result = new List<DisplayMode>();
            if (endpoint == null) return result.ToArray();
            for (int index = 0; index < 4096; index++)
            {
                DisplayMode mode;
                if (!ReadMode(endpoint.Source, index, out mode)) break;
                if (mode.Valid) result.Add(mode);
            }
            return result.ToArray();
        }

        public bool TrySwitchMode(DisplayEndpoint endpoint, DisplayMode expected, DisplayMode desired, Func<bool> prepare)
        {
            if (endpoint == null || !desired.Compatible(expected)) return false;
            try
            {
                DisplayPath path;
                if (!TryPath(endpoint.Source, endpoint.Identity, out path)) return false;
                DevMode raw = BlankDevMode();
                string source = path.Endpoint.Source;
                if (!EnumDisplaySettingsExW(source, -1, ref raw, 0) || !ReadMode(raw).Equals(expected)) return false;
                if (prepare != null && (!prepare() || !TryPath(endpoint.Source, endpoint.Identity, out path)
                    || !EnumDisplaySettingsExW(source, -1, ref raw, 0) || !ReadMode(raw).Equals(expected))) return false;
                raw.Fields = ModeFields;
                raw.Width = (uint)desired.Width;
                raw.Height = (uint)desired.Height;
                raw.Refresh = (uint)desired.Refresh;
                // 不写入注册表 当前桌面模式在重启后由系统重置
                return ChangeDisplaySettingsExW(source, ref raw, IntPtr.Zero, prepare == null ? 0u : CdsFullscreen, IntPtr.Zero) == 0;
            }
            catch { return false; }
        }

        public bool TryReadHdr(DisplayEndpoint endpoint, out bool supported, out bool enabled)
        {
            supported = enabled = false;
            DisplayPath path;
            bool modern;
            return endpoint != null && TryPath(endpoint.Source, endpoint.Identity, out path)
                && ReadHdr(path, out supported, out enabled, out modern);
        }

        public bool TrySwitchHdr(DisplayEndpoint endpoint, bool expected, bool desired, Func<bool> prepare)
        {
            try
            {
                DisplayPath path;
                bool supported, enabled, modern;
                if (endpoint == null || !TryPath(endpoint.Source, endpoint.Identity, out path)
                    || !ReadHdr(path, out supported, out enabled, out modern) || !supported || enabled != expected)
                    return false;
                if (prepare != null && (!prepare() || !TryPath(endpoint.Source, endpoint.Identity, out path)
                    || !ReadHdr(path, out supported, out enabled, out modern) || !supported || enabled != expected)) return false;
                var settings = new ColorChange
                {
                    Header = Header<ColorChange>(modern ? SetHdr : SetAdvancedColor, path.Target.Adapter, path.Target.Id),
                    Flags = desired ? 1u : 0u
                };
                return DisplayConfigSetDeviceInfo(ref settings) == 0;
            }
            catch { return false; }
        }

        private static bool ReadHdr(DisplayPath path, out bool supported, out bool enabled, out bool modern)
        {
            supported = enabled = modern = false;
            try
            {
                var info = new ColorInfo2 { Header = Header<ColorInfo2>(GetAdvancedColor2, path.Target.Adapter, path.Target.Id) };
                if (DisplayConfigGetDeviceInfo(ref info) == 0)
                {
                    modern = true;
                    supported = (info.Flags & 0x10u) != 0 && (info.Flags & 0x8u) == 0;
                    enabled = (info.Flags & 0x20u) != 0;
                    return true;
                }
                var legacy = new ColorInfo { Header = Header<ColorInfo>(GetAdvancedColor, path.Target.Adapter, path.Target.Id) };
                if (DisplayConfigGetDeviceInfo(ref legacy) != 0) return false;
                supported = (legacy.Flags & 1u) != 0 && (legacy.Flags & 0xcu) == 0;
                enabled = (legacy.Flags & 2u) != 0 && (legacy.Flags & 4u) == 0;
                return true;
            }
            catch { return false; }
        }

        private static bool TryPath(string source, string identity, out DisplayPath found)
        {
            found = null;
            if (string.IsNullOrEmpty(source) && string.IsNullOrEmpty(identity)) return false;
            try
            {
                List<DisplayPath> paths;
                if (!ReadPaths(out paths)) return false;
                return SelectPath(paths, source, identity, out found);
            }
            catch { return false; }
        }

        private static bool SelectPath(List<DisplayPath> paths, string source, string identity, out DisplayPath found)
        {
            found = null;
            foreach (DisplayPath path in paths)
            {
                if (source != null && !Same(source, path.Endpoint.Source)) continue;
                if (identity != null && !Same(identity, path.Endpoint.Identity)) continue;
                if (found != null) return false;
                found = path;
            }
            if (found == null || !found.Target.Available || string.IsNullOrWhiteSpace(found.Endpoint.Identity)) return false;
            // 复制显示可能共享 GDI 源或属于同一虚拟复制组
            foreach (DisplayPath path in paths)
            {
                if (path == found) continue;
                if (Same(found.Endpoint.Source, path.Endpoint.Source) || Same(found.Endpoint.Identity, path.Endpoint.Identity)
                    || (found.CloneGroup != NoCloneGroup && found.CloneGroup == path.CloneGroup))
                    return false;
            }
            return true;
        }

#if PAVISE_SELFTEST
        internal static bool TrySelectTestPath(DisplayEndpoint[] endpoints, uint[] clones, bool[] available,
            string source, string identity, out DisplayEndpoint endpoint)
        {
            var paths = new List<DisplayPath>();
            for (int i = 0; i < endpoints.Length; i++)
                paths.Add(new DisplayPath { Endpoint = endpoints[i], CloneGroup = clones[i], Target = new PathTarget { Available = available[i] } });
            DisplayPath result;
            bool found = SelectPath(paths, source, identity, out result);
            endpoint = found ? result.Endpoint : null;
            return found;
        }
#endif

        private static bool ReadPaths(out List<DisplayPath> paths)
        {
            paths = new List<DisplayPath>();
            for (int attempt = 0; attempt < 4; attempt++)
            {
                uint pathCount, modeCount;
                if (GetDisplayConfigBufferSizes(QueryActiveVirtualPaths, out pathCount, out modeCount) != 0
                    || pathCount > 4096 || modeCount > 8192) return false;
                if (pathCount == 0) return true;
                var input = new PathInfo[pathCount];
                var modes = new ModeInfo[Math.Max(modeCount, 1u)];
                int result = QueryDisplayConfig(QueryActiveVirtualPaths, ref pathCount, input, ref modeCount, modes, IntPtr.Zero);
                if (result == 122) continue;
                if (result != 0 || pathCount > input.Length) return false;
                for (int index = 0; index < pathCount; index++)
                {
                    PathInfo path = input[index];
                    if ((path.Flags & PathActive) == 0) continue;
                    var source = new SourceName { Header = Header<SourceName>(GetSourceName, path.Source.Adapter, path.Source.Id) };
                    if (DisplayConfigGetDeviceInfo(ref source) != 0 || string.IsNullOrWhiteSpace(source.Name)) return false;
                    var target = new TargetName { Header = Header<TargetName>(GetTargetName, path.Target.Adapter, path.Target.Id) };
                    bool hasTarget = DisplayConfigGetDeviceInfo(ref target) == 0;
                    paths.Add(new DisplayPath
                    {
                        Endpoint = new DisplayEndpoint { Source = source.Name, Identity = hasTarget ? target.DevicePath : null,
                            Name = hasTarget ? target.FriendlyName : null },
                        Target = path.Target,
                        CloneGroup = (path.Flags & PathVirtualMode) != 0 ? path.Source.ModeIndex & 0xffffu : NoCloneGroup
                    });
                }
                return true;
            }
            return false;
        }

        private static bool ReadMode(string source, int index, out DisplayMode mode)
        {
            mode = default(DisplayMode);
            try
            {
                DevMode raw = BlankDevMode();
                if (string.IsNullOrEmpty(source) || !EnumDisplaySettingsExW(source, index, ref raw, 0)) return false;
                mode = ReadMode(raw);
                return index >= 0 || mode.Valid;
            }
            catch { return false; }
        }

        private static DevMode BlankDevMode()
        {
            return new DevMode { Size = (ushort)SizeOf<DevMode>() };
        }

        private static DisplayMode ReadMode(DevMode raw)
        {
            return new DisplayMode
            {
                Width = (int)raw.Width, Height = (int)raw.Height, Refresh = (int)raw.Refresh, Bits = (int)raw.Bits,
                Orientation = (int)raw.Orientation, FixedOutput = (int)raw.FixedOutput, Flags = (int)raw.DisplayFlags
            };
        }

        private static uint SizeOf<T>() { return (uint)Marshal.SizeOf(typeof(T)); }
        private static bool Same(string a, string b) { return string.Equals(a, b, StringComparison.OrdinalIgnoreCase); }

        private static InfoHeader Header<T>(uint type, Luid adapter, uint id)
        {
            return new InfoHeader { Type = type, Size = SizeOf<T>(), Adapter = adapter, Id = id };
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct Rect { internal int Left, Top, Right, Bottom; }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct MonitorInfo
        {
            internal uint Size;
            internal Rect Monitor, Work;
            internal uint Flags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] internal string Source;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct DevMode
        {
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] internal string DeviceName;
            internal ushort SpecVersion, DriverVersion, Size, DriverExtra;
            internal uint Fields;
            internal int PositionX, PositionY;
            internal uint Orientation, FixedOutput;
            internal short Color, Duplex, Resolution, TTOption, Collate;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] internal string FormName;
            internal ushort LogPixels;
            internal uint Bits, Width, Height, DisplayFlags, Refresh, IcmMethod, IcmIntent,
                MediaType, DitherType, Reserved1, Reserved2, PanningWidth, PanningHeight;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct Luid { internal uint Low; internal int High; }

        [StructLayout(LayoutKind.Sequential)]
        private struct PathSource
        {
            internal Luid Adapter;
            internal uint Id, ModeIndex, Status;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct PathTarget
        {
            internal Luid Adapter;
            internal uint Id, ModeIndex, Technology, Rotation, Scaling, RefreshNumerator, RefreshDenominator, Ordering;
            [MarshalAs(UnmanagedType.Bool)] internal bool Available;
            internal uint Status;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct PathInfo { internal PathSource Source; internal PathTarget Target; internal uint Flags; }

        [StructLayout(LayoutKind.Sequential)]
        private struct ModeInfo
        {
            internal uint Type, Id;
            internal Luid Adapter;
            internal ulong Data0, Data1, Data2, Data3, Data4, Data5;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct InfoHeader { internal uint Type, Size; internal Luid Adapter; internal uint Id; }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct SourceName
        {
            internal InfoHeader Header;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] internal string Name;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct TargetName
        {
            internal InfoHeader Header;
            internal uint Flags, Technology;
            internal ushort EdidManufacturer, EdidProduct;
            internal uint Connector;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] internal string FriendlyName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] internal string DevicePath;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct ColorInfo { internal InfoHeader Header; internal uint Flags, Encoding, BitsPerChannel; }

        [StructLayout(LayoutKind.Sequential)]
        private struct ColorInfo2 { internal InfoHeader Header; internal uint Flags, Encoding, BitsPerChannel, ActiveColorMode; }

        [StructLayout(LayoutKind.Sequential)]
        private struct ColorChange { internal InfoHeader Header; internal uint Flags; }

        [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);
        [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetMonitorInfoW(IntPtr monitor, ref MonitorInfo info);
        [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool EnumDisplaySettingsExW(string source, int index, ref DevMode mode, uint flags);
        [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern int ChangeDisplaySettingsExW(string source, ref DevMode mode, IntPtr hwnd, uint flags, IntPtr param);
        [DllImport("user32.dll")]
        private static extern int GetDisplayConfigBufferSizes(uint flags, out uint pathCount, out uint modeCount);
        [DllImport("user32.dll")]
        private static extern int QueryDisplayConfig(uint flags, ref uint pathCount, [Out] PathInfo[] paths,
            ref uint modeCount, [Out] ModeInfo[] modes, IntPtr topology);
        [DllImport("user32.dll")] private static extern int DisplayConfigGetDeviceInfo(ref SourceName value);
        [DllImport("user32.dll")] private static extern int DisplayConfigGetDeviceInfo(ref TargetName value);
        [DllImport("user32.dll")] private static extern int DisplayConfigGetDeviceInfo(ref ColorInfo value);
        [DllImport("user32.dll")] private static extern int DisplayConfigGetDeviceInfo(ref ColorInfo2 value);
        [DllImport("user32.dll")] private static extern int DisplayConfigSetDeviceInfo(ref ColorChange value);
    }
}
