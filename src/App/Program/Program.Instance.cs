using System;
using System.Diagnostics;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Threading;

namespace PaviseApp
{
    internal static partial class Program
    {
        internal static bool RecreateSingleInstanceMutex(ref Mutex mutex, string name)
        {
            if (mutex != null)
            {
                mutex.Dispose();
                mutex = null;
            }
            bool createdNew = false;
            try
            {
                mutex = new Mutex(true, name, out createdNew);
            }
            catch
            {
                createdNew = false;
            }
            return createdNew;
        }

        private static EventWaitHandle CreateSignalEvent(string name)
        {
            try
            {
                EventWaitHandleSecurity eventWaitHandleSecurity = new EventWaitHandleSecurity();
                eventWaitHandleSecurity.AddAccessRule(new EventWaitHandleAccessRule(WindowsIdentity.GetCurrent().User, EventWaitHandleRights.FullControl, AccessControlType.Allow));
                bool createdNew;
                return new EventWaitHandle(false, EventResetMode.AutoReset, name, out createdNew, eventWaitHandleSecurity);
            }
            catch
            {
            }
            try
            {
                return new EventWaitHandle(false, EventResetMode.AutoReset, name);
            }
            catch
            {
                return null;
            }
        }

        internal static int CompareVersions(string left, string right)
        {
            Version result;
            if (!Version.TryParse(NormalizeVersion(left), out result))
            {
                result = new Version(0, 0);
            }
            Version result2;
            if (!Version.TryParse(NormalizeVersion(right), out result2))
            {
                result2 = new Version(0, 0);
            }
            return result.CompareTo(result2);
        }

        private static string NormalizeVersion(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                return "0.0.0.0";
            }
            string rawTrimmed = raw.Trim();
            if (rawTrimmed.StartsWith("v", StringComparison.OrdinalIgnoreCase))
            {
                rawTrimmed = rawTrimmed.Substring(1);
            }
            int splitCount = rawTrimmed.Split('.').Length;
            for (int i = splitCount; i < 4; i++)
            {
                rawTrimmed += ".0";
            }
            return rawTrimmed;
        }

        private static bool TryReplaceOlderInstance()
        {
            Process process = null;
            try
            {
                int id;
                int sessionId;
                using (Process process2 = Process.GetCurrentProcess())
                {
                    id = process2.Id;
                    sessionId = process2.SessionId;
                }
                Process[] processes = Process.GetProcesses();
                foreach (Process process3 in processes)
                {
                    if (process3.Id == id)
                    {
                        process3.Dispose();
                        continue;
                    }
                    string fileVersion = null;
                    try
                    {
                        if (process3.SessionId == sessionId)
                        {
                            FileVersionInfo fileVersionInfo = process3.MainModule.FileVersionInfo;
                            if (IsOlderPaviseInstance(fileVersionInfo.ProductName, fileVersionInfo.CompanyName, fileVersionInfo.FileVersion))
                            {
                                fileVersion = fileVersionInfo.FileVersion;
                            }
                        }
                    }
                    catch
                    {
                    }
                    if (fileVersion != null && CompareVersions(App.Version, fileVersion) > 0 && process == null)
                    {
                        process = process3;
                    }
                    else
                    {
                        process3.Dispose();
                    }
                }
                if (process == null)
                {
                    return false;
                }
                try
                {
                    using (EventWaitHandle eventWaitHandle = EventWaitHandle.OpenExisting("Global\\Pavise_Exit"))
                    {
                        eventWaitHandle.Set();
                    }
                }
                catch
                {
                    return false;
                }
                if (!process.WaitForExit(20000))
                {
                    return false;
                }
                return true;
            }
            catch
            {
                return false;
            }
            finally
            {
                if (process != null)
                {
                    process.Dispose();
                }
            }
        }

        internal static bool IsOlderPaviseInstance(string product, string company, string version)
        {
            Version result;
            if (string.Equals(product, "Pavise Auto", StringComparison.OrdinalIgnoreCase) && string.Equals(company, "bdth", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(version) && Version.TryParse(NormalizeVersion(version), out result))
            {
                return CompareVersions(App.Version, version) > 0;
            }
            return false;
        }

    }
}
