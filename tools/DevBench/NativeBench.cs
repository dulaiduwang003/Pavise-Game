using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;

namespace PaviseApp
{
    internal sealed class NativeBench : IDisposable
    {
        private const string ImageName = "Pavise.DevBench.Native";
        private const int Abi = 5;
        private const uint LoadLibrarySearchSystem32 = 0x00000800;

        internal const int StatusOk = 0, StatusBadConfig = 1, StatusLoad = 2, StatusWindow = 3, StatusDevice = 4,
            StatusShader = 5, StatusLostForeground = 6, StatusMemory = 7, StatusClosed = 8, StatusUserInput = 9,
            StatusStartupTimeout = 10;

        private string path;
        private IntPtr module;
        internal RunFunction Run { get; private set; }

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
            internal int ActiveFrames, Shots, Hits, Kills, Deaths, ControlPercent;
            internal int Commands, Snapshots, RttMs, LinkFailed;
        }

        internal const int ConfigSize = 32, FrameSize = 16, LatencySize = 24, OutcomeSize = 360;

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int AbiFunction();
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        internal delegate int RunFunction(ref Config config, [Out] Frame[] frames, int frameCapacity, [Out] Latency[] latencies, int latencyCapacity, ref Outcome outcome);

        internal static bool SizesMatch()
        {
            return Marshal.SizeOf(typeof(Config)) == ConfigSize && Marshal.SizeOf(typeof(Frame)) == FrameSize
                && Marshal.SizeOf(typeof(Latency)) == LatencySize && Marshal.SizeOf(typeof(Outcome)) == OutcomeSize;
        }

        internal static NativeBench Load(out string reason)
        {
            var native = new NativeBench();
            try
            {
                if (IntPtr.Size != 8) { reason = "32-bit process"; return null; }
                if (!SizesMatch()) { reason = "structure layout mismatch"; return null; }

                using (Stream image = Assembly.GetExecutingAssembly().GetManifestResourceStream(ImageName))
                {
                    if (image == null) { reason = "bench native image missing"; return null; }
                    string path = Path.Combine(Path.GetTempPath(), "PaviseDevBench-" + Guid.NewGuid().ToString("N") + ".dll");
                    using (var written = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    {
                        native.path = path;
                        image.CopyTo(written);
                    }

                    using (var held = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                    {
                        image.Position = 0;
                        if (!SameImage(image, held)) { reason = "bench native image verification failed"; return null; }
                        native.module = LoadLibraryExW(path, IntPtr.Zero, LoadLibrarySearchSystem32);
                        if (native.module == IntPtr.Zero) { reason = "bench native load failed code=" + Marshal.GetLastWin32Error(); return null; }
                    }
                }

                IntPtr abiAddress = GetProcAddress(native.module, "PvBenchAbi");
                IntPtr runAddress = GetProcAddress(native.module, "PvBenchRun");
                if (abiAddress == IntPtr.Zero || runAddress == IntPtr.Zero) { reason = "bench exports missing"; return null; }
                int version = ((AbiFunction)Marshal.GetDelegateForFunctionPointer(abiAddress, typeof(AbiFunction)))();
                if (version != Abi) { reason = "bench ABI " + version + " vs program " + Abi; return null; }
                native.Run = (RunFunction)Marshal.GetDelegateForFunctionPointer(runAddress, typeof(RunFunction));
                reason = "";
                return native;
            }
            catch (Exception ex)
            {
                reason = "bench native setup failed " + ex.GetType().Name;
                return null;
            }
            finally
            {
                if (native.Run == null) native.Dispose();
            }
        }

        private static bool SameImage(Stream image, Stream held)
        {
            if (image.Length != held.Length) return false;
            var expected = new byte[65536];
            var actual = new byte[65536];
            int count;
            while ((count = image.Read(expected, 0, expected.Length)) != 0)
            {
                int offset = 0;
                while (offset < count)
                {
                    int read = held.Read(actual, offset, count - offset);
                    if (read == 0) return false;
                    offset += read;
                }
                for (int i = 0; i < count; i++) if (actual[i] != expected[i]) return false;
            }
            return true;
        }

        public void Dispose()
        {
            if (module != IntPtr.Zero) { FreeLibrary(module); module = IntPtr.Zero; }
            if (path == null) return;
            try { File.Delete(path); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            path = null;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
        private static extern IntPtr LoadLibraryExW(string path, IntPtr file, uint flags);

        [DllImport("kernel32.dll", CharSet = CharSet.Ansi, ExactSpelling = true, SetLastError = true)]
        private static extern IntPtr GetProcAddress(IntPtr module, string name);

        [DllImport("kernel32.dll")]
        private static extern bool FreeLibrary(IntPtr module);
    }
}
