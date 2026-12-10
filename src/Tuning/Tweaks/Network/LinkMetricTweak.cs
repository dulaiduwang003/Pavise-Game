using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;

namespace PaviseApp
{
    internal static class LinkMetricTweak
    {
        private sealed class Probe
        {
            public int WiredIndex = -1;

            public Guid WiredAdapter;

            public bool DefaultRouteWireless;
        }

        private const string ReceiptKey = "LinkMetricReceipt";
        private const uint WiredMetric = 5;

        private static readonly object lk = new object();

        private const string ReadV4Script = @"
$ErrorActionPreference = 'Stop'
$guid = [guid]$env:PAVISE_LM_GUID
$adapter = @(Get-NetAdapter -IncludeHidden | Where-Object { [guid]$_.InterfaceGuid -eq $guid })
if ($adapter.Count -eq 0) { 'ADAPTER_MISSING'; exit }
if ($adapter.Count -ne 1) { throw 'Multiple interfaces match the saved adapter' }
$index = $adapter[0].InterfaceIndex
function ReadV4 {
    $row = @(Get-NetIPInterface -InterfaceIndex $index -AddressFamily IPv4)
    if ($row.Count -ne 1) { throw 'Could not identify one IPv4 interface' }
    $row[0]
}
function MatchMetric($row, $automatic, $metric) {
    return ($row.AutomaticMetric -eq $automatic -and ($automatic -eq 'Enabled' -or $row.InterfaceMetric -eq $metric))
}
$row = ReadV4
";

        private const string QueryScript = ReadV4Script + @"
if ($row.AutomaticMetric -ne 'Enabled' -and $row.AutomaticMetric -ne 'Disabled') { throw 'Unknown automatic metric state' }
$automatic = if ($row.AutomaticMetric -eq 'Enabled') { '1' } else { '0' }
'STATE|' + $automatic + '|' + $row.InterfaceMetric.ToString([cultureinfo]::InvariantCulture)
";

        private const string SetV4Script = ReadV4Script + @"
$original = if ($env:PAVISE_LM_AUTO -eq '1') { 'Enabled' } else { 'Disabled' }
$originalMetric = [uint32]$env:PAVISE_LM_ORIGINAL
$wanted = [uint32]$env:PAVISE_LM_METRIC
if ($env:PAVISE_LM_RESTORE -eq '1') {
    if (!(MatchMetric $row 'Disabled' $wanted)) { 'METRIC_OK'; exit }
    if ($original -eq 'Enabled') {
        Set-NetIPInterface -InterfaceIndex $index -AddressFamily IPv4 -AutomaticMetric Enabled
    } else {
        Set-NetIPInterface -InterfaceIndex $index -AddressFamily IPv4 -AutomaticMetric Disabled -InterfaceMetric $originalMetric
    }
    $expected = $original
    $expectedMetric = $originalMetric
} else {
    if (MatchMetric $row 'Disabled' $wanted) { 'METRIC_OK'; exit }
    if (!(MatchMetric $row $original $originalMetric)) { throw 'Interface metric changed before apply' }
    Set-NetIPInterface -InterfaceIndex $index -AddressFamily IPv4 -AutomaticMetric Disabled -InterfaceMetric $wanted
    $expected = 'Disabled'
    $expectedMetric = $wanted
}
if (MatchMetric (ReadV4) $expected $expectedMetric) { 'METRIC_OK' }
";

        private const string RestoreLegacyScript = @"
$ErrorActionPreference = 'Stop'
$index = [int]$env:PAVISE_LM_INDEX
$wanted = [uint32]$env:PAVISE_LM_METRIC
$adapter = @(Get-NetAdapter -IncludeHidden | Where-Object { $_.InterfaceIndex -eq $index })
if ($adapter.Count -eq 0) { 'METRIC_OK'; exit }
if ($adapter.Count -ne 1) { throw 'Multiple interfaces match the saved index' }
$families = @(Get-NetIPInterface | Where-Object { $_.InterfaceIndex -eq $index } | Select-Object -ExpandProperty AddressFamily -Unique)
foreach ($family in $families) {
    $row = @(Get-NetIPInterface -InterfaceIndex $index -AddressFamily $family)
    if ($row.Count -ne 1) { exit 1 }
    if ($row[0].AutomaticMetric -ne 'Disabled' -or $row[0].InterfaceMetric -ne $wanted) { continue }
    Set-NetIPInterface -InterfaceIndex $index -AddressFamily $family -AutomaticMetric Enabled
    $verified = @(Get-NetIPInterface -InterfaceIndex $index -AddressFamily $family)
    if ($verified.Count -ne 1 -or $verified[0].AutomaticMetric -ne 'Enabled') { exit 1 }
}
'METRIC_OK'
";

        public static bool RepairedByPavise
        {
            get
            {
                return Settings.LoadStr(ReceiptKey, "").Length > 0;
            }
        }

