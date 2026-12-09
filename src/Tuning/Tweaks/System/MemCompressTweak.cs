using System;
using System.Globalization;
using System.Management;
using System.Runtime.InteropServices;

namespace PaviseApp
{
    internal static class MemCompressTweak
    {
        private const string OnKey = "MemCompressOffByPavise";

        private const string SnapKey = "PrevMMAgent";

        private const string RepairKey = "PrevMemoryCompressionRepairV1";

        private const string WmiNamespace = @"\\.\root\Microsoft\Windows\PS_MMAgent";

        private const string WmiClassName = "PS_MMAgent";

        private static readonly object lk = new object();

        private static bool commandsUnavailable;

        public static bool EnabledByPavise
        {
            get
            {
                return Settings.Load("MemCompressOffByPavise", false);
            }
        }

        public static bool OwnsState
        {
            get
            {
                if (!EnabledByPavise && Settings.LoadStr("PrevMMAgent", "").Length <= 0)
                {
                    return Settings.LoadStr(RepairKey, "").Length > 0;
                }
                return true;
            }
        }

        [DllImport("kernel32.dll")]
        private static extern bool GetPhysicallyInstalledSystemMemory(out ulong totalMemoryInKilobytes);

        internal static bool TryInstalledMemory(out ulong installedKb)
        {
            installedKb = 0uL;
            try
            {
                return GetPhysicallyInstalledSystemMemory(out installedKb) && installedKb != 0;
            }
            catch
            {
                return false;
            }
        }

        internal static bool ParseState(string output, out bool compression, out bool combining)
        {
            compression = (combining = false);
            if (string.IsNullOrEmpty(output))
            {
                return false;
            }
            string[] trimParts = output.Trim().Split(',');
            if (trimParts.Length < 2)
            {
                return false;
            }
            bool tryParse = bool.TryParse(trimParts[0].Trim(), out compression);
            bool result = bool.TryParse(trimParts[1].Trim(), out combining);
            if (tryParse)
            {
                return result;
            }
            return false;
        }

        internal static bool ParseSnapshot(string snapshot, out bool compression, out bool combining)
        {
            compression = (combining = false);
            if (string.IsNullOrEmpty(snapshot))
            {
                return false;
            }
            string[] snapshotParts = snapshot.Split(',');
            if (snapshotParts.Length != 2 || (snapshotParts[0] != "0" && snapshotParts[0] != "1") || (snapshotParts[1] != "0" && snapshotParts[1] != "1"))
            {
                return false;
            }
            compression = snapshotParts[0] == "1";
            combining = snapshotParts[1] == "1";
            return true;
        }

        internal static bool SnapshotRestored(string snapshot, bool compression, bool combining)
        {
            bool compression2;
            bool combining2;
            if (ParseSnapshot(snapshot, out compression2, out combining2) && (!compression2 || compression))
            {
                if (combining2)
                {
                    return combining;
                }
                return true;
            }
            return false;
        }

        internal static string RestoreArguments(string snapshot)
        {
            bool compression;
            bool combining;
            if (!ParseSnapshot(snapshot, out compression, out combining))
            {
                return "";
            }
            string restoreArgumentsResult = "";
            if (compression)
            {
                restoreArgumentsResult += " -MemoryCompression";
            }
            if (combining)
            {
                restoreArgumentsResult += " -PageCombining";
            }
            return restoreArgumentsResult;
        }

