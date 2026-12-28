using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using System.Xml;

namespace PaviseApp
{
    internal static class TaskHelper
    {
        public const string TaskName = "PaviseAuto";

        public const string AutostartArgument = "--autostart";

        internal const string AutostartDataArgument = "--autostart-data";

        private const string RepairFailKey = "AutostartRepairFails";

        private const int RepairGiveUp = 3;

        private static volatile int cachedEnabled = -1;

        private static readonly object startupGate = new object();

        private static readonly object startupUiGate = new object();
        private static bool startupUiStopped;
        private static bool startupUiChanging;

#if PAVISE_SELFTEST
        internal delegate int StartupRunForTest(string arguments, bool capture, out string stdout);
        internal static StartupRunForTest RunForTest;
        internal static Func<string, bool?> PresenceForTest;
#endif

        [ThreadStatic]
        private static string lastSchtasksError;

        public static string LastSchtasksError
        {
            get
            {
                return lastSchtasksError;
            }
        }

        public static bool TaskExists()
        {
            bool taskExists = Run("/Query /TN PaviseAuto") == 0;
            return taskExists;
        }

        public static bool IsStartupTaskEnabled()
        {
            lock (startupGate)
            {
                string stdout;
                bool taskRead = ReadTaskXml(TaskName, out stdout) == 0;
                var task = taskRead ? StartupTaskDefinition.Read(stdout) : null;
                bool taskEnabled = task != null && task.CanLaunch && !string.IsNullOrEmpty(Paths.Data) &&
                    string.Equals(task.Arguments, BuildStartupArguments(Paths.Data), StringComparison.OrdinalIgnoreCase);
                cachedEnabled = (taskEnabled ? 1 : 0);
                return taskEnabled;
            }
        }

        public static bool IsStartupTaskEnabledCached()
        {
            return cachedEnabled == 1;
        }

        // 还没查到过实际状态时 界面上的勾选只是默认值 不能拿来决定开关方向
        internal static bool StartupTaskStateKnown
        {
            get { return cachedEnabled >= 0; }
        }

        internal static bool? UpdateStartupTaskFromUi(bool? enabled, Func<bool> query, Func<bool, int> change, out string failure)
        {
            failure = null;
            lock (startupGate)
            {
                lock (startupUiGate)
                {
                    if (startupUiStopped) return null;
                    startupUiChanging = true;
                }
                try
                {
                    try
                    {
                        bool desired = enabled ?? !query();
                        int result = change(desired);
                        if (result == 0) return desired;
                        failure = string.IsNullOrWhiteSpace(LastSchtasksError) ? "schtasks rc=" + result : LastSchtasksError;
                    }
                    catch (Exception error)
                    {
                        failure = error.Message;
                    }
                    Logger.Warn(Lang.T("msg.taskfail") + " " + failure);
                    try { return query(); }
                    catch { return null; }
                }
                finally
                {
                    lock (startupUiGate)
                    {
                        startupUiChanging = false;
                        Monitor.PulseAll(startupUiGate);
                    }
                }
            }
        }

        internal static bool StopStartupTaskUiChanges(int timeoutMs)
        {
            Stopwatch clock = Stopwatch.StartNew();
            lock (startupUiGate)
            {
                startupUiStopped = true;
                while (startupUiChanging)
                {
                    long remaining = timeoutMs - clock.ElapsedMilliseconds;
                    if (remaining <= 0) return false;
                    Monitor.Wait(startupUiGate, (int)remaining);
                }
                return true;
            }
        }

        public static int CreateStartupTask()
        {
            lock (startupGate)
            {
                try
                {
                    if (!SelfUpdateInstaller.AllowStartupMaintenance(Application.ExecutablePath)) throw new IOException("Startup maintenance is blocked by an active update or a newer committed version.");
                    string arguments = BuildStartupArguments(Paths.Data);
                    string executable = StartupPayload.Ensure(Application.ExecutablePath);
                    return RegisterStartupTask(executable, arguments, ResolveFallback(null), true);
                }
                catch (Exception ex)
                {
                    lastSchtasksError = ex.Message;
                    return -1;
                }
            }
        }

        private static string ResolveFallback(StartupTaskDefinition current)
        {
            return AutostartFallback.Resolve(StartupPayload.ManagedRoot, Application.ExecutablePath,
                Settings.LoadStr(SelfUpdateInstaller.OriginKey, ""), current == null ? null : current.FallbackCommand);
        }

        private static int RegisterStartupTask(string executable, string arguments, string fallback, bool allowFallback)
        {
            int startupTaskFromXml = CreateStartupTaskFromXml(executable, arguments, fallback);
            if (startupTaskFromXml != 0 && allowFallback)
            {
                startupTaskFromXml = Run("/Create /F /SC ONLOGON /RL HIGHEST /TN PaviseAuto /TR " + QuoteCommandArgument(BuildStartupCommandLine(executable, arguments)));
            }
            if (startupTaskFromXml != 0) return startupTaskFromXml;
            return ConfirmStartupTask(executable, arguments);
        }

