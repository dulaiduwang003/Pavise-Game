using System;
using System.IO;
using System.Runtime.InteropServices;

namespace PaviseApp
{
    // 性能台架被测程序的入口 源码在 src/Native/PaviseBench.cpp
    // 正式构建定义了 PAVISE_EMBEDDED_NATIVE 导出就在 Pavise.exe 主模块里 不写出也不加载任何文件
    // 测试构建只有 csc 没有链接这一步 把 NativeBenchImage.cs 里的 DLL 落盘后加载 落盘与核对见 NativeImageFile
    // 只在 --bench 子进程里加载 平时启动的 Pavise 不碰它
    internal static class NativeBench
    {
        internal const string FileName = "PaviseBench.dll";
        internal const int Abi = 3;

        internal const int FlagHidden = 1, FlagWarp = 2, FlagInjectInput = 4, FlagPostInput = 8, FlagUncapped = 16;
        // 预热等启动方放行再计时 放行事件名见 BenchRunner.ReleaseEventName
        internal const int FlagWaitRelease = 32;
        // 被测程序等放行的上限 和 PaviseBench.cpp 的 ReleaseWaitLimitSeconds 一致 必须比启动方的等待上限长
        internal const int ReleaseWaitLimitSeconds = 420;

        internal const int StatusOk = 0, StatusBadConfig = 1, StatusLoad = 2, StatusWindow = 3, StatusDevice = 4,
            StatusShader = 5, StatusLostForeground = 6, StatusMemory = 7, StatusClosed = 8, StatusUserInput = 9;

        // 以下结构和 PaviseBench.cpp 逐字段一致 大小由原生侧 static_assert 和 SizeChecks 锁定
        [StructLayout(LayoutKind.Sequential)]
        internal struct Config
        {
            internal int Size;
            internal int Genre;
            internal int Seconds;
            internal int WarmupMs;
            internal int Width;
            internal int Height;
            internal int Flags;
            internal uint Seed;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct Frame
        {
            internal long Qpc;
            internal float FrameMs;
            internal float CpuMs;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct Latency
        {
            internal long Posted;
            internal long Received;
            internal long Presented;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        internal struct Outcome
        {
            internal int Size;
            internal int Status;
            internal int Stage;
            internal uint Hr;
            internal int Frames;
            internal int Latencies;
            internal int Workers;
            internal int Draws;
            internal int Width;
            internal int Height;
            internal int Tearing;
            internal int Software;
            internal int LostForeground;
            internal int Occluded;
            internal long Frequency;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] internal string Adapter;
        }

        internal const int ConfigSize = 32, FrameSize = 16, LatencySize = 24, OutcomeSize = 320;

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int AbiFunction();
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        internal delegate int RunFunction(ref Config config, [Out] Frame[] frames, int frameCapacity, [Out] Latency[] latencies, int latencyCapacity, ref Outcome outcome);

        internal static bool SizesMatch()
        {
            return Marshal.SizeOf(typeof(Config)) == ConfigSize && Marshal.SizeOf(typeof(Frame)) == FrameSize
                && Marshal.SizeOf(typeof(Latency)) == LatencySize && Marshal.SizeOf(typeof(Outcome)) == OutcomeSize;
        }

        // 取不到入口时返回 null 原因放进 reason
        internal static RunFunction Load(out string reason)
        {
            try
            {
                if (IntPtr.Size != 8) { reason = "32-bit process"; return null; }
                if (!SizesMatch()) { reason = "structure layout mismatch"; return null; }
                return LoadModule(out reason);
            }
            catch (Exception ex)
            {
                reason = "bench native setup failed " + ex.GetType().Name;
                return null;
            }
        }

        private static RunFunction Bind(IntPtr module, out string reason)
        {
            IntPtr abiAddress = GetProcAddress(module, "PvBenchAbi");
            IntPtr runAddress = GetProcAddress(module, "PvBenchRun");
            if (abiAddress == IntPtr.Zero || runAddress == IntPtr.Zero) { reason = "bench exports missing"; return null; }
            int version = ((AbiFunction)Marshal.GetDelegateForFunctionPointer(abiAddress, typeof(AbiFunction)))();
            if (version != Abi) { reason = "bench ABI " + version + " vs program " + Abi; return null; }
            reason = "";
            return (RunFunction)Marshal.GetDelegateForFunctionPointer(runAddress, typeof(RunFunction));
        }

#if PAVISE_EMBEDDED_NATIVE
        private static RunFunction LoadModule(out string reason)
        {
            IntPtr module = GetModuleHandleW(null);
            if (module == IntPtr.Zero) { reason = "main module unreadable"; return null; }
            return Bind(module, out reason);
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr GetModuleHandleW(string name);
#else
        private static RunFunction LoadModule(out string reason)
        {
            string path;
            using (FileStream held = NativeImageFile.Prepare(NativeBenchImage.Base64, NativeBenchImage.Length, NativeBenchImage.Sha256, FileName, out path, out reason))
            {
                if (held == null) return null;
                // 依赖只从系统目录取 文件在核对后一直禁止改写 直到映射完成
                IntPtr module = LoadLibraryExW(path, IntPtr.Zero, LoadLibrarySearchSystem32);
                if (module == IntPtr.Zero) { reason = "bench native load failed code=" + Marshal.GetLastWin32Error(); return null; }
                RunFunction loaded = Bind(module, out reason);
                if (loaded == null) FreeLibrary(module);
                return loaded;
            }
        }

        private const uint LoadLibrarySearchSystem32 = 0x00000800;

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr LoadLibraryExW(string path, IntPtr file, uint flags);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool FreeLibrary(IntPtr module);
#endif

        [DllImport("kernel32.dll", CharSet = CharSet.Ansi, ExactSpelling = true, SetLastError = true)]
        private static extern IntPtr GetProcAddress(IntPtr module, string name);
    }
}
