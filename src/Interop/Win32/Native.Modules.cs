using System;
using System.Runtime.InteropServices;

namespace PaviseApp
{
    internal static partial class Native
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct ModuleEntry32
        {
            public uint Size;
            public uint ModuleId;
            public uint ProcessId;
            public uint GlobalUsage;
            public uint ProcessUsage;
            public IntPtr BaseAddress;
            public uint BaseSize;
            public IntPtr Module;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
            public string Name;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
            public string Path;
        }

        [DllImport("kernel32.dll", SetLastError = true, EntryPoint = "CreateToolhelp32Snapshot")]
        private static extern IntPtr CreateModuleSnapshot(uint flags, uint pid);

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode, EntryPoint = "Module32FirstW")]
        private static extern bool ModuleFirst(IntPtr snapshot, ref ModuleEntry32 entry);

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode, EntryPoint = "Module32NextW")]
        private static extern bool ModuleNext(IntPtr snapshot, ref ModuleEntry32 entry);

        internal static bool ProcessHasAnyModule(int pid, string[] names)
        {
            if (pid <= 0 || names == null || names.Length == 0) return false;
            IntPtr snapshot = new IntPtr(-1);
            for (int attempt = 0; attempt < 3; attempt++)
            {
                snapshot = CreateModuleSnapshot(0x18u, (uint)pid);
                if (snapshot != new IntPtr(-1) || Marshal.GetLastWin32Error() != 24) break;
            }
            if (snapshot == new IntPtr(-1)) return false;
            try
            {
                ModuleEntry32 entry = new ModuleEntry32();
                entry.Size = (uint)Marshal.SizeOf(typeof(ModuleEntry32));
                bool more = ModuleFirst(snapshot, ref entry);
                while (more)
                {
                    foreach (string name in names)
                        if (string.Equals(entry.Name, name, StringComparison.OrdinalIgnoreCase)) return true;
                    more = ModuleNext(snapshot, ref entry);
                }
                return false;
            }
            finally
            {
                CloseHandle(snapshot);
            }
        }
    }
}