        // schtasks 返回成功不代表登录时就能启动。读回失败时必须保留旧路径和副本。
        private static int ConfirmStartupTask(string executable, string arguments)
        {
            string xml;
            int result = ReadTaskXml(TaskName, out xml);
            if (result != 0) return result;
            var task = StartupTaskDefinition.Read(xml);
            if (task == null || !task.Matches(executable, arguments) ||
                !StartupPayload.IsVerifiedExecutable(executable, StartupPayload.ManagedRoot))
            {
                lastSchtasksError = Lang.Text("已写入任务，但登录账户、触发器或启动文件未通过核对。旧版自启文件已保留。",
                    "The task was written, but the account, logon trigger or startup file could not be verified. Previous files were kept.");
                return -1;
            }
            RememberStartupTask(executable);
            return 0;
        }

        private static void RememberStartupTask(string executable)
        {
            cachedEnabled = 1;
            Settings.SaveStr("AutostartExe", executable);
            Settings.Remove(RepairFailKey);
            RemoveStalePayloads(executable);
        }

        private static void ForgetStartupTask(bool explicitRemoval)
        {
            cachedEnabled = 0;
            if (Settings.LoadStr("AutostartExe", null) != null) Settings.Remove("AutostartExe");
            if (Settings.LoadStr(RepairFailKey, null) != null) Settings.Remove(RepairFailKey);
            RemoveStalePayloads(null, explicitRemoval);
        }

        private static void RemoveStalePayloads(string executable, bool retireEnabled = true)
        {
            try
            {
                if (!SelfUpdateInstaller.AllowStartupMaintenance(Application.ExecutablePath)) return;
                LegacyStartup.Cleanup(retireEnabled);
                int cleanupResult = StartupPayload.Cleanup(StartupPayload.ManagedRoot, executable, Application.ExecutablePath);
                string legacyRoot = StartupPayload.LegacyRoot;
                if (!string.IsNullOrEmpty(legacyRoot)) cleanupResult += StartupPayload.Cleanup(legacyRoot, executable, Application.ExecutablePath);
                if (cleanupResult > 0)
                {
                    Logger.Info(() => Logger.Text("已删除不再使用的自启副本 ", "Removed unused autostart copies: ") + cleanupResult);
                }
            }
            catch
            {
            }
        }