        internal static bool Decide(bool wiredWithGatewayUp, bool defaultRouteWireless)
        {
            if (wiredWithGatewayUp)
            {
                return defaultRouteWireless;
            }
            return false;
        }

        private static Probe Inspect()
        {
            Probe probe = new Probe();
            int bestInterfaceIndexResult = BestInterfaceIndex();
            NetworkInterface[] allNetworkInterfaces = NetworkInterface.GetAllNetworkInterfaces();
            foreach (NetworkInterface networkInterface in allNetworkInterfaces)
            {
                if (networkInterface.OperationalStatus != OperationalStatus.Up)
                {
                    continue;
                }
                NetworkInterfaceType networkInterfaceType = networkInterface.NetworkInterfaceType;
                if (networkInterfaceType == NetworkInterfaceType.Loopback || networkInterfaceType == NetworkInterfaceType.Tunnel)
                {
                    continue;
                }
                bool hasGateway = false;
                int wiredIndexValue = -1;
                try
                {
                    IPInterfaceProperties iPProperties = networkInterface.GetIPProperties();
                    foreach (GatewayIPAddressInformation gatewayAddress in iPProperties.GatewayAddresses)
                    {
                        if (gatewayAddress != null && gatewayAddress.Address != null && gatewayAddress.Address.AddressFamily == AddressFamily.InterNetwork
                            && !gatewayAddress.Address.Equals(IPAddress.Any))
                        {
                            hasGateway = true;
                            break;
                        }
                    }
                    try
                    {
                        wiredIndexValue = iPProperties.GetIPv4Properties().Index;
                    }
                    catch
                    {
                    }
                }
                catch
                {
                }
                if (!hasGateway)
                {
                    continue;
                }
                switch (networkInterfaceType)
                {
                case NetworkInterfaceType.Wireless80211:
                    if (wiredIndexValue > 0 && wiredIndexValue == bestInterfaceIndexResult)
                    {
                        probe.DefaultRouteWireless = true;
                    }
                    break;
                case NetworkInterfaceType.Ethernet:
                case NetworkInterfaceType.FastEthernetT:
                case NetworkInterfaceType.FastEthernetFx:
                case NetworkInterfaceType.GigabitEthernet:
                    Guid adapter;
                    if (wiredIndexValue <= 0 || !Guid.TryParse(networkInterface.Id, out adapter) || adapter == Guid.Empty) break;
                    if (probe.WiredIndex > 0)
                    {
                        probe.WiredIndex = -2;
                    }
                    else if (probe.WiredIndex == -1)
                    {
                        probe.WiredIndex = wiredIndexValue;
                        probe.WiredAdapter = adapter;
                    }
                    break;
                }
            }
            return probe;
        }

        [DllImport("iphlpapi.dll")]
        private static extern int GetBestInterface(uint destAddr, out uint bestIfIndex);

        private static int BestInterfaceIndex()
        {
            try
            {
                uint bestIfIndex;
                if (GetBestInterface(134744072u, out bestIfIndex) == 0)
                {
                    return (int)bestIfIndex;
                }
            }
            catch
            {
            }
            return -1;
        }

        public static bool NeedsRepair()
        {
            if (RepairedByPavise)
            {
                return false;
            }
            try
            {
                Probe probe = Inspect();
                return probe.WiredIndex > 0 && Decide(true, probe.DefaultRouteWireless);
            }
            catch
            {
                return false;
            }
        }

        public static string Describe()
        {
            if (RepairedByPavise)
            {
                return Lang.T("linkmetric.repaired");
            }
            try
            {
                Probe probe = Inspect();
                if (probe.WiredIndex == -2)
                {
                    return Lang.T("linkmetric.ambiguous");
                }
                if (probe.WiredIndex <= 0)
                {
                    return Lang.T("linkmetric.nowired");
                }
                return probe.DefaultRouteWireless ? Lang.T("linkmetric.wireless") : Lang.T("linkmetric.ok");
            }
            catch
            {
                return Lang.T("linkmetric.nowired");
            }
        }

        public static bool Repair()
        {
            lock (lk)
            {
                string existing;
                if (!Settings.TryLoadStr(ReceiptKey, out existing)) return false;
                if (existing.Length != 0)
                {
                    Guid existingAdapter;
                    bool existingAutomatic;
                    uint existingMetric;
                    int legacyIndex;
                    if (TryParseReceipt(existing, out existingAdapter, out existingAutomatic, out existingMetric))
                        return Settings.SaveStrDurable(ReceiptKey, existing) && ApplyRecordedMetric(existingAdapter, existingAutomatic, existingMetric);
                    return TryParseLegacyIndex(existing, out legacyIndex);
                }
                Probe probe;
                try
                {
                    probe = Inspect();
                }
                catch
                {
                    return false;
                }
                if (probe.WiredIndex <= 0 || !probe.DefaultRouteWireless)
                {
                    return true;
                }
                var args = new Dictionary<string, string> { { "PAVISE_LM_GUID", probe.WiredAdapter.ToString("D") } };
                string stdout;
                bool automatic;
                uint metric;
                if (!PsRunner.Run(QueryScript, "link-metric-query", 30000, args, out stdout)
                    || !TryParseMetric(stdout.Trim(), out automatic, out metric))
                {
                    Logger.Error(() => Lang.T("log.linkmetric.1"));
                    return false;
                }
                if (!automatic && metric == WiredMetric) return true;
                string receipt = "v2|" + (automatic ? "1" : "0") + "|" + metric.ToString(CultureInfo.InvariantCulture) + "|" + probe.WiredAdapter.ToString("D");
                // 写入前持久化原值 即使系统调用超时也能沿用同一条恢复记录
                return Settings.SaveStrDurable(ReceiptKey, receipt) && ApplyRecordedMetric(probe.WiredAdapter, automatic, metric);
            }
        }

