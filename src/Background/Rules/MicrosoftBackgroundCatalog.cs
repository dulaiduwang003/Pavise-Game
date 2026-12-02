using System;
using System.Collections.Generic;

namespace PaviseApp
{
    // 对局期间用不到的微软后台工作进程 不论是否在会话 0 或 Windows 目录下 都按普通后台治理
    // 只收独立的工作进程 不收 svchost 等共享宿主 安全软件 输入法 驱动宿主和 WMI
    // 路径不在预期位置或读不到路径时不认 交回原有保护规则
    internal static class MicrosoftBackgroundCatalog
    {
        // 位于 Windows 目录下的工作进程
        private static readonly HashSet<string> WindowsWorkers = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            // 搜索索引
            "searchindexer", "searchprotocolhost", "searchfilterhost",
            // 遥测与兼容性评估
            "compattelrunner", "devicecensus", "aggregatorhost", "wsqmcons",
            // Windows 更新与组件维护
            "tiworker", "mousocoreworker", "usoclient", "sihclient", "waasmedicagent", "dismhost", "musnotification", "musnotificationux",
            // 磁盘维护与错误报告上传
            "defrag", "cleanmgr", "wermgr"
        };

        // 位于 Program Files 下的微软更新程序 名称对应所在的相对目录
        private static readonly Dictionary<string, string[]> ProgramWorkers = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
        {
            { "microsoftedgeupdate", new[] { "Microsoft\\EdgeUpdate" } },
            { "officeclicktorun", new[] { "Common Files\\microsoft shared\\ClickToRun" } }
        };

        // 不进重点压制的成员 Office 即点即用服务同时承载正在运行的 Office 程序 硬上限会让它们卡住
        private static readonly HashSet<string> OrdinaryOnly = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "officeclicktorun" };

        private static readonly string[] ProgramRoots = CollectProgramRoots();

        // 名单成员默认直接进重点压制 Job 限 CPU 硬上限 锁 Idle 并限磁盘速率
        internal static bool Focused(string name)
        {
            return Known(name) && !OrdinaryOnly.Contains(WhitelistRule.NormalizeName(name));
        }

        // 会话 0 的进程不在快照的路径解析范围内 名称命中时才单独读一次映像路径
        internal static bool Matches(int pid, string name, string path, string windowsRoot, out string resolvedPath)
        {
            resolvedPath = path;
            if (!Known(name)) return false;
            if (string.IsNullOrEmpty(resolvedPath)) resolvedPath = ReadImagePath(pid);
            return Matches(name, resolvedPath, windowsRoot);
        }

        internal static bool Known(string name)
        {
            string normalized = WhitelistRule.NormalizeName(name);
            return normalized.Length > 0 && (WindowsWorkers.Contains(normalized) || ProgramWorkers.ContainsKey(normalized));
        }

        private static string ReadImagePath(int pid)
        {
            if (pid <= 4) return null;
            IntPtr process = Native.OpenProcess(0x1000, false, pid);
            if (process == IntPtr.Zero) return null;
            try { return Native.ImagePath(process); }
            finally { Native.CloseHandle(process); }
        }

        internal static bool Matches(string name, string path, string windowsRoot)
        {
            string normalized = WhitelistRule.NormalizeName(name);
            if (normalized.Length == 0 || string.IsNullOrEmpty(path)) return false;
            string image = WhitelistRule.NormalizeImagePath(path);
            if (image.Length == 0) return false;
            if (WindowsWorkers.Contains(normalized))
            {
                return !string.IsNullOrEmpty(windowsRoot) && FamilyBoundary.UnderRoot(image, windowsRoot);
            }
            string[] folders;
            if (!ProgramWorkers.TryGetValue(normalized, out folders)) return false;
            foreach (string root in ProgramRoots)
            {
                foreach (string folder in folders)
                {
                    if (FamilyBoundary.UnderRoot(image, root.TrimEnd('\\') + "\\" + folder)) return true;
                }
            }
            return false;
        }

        private static string[] CollectProgramRoots()
        {
            var roots = new List<string>();
            foreach (string variable in new[] { "ProgramW6432", "ProgramFiles", "ProgramFiles(x86)" })
            {
                string value = null;
                try { value = Environment.GetEnvironmentVariable(variable); }
                catch (System.Security.SecurityException) { }
                value = WhitelistRule.NormalizeImagePath(value);
                if (value.Length > 0 && !roots.Exists(r => string.Equals(r, value, StringComparison.OrdinalIgnoreCase))) roots.Add(value);
            }
            return roots.ToArray();
        }
    }
}
