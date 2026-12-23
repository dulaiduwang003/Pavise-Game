using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.InteropServices;

namespace PaviseApp
{
    internal static class MaintenanceTaskStop
    {
        internal sealed class RunningTask
        {
            internal string Path;
            internal Action Stop;
        }

        private const string Root = "\\Microsoft\\Windows\\";

        private static readonly HashSet<string> stoppable = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            Root + "Application Experience\\Microsoft Compatibility Appraiser",
            Root + "Application Experience\\Microsoft Compatibility Appraiser Exp",
            Root + "Application Experience\\ProgramDataUpdater",
            Root + "Application Experience\\MareBackup",
            Root + "Application Experience\\StartupAppTask",
            Root + "Customer Experience Improvement Program\\Consolidator",
            Root + "Customer Experience Improvement Program\\UsbCeip",
            Root + ".NET Framework\\.NET Framework NGEN v4.0.30319",
            Root + ".NET Framework\\.NET Framework NGEN v4.0.30319 64",
            Root + "Defrag\\ScheduledDefrag",
            Root + "DiskCleanup\\SilentCleanup",
            Root + "DiskDiagnostic\\Microsoft-Windows-DiskDiagnosticDataCollector",
            Root + "Servicing\\StartComponentCleanup",
            Root + "Maintenance\\WinSAT",
            Root + "Maps\\MapsUpdateTask",
            Root + "Power Efficiency Diagnostics\\AnalyzeSystem",
            Root + "Shell\\IndexerAutomaticMaintenance",
            Root + "Windows Error Reporting\\QueueReporting"
        };

        internal static bool Stoppable(string path)
        {
            return path != null && stoppable.Contains(path);
        }

        internal static List<string> Stop(IEnumerable<RunningTask> running)
        {
            var stopped = new List<string>();
            foreach (RunningTask task in running)
            {
                if (task == null || !Stoppable(task.Path)) continue;
                try { task.Stop(); }
                catch { continue; }
                stopped.Add(task.Path.Substring(task.Path.LastIndexOf('\\') + 1));
            }
            return stopped;
        }

        internal static List<string> StopRunning()
        {
#if PAVISE_SELFTEST || PAVISE_PERFLAB
            return new List<string>();
#else
            var held = new List<object>();
            try
            {
                object service = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service", true));
                held.Add(service);
                Call(service, "Connect", BindingFlags.InvokeMethod);
                object collection = Call(service, "GetRunningTasks", BindingFlags.InvokeMethod, 1);
                held.Add(collection);
                int count = Convert.ToInt32(Call(collection, "Count", BindingFlags.GetProperty));
                var running = new List<RunningTask>();
                for (int i = 1; i <= count && i <= 1024; i++)
                {
                    try
                    {
                        object item = Call(collection, "Item", BindingFlags.GetProperty, i);
                        held.Add(item);
                        running.Add(new RunningTask
                        {
                            Path = Convert.ToString(Call(item, "Path", BindingFlags.GetProperty)),
                            Stop = delegate { Call(item, "Stop", BindingFlags.InvokeMethod); }
                        });
                    }
                    catch { }
                }
                return Stop(running);
            }
            catch
            {
                return new List<string>();
            }
            finally
            {
                for (int i = held.Count - 1; i >= 0; i--)
                    try { if (held[i] != null && Marshal.IsComObject(held[i])) Marshal.FinalReleaseComObject(held[i]); }
                    catch { }
            }
#endif
        }

        private static object Call(object target, string name, BindingFlags kind, params object[] arguments)
        {
            return target.GetType().InvokeMember(name, kind, null, target, arguments);
        }
    }
}