        internal static bool QueryState(out bool compression, out bool combining)
        {
            compression = (combining = false);
            lock (lk)
            {
                if (commandsUnavailable)
                {
                    return false;
                }
#if PAVISE_SELFTEST
                if (QueryForTest == null) throw new InvalidOperationException("MMAgent WMI queries require an injected test double.");
                return QueryForTest(out compression, out combining);
#else
                try
                {
                    ManagementScope scope = CreateScope();
                    using (var mmAgent = new ManagementClass(scope, new ManagementPath(WmiClassName), new ObjectGetOptions(null, TimeSpan.FromSeconds(10), false)))
                    using (ManagementBaseObject output = mmAgent.InvokeMethod("Get", null, new InvokeMethodOptions { Timeout = TimeSpan.FromSeconds(10) }))
                    {
                        if (output == null)
                        {
                            return false;
                        }
                        object returnValue = output["ReturnValue"];
                        if (returnValue != null && Convert.ToUInt32(returnValue, CultureInfo.InvariantCulture) != 0u)
                        {
                            return false;
                        }
                        ManagementBaseObject result = output["CmdletOutput"] as ManagementBaseObject;
                        if (result == null)
                        {
                            return false;
                        }
                        using (result)
                        {
                            object memoryCompression = result["MemoryCompression"];
                            object pageCombining = result["PageCombining"];
                            if (!(memoryCompression is bool) || !(pageCombining is bool))
                            {
                                return false;
                            }
                            compression = (bool)memoryCompression;
                            combining = (bool)pageCombining;
                            return true;
                        }
                    }
                }
                catch (ManagementException error)
                {
                    if (IsUnavailableWmiError(error))
                    {
                        commandsUnavailable = true;
                    }
                    return false;
                }
                catch
                {
                    return false;
                }
#endif
            }
        }

#if PAVISE_SELFTEST
        internal delegate bool QueryOverride(out bool compression, out bool combining);
        internal delegate bool InvokeOverride(string method, bool memoryCompression, bool pageCombining);
        internal static QueryOverride QueryForTest = null;
        internal static InvokeOverride InvokeForTest = null;
        static MemCompressTweak()
        {
            Settings.AfterTransientResetForTest += delegate
            {
                lock (lk)
                {
                    commandsUnavailable = false;
                    QueryForTest = null;
                    InvokeForTest = null;
                }
            };
        }
#endif

        private static ManagementScope CreateScope()
        {
            var options = new ConnectionOptions { Timeout = TimeSpan.FromSeconds(10) };
            var scope = new ManagementScope(WmiNamespace, options);
            scope.Connect();
            return scope;
        }

        private static bool IsUnavailableWmiError(ManagementException error)
        {
            return error.ErrorCode == ManagementStatus.InvalidNamespace
                || error.ErrorCode == ManagementStatus.InvalidClass
                || error.ErrorCode == ManagementStatus.NotFound
                || error.ErrorCode == ManagementStatus.ProviderLoadFailure;
        }

        private static bool InvokeAgentMethod(string method, bool memoryCompression, bool pageCombining)
        {
            if (method != "Enable" && method != "Disable")
            {
                throw new ArgumentException("Unexpected MMAgent WMI method");
            }
            lock (lk)
            {
                if (commandsUnavailable)
                {
                    return false;
                }
#if PAVISE_SELFTEST
                if (InvokeForTest == null) throw new InvalidOperationException("MMAgent WMI mutations require an injected test double.");
                return InvokeForTest(method, memoryCompression, pageCombining);
#else
                try
                {
                    ManagementScope scope = CreateScope();
                    using (var mmAgent = new ManagementClass(scope, new ManagementPath(WmiClassName), new ObjectGetOptions(null, TimeSpan.FromSeconds(10), false)))
                    using (ManagementBaseObject input = mmAgent.GetMethodParameters(method))
                    {
                        if (memoryCompression)
                        {
                            input["MemoryCompression"] = true;
                        }
                        if (pageCombining)
                        {
                            input["PageCombining"] = true;
                        }
                        using (ManagementBaseObject output = mmAgent.InvokeMethod(method, input, new InvokeMethodOptions { Timeout = TimeSpan.FromSeconds(10) }))
                        {
                            if (output == null)
                            {
                                return false;
                            }
                            object returnValue = output["ReturnValue"];
                            return returnValue == null || Convert.ToUInt32(returnValue, CultureInfo.InvariantCulture) == 0u;
                        }
                    }
                }
                catch (ManagementException error)
                {
                    if (IsUnavailableWmiError(error))
                    {
                        commandsUnavailable = true;
                    }
                    return false;
                }
                catch
                {
                    return false;
                }
#endif
            }
        }

