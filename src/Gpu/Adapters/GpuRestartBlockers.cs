using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.Eventing.Reader;
using System.Globalization;
using System.IO;
using System.Management;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;

namespace PaviseApp
{
    internal sealed class GpuRestartBlocker
    {
        internal int ProcessId;
        internal string ImagePath = "";
        internal string Name = "";
        internal bool VirtualMachine;
        internal string VmName = "";

        internal string Describe()
        {
            if (VirtualMachine)
                return VmName.Length > 0
                    ? Lang.F("env.gpu.spoof.blocker.vm", VmName)
                    : Lang.T("env.gpu.spoof.blocker.vm.unknown");
            string name = Name.Length > 0 ? Name : Path.GetFileName(ImagePath);
            if (name.Length == 0) name = Lang.T("env.gpu.spoof.name.unknown");
            return ProcessId > 0 ? name + " (PID " + ProcessId.ToString(CultureInfo.InvariantCulture) + ")" : name;
        }
    }

    internal static class GpuRestartBlockers
    {
        private const int VetoEventId = 225;
        private const string Provider = "Microsoft-Windows-Kernel-PnP";

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern uint QueryDosDevice(string deviceName, StringBuilder targetPath, int max);

        private static readonly Regex VmGuid = new Regex(@"\b([0-9A-Fa-f]{8}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{12})\b");

        internal static List<GpuRestartBlocker> Find(string instanceId, DateTime sinceUtc)
        {
            var result = new List<GpuRestartBlocker>();
            if (string.IsNullOrEmpty(instanceId)) return result;
            try
            {
                string time = sinceUtc.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture);
                string query = "*[System[Provider[@Name='" + Provider + "'] and (EventID=" + VetoEventId.ToString(CultureInfo.InvariantCulture)
                    + ") and TimeCreated[@SystemTime>='" + time + "']]]";
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                using (var reader = new EventLogReader(new EventLogQuery("System", PathType.LogName, query)))
                {
                    for (EventRecord record = reader.ReadEvent(); record != null; record = reader.ReadEvent())
                    {
                        using (record)
                        {
                            GpuRestartBlocker blocker = Parse(record.ToXml(), instanceId);
                            if (blocker == null) continue;
                            string key = blocker.ImagePath + "|" + blocker.ProcessId.ToString(CultureInfo.InvariantCulture);
                            if (seen.Add(key)) result.Add(blocker);
                        }
                    }
                }
            }
            catch (EventLogException) { }
            catch (UnauthorizedAccessException) { }
            catch (InvalidOperationException) { }
            return result;
        }

        internal static GpuRestartBlocker Parse(string xml, string instanceId)
        {
            var values = new List<KeyValuePair<string, string>>();
            try
            {
                var document = new XmlDocument { XmlResolver = null };
                document.LoadXml(xml);
                foreach (XmlNode node in document.GetElementsByTagName("Data"))
                {
                    XmlAttribute name = node.Attributes == null ? null : node.Attributes["Name"];
                    values.Add(new KeyValuePair<string, string>(name == null ? "" : name.Value, (node.InnerText ?? "").Trim()));
                }
            }
            catch (XmlException) { return null; }
            bool device = false;
            string path = "", commandLine = "";
            int pid = 0;
            foreach (KeyValuePair<string, string> pair in values)
            {
                string key = pair.Key, value = pair.Value;
                if (value.Length == 0) continue;
                if (string.Equals(value, instanceId, StringComparison.OrdinalIgnoreCase)) { device = true; continue; }
                if (key.IndexOf("CommandLine", StringComparison.OrdinalIgnoreCase) >= 0) { commandLine = value; continue; }
                int number;
                if (key.IndexOf("ProcessId", StringComparison.OrdinalIgnoreCase) >= 0 && int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out number)) { pid = number; continue; }
                if (path.Length == 0 && value.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) path = value;
            }
            if (!device) return null;
            var blocker = new GpuRestartBlocker { ProcessId = pid, ImagePath = DosPath(path) };
            string file = Path.GetFileName(blocker.ImagePath);
            if (string.Equals(file, "vmwp.exe", StringComparison.OrdinalIgnoreCase))
            {
                blocker.VirtualMachine = true;
                Match match = VmGuid.Match(commandLine);
                if (match.Success) blocker.VmName = VirtualMachineName(match.Groups[1].Value);
            }
            else blocker.Name = FriendlyName(blocker.ImagePath, pid);
            return blocker;
        }

        private static string DosPath(string path)
        {
            if (!path.StartsWith(@"\Device\", StringComparison.OrdinalIgnoreCase)) return path;
            try
            {
                foreach (string drive in Environment.GetLogicalDrives())
                {
                    string letter = drive.TrimEnd('\\');
                    var target = new StringBuilder(512);
                    if (QueryDosDevice(letter, target, target.Capacity) == 0) continue;
                    string prefix = target.ToString();
                    if (path.StartsWith(prefix + @"\", StringComparison.OrdinalIgnoreCase)) return letter + path.Substring(prefix.Length);
                }
            }
            catch { }
            return path;
        }

        private static string FriendlyName(string path, int pid)
        {
            string file = Path.GetFileName(path);
            try
            {
                if (path.Length > 0 && File.Exists(path))
                {
                    FileVersionInfo info = FileVersionInfo.GetVersionInfo(path);
                    string description = (info.FileDescription ?? "").Trim();
                    if (description.Length == 0) description = (info.ProductName ?? "").Trim();
                    if (description.Length > 0 && !string.Equals(description, file, StringComparison.OrdinalIgnoreCase))
                        return description + " (" + file + ")";
                }
            }
            catch { }
            if (file.Length == 0 && pid > 0)
            {
                try { using (Process process = Process.GetProcessById(pid)) file = process.ProcessName + ".exe"; }
                catch { }
            }
            return file;
        }

        private static string VirtualMachineName(string guid)
        {
            try
            {
                using (var searcher = new ManagementObjectSearcher(@"root\virtualization\v2",
                    "SELECT ElementName FROM Msvm_ComputerSystem WHERE Name='" + guid.Replace("'", "") + "'"))
                {
                    foreach (ManagementBaseObject item in searcher.Get())
                        using (item)
                        {
                            object name = item["ElementName"];
                            if (name != null && name.ToString().Length > 0) return name.ToString();
                        }
                }
            }
            catch { }
            return "";
        }
    }
}
