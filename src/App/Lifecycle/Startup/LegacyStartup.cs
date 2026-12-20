using System;
using System.Diagnostics;
using System.IO;
using Microsoft.Win32;

namespace PaviseApp
{
    // 旧版用产品名作根任务名，并在同名用户设置中记录启动路径。不能只凭任务名删除。
    internal static class LegacyStartup
    {
#if PAVISE_SELFTEST
        internal static Func<string, string> ReadForTest;
        internal static Action<string, string> ForgetForTest;
#endif
        internal static void Cleanup(bool retireEnabled)
        {
            foreach (string name in new[] { "Aegis", "Pavise" })
            {
                try { Retire(name, retireEnabled); }
                catch (Exception error)
                {
                    Logger.Warn(Lang.Text("旧版自启清理未完成 ", "Incomplete legacy startup cleanup ") + name + " " + error.GetType().Name);
                }
            }
        }

        private static void Retire(string name, bool retireEnabled)
        {
            string path = StoredPath(name);
            if (string.IsNullOrWhiteSpace(path)) return;
            bool? exists = TaskHelper.ReadTaskPresence(name);
            if (!exists.HasValue) return;
            if (exists.Value)
            {
                string xml;
                if (!TaskHelper.TryReadTaskXml(name, out xml)) return;
                var task = StartupTaskDefinition.Read(xml);
                if (task == null || !task.Logon || !task.Interactive || !task.Highest ||
                    !string.Equals(task.Command, path, StringComparison.OrdinalIgnoreCase) ||
                    (task.Arguments != TaskHelper.AutostartArgument && !(name == "Aegis" && task.Arguments.Length == 0)))
                    return;
                // 路径可能已被别的软件复用。文件仍在时核对旧版的发布者和产品名。
                if (path.Length < 4 || path[1] != ':' || path[2] != '\\' || !path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return;
                try
                {
                    if ((File.GetAttributes(path) & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0) return;
                    var info = FileVersionInfo.GetVersionInfo(path);
                    if (!string.Equals(info.CompanyName, "bdth", StringComparison.OrdinalIgnoreCase) ||
                        !string.Equals(info.ProductName, name, StringComparison.OrdinalIgnoreCase)) return;
                    if (!retireEnabled && task.Enabled && !task.TriggerDisabled) return;
                }
                catch (FileNotFoundException) { }
                catch (DirectoryNotFoundException) { }

                string current;
                if (!TaskHelper.TryReadTaskXml(name, out current) || current != xml || StoredPath(name) != path) return;
                if (TaskHelper.Run("/Delete /F /TN " + name) != 0 || TaskHelper.ReadTaskPresence(name) != false)
                {
                    Logger.Warn(Lang.Text("旧版自启任务未能删除，保留原记录 ", "Could not remove the legacy task, keeping its record ") + name);
                    return;
                }
            }
            ForgetPath(name, path);
        }

        private static string StoredPath(string name)
        {
#if PAVISE_SELFTEST
            return ReadForTest == null ? null : ReadForTest(name);
#else
            using (var key = Registry.CurrentUser.OpenSubKey(@"Software\" + name))
                return key == null ? null : key.GetValue("AutostartExe", null, RegistryValueOptions.DoNotExpandEnvironmentNames) as string;
#endif
        }

        private static void ForgetPath(string name, string path)
        {
#if PAVISE_SELFTEST
            if (ForgetForTest != null) ForgetForTest(name, path);
#else
            using (var key = Registry.CurrentUser.OpenSubKey(@"Software\" + name, true))
                if (key != null && (key.GetValue("AutostartExe", null, RegistryValueOptions.DoNotExpandEnvironmentNames) as string) == path)
                    key.DeleteValue("AutostartExe", false);
#endif
        }
    }
}