        public static bool EnableCompression()
        {
            lock (lk)
            {
                bool compression;
                bool combining;
                if (!QueryState(out compression, out combining))
                {
                    Logger.Error(Lang.T("log.memcompress.1"));
                    return false;
                }
                if (compression)
                {
                    return true;
                }
                string value;
                if (!Settings.TryLoadStr(RepairKey, out value) || (value.Length > 0 && value != "0"))
                {
                    Logger.Error(() => Lang.T("log.memcompress.2"));
                    return false;
                }
                bool recordAbsent = value.Length == 0;
                if (recordAbsent && (!Settings.SaveStr(RepairKey, "0") || Settings.LoadStr(RepairKey, "") != "0"))
                {
                    Logger.Error(() => Lang.T("log.memcompress.2"));
                    return false;
                }
                InvokeAgentMethod("Enable", true, false);
                bool compression2;
                bool combining2;
                bool state = QueryState(out compression2, out combining2);
                if (state && compression2)
                {
                    Logger.Success(() => Lang.T("audit.mem.enabled"));
                    return true;
                }
                if (state && !compression2 && recordAbsent && !ClearRepairReceipt())
                {
                    Logger.Info(() => Lang.T("log.memcompress.5"));
                }
                Logger.Error(Lang.T("audit.mem.failed"));
                return false;
            }
        }

        private static bool ClearRepairReceipt()
        {
            string value;
            if (Settings.SaveStr(RepairKey, "") && Settings.TryLoadStr(RepairKey, out value))
            {
                return value.Length == 0;
            }
            return false;
        }

        private static bool RestoreCompressionRepair()
        {
            string value;
            if (!Settings.TryLoadStr(RepairKey, out value))
            {
                return false;
            }
            if (value.Length == 0)
            {
                return true;
            }
            if (value != "0")
            {
                return false;
            }
            bool compression;
            bool combining;
            if (!QueryState(out compression, out combining))
            {
                return false;
            }
            if (compression)
            {
                InvokeAgentMethod("Disable", true, false);
                if (!QueryState(out compression, out combining) || compression)
                {
                    return false;
                }
            }
            return ClearRepairReceipt();
        }

        private static bool RestoreSnapshot(string snapshot)
        {
            bool compression;
            bool combining;
            if (!ParseSnapshot(snapshot, out compression, out combining))
            {
                return false;
            }
            if (!compression && !combining)
            {
                return true;
            }
            InvokeAgentMethod("Enable", compression, combining);
            bool compression2;
            bool combining2;
            if (QueryState(out compression2, out combining2))
            {
                return SnapshotRestored(snapshot, compression2, combining2);
            }
            return false;
        }

        private static bool ClearOwnership()
        {
            bool memCompressOffByPaviseEnabled = Settings.Save("MemCompressOffByPavise", false);
            bool prevMMAgentEnabled = Settings.SaveStr("PrevMMAgent", "");
            string value;
            if (memCompressOffByPaviseEnabled && prevMMAgentEnabled && !Settings.Load("MemCompressOffByPavise", true) && Settings.TryLoadStr("PrevMMAgent", out value))
            {
                return value.Length == 0;
            }
            return false;
        }

        public static bool Restore()
        {
            lock (lk)
            {
                if (!RestoreCompressionRepair())
                {
                    Logger.Warn(() => Lang.T("log.memcompress.5"));
                    return false;
                }
                string prevMMAgentValue = Settings.LoadStr("PrevMMAgent", "");
                if (prevMMAgentValue.Length > 0 && !RestoreSnapshot(prevMMAgentValue))
                {
                    Logger.Warn(() => Lang.T("log.memcompress.5"));
                    return false;
                }
                if (!ClearOwnership())
                {
                    Logger.Info(() => Lang.T("log.memcompress.5"));
                    return false;
                }
                Logger.Success(() => Lang.T("log.memcompress.6"));
                return true;
            }
        }
    }
}