        private static int CreateStartupTaskFromXml(string executable, string arguments, string fallback)
        {
            string combinedPath = null;
            try
            {
                string startupTaskXml = BuildStartupTaskXml(executable, arguments, fallback);
                if (startupTaskXml == null)
                {
                    lastSchtasksError = Lang.T("t.taskhelper.14");
                    return -1;
                }
                string path = (string.IsNullOrEmpty(Paths.Data) ? Path.GetTempPath() : Paths.Data);
                combinedPath = Path.Combine(path, "Pavise_" + Guid.NewGuid().ToString("N") + ".xml");
                byte[] preamble = Encoding.Unicode.GetPreamble();
                byte[] bytes = Encoding.Unicode.GetBytes(startupTaskXml);
                byte[] expected = new byte[preamble.Length + bytes.Length];
                Buffer.BlockCopy(preamble, 0, expected, 0, preamble.Length);
                Buffer.BlockCopy(bytes, 0, expected, preamble.Length, bytes.Length);
                using (FileStream fileStream = new FileStream(combinedPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    fileStream.Write(expected, 0, expected.Length);
                    fileStream.Flush();
                }
                // 数据目录用户可写 导入期间持有只读句柄 禁止别人改写或替换 并核对内容就是刚生成的定义
                using (FileStream held = new FileStream(combinedPath, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    byte[] actual = new byte[expected.Length + 1];
                    int read = 0, n;
                    while (read < actual.Length && (n = held.Read(actual, read, actual.Length - read)) > 0) read += n;
                    if (read != expected.Length) throw new IOException("Startup task definition changed before import");
                    for (int i = 0; i < expected.Length; i++)
                        if (actual[i] != expected[i]) throw new IOException("Startup task definition changed before import");
                    return Run("/Create /F /TN PaviseAuto /XML \"" + combinedPath + "\"");
                }
            }
            catch (Exception ex)
            {
                lastSchtasksError = ex.Message;
                return -1;
            }
            finally
            {
                try
                {
                    if (combinedPath != null)
                    {
                        File.Delete(combinedPath);
                    }
                }
                catch
                {
                }
            }
        }

        internal static string BuildStartupTaskXml(string exePath)
        {
            return BuildStartupTaskXml(exePath, BuildStartupArguments(Paths.Data));
        }

        internal static string BuildStartupTaskXml(string exePath, string arguments)
        {
            return BuildStartupTaskXml(exePath, arguments, null);
        }

        private static string ExecXml(string executable, string arguments)
        {
            return "<Exec><Command>" + XmlText(executable) + "</Command><Arguments>" + XmlText(arguments) + "</Arguments><WorkingDirectory>" + XmlText(Path.GetDirectoryName(executable)) + "</WorkingDirectory></Exec>";
        }

        internal static string BuildStartupTaskXml(string exePath, string arguments, string fallback)
        {
            string value;
            try
            {
                using (WindowsIdentity windowsIdentity = WindowsIdentity.GetCurrent())
                {
                    value = windowsIdentity.User.Value;
                }
            }
            catch
            {
                value = null;
            }
            if (string.IsNullOrEmpty(value))
            {
                value = Environment.UserDomainName + "\\" + Environment.UserName;
                if (value.Length <= 1)
                {
                    return null;
                }
            }
            string actions = ExecXml(exePath, arguments) + (string.IsNullOrEmpty(fallback) ? "" : ExecXml(fallback, AutostartFallback.Argument + " " + arguments));
            string nowText = DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture);
            return "<?xml version=\"1.0\" encoding=\"UTF-16\"?>\r\n<Task version=\"1.2\" xmlns=\"http://schemas.microsoft.com/windows/2004/02/mit/task\">\r\n  <RegistrationInfo><URI>\\PaviseAuto</URI></RegistrationInfo>\r\n  <Principals><Principal id=\"Author\"><UserId>" + XmlText(value) + "</UserId><LogonType>InteractiveToken</LogonType><RunLevel>HighestAvailable</RunLevel></Principal></Principals>\r\n  <Settings><DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries><StopIfGoingOnBatteries>false</StopIfGoingOnBatteries><ExecutionTimeLimit>PT0S</ExecutionTimeLimit><MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy><Priority>4</Priority></Settings>\r\n  <Triggers><LogonTrigger><StartBoundary>" + nowText + "</StartBoundary></LogonTrigger></Triggers>\r\n  <Actions Context=\"Author\">" + actions + "</Actions>\r\n</Task>";
        }

        private static string XmlText(string value)
        {
            return (value ?? "").Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");
        }

        internal static string BuildStartupArguments(string dataPath)
        {
            if (!Paths.IsAbsoluteStartupDataPath(dataPath))
            {
                throw new ArgumentException("An absolute startup data directory is required");
            }
            return "--autostart --autostart-data " + QuoteCommandArgument(Path.GetFullPath(dataPath));
        }

        internal static string BuildStartupCommandLine(string executable, string arguments)
        {
            return QuoteCommandArgument(executable) + " " + arguments;
        }

        internal static string QuoteCommandArgument(string value)
        {
            StringBuilder stringBuilder = new StringBuilder("\"");
            int processedCount = 0;
            string valueOffset = value ?? "";
            foreach (char c in valueOffset)
            {
                switch (c)
                {
                case '\\':
                    processedCount++;
                    break;
                case '"':
                    stringBuilder.Append('\\', processedCount * 2 + 1);
                    stringBuilder.Append(c);
                    processedCount = 0;
                    break;
                default:
                    stringBuilder.Append('\\', processedCount);
                    processedCount = 0;
                    stringBuilder.Append(c);
                    break;
                }
            }
            stringBuilder.Append('\\', processedCount * 2);
            stringBuilder.Append('"');
            return stringBuilder.ToString();
        }

        internal static bool IsVolatileAutostartPath(string path)
        {
            if (string.IsNullOrEmpty(path))
            {
                return true;
            }
            string toLowerInvariantResult = path.Replace('/', '\\').ToLowerInvariant();
            if (!toLowerInvariantResult.Contains("\\temp\\") && !toLowerInvariantResult.Contains("\\tmp\\") && !toLowerInvariantResult.Contains("\\xwechat_files\\") && !toLowerInvariantResult.Contains("\\wechat files\\") && !toLowerInvariantResult.Contains("\\inetcache\\"))
            {
                return toLowerInvariantResult.Contains("\\$recycle.bin\\");
            }
            return true;
        }

        public static int DeleteStartupTask()
        {
            lock (startupGate)
            {
                int runResult = Run("/Delete /F /TN PaviseAuto");
                if (runResult == 0)
                {
                    if (ReadStartupTaskPresence() != false)
                    {
                        lastSchtasksError = Lang.Text("无法确认自启任务已删除，已保留原启动文件。", "Task removal could not be confirmed. Startup files were kept.");
                        return -1;
                    }
                    ForgetStartupTask(true);
                }
                return runResult;
            }
        }

        internal static bool RemoveStartupTaskForUninstall()
        {
            lastSchtasksError = null;
            lock (startupGate)
            {
                bool removeStartupTaskForUninstallSucceeded = RemoveStartupTaskForUninstall(ReadStartupTaskPresence, DeleteStartupTask);
                if (removeStartupTaskForUninstallSucceeded)
                {
                    try
                    {
                        StartupPayload.Cleanup(StartupPayload.ManagedRoot, Application.ExecutablePath);
                    }
                    catch
                    {
                    }
                }
                return removeStartupTaskForUninstallSucceeded;
            }
        }

        internal static bool RemoveStartupTaskForUninstall(Func<bool?> readPresence, Func<int> remove)
        {
            try
            {
                bool? readPresenceResult = readPresence();
                if (!readPresenceResult.HasValue)
                {
                    return false;
                }
                if (readPresenceResult.Value)
                {
                    remove();
                    readPresenceResult = readPresence();
                    if (!readPresenceResult.HasValue || readPresenceResult.Value)
                    {
                        return false;
                    }
                }
                cachedEnabled = 0;
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static bool? ReadStartupTaskPresence()
        {
            return ReadTaskPresence(TaskName);
        }

        internal static bool TryReadTaskXml(string name, out string xml)
        {
            return ReadTaskXml(name, out xml) == 0;
        }

        private static int ReadTaskXml(string name, out string xml)
        {
#if PAVISE_SELFTEST
            return RunCore("/Query /TN " + name + " /XML", true, out xml);
#else
            lastSchtasksError = null;
            bool? found = OpenTask(name, true, out xml);
            if (found == true && !string.IsNullOrEmpty(xml)) return 0;
            xml = null;
            return found == false ? 1 : -1;
#endif
        }

        internal static bool? ReadTaskPresence(string name)
        {
#if PAVISE_SELFTEST
            return PresenceForTest == null ? (bool?)null : PresenceForTest(name);
#else
            string xml;
            return OpenTask(name, false, out xml);
#endif
        }

#if !PAVISE_SELFTEST
        private static bool? OpenTask(string name, bool readXml, out string xml)
        {
            xml = null;
            object service = null;
            object folder = null;
            object task = null;
            try
            {
                Type type = Type.GetTypeFromProgID("Schedule.Service", true);
                service = Activator.CreateInstance(type);
                type.InvokeMember("Connect", BindingFlags.InvokeMethod, null, service, new object[4]
                {
                    Type.Missing,
                    Type.Missing,
                    Type.Missing,
                    Type.Missing
                });
                folder = type.InvokeMember("GetFolder", BindingFlags.InvokeMethod, null, service, new object[1] { "\\" });
                try
                {
                    task = folder.GetType().InvokeMember("GetTask", BindingFlags.InvokeMethod, null, folder, new object[1] { name });
                    if (task == null) return null;
                    if (readXml) xml = task.GetType().InvokeMember("Xml", BindingFlags.GetProperty, null, task, null) as string;
                    return true;
                }
                catch (Exception error)
                {
                    while (error is TargetInvocationException && error.InnerException != null)
                    {
                        error = error.InnerException;
                    }
                    lastSchtasksError = error.Message;
                    if (Marshal.GetHRForException(error) == -2147024894)
                    {
                        return false;
                    }
                    return null;
                }
            }
            catch (Exception ex)
            {
                lastSchtasksError = ex.Message;
                return null;
            }
            finally
            {
                foreach (object instance in new object[3] { task, folder, service })
                {
                    if (instance != null && Marshal.IsComObject(instance))
                    {
                        try
                        {
                            Marshal.ReleaseComObject(instance);
                        }
                        catch
                        {
                        }
                    }
                }
            }
        }
#endif

        public static void RefreshStartupTask()
        {
            lock (startupGate)
            {
                try
                {
                    string source = Application.ExecutablePath;
                    if (!SelfUpdateInstaller.AllowStartupMaintenance(source)) return;
                    if (!TaskExists())
                    {
                        // 查询失败也可能是服务未就绪。只有确认任务不存在才能移除旧记录。
                        if (ReadStartupTaskPresence() == false) ForgetStartupTask(false);
                        return;
                    }
                    string xml;
                    var task = TryReadTaskXml(TaskName, out xml) ? StartupTaskDefinition.Read(xml) : null;
                    if (task == null)
                    {
                        Logger.Info(() => Lang.T("log.taskhelper.1"));
                        return;
                    }
                    string arguments = BuildStartupArguments(Paths.Data);
                    bool canLaunch = task.CanLaunch;
                    bool argumentsMatch = string.Equals(task.Arguments, arguments, StringComparison.OrdinalIgnoreCase);
                    cachedEnabled = canLaunch && argumentsMatch ? 1 : 0;
                    if (!task.Enabled || task.TriggerDisabled) return;
                    if (!argumentsMatch && task.Arguments != AutostartArgument &&
                        !StartupPayload.IsManagedExecutable(task.Command) &&
                        !string.Equals(task.Command, Settings.LoadStr("AutostartExe", ""), StringComparison.OrdinalIgnoreCase))
                    {
                        Logger.Warn(Lang.Text("无法确认 PaviseAuto 任务属于本程序，已保留原任务。", "Could not identify the PaviseAuto task. It was left unchanged."));
                        return;
                    }
                    if (ShouldPreserveLegacyTarget(source, task.Command, StartupPayload.ManagedRoot))
                    {
                        Logger.Warn(() => Lang.T("log.taskhelper.2") + source + Lang.T("log.taskhelper.3"));
                        return;
                    }
                    bool copyMissing = !File.Exists(task.Command);
                    string executable = StartupPayload.Ensure(source);
                    bool moved = NeedsStartupTaskRefresh(executable, task.Command);
                    string fallback = ResolveFallback(task);
                    if (canLaunch && !moved && argumentsMatch)
                    {
                        if (StartupTaskSettingsStale(xml) || !task.FallbackMatches(fallback, arguments)) RepairStartupTaskSettings(executable, arguments, fallback);
                        else RememberStartupTask(executable);
                        return;
                    }
                    if (!canLaunch)
                        Logger.Warn(copyMissing
                            ? Lang.Text("自启副本已被删除，可能是安全软件或清理软件所为，已重新生成。请把该文件夹加入信任：", "The autostart copy was deleted, possibly by security or cleanup software, and has been rebuilt. Please trust this folder: ") + StartupPayload.ManagedRoot
                            : Lang.Text("自启任务的登录触发器、权限或启动路径无效，正在重新注册。", "Invalid logon trigger, privileges or startup path. Registering the task again."));
                    else
                        Logger.Info(() => moved ? Lang.T("t.taskhelper.4") + task.Command + " " + executable
                            : Lang.T("t.taskhelper.6") + arguments + Lang.T("t.taskhelper.7"));
                    int result = RegisterStartupTask(executable, arguments, fallback, true);
                    if (result != 0)
                        Logger.Warn((moved ? Lang.T("log.taskhelper.8") : Lang.T("log.taskhelper.9")) + result + DescribeSchtasksError());
                }
                catch (Exception ex)
                {
                    lastSchtasksError = ex.Message;
                    Logger.Warn(Lang.T("log.taskhelper.8") + "-1" + DescribeSchtasksError());
                }
            }
        }

        internal static bool ShouldPreserveLegacyTarget(string currentExecutable, string target, string managedRoot)
        {
            return ShouldPreserveLegacyTarget(currentExecutable, target, managedRoot, File.Exists(target));
        }

        internal static bool ShouldPreserveLegacyTarget(string currentExecutable, string target, string managedRoot, bool targetExists)
        {
            if (IsVolatileAutostartPath(currentExecutable) && !IsVolatileAutostartPath(target) && !StartupPayload.IsManagedExecutable(target, managedRoot) && !StartupPayload.IsLegacyManagedExecutable(target) && NeedsStartupTaskRefresh(currentExecutable, target))
            {
                return targetExists;
            }
            return false;
        }

        private static void RepairStartupTaskSettings(string executable, string arguments, string fallback)
        {
            int processedCount = RepairFailCount();
            if (processedCount < RepairGiveUp)
            {
                int startupTaskFromXml = CreateStartupTaskFromXml(executable, arguments, fallback);
                if (startupTaskFromXml == 0) startupTaskFromXml = ConfirmStartupTask(executable, arguments);
                if (startupTaskFromXml == 0)
                {
                    Logger.Log(() => Lang.T("log.taskhelper.10"));
                }
                else
                {
                    processedCount++;
                    Settings.SaveStr(RepairFailKey, processedCount.ToString(CultureInfo.InvariantCulture));
                    if (processedCount >= RepairGiveUp)
                        Logger.Warn(() => Lang.T("log.taskhelper.11") + startupTaskFromXml + DescribeSchtasksError() + Lang.T("t.taskhelper.12"));
                    else Logger.Info(() => Lang.T("log.taskhelper.13") + startupTaskFromXml + DescribeSchtasksError());
                }
            }
        }

        private static int RepairFailCount()
        {
            int result;
            if (!int.TryParse(Settings.LoadStr(RepairFailKey, "0"), out result) || result <= 0)
            {
                return 0;
            }
            return result;
        }

        private static string DescribeSchtasksError()
        {
            string lastSchtasksErrorSnapshot = lastSchtasksError;
            if (!string.IsNullOrEmpty(lastSchtasksErrorSnapshot))
            {
                return Lang.T("t.taskhelper.16") + lastSchtasksErrorSnapshot;
            }
            return "";
        }

        internal static bool StartupTaskSettingsStale(string xml)
        {
            if (string.IsNullOrWhiteSpace(xml))
            {
                return false;
            }
            try
            {
                XmlDocument xmlDocument = new XmlDocument();
                xmlDocument.XmlResolver = null;
                xmlDocument.LoadXml(xml.TrimStart('\ufeff'));
                XmlNode settings = xmlDocument.SelectSingleNode("/*[local-name()='Task']/*[local-name()='Settings']");
                // 任务默认优先级 7 会让 Pavise 以低于正常的 CPU 优先级和低 I/O 与内存页优先级启动 对局中响应变慢 老任务按这条重写成 4（正常）
                return !SettingEquals(settings, "ExecutionTimeLimit", "PT0S") || !SettingEquals(settings, "DisallowStartIfOnBatteries", "false") || !SettingEquals(settings, "StopIfGoingOnBatteries", "false")
                    || !SettingEquals(settings, "Priority", "4");
            }
            catch
            {
                return false;
            }
        }

        internal static bool StartupTaskEnabled(string xml)
        {
            if (string.IsNullOrWhiteSpace(xml))
            {
                return false;
            }
            try
            {
                XmlDocument xmlDocument = new XmlDocument();
                xmlDocument.XmlResolver = null;
                xmlDocument.LoadXml(xml.TrimStart('\ufeff'));
                XmlNode xmlNode = xmlDocument.SelectSingleNode("/*[local-name()='Task']/*[local-name()='Settings']/*[local-name()='Enabled']");
                if (xmlNode == null)
                {
                    return true;
                }
                return string.Equals(xmlNode.InnerText.Trim(), "true", StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                return false;
            }
        }

        private static bool SettingEquals(XmlNode settings, string name, string expected)
        {
            if (settings == null)
            {
                return true;
            }
            XmlNode xmlNode = settings.SelectSingleNode("*[local-name()='" + name + "']");
            if (xmlNode == null)
            {
                return false;
            }
            return string.Equals((xmlNode.InnerText ?? "").Trim(), expected, StringComparison.OrdinalIgnoreCase);
        }

        internal static bool NeedsStartupTaskRefresh(string currentExecutable, string taskExecutable)
        {
            if (string.IsNullOrWhiteSpace(currentExecutable))
            {
                return false;
            }
            if (string.IsNullOrWhiteSpace(taskExecutable))
            {
                return false;
            }
            try
            {
                string fullPath = Path.GetFullPath(currentExecutable.Trim().Trim('"'));
                string fullPath2 = Path.GetFullPath(taskExecutable.Trim().Trim('"'));
                return !string.Equals(fullPath, fullPath2, StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                return !string.Equals(currentExecutable.Trim().Trim('"'), taskExecutable.Trim().Trim('"'), StringComparison.OrdinalIgnoreCase);
            }
        }

        // 替代应用确认启动前 保留完整的原任务 XML
        internal static string CaptureStartupTaskForUpdate()
        {
            lock (startupGate)
            {
                string xml;
                if (ReadTaskXml(TaskName, out xml) == 0)
                {
                    if (string.IsNullOrWhiteSpace(ParseTaskCommandXml(xml)) || ParseTaskArgumentsXml(xml) == null) throw new IOException("The startup task could not be read safely.");
                    return xml;
                }
                if (UpdateTaskCaptureCanBeAbsent(ReadStartupTaskPresence())) return null;
                throw new IOException("The startup task exists but could not be captured.");
            }
        }

        internal static bool UpdateTaskCaptureCanBeAbsent(bool? presence)
        {
            if (!presence.HasValue) throw new IOException("The startup task status is unknown; automatic update was stopped.");
            return !presence.Value;
        }

        internal static string BuildStartupTaskUpdateXml(string originalXml, string executable, string dataDirectory)
        {
            XmlDocument document = new XmlDocument(); document.XmlResolver = null;
            using (XmlReader reader = XmlReader.Create(new StringReader(originalXml), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null })) document.Load(reader);
            XmlNode exec = document.SelectSingleNode("/*[local-name()='Task']/*[local-name()='Actions']/*[local-name()='Exec']");
            if (exec == null || !StartupTaskDefinition.SupportedActions(document.SelectNodes("/*[local-name()='Task']/*[local-name()='Actions']/*"))) throw new IOException("The startup task has unsupported actions.");
            foreach (string name in new[] { "Command", "Arguments", "WorkingDirectory" })
            {
                XmlNode node = exec.SelectSingleNode("*[local-name()='" + name + "']");
                if (node == null) { node = document.CreateElement(name, exec.NamespaceURI); exec.AppendChild(node); }
                node.InnerText = name == "Command" ? executable : name == "Arguments" ? BuildStartupArguments(dataDirectory) : Path.GetDirectoryName(executable);
            }
            return document.OuterXml;
        }

        internal static void RetargetStartupTaskForUpdate(string originalXml, string executable, string dataDirectory, string transactionDirectory, out string installedXml)
        {
            installedXml = null;
            if (originalXml == null) return;
            lock (startupGate)
            {
                string current = CaptureStartupTaskForUpdate();
                if (current == null || !SameUpdateTaskXml(current, originalXml)) throw new IOException("The startup task changed while the update was prepared.");
                string updated = BuildStartupTaskUpdateXml(originalXml, executable, dataDirectory);
                installedXml = updated;
                RestoreStartupTaskForUpdate(updated, transactionDirectory);
                if (!StartupTaskMatchesUpdate(originalXml, executable, dataDirectory)) throw new IOException("The updated startup task could not be verified.");
                string captured = CaptureStartupTaskForUpdate();
                if (captured != null) installedXml = captured;
                Settings.SaveStr("AutostartExe", executable);
            }
        }

        internal static bool SameUpdateTaskXml(string first, string second)
        {
            try
            {
                XmlDocument left = new XmlDocument(), right = new XmlDocument(); left.XmlResolver = null; right.XmlResolver = null;
                using (XmlReader reader = XmlReader.Create(new StringReader(first), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null })) left.Load(reader);
                using (XmlReader reader = XmlReader.Create(new StringReader(second), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null })) right.Load(reader);
                return left.DocumentElement.OuterXml == right.DocumentElement.OuterXml;
            }
            catch { return false; }
        }

        internal static bool RestoreStartupTaskIfStillOwned(string originalXml, string installedXml, string transactionDirectory)
        {
            if (installedXml == null) return true;
            lock (startupGate)
            {
                string current = CaptureStartupTaskForUpdate();
                if (current == null || !SameUpdateTaskXml(current, installedXml)) return false;
                RestoreStartupTaskForUpdate(originalXml, transactionDirectory);
                return true;
            }
        }

        internal static void RestoreStartupTaskForUpdate(string xml, string transactionDirectory)
        {
            if (xml == null) return;
            lock (startupGate)
            {
                string path = Path.Combine(transactionDirectory, "startup-task.xml");
                SelfUpdateInstaller.RejectRedirects(path);
                try
                {
                    File.WriteAllText(path, xml, Encoding.Unicode);
                    if (Run("/Create /F /TN PaviseAuto /XML " + QuoteCommandArgument(path)) != 0) throw new IOException("The startup task could not be written. " + LastSchtasksError);
                    cachedEnabled = StartupTaskEnabled(xml) ? 1 : 0;
                    Settings.SaveStr("AutostartExe", ParseTaskCommandXml(xml));
                }
                finally { try { File.Delete(path); } catch { } }
            }
        }

        internal static bool StartupTaskMatchesUpdate(string originalXml, string executable, string dataDirectory)
        {
            if (originalXml == null)
            {
#if PAVISE_SELFTEST && PAVISE_UPDATE_INSTALLER_CHECKS
                if (SelfUpdateInstaller.FixtureRoot != null) return true;
#endif
                return ReadStartupTaskPresence() == false;
            }
            lock (startupGate)
            {
                string xml;
                if (ReadTaskXml(TaskName, out xml) != 0) return false;
                return string.Equals(ParseTaskCommandXml(xml), executable, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(ParseTaskArgumentsXml(xml), BuildStartupArguments(dataDirectory), StringComparison.OrdinalIgnoreCase)
                    && StartupTaskEnabled(xml) == StartupTaskEnabled(originalXml)
                    && StartupPayload.IsVerifiedExecutable(executable, StartupPayload.ManagedRoot);
            }
        }

        internal static bool TryReadTaskTarget(out string command, out string arguments)
        {
            command = null;
            arguments = null;
            string stdout;
            if (ReadTaskXml(TaskName, out stdout) != 0)
            {
                return false;
            }
            var task = StartupTaskDefinition.Read(stdout);
            if (task == null || !task.CanLaunch) return false;
            command = task.Command;
            arguments = task.Arguments;
            return true;
        }

        internal static bool IsCurrentTaskTarget(string currentExecutable, string dataPath, string taskExecutable, string taskArguments)
        {
            try
            {
                return IsCurrentTaskTarget(currentExecutable, dataPath, taskExecutable, taskArguments, StartupPayload.ManagedRoot);
            }
            catch
            {
                return false;
            }
        }

        internal static bool IsCurrentTaskTarget(string currentExecutable, string dataPath, string taskExecutable, string taskArguments, string managedRoot)
        {
            try
            {
                string expectedExecutable = StartupPayload.GetExpectedExecutable(currentExecutable, managedRoot);
                return !NeedsStartupTaskRefresh(expectedExecutable, taskExecutable) && StartupPayload.IsVerifiedExecutable(taskExecutable, managedRoot) && string.Equals(BuildStartupArguments(dataPath), taskArguments, StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                return false;
            }
        }

        internal static string ParseTaskArgumentsXml(string xml)
        {
            if (string.IsNullOrWhiteSpace(xml))
            {
                return null;
            }
            try
            {
                XmlDocument xmlDocument = new XmlDocument();
                xmlDocument.XmlResolver = null;
                xmlDocument.LoadXml(xml.TrimStart('\ufeff'));
                XmlNode xmlNode = xmlDocument.SelectSingleNode("/*[local-name()='Task']/*[local-name()='Actions']/*[local-name()='Exec']");
                if (xmlNode == null)
                {
                    return null;
                }
                XmlNode xmlNode2 = xmlNode.SelectSingleNode("*[local-name()='Arguments']");
                return (xmlNode2 == null) ? "" : (xmlNode2.InnerText ?? "").Trim();
            }
            catch
            {
                return null;
            }
        }

        internal static string ParseTaskCommandXml(string xml)
        {
            if (string.IsNullOrWhiteSpace(xml))
            {
                return null;
            }
            try
            {
                XmlDocument xmlDocument = new XmlDocument();
                xmlDocument.XmlResolver = null;
                xmlDocument.LoadXml(xml.TrimStart('\ufeff'));
                XmlNode xmlNode = xmlDocument.SelectSingleNode("/*[local-name()='Task']/*[local-name()='Actions']/*[local-name()='Exec']/*[local-name()='Command']");
                if (xmlNode == null)
                {
                    return null;
                }
                string trimTrimmed = (xmlNode.InnerText ?? "").Trim().Trim('"');
                return (trimTrimmed.Length == 0) ? null : trimTrimmed;
            }
            catch
            {
                return null;
            }
        }

        public static int Run(string arguments)
        {
            string stdout;
            return RunCore(arguments, false, out stdout);
        }

        private static int RunCore(string arguments, bool capture, out string stdout)
        {
            stdout = null;
            lastSchtasksError = null;
#if PAVISE_SELFTEST
            if (RunForTest != null) return RunForTest(arguments, capture, out stdout);
            lastSchtasksError = "Scheduled task operations must be mocked in self-tests";
            return -1;
#endif
            try
            {
                ProcessStartInfo processStartInfo = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "schtasks.exe"), arguments);
                processStartInfo.CreateNoWindow = true;
                processStartInfo.UseShellExecute = false;
                processStartInfo.RedirectStandardOutput = capture;
                processStartInfo.RedirectStandardError = true;
                using (Process process = Process.Start(processStartInfo))
                {
                    StringBuilder buf = new StringBuilder();
                    StringBuilder err = new StringBuilder();
                    if (capture)
                    {
                        process.OutputDataReceived += delegate(object s, DataReceivedEventArgs e)
                        {
                            if (e.Data != null)
                            {
                                lock (buf)
                                {
                                    buf.AppendLine(e.Data);
                                }
                            }
                        };
                        process.BeginOutputReadLine();
                    }
                    process.ErrorDataReceived += delegate(object s, DataReceivedEventArgs e)
                    {
                        if (e.Data != null)
                        {
                            lock (err)
                            {
                                err.AppendLine(e.Data);
                            }
                        }
                    };
                    process.BeginErrorReadLine();
                    if (!process.WaitForExit(15000))
                    {
                        try
                        {
                            process.Kill();
                        }
                        catch
                        {
                        }
                        lastSchtasksError = Lang.T("t.taskhelper.15");
                        return -1;
                    }
                    process.WaitForExit();
                    if (capture)
                    {
                        lock (buf)
                        {
                            stdout = buf.ToString();
                        }
                    }
                    lock (err)
                    {
                        lastSchtasksError = CondenseError(err.ToString());
                    }
                    return process.ExitCode;
                }
            }
            catch (Exception ex)
            {
                lastSchtasksError = ex.Message;
                return -1;
            }
        }

        private static string CondenseError(string raw)
        {
            if (string.IsNullOrEmpty(raw))
            {
                return null;
            }
            string[] rawParts = raw.Split(new char[2] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            List<string> list = new List<string>();
            string[] textEntries = rawParts;
            foreach (string entryText in textEntries)
            {
                string entryTextTrimmed = entryText.Trim();
                if (entryTextTrimmed.Length > 0)
                {
                    list.Add(entryTextTrimmed);
                }
            }
            if (list.Count == 0)
            {
                return null;
            }
            string joinResult = string.Join(" ", list.ToArray());
            if (joinResult.Length <= 240)
            {
                return joinResult;
            }
            return joinResult.Substring(0, 240);
        }
    }
}
