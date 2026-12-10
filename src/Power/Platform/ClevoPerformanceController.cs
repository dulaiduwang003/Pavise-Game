using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace PaviseApp
{
    // 蓝天 (Clevo) InsydeDCHU 性能档控制器
    // 协议命令编号与读写流程参考 Jannik99/ClevoControl (MIT License)
    // 运行时按需从 Windows DriverStore 加载厂商自带的 InsydeDCHU.dll 不随程序分发专有驱动
    internal static class ClevoPerformanceController
    {
        internal const int ModeQuiet = 0;
        internal const int ModePowerSaving = 1;
        internal const int ModePerformance = 2;
        internal const int ModeEntertainment = 3;

        private const int CmdGetFanInfo = 0x0C;
        private const int CmdGetSpecs = 0x0D;
        private const int CmdFanDuty = 0x68;
        private const int CmdOption = 0x79;
        private const uint OptFanMode = 0x01u;
        private const uint OptPerformanceProfile = 0x19u;
        private const int SpecBufferSize = 256;

        internal interface IRuntime
        {
            bool IsAvailable(out string libraryPath);
            bool ReadSpec(byte[] buffer);
            bool ReadFanBuffer(byte[] buffer);
            bool ReadAppSetting(int page, int offset, out byte value);
            bool WriteOption(uint subCommand, uint value);
            bool WriteFanDuty(byte cpuDuty, byte gpuDuty);
            bool WriteAppSetting(int page, int offset, byte value);
            void Pause();
        }

        private static readonly IRuntime native = new DchuRuntime();
#if PAVISE_SELFTEST
        internal static IRuntime RuntimeForTest;
#endif
        private static volatile string detail = "";

        internal static string Detail { get { return detail; } }

        // 原厂 DLL 在 Pavise 进程内执行 调用前写下标记 正常返回再清除
        // 上次进程死在调用里时标记会留下 同一版本不再加载 避免每次启动都崩
        internal const string CallMarkerKey = "ClevoDchuCallV1";
        private const int CallTimeoutMs = 3000;
        private static volatile bool hung, blocked;
        private static int markerChecked;

        // 只在用户开启厂商性能模式或还有待恢复的原档时才加载原厂 DLL
        private static bool Allowed()
        {
            if (hung || blocked) return false;
#if PAVISE_SELFTEST
            if (RuntimeForTest != null) return true;
#endif
            if (Interlocked.Exchange(ref markerChecked, 1) == 0)
            {
                string marker = Settings.LoadStr(CallMarkerKey, "");
                if (string.Equals(marker, App.Version, StringComparison.Ordinal))
                {
                    blocked = true;
                    detail = Text("蓝天 (Clevo) InsydeDCHU：上次调用原厂驱动时 Pavise 异常退出，本版本不再调用",
                        "Clevo InsydeDCHU: Pavise exited during a previous OEM driver call; this version will not call it again");
                    Logger.Warn(() => detail);
                    return false;
                }
                if (marker.Length != 0) Settings.SaveStr(CallMarkerKey, "");
            }
            return Settings.LoadCached(LaptopPerfMode.PreferenceKey, false)
                || LaptopPerfMode.HasResidue
                || ClevoSmartSilentController.HasFanResidue;
        }

        // 功能关着时只看驱动库里有没有原厂 DLL 不加载 让设置里能显示开关 开启后再加载核验
        internal static bool InstalledWithoutLoading()
        {
            if (hung || blocked || Settings.LoadCached(LaptopPerfMode.PreferenceKey, false) || LaptopPerfMode.HasResidue) return false;
            if (DchuRuntime.FindCandidates().Count == 0) return false;
            detail = Text("蓝天 (Clevo) InsydeDCHU：已找到原厂驱动，开启后才加载并核验",
                "Clevo InsydeDCHU: OEM driver found; it is loaded and verified only after you turn this on");
            return true;
        }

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
            if (!Allowed()) return false;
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
                    "蓝天 (Clevo) InsydeDCHU：可切换性能档，退局恢复原档；档位读自厂商设置记录，无法直接从 EC 读回",
                    "Clevo InsydeDCHU: performance mode switching available and restored after the match; the mode is read from the vendor settings store, not from the EC");
                return true;
            }
            catch
            {
                return false;
            }
        }

        internal static bool Write(int mode)
        {
            if (!IsKnownMode(mode) || !Allowed()) return false;
            IRuntime runtime = Runtime;
            if (runtime == null) return false;
            try
            {
                string libraryPath;
                if (!runtime.IsAvailable(out libraryPath)) return false;
                if (!runtime.WriteOption(OptPerformanceProfile, (uint)mode)) return false;
                // 同步写入 AppSettings 保持与原厂 Control Center 及 Fn 快捷键状态一致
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

        internal static bool IsHardwareAvailable()
        {
            if (!Allowed()) return false;
            IRuntime runtime = Runtime;
            if (runtime == null) return false;
            try
            {
                string libraryPath;
                if (!runtime.IsAvailable(out libraryPath)) return false;
                byte[] spec = new byte[SpecBufferSize];
                return runtime.ReadSpec(spec) && HasNonZeroByte(spec);
            }
            catch
            {
                return false;
            }
        }

        internal static bool TryReadTemps(out int cpuTemp, out int gpuTemp)
        {
            cpuTemp = 0;
            gpuTemp = 0;
            if (!Allowed()) return false;
            IRuntime runtime = Runtime;
            if (runtime == null) return false;
            try
            {
                string libraryPath;
                if (!runtime.IsAvailable(out libraryPath)) return false;
                byte[] buf = new byte[SpecBufferSize];
                if (!runtime.ReadFanBuffer(buf)) return false;
                cpuTemp = buf[18];
                gpuTemp = buf[21];
                return cpuTemp > 0 || gpuTemp > 0;
            }
            catch
            {
                return false;
            }
        }

        internal static bool TrySetFanDuty(byte cpuDuty, byte gpuDuty)
        {
            if (!Allowed()) return false;
            IRuntime runtime = Runtime;
            if (runtime == null) return false;
            try
            {
                string libraryPath;
                if (!runtime.IsAvailable(out libraryPath)) return false;
                return runtime.WriteFanDuty(cpuDuty, gpuDuty);
            }
            catch
            {
                return false;
            }
        }

        internal static bool RestoreAutoFan()
        {
            if (!Allowed()) return false;
            IRuntime runtime = Runtime;
            if (runtime == null) return false;
            try
            {
                string libraryPath;
                if (!runtime.IsAvailable(out libraryPath)) return false;
                // 蓝天 EC 标准自动风扇复位序列：先发 Max(1) 间隔 150ms 再发 Auto(0)，确保退出直写占空比模式
                bool ok1 = runtime.WriteOption(OptFanMode, 1u);
                Thread.Sleep(150);
                bool ok2 = runtime.WriteOption(OptFanMode, 0u);
                return ok1 && ok2;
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
            // 只搜 DLL 所在目录和 System32 不走 PATH 与当前目录
            private const uint LoadLibrarySearchFlags = 0x00000100u | 0x00000800u;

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

            [DllImport("kernel32.dll", SetLastError = true)]
            private static extern bool FreeLibrary(IntPtr module);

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

            public bool ReadFanBuffer(byte[] buffer)
            {
                if (buffer == null || buffer.Length < SpecBufferSize) return false;
                GetDchuDataBufferFn fn = getDataBuffer;
                if (fn == null) return false;
                return ExecuteLocked(delegate
                {
                    fn(CmdGetFanInfo, buffer);
                    return true;
                });
            }

            public bool WriteFanDuty(byte cpuDuty, byte gpuDuty)
            {
                SetDchuDataFn fn = setData;
                if (fn == null) return false;
                uint payload = (uint)cpuDuty | ((uint)gpuDuty << 8);
                byte[] bytes = BitConverter.GetBytes(payload);
                return ExecuteLocked(delegate
                {
                    fn(CmdFanDuty, bytes, bytes.Length);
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

            // 原生调用放到独立后台线程 超时就认定驱动卡死 本进程不再调用 也不拖住电源恢复和退出
            private bool ExecuteLocked(Func<bool> action)
            {
                if (hung || !Monitor.TryEnter(ioLock, TimeSpan.FromSeconds(4.0))) return false;
                try
                {
                    if (hung) return false;
                    bool ok = false;
                    Settings.SaveStr(CallMarkerKey, App.Version);
                    Thread worker = new Thread(delegate() { try { ok = action(); } catch { ok = false; } });
                    worker.IsBackground = true;
                    worker.Name = "Pavise Clevo DCHU";
                    worker.Start();
                    if (!worker.Join(CallTimeoutMs))
                    {
                        hung = true;
                        detail = Text("蓝天 (Clevo) InsydeDCHU：原厂驱动调用超时，本次运行不再调用",
                            "Clevo InsydeDCHU: the OEM driver call timed out; it will not be called again this run");
                        Logger.Warn(() => detail);
                        return false;
                    }
                    Settings.SaveStr(CallMarkerKey, "");
                    return ok;
                }
                finally
                {
                    Monitor.Exit(ioLock);
                }
            }

            private bool TryBind(string path)
            {
                if (string.IsNullOrEmpty(path) || !File.Exists(path) || !InDriverStore(path)) return false;
                IntPtr handle = LoadLibraryEx(path, IntPtr.Zero, LoadLibrarySearchFlags);
                if (handle == IntPtr.Zero) return false;
                IntPtr pSet = GetProcAddress(handle, "SetDCHU_Data");
                IntPtr pGetBuf = GetProcAddress(handle, "GetDCHU_Data_Buffer");
                IntPtr pRead = GetProcAddress(handle, "ReadAppSettings");
                IntPtr pWrite = GetProcAddress(handle, "WriteAppSettings");
                if (pSet == IntPtr.Zero || pGetBuf == IntPtr.Zero || pRead == IntPtr.Zero || pWrite == IntPtr.Zero)
                {
                    FreeLibrary(handle);
                    return false;
                }
                setData = (SetDchuDataFn)Marshal.GetDelegateForFunctionPointer(pSet, typeof(SetDchuDataFn));
                getDataBuffer = (GetDchuDataBufferFn)Marshal.GetDelegateForFunctionPointer(pGetBuf, typeof(GetDchuDataBufferFn));
                readSettings = (ReadAppSettingsFn)Marshal.GetDelegateForFunctionPointer(pRead, typeof(ReadAppSettingsFn));
                writeSettings = (WriteAppSettingsFn)Marshal.GetDelegateForFunctionPointer(pWrite, typeof(WriteAppSettingsFn));
                loadedPath = path;
                moduleHandle = handle;
                return true;
            }

            internal static List<string> FindCandidates()
            {
                var found = new List<string>();
                string windir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
                if (!string.IsNullOrEmpty(windir))
                {
                    string repo = Path.Combine(Path.Combine(Path.Combine(windir, "System32"), "DriverStore"), "FileRepository");
                    CollectDriverStore(repo, "acpibridge*", found);
                    CollectDriverStore(repo, "acpi0002*", found);
                }
                return found;
            }

            private static string DriverStoreRoot()
            {
                string windir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
                return string.IsNullOrEmpty(windir) ? "" : Path.Combine(Path.Combine(Path.Combine(windir, "System32"), "DriverStore"), "FileRepository");
            }

            // 只认系统驱动库里的副本 那里只有管理员和 TrustedInstaller 能写 路径和上级目录都不能是重解析点
            private static bool InDriverStore(string path)
            {
                try
                {
                    string root = DriverStoreRoot();
                    if (root.Length == 0) return false;
                    string full = Path.GetFullPath(path);
                    if (!full.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) return false;
                    for (string current = full; current.Length > root.Length; current = Path.GetDirectoryName(current))
                    {
                        if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0) return false;
                    }
                    return true;
                }
                catch
                {
                    return false;
                }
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