        private static bool ApplyRecordedMetric(Guid adapter, bool automatic, uint metric)
        {
            if (SetV4(adapter, automatic, metric, false))
            {
                Logger.Success(() => Lang.T("log.linkmetric.2"));
                return true;
            }
            // 超时时运行器仍持有上个操作 恢复也会报未完成 记录留给后续处理
            if (SetV4(adapter, automatic, metric, true)) Settings.SaveStrDurable(ReceiptKey, "");
            Logger.Error(() => Lang.T("log.linkmetric.1"));
            return false;
        }

        public static bool Restore()
        {
            lock (lk)
            {
                string linkMetricReceiptValue;
                if (!Settings.TryLoadStr(ReceiptKey, out linkMetricReceiptValue))
                {
                    Logger.Warn(() => Lang.T("log.linkmetric.3"));
                    return false;
                }
                if (string.IsNullOrEmpty(linkMetricReceiptValue))
                {
                    return true;
                }
                if (!RestoreReceipt(linkMetricReceiptValue) || !Settings.SaveStrDurable(ReceiptKey, ""))
                {
                    Logger.Warn(() => Lang.T("log.linkmetric.3"));
                    return false;
                }
                Logger.Success(() => Lang.T("log.linkmetric.4"));
                return true;
            }
        }

        private static bool RestoreReceipt(string receipt)
        {
            Guid adapter;
            bool automatic;
            uint metric;
            if (TryParseReceipt(receipt, out adapter, out automatic, out metric))
            {
                return SetV4(adapter, automatic, metric, true);
            }
            int index;
            if (!TryParseLegacyIndex(receipt, out index)) return false;
            // 旧记录只保存接口索引 当年会修改两个地址族
            var args = new Dictionary<string, string>
            {
                { "PAVISE_LM_INDEX", index.ToString(CultureInfo.InvariantCulture) },
                { "PAVISE_LM_METRIC", WiredMetric.ToString(CultureInfo.InvariantCulture) }
            };
            string stdout;
            return PsRunner.Run(RestoreLegacyScript, "link-metric-restore-legacy", 30000, args, out stdout) && stdout.Trim() == "METRIC_OK";
        }

        private static bool TryParseMetric(string text, out bool automatic, out uint metric)
        {
            string[] parts = text.Split('|');
            automatic = parts.Length == 3 && parts[1] == "1";
            metric = 0;
            return parts.Length == 3 && parts[0] == "STATE" && (automatic || parts[1] == "0")
                && uint.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out metric);
        }

        private static bool TryParseReceipt(string receipt, out Guid adapter, out bool automatic, out uint metric)
        {
            string[] parts = receipt.Split('|');
            adapter = Guid.Empty;
            automatic = parts.Length == 4 && parts[1] == "1";
            metric = 0;
            return parts.Length == 4 && parts[0] == "v2" && (automatic || parts[1] == "0")
                && uint.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out metric)
                && Guid.TryParseExact(parts[3], "D", out adapter) && adapter != Guid.Empty;
        }

        private static bool TryParseLegacyIndex(string receipt, out int index)
        {
            return int.TryParse(receipt, NumberStyles.None, CultureInfo.InvariantCulture, out index) && index > 0;
        }

        private static bool SetV4(Guid adapter, bool automatic, uint metric, bool restore)
        {
            var args = new Dictionary<string, string>
            {
                { "PAVISE_LM_GUID", adapter.ToString("D") },
                { "PAVISE_LM_AUTO", automatic ? "1" : "0" },
                { "PAVISE_LM_ORIGINAL", metric.ToString(CultureInfo.InvariantCulture) },
                { "PAVISE_LM_METRIC", WiredMetric.ToString(CultureInfo.InvariantCulture) },
                { "PAVISE_LM_RESTORE", restore ? "1" : "0" }
            };
            string stdout;
            if (!PsRunner.Run(SetV4Script, restore ? "link-metric-restore" : "link-metric-apply", 30000, args, out stdout)) return false;
            string status = stdout.Trim();
            return status == "METRIC_OK" || (restore && status == "ADAPTER_MISSING");
        }
    }
}
