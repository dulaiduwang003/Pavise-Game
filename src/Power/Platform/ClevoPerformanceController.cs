using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace PaviseApp
{
    // 蓝天 (Clevo) InsydeDCHU 性能档控制器
    // 协议命令编号与读写流程参考 Jannik99/ClevoControl (MIT License)
    // 运行时按需从 Windows DriverStore 加载厂商自带的 InsydeDCHU.dll，不随程序分发专有驱动
    internal static class ClevoPerformanceController
    {
        internal const int ModeQuiet = 0;
        internal const int ModePowerSaving = 1;
        internal const int ModePerformance = 2;
        internal const int ModeEntertainment = 3;

        private const int CmdGetSpecs = 0x0D;
        private const int CmdOption = 0x79;
        private const uint OptPerformanceProfile = 0x19u;
        private const int SpecBufferSize = 256;

        internal interface IRuntime
        {
            bool IsAvailable(out string libraryPath);
            bool ReadSpec(byte[] buffer);
            bool ReadAppSetting(int page, int offset, out byte value);
            bool WriteOption(uint subCommand, uint value);
            bool WriteAppSetting(int page, int offset, byte value);
            void Pause();
        }

        private static readonly IRuntime native = new DchuRuntime();
#if PAVISE_SELFTEST
        internal static IRuntime RuntimeForTest;
#endif
        private static volatile string detail = "";

        internal static string Detail { get { return detail; } }

        private static IRuntime Runtime
        {
            get
            {
#if PAVISE_SELFTEST
                return RuntimeForTest;
#else
                return native;
#endif
            }
        }

        private static string Text(string zh, string en) { return Lang.Text(zh, en); }

        internal static bool IsKnownMode(int mode)
        {
            return mode >= ModeQuiet && mode <= ModeEntertainment;
        }

        internal static bool IsPerformance(int mode)
        {
            return mode == ModePerformance;
        }

        internal static bool Read(out int mode)
        {
            mode = -1;
            IRuntime runtime = Runtime;
            if (runtime == null) return false;
            try
            {
                string libraryPath;
                if (!runtime.IsAvailable(out libraryPath)) return false;
                byte[] spec = new byte[SpecBufferSize];
                if (!runtime.ReadSpec(spec) || !HasNonZeroByte(spec)) return false;
                byte stored;
                if (!runtime.ReadAppSetting(1, 1, out stored) || !IsKnownMode(stored)) return false;
                mode = stored;
                detail = Text(
                    "蓝天 (Clevo) InsydeDCHU：原档读取与切档核验可用，退局恢复原档",
                    "Clevo InsydeDCHU: original-mode reads and switch verification available");
                return true;
            }
            catch
            {
                return false;
            }
        }

        internal static bool Write(int mode)
        {
            if (!IsKnownMode(mode)) return false;
            IRuntime runtime = Runtime;
            if (runtime == null) return false;
            try
            {
                string libraryPath;
                if (!runtime.IsAvailable(out libraryPath)) return false;
                if (!runtime.WriteOption(OptPerformanceProfile, (uint)mode)) return false;
                // 同步写入 AppSettings，保持与原厂 Control Center 及 Fn 快捷键状态一致
                if (!runtime.WriteAppSetting(1, 1, (byte)mode)) return false;
                return LaptopPerfMode.VerifyReadback(delegate
                {
                    byte current;
                    return runtime.ReadAppSetting(1, 1, out current) && IsKnownMode(current) ? (int)current : -1;
                }, mode, delegate { runtime.Pause(); });
            }
            catch
            {
                return false;
            }
        }

        private static bool HasNonZeroByte(byte[] buffer)
        {
            if (buffer == null) return false;
            for (int i = 0; i < buffer.Length; i++)
            {
                if (buffer[i] != 0) return true;
            }
            return false;
        }

        private sealed class DchuRuntime : IRuntime
        {
            private const string DllName = "InsydeDCHU.dll";
            private const uint LoadWithAlteredSearchPath = 0x00000008u;

            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            private delegate int SetDchuDataFn(int command, [In] byte[] data, int length);

            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            private delegate int GetDchuDataBufferFn(int command, [Out] byte[] buffer);

            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            private delegate int ReadAppSettingsFn(int page, int offset, int length, [Out] byte[] buffer);

            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            private delegate int WriteAppSettingsFn(int page, int offset, int length, [In] byte[] buffer);

            [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
            private static extern IntPtr LoadLibraryEx(string fileName, IntPtr file, uint flags);

            [DllImport("kernel32.dll", CharSet = CharSet.Ansi, ExactSpelling = true, SetLastError = true)]
            private static extern IntPtr GetProcAddress(IntPtr module, string procName);

            private readonly object loadLock = new object();
            private readonly object ioLock = new object();

            private IntPtr moduleHandle;
            private string loadedPath;
            private SetDchuDataFn setData;
            private GetDchuDataBufferFn getDataBuffer;
            private ReadAppSettingsFn readSettings;
            private WriteAppSettingsFn writeSettings;

            public bool IsAvailable(out string libraryPath)
            {
                libraryPath = null;
                lock (loadLock)
                {
                    if (moduleHandle != IntPtr.Zero)
                    {
                        libraryPath = loadedPath;
                        return true;
                    }
                    foreach (string candidate in FindCandidates())
                    {
                        if (TryBind(candidate))
                        {
                            libraryPath = loadedPath;
                            return true;
                        }
                    }
                    return false;
                }
            }

            public bool ReadSpec(byte[] buffer)
            {
                if (buffer == null || buffer.Length < SpecBufferSize) return false;
                GetDchuDataBufferFn fn = getDataBuffer;
                if (fn == null) return false;
                return ExecuteLocked(delegate
                {
                    fn(CmdGetSpecs, buffer);
                    return true;
                });
            }

            public bool ReadAppSetting(int page, int offset, out byte value)
            {
                value = 0;
                ReadAppSettingsFn fn = readSettings;
                if (fn == null) return false;
                byte result = 0;
                bool ok = ExecuteLocked(delegate
                {
                    byte[] buf = new byte[1];
                    fn(page, offset, 1, buf);
                    result = buf[0];
                    return true;
                });
                if (ok) value = result;
                return ok;
            }

            public bool WriteOption(uint subCommand, uint value)
            {
                SetDchuDataFn fn = setData;
                if (fn == null) return false;
                uint payload = (subCommand << 24) | (value & 0x00FFFFFFu);
                byte[] bytes = BitConverter.GetBytes(payload);
                return ExecuteLocked(delegate
                {
                    fn(CmdOption, bytes, bytes.Length);
                    return true;
                });
            }

            public bool WriteAppSetting(int page, int offset, byte value)
            {
                WriteAppSettingsFn fn = writeSettings;
                if (fn == null) return false;
                byte[] bytes = new byte[] { value };
                return ExecuteLocked(delegate
                {
                    fn(page, offset, bytes.Length, bytes);
                    return true;
                });
            }

            public void Pause()
            {
                Thread.Sleep(100);
            }

            private bool ExecuteLocked(Func<bool> action)
            {
                if (!Monitor.TryEnter(ioLock, TimeSpan.FromSeconds(4.0))) return false;
                try
                {
                    return action();
                }
                catch
                {
                    return false;
                }
                finally
                {
                    Monitor.Exit(ioLock);
                }
            }

            private bool TryBind(string path)
            {
                if (string.IsNullOrEmpty(path) || !File.Exists(path)) return false;
                IntPtr handle = LoadLibraryEx(path, IntPtr.Zero, LoadWithAlteredSearchPath);
                if (handle == IntPtr.Zero) return false;
                IntPtr pSet = GetProcAddress(handle, "SetDCHU_Data");
                IntPtr pGetBuf = GetProcAddress(handle, "GetDCHU_Data_Buffer");
                IntPtr pRead = GetProcAddress(handle, "ReadAppSettings");
                IntPtr pWrite = GetProcAddress(handle, "WriteAppSettings");
                if (pSet == IntPtr.Zero || pGetBuf == IntPtr.Zero || pRead == IntPtr.Zero || pWrite == IntPtr.Zero)
                    return false;
                setData = (SetDchuDataFn)Marshal.GetDelegateForFunctionPointer(pSet, typeof(SetDchuDataFn));
                getDataBuffer = (GetDchuDataBufferFn)Marshal.GetDelegateForFunctionPointer(pGetBuf, typeof(GetDchuDataBufferFn));
                readSettings = (ReadAppSettingsFn)Marshal.GetDelegateForFunctionPointer(pRead, typeof(ReadAppSettingsFn));
                writeSettings = (WriteAppSettingsFn)Marshal.GetDelegateForFunctionPointer(pWrite, typeof(WriteAppSettingsFn));
                loadedPath = path;
                moduleHandle = handle;
                return true;
            }

            private static List<string> FindCandidates()
            {
                var found = new List<string>();
                string windir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
                if (!string.IsNullOrEmpty(windir))
                {
                    string repo = Path.Combine(Path.Combine(Path.Combine(windir, "System32"), "DriverStore"), "FileRepository");
                    CollectDriverStore(repo, "acpibridge*", found);
                    CollectDriverStore(repo, "acpi0002*", found);
                }
                string programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
                if (!string.IsNullOrEmpty(programFiles))
                {
                    string apps = Path.Combine(programFiles, "WindowsApps");
                    try
                    {
                        if (Directory.Exists(apps))
                        {
                            string[] dirs = Directory.GetDirectories(apps, "CLEVOCO.*");
                            for (int i = 0; i < dirs.Length; i++)
                            {
                                try
                                {
                                    string[] files = Directory.GetFiles(dirs[i], DllName, SearchOption.AllDirectories);
                                    for (int j = 0; j < files.Length; j++)
                                    {
                                        if (!found.Contains(files[j])) found.Add(files[j]);
                                    }
                                }
                                catch { }
                            }
                        }
                    }
                    catch { }
                }
                return found;
            }

            private static void CollectDriverStore(string repo, string pattern, List<string> target)
            {
                try
                {
                    if (!Directory.Exists(repo)) return;
                    string[] dirs = Directory.GetDirectories(repo, pattern);
                    var items = new List<string>();
                    for (int i = 0; i < dirs.Length; i++)
                    {
                        string dll = Path.Combine(dirs[i], DllName);
                        if (File.Exists(dll)) items.Add(dll);
                    }
                    items.Sort(delegate(string a, string b)
                    {
                        return File.GetLastWriteTimeUtc(b).CompareTo(File.GetLastWriteTimeUtc(a));
                    });
                    for (int i = 0; i < items.Count; i++)
                    {
                        if (!target.Contains(items[i])) target.Add(items[i]);
                    }
                }
                catch { }
            }
        }
    }
}
