using System;
using System.Collections.Generic;
using System.Net;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;

namespace PaviseApp
{
    internal static class LinkMetricTweak
    {
        private sealed class Probe
        {
            public int WiredIndex = -1;

            public bool DefaultRouteWireless;
        }

        private const string ReceiptKey = "LinkMetricReceipt";

        private const ushort AddressFamilyIpv4 = 2;

        private const uint WiredMetricValue = 5u;

        private const int ErrorFileNotFound = 2;

        private const int ErrorNotFound = 1168;

        private static readonly object lk = new object();

        [StructLayout(LayoutKind.Explicit, Size = 168)]
        private struct MibIpInterfaceRow
        {
            [FieldOffset(0)]
            public ushort Family;

            [FieldOffset(8)]
            public ulong InterfaceLuid;

            [FieldOffset(16)]
            public uint InterfaceIndex;

            [FieldOffset(44)]
            public byte UseAutomaticMetric;

            [FieldOffset(148)]
            public uint Metric;
        }

        [DllImport("iphlpapi.dll")]
        private static extern void InitializeIpInterfaceEntry(ref MibIpInterfaceRow row);

        [DllImport("iphlpapi.dll")]
        private static extern int GetIpInterfaceEntry(ref MibIpInterfaceRow row);

        [DllImport("iphlpapi.dll")]
        private static extern int SetIpInterfaceEntry(ref MibIpInterfaceRow row);

        public static bool RepairedByPavise
        {
            get
            {
                return Settings.LoadStr("LinkMetricReceipt", "").Length > 0;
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
                        if (gatewayAddress != null && gatewayAddress.Address != null && !gatewayAddress.Address.Equals(IPAddress.Any))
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
                    if (probe.WiredIndex > 0)
                    {
                        probe.WiredIndex = -2;
                    }
                    else
                    {
                        probe.WiredIndex = wiredIndexValue;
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
                if (RepairedByPavise)
                {
                    return true;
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
                if (!ApplyIndex(probe.WiredIndex, WiredMetricValue))
                {
                    Logger.Error(() => Lang.T("log.linkmetric.1"));
                    return false;
                }
                Settings.SaveStr("LinkMetricReceipt", probe.WiredIndex.ToString());
                if (Settings.LoadStr("LinkMetricReceipt", "") != probe.WiredIndex.ToString())
                {
                    RestoreIndex(probe.WiredIndex);
                    return false;
                }
                Logger.Success(() => Lang.T("log.linkmetric.2"));
                return true;
            }
        }

        public static bool Restore()
        {
            lock (lk)
            {
                string linkMetricReceiptValue;
                if (!Settings.TryLoadStr("LinkMetricReceipt", out linkMetricReceiptValue))
                {
                    Logger.Warn(() => Lang.T("log.linkmetric.3"));
                    return false;
                }
                if (string.IsNullOrEmpty(linkMetricReceiptValue))
                {
                    return true;
                }
                int result;
                if (int.TryParse(linkMetricReceiptValue, out result) && !RestoreIndex(result))
                {
                    Logger.Warn(() => Lang.T("log.linkmetric.3"));
                    return false;
                }
                Settings.SaveStr("LinkMetricReceipt", "");
                Logger.Success(() => Lang.T("log.linkmetric.4"));
                return true;
            }
        }

        private static int TryGetIpv4Row(int index, out MibIpInterfaceRow row)
        {
            row = default(MibIpInterfaceRow);
            if (index <= 0)
            {
                return ErrorNotFound;
            }
            InitializeIpInterfaceEntry(ref row);
            row.Family = AddressFamilyIpv4;
            row.InterfaceIndex = (uint)index;
            return GetIpInterfaceEntry(ref row);
        }

        private static bool HasInterfaceIndex(int index)
        {
            if (index <= 0)
            {
                return false;
            }
            try
            {
                foreach (NetworkInterface networkInterface in NetworkInterface.GetAllNetworkInterfaces())
                {
                    try
                    {
                        if (networkInterface.GetIPProperties().GetIPv4Properties().Index == index)
                        {
                            return true;
                        }
                    }
                    catch
                    {
                    }
                }
            }
            catch
            {
            }
            return false;
        }

        private static bool ApplyIndex(int index, uint metric)
        {
            try
            {
                MibIpInterfaceRow row;
                if (TryGetIpv4Row(index, out row) != 0)
                {
                    return false;
                }
                MibIpInterfaceRow update = default(MibIpInterfaceRow);
                InitializeIpInterfaceEntry(ref update);
                update.Family = AddressFamilyIpv4;
                update.InterfaceLuid = row.InterfaceLuid;
                update.InterfaceIndex = row.InterfaceIndex;
                update.UseAutomaticMetric = 0;
                update.Metric = metric;
                if (SetIpInterfaceEntry(ref update) != 0)
                {
                    return false;
                }
                MibIpInterfaceRow verify;
                return TryGetIpv4Row(index, out verify) == 0 && verify.UseAutomaticMetric == 0 && verify.Metric == metric;
            }
            catch
            {
                return false;
            }
        }

        private static bool RestoreIndex(int index)
        {
            try
            {
                MibIpInterfaceRow row;
                int status = TryGetIpv4Row(index, out row);
                if (status == ErrorFileNotFound || status == ErrorNotFound)
                {
                    return !HasInterfaceIndex(index);
                }
                if (status != 0)
                {
                    return false;
                }
                if (row.UseAutomaticMetric != 0)
                {
                    return true;
                }
                MibIpInterfaceRow update = default(MibIpInterfaceRow);
                InitializeIpInterfaceEntry(ref update);
                update.Family = AddressFamilyIpv4;
                update.InterfaceLuid = row.InterfaceLuid;
                update.InterfaceIndex = row.InterfaceIndex;
                update.UseAutomaticMetric = 1;
                if (SetIpInterfaceEntry(ref update) != 0)
                {
                    return false;
                }
                MibIpInterfaceRow verify;
                return TryGetIpv4Row(index, out verify) == 0 && verify.UseAutomaticMetric != 0;
            }
            catch
            {
                return false;
            }
        }
    }
}
