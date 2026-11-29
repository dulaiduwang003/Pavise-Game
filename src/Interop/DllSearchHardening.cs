using System;
using System.IO;
using System.Runtime.InteropServices;

namespace PaviseApp
{
    // 管理员进程按名字加载 DLL 时不搜程序目录和 PATH 只搜 System32 和显式加入的受保护目录
    // 程序目录可能在桌面或下载目录 普通权限进程能往里放同名 DLL
    internal static class DllSearchHardening
    {
        private const uint LoadLibrarySearchUserDirs = 0x400;

        private const uint LoadLibrarySearchSystem32 = 0x800;

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool SetDefaultDllDirectories(uint directoryFlags);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr AddDllDirectory(string newDirectory);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool SetDllDirectoryW(string pathName);

        internal static void Apply()
        {
            try
            {
                SetDllDirectoryW("");
                if (!SetDefaultDllDirectories(LoadLibrarySearchSystem32 | LoadLibrarySearchUserDirs)) return;
                // 旧版 NVIDIA 驱动把 nvml.dll 装在这里 Program Files 普通用户写不了
                string programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
                if (string.IsNullOrEmpty(programFiles)) return;
                string nvsmi = Path.Combine(programFiles, "NVIDIA Corporation", "NVSMI");
                if (Directory.Exists(nvsmi)) AddDllDirectory(nvsmi);
            }
            catch
            {
            }
        }
    }
}
