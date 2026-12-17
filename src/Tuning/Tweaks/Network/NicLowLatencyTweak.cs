using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;

namespace PaviseApp
{
    internal interface INicLowLatencyBackend
    {
        bool TryFindGamingAdapter(out Guid adapterGuid, out string classSubKey);
        bool AdapterMatches(Guid adapterGuid, string classSubKey);
        bool DriverSupportsNdisParam(string classSubKey, string paramName);
        string ReadValue(bool tcpScope, string targetKey, string valueName);
        bool WriteValue(bool tcpScope, string targetKey, string valueName, string encodedValue);
        string ReadGlobalUro();
        bool WriteGlobalUro(string encodedValue);
        bool RestartAdapter(Guid adapterGuid);
    }

    // 网卡硬件与协议栈反攒包直通：关闭活跃物理网卡的 RSC/包合并/中断节流/LSO/EEE 节能以太网，并在接口层启用立即 ACK 与禁用 Nagle
    internal static class NicLowLatencyTweak
    {
        internal const string PreferenceKey = "NicLowLatencyV1";
        internal const string ReceiptKey = "NicLowLatencyReceiptV1";
        internal const string NetClassPath = "SYSTEM\\CurrentControlSet\\Control\\Class\\{4d36e972-e325-11ce-bfc1-08002be10318}";
        internal const string TcpInterfacesPath = "SYSTEM\\CurrentControlSet\\Services\\Tcpip\\Parameters\\Interfaces";

        internal const string GlobalUroName = "UdpRscOffload";

        private static readonly string[] NdisZeroCandidates = new string[]
        {
            "*InterruptModeration",
            "*PacketCoalescing",
            "*RscIPv4",
            "*RscIPv6",
            "*UdpRsc",
            "*LsoV2IPv4",
            "*LsoV2IPv6",
            "*EEE",
            "EEE",
            "AdvancedEEE",
            "GreenEthernet",
            "ULPMode"
        };

        private static readonly string[] TcpOneCandidates = new string[]
        {
            "TcpAckFrequency",
            "TCPNoDelay"
        };

        private static readonly object sync = new object();

#if PAVISE_SELFTEST
        internal static INicLowLatencyBackend BackendForTest;
#endif
        private static readonly INicLowLatencyBackend DefaultBackend = new WindowsNicLowLatencyBackend();

        private static INicLowLatencyBackend Backend
        {
            get
            {
#if PAVISE_SELFTEST
                if (BackendForTest == null) throw new InvalidOperationException("Unmocked NIC low-latency backend");
                return BackendForTest;
#else
                return DefaultBackend;
#endif
            }
        }

        internal sealed class ReceiptItem
        {
            internal bool TcpScope;
            internal bool UdpGlobalScope;
            internal string Name;
            internal string Original;
            internal string Applied;
        }

        private static bool IsClassSlot(string slot)
        {
            if (slot == null || slot.Length != 4) return false;
            foreach (char c in slot) if (c < '0' || c > '9') return false;
            return true;
        }

        private static bool IsOwnedValue(bool tcp, bool udpGlobal, string name, string original, string applied)
        {
            if (udpGlobal)
                return name == GlobalUroName && (original == "s:enabled" || original == "s:disabled") && applied == "s:disabled";
            if (Array.IndexOf(tcp ? TcpOneCandidates : NdisZeroCandidates, name) < 0) return false;
            bool dword = original.StartsWith("d:", StringComparison.Ordinal);
            if (dword)
            {
                int value;
                if (!int.TryParse(original.Substring(2), NumberStyles.Integer, CultureInfo.InvariantCulture, out value)
                    || original != "d:" + value.ToString(CultureInfo.InvariantCulture)) return false;
            }
            else if (original != "absent" && (!original.StartsWith("s:", StringComparison.Ordinal) || original.IndexOf('\0') >= 0)) return false;
            return applied == (tcp ? "d:1" : dword ? "d:0" : "s:0");
        }

        internal sealed class Receipt
        {
            internal Guid AdapterGuid;
            internal string ClassSubKey;
            internal bool Pending;
            internal readonly List<ReceiptItem> Items = new List<ReceiptItem>();

            internal string Encode()
            {
                var sb = new StringBuilder();
                sb.Append(Pending ? "pending-v1|" : "v1|").Append(AdapterGuid.ToString("D")).Append('|').Append(ClassSubKey ?? "").Append('|');
                for (int i = 0; i < Items.Count; i++)
                {
                    if (i > 0) sb.Append(';');
                    ReceiptItem item = Items[i];
                    string scope = item.UdpGlobalScope ? "uro" : item.TcpScope ? "tcp" : "ndis";
                    sb.Append(scope).Append(',')
                      .Append(ToB64(item.Name)).Append(',')
                      .Append(ToB64(item.Original)).Append(',')
                      .Append(ToB64(item.Applied));
                }
                return sb.ToString();
            }

            internal static bool TryParse(string raw, out Receipt receipt)
            {
                receipt = null;
                if (string.IsNullOrEmpty(raw) || raw.Length > 131072) return false;
                string[] parts = raw.Split('|');
                Guid guid;
                if (parts.Length != 4 || (parts[0] != "v1" && parts[0] != "pending-v1")
                    || !Guid.TryParseExact(parts[1], "D", out guid) || guid == Guid.Empty)
                    return false;
                if (!IsClassSlot(parts[2])) return false;
                var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var parsed = new Receipt { AdapterGuid = guid, ClassSubKey = parts[2], Pending = parts[0] == "pending-v1" };
                if (parts[3].Length > 0)
                {
                    string[] entries = parts[3].Split(';');
                    foreach (string entry in entries)
                    {
                        string[] fields = entry.Split(',');
                        string name, orig, applied;
                        if (fields.Length != 4 || (fields[0] != "tcp" && fields[0] != "ndis" && fields[0] != "uro")
                            || !FromB64(fields[1], out name) || string.IsNullOrEmpty(name)
                            || !FromB64(fields[2], out orig) || string.IsNullOrEmpty(orig)
                            || !FromB64(fields[3], out applied) || string.IsNullOrEmpty(applied))
                            return false;
                        bool tcp = fields[0] == "tcp";
                        bool uro = fields[0] == "uro";
                        if (!names.Add(name) || !IsOwnedValue(tcp, uro, name, orig, applied)) return false;
                        parsed.Items.Add(new ReceiptItem
                        {
                            TcpScope = tcp,
                            UdpGlobalScope = uro,
                            Name = name,
                            Original = orig,
                            Applied = applied
                        });
                    }
                }
                if (parsed.Items.Count == 0) return false;
                receipt = parsed;
                return true;
            }
        }

        public static bool HasResidue
        {
            get
            {
                string raw;
                return !Settings.TryLoadStr(ReceiptKey, out raw) || !string.IsNullOrEmpty(raw);
            }
        }

        public static bool OwnsState
        {
            get { return Settings.LoadStr(ReceiptKey, "").Length > 0; }
        }

        internal static bool RestorePending
        {
            get
            {
                string raw;
                Receipt receipt;
                return !Settings.TryLoadStr(ReceiptKey, out raw)
                    || (!string.IsNullOrEmpty(raw) && (!Receipt.TryParse(raw, out receipt) || receipt.Pending));
            }
        }

        public static bool Supported()
        {
            try
            {
                Guid guid;
                string subKey;
                return Backend.TryFindGamingAdapter(out guid, out subKey);
            }
            catch
            {
                return false;
            }
        }

        public static bool Apply(bool allowAdapterRestart = true)
        {
            lock (sync)
            {
                string existingRaw;
                if (!Settings.TryLoadStr(ReceiptKey, out existingRaw)) return false;
                if (!string.IsNullOrEmpty(existingRaw))
                {
                    Receipt existing;
                    if (!Receipt.TryParse(existingRaw, out existing))
                    {
                        Logger.Error(Logger.Text("网卡低延迟回执损坏，已保留记录并停止新写入", "NIC low-latency receipt damaged; record retained and apply aborted"));
                        return false;
                    }
                    // 不覆盖局外修改，也不把旧网卡的回执转移给另一块设备。
                    Guid currentId;
                    string currentSlot;
                    return !existing.Pending && Backend.TryFindGamingAdapter(out currentId, out currentSlot) && currentId == existing.AdapterGuid
                        && currentSlot == existing.ClassSubKey && VerifyReceiptApplied(existing);
                }

                Guid adapterGuid;
                string classSubKey;
                INicLowLatencyBackend backend = Backend;
                if (!backend.TryFindGamingAdapter(out adapterGuid, out classSubKey)
                    || adapterGuid == Guid.Empty || !IsClassSlot(classSubKey) || !backend.AdapterMatches(adapterGuid, classSubKey))
                {
                    Logger.Info(Logger.Text("网卡低延迟直通：未找到唯一活跃物理默认网关网卡", "NIC low-latency direct: no unique active physical default-gateway adapter found"));
                    return false;
                }

                string tcpKey = adapterGuid.ToString("B");
                var plan = new Receipt { AdapterGuid = adapterGuid, ClassSubKey = classSubKey ?? "" };

                foreach (string tcpName in TcpOneCandidates)
                {
                    string current = backend.ReadValue(true, tcpKey, tcpName);
                    if (current == null) return false;
                    plan.Items.Add(new ReceiptItem { TcpScope = true, Name = tcpName, Original = current, Applied = "d:1" });
                }

                if (!string.IsNullOrEmpty(classSubKey))
                {
                    foreach (string ndisName in NdisZeroCandidates)
                    {
                        string current = backend.ReadValue(false, classSubKey, ndisName);
                        if (current == null) continue;
                        if (current == "absent" && !backend.DriverSupportsNdisParam(classSubKey, ndisName)) continue;
                        string wanted = current.StartsWith("d:", StringComparison.Ordinal) ? "d:0" : "s:0";
                        plan.Items.Add(new ReceiptItem { TcpScope = false, Name = ndisName, Original = current, Applied = wanted });
                    }
                }

                // Win11 全局 UDP 接收段合并（URO）同步关闭，不支持的老系统自动跳过
                string globalUro = backend.ReadGlobalUro();
                if (globalUro == "s:enabled" || globalUro == "s:disabled")
                {
                    plan.Items.Add(new ReceiptItem
                    {
                        UdpGlobalScope = true,
                        Name = GlobalUroName,
                        Original = globalUro,
                        Applied = "s:disabled"
                    });
                }

                if (plan.Items.Count == 0) return false;
                bool anyChange = false;
                foreach (ReceiptItem item in plan.Items)
                {
                    if (item.Original != item.Applied) { anyChange = true; break; }
                }
                if (!anyChange) return true;

                // 写入任何系统键值前先持久化原值回执
                plan.Pending = true;
                string encoded = plan.Encode();
                Receipt decoded;
                if (!Receipt.TryParse(encoded, out decoded) || !Settings.SaveStrDurable(ReceiptKey, encoded))
                {
                    Logger.Error(Logger.Text("无法保存网卡恢复记录，已取消写入", "Could not save the NIC restore record. Write cancelled."));
                    return false;
                }

                bool ndisChanged = false;
                bool allOk = true;
                foreach (ReceiptItem item in plan.Items)
                {
                    if (item.Original == item.Applied) continue;
                    if (!backend.AdapterMatches(adapterGuid, classSubKey)
                        || ReadItem(backend, item, tcpKey, plan.ClassSubKey) != item.Original
                        || !WriteItem(backend, item, tcpKey, plan.ClassSubKey, item.Applied)
                        || ReadItem(backend, item, tcpKey, plan.ClassSubKey) != item.Applied)
                    {
                        allOk = false;
                        break;
                    }
                    if (!item.TcpScope && !item.UdpGlobalScope) ndisChanged = true;
                }

                bool restart = allOk && ndisChanged && allowAdapterRestart;
                if (restart && (!backend.AdapterMatches(adapterGuid, classSubKey) || !backend.RestartAdapter(adapterGuid)))
                    allOk = false;
                plan.Pending = false;
                if (!allOk || !VerifyReceiptApplied(plan) || !Settings.SaveStrDurable(ReceiptKey, plan.Encode()))
                {
                    bool recovered = RestoreCore(plan, restart) && Settings.SaveStrDurable(ReceiptKey, "");
                    Logger.Warn(recovered
                        ? Logger.Text("网卡低延迟设置失败，已按记录回滚", "NIC settings failed and were rolled back")
                        : Logger.Text("网卡低延迟设置失败，恢复未完成，已保留记录", "NIC settings failed. Restore incomplete. Receipt retained."));
                    return false;
                }

                Logger.Success(Logger.Format("网卡低延迟直通已应用：接口={0} 调整项={1}", "NIC low-latency direct applied: adapter={0} items={1}",
                    adapterGuid.ToString("B"), plan.Items.Count));
                return true;
            }
        }

        public static bool Restore(bool allowAdapterRestart = true)
        {
            lock (sync)
            {
                string raw;
                if (!Settings.TryLoadStr(ReceiptKey, out raw)) return false;
                if (string.IsNullOrEmpty(raw)) return true;
                Receipt receipt;
                if (!Receipt.TryParse(raw, out receipt))
                {
                    Logger.Warn(Logger.Text("网卡低延迟恢复记录格式无效，保留原记录", "Invalid NIC restore record. Original record retained."));
                    return false;
                }
                if (!receipt.Pending)
                {
                    receipt.Pending = true;
                    if (!Settings.SaveStrDurable(ReceiptKey, receipt.Encode())) return false;
                }
                if (!RestoreCore(receipt, allowAdapterRestart)) return false;
                if (!Settings.SaveStrDurable(ReceiptKey, "")) return false;
                Logger.Success(Logger.Format("网卡低延迟直通已按回执恢复：接口={0}", "NIC low-latency direct restored from receipt: adapter={0}",
                    receipt.AdapterGuid.ToString("B")));
                return true;
            }
        }

        private static string ReadItem(INicLowLatencyBackend backend, ReceiptItem item, string tcpKey, string classSubKey)
        {
            return item.UdpGlobalScope ? backend.ReadGlobalUro() : backend.ReadValue(item.TcpScope, item.TcpScope ? tcpKey : classSubKey, item.Name);
        }

        private static bool WriteItem(INicLowLatencyBackend backend, ReceiptItem item, string tcpKey, string classSubKey, string value)
        {
            return item.UdpGlobalScope ? backend.WriteGlobalUro(value) : backend.WriteValue(item.TcpScope, item.TcpScope ? tcpKey : classSubKey, item.Name, value);
        }

        private static bool VerifyReceiptApplied(Receipt receipt)
        {
            INicLowLatencyBackend backend = Backend;
            if (!backend.AdapterMatches(receipt.AdapterGuid, receipt.ClassSubKey)) return false;
            string tcpKey = receipt.AdapterGuid.ToString("B");
            foreach (ReceiptItem item in receipt.Items)
            {
                if (ReadItem(backend, item, tcpKey, receipt.ClassSubKey) != item.Applied) return false;
            }
            return true;
        }

        private static bool RestoreCore(Receipt receipt, bool allowAdapterRestart)
        {
            INicLowLatencyBackend backend = Backend;
            if (!backend.AdapterMatches(receipt.AdapterGuid, receipt.ClassSubKey)) return false;
            string tcpKey = receipt.AdapterGuid.ToString("B");
            bool ndisTouched = false;
            bool ok = true;
            var restored = new List<ReceiptItem>();
            foreach (ReceiptItem item in receipt.Items)
            {
                if (item.Applied == item.Original) continue;
                string current = ReadItem(backend, item, tcpKey, receipt.ClassSubKey);
                if (current == null) { ok = false; continue; }
                // 若外部已改写为不同于本方写入值的设置 保留外部更改不强行覆盖
                if (current != item.Applied && current != item.Original) continue;
                // 已写回但重载失败时，下次恢复仍需重试重载。
                if (!item.TcpScope && !item.UdpGlobalScope) ndisTouched = true;
                restored.Add(item);
                if (current == item.Original) continue;
                if (!backend.AdapterMatches(receipt.AdapterGuid, receipt.ClassSubKey)
                    || !WriteItem(backend, item, tcpKey, receipt.ClassSubKey, item.Original)
                    || ReadItem(backend, item, tcpKey, receipt.ClassSubKey) != item.Original)
                {
                    ok = false;
                    continue;
                }
            }
            if (ok && ndisTouched && allowAdapterRestart)
            {
                if (!backend.AdapterMatches(receipt.AdapterGuid, receipt.ClassSubKey)
                    || !backend.RestartAdapter(receipt.AdapterGuid)
                    || !backend.AdapterMatches(receipt.AdapterGuid, receipt.ClassSubKey)) return false;
                foreach (ReceiptItem item in restored)
                {
                    if (ReadItem(backend, item, tcpKey, receipt.ClassSubKey) != item.Original) return false;
                }
            }
            return ok;
        }

        private static string ToB64(string text)
        {
            return Convert.ToBase64String(Encoding.UTF8.GetBytes(text ?? ""));
        }

        private static bool FromB64(string b64, out string text)
        {
            text = null;
            try
            {
                text = Encoding.UTF8.GetString(Convert.FromBase64String(b64));
                return true;
            }
            catch
            {
                return false;
            }
        }

        private sealed class WindowsNicLowLatencyBackend : INicLowLatencyBackend
        {
            [DllImport("iphlpapi.dll")]
            private static extern int GetBestInterface(uint destAddr, out uint bestIfIndex);

            private const string RestartScript = @"
$ErrorActionPreference = 'Stop'
$guid = [guid]$env:PAVISE_NIC_GUID
$adapter = @(Get-NetAdapter -Physical -ErrorAction Stop | Where-Object { [guid]$_.InterfaceGuid -eq $guid })
if ($adapter.Count -ne 1) { throw 'Physical adapter not found or ambiguous' }
Restart-NetAdapter -InputObject $adapter[0] -Confirm:$false -ErrorAction Stop | Out-Null
'NIC_OK'
";

            public bool TryFindGamingAdapter(out Guid adapterGuid, out string classSubKey)
            {
                adapterGuid = Guid.Empty;
                classSubKey = null;
                int bestIndex = -1;
                try
                {
                    uint idx;
                    if (GetBestInterface(134744072u, out idx) == 0) bestIndex = (int)idx;
                }
                catch { }

                Guid candidate = Guid.Empty;
                int gatewayMatches = 0;
                foreach (NetworkInterface ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != OperationalStatus.Up) continue;
                    NetworkInterfaceType t = ni.NetworkInterfaceType;
                    if (t == NetworkInterfaceType.Loopback || t == NetworkInterfaceType.Tunnel || t == NetworkInterfaceType.Ppp)
                        continue;
                    Guid parsed;
                    if (!Guid.TryParse(ni.Id, out parsed) || parsed == Guid.Empty) continue;
                    int ifIndex = -1;
                    bool hasV4Gateway = false;
                    try
                    {
                        IPInterfaceProperties props = ni.GetIPProperties();
                        foreach (GatewayIPAddressInformation gw in props.GatewayAddresses)
                        {
                            if (gw != null && gw.Address != null && gw.Address.AddressFamily == AddressFamily.InterNetwork
                                && !gw.Address.Equals(IPAddress.Any))
                            {
                                hasV4Gateway = true;
                                break;
                            }
                        }
                        ifIndex = props.GetIPv4Properties().Index;
                    }
                    catch { }
                    if (!hasV4Gateway) continue;
                    string foundSubKey = FindNdisClassSubKey(parsed);
                    // 仅接受在物理网卡类下有真实 NDIS 驱动实例的接口，排除虚拟网桥和 VPN 虚拟适配器
                    if (string.IsNullOrEmpty(foundSubKey)) continue;
                    if (bestIndex > 0 && ifIndex == bestIndex)
                    {
                        adapterGuid = parsed;
                        classSubKey = foundSubKey;
                        return true;
                    }
                    candidate = parsed;
                    classSubKey = foundSubKey;
                    gatewayMatches++;
                }

                if (bestIndex <= 0 && gatewayMatches == 1 && candidate != Guid.Empty)
                {
                    adapterGuid = candidate;
                    return true;
                }
                classSubKey = null;
                return false;
            }

            private static string FindNdisClassSubKey(Guid adapterGuid)
            {
                string target = adapterGuid.ToString("B");
                try
                {
                    using (RegistryKey machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
                    using (RegistryKey netClass = machine.OpenSubKey(NetClassPath))
                    {
                        if (netClass == null) return null;
                        foreach (string sub in netClass.GetSubKeyNames())
                        {
                            if (!IsClassSlot(sub)) continue;
                            using (RegistryKey inst = netClass.OpenSubKey(sub))
                            {
                                if (inst == null) continue;
                                string cfgId = inst.GetValue("NetCfgInstanceId") as string;
                                if (!string.Equals(cfgId, target, StringComparison.OrdinalIgnoreCase)) continue;
                                int characteristics = inst.GetValue("Characteristics") is int ? (int)inst.GetValue("Characteristics") : 0;
                                // NCF_PHYSICAL = 0x4 过滤纯虚拟网卡
                                if ((characteristics & 0x4) == 0) return null;
                                return sub;
                            }
                        }
                    }
                }
                catch { }
                return null;
            }

            public bool AdapterMatches(Guid adapterGuid, string classSubKey)
            {
                if (!IsClassSlot(classSubKey) || adapterGuid == Guid.Empty) return false;
                try
                {
                    using (RegistryKey machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
                    using (RegistryKey inst = machine.OpenSubKey(NetClassPath + "\\" + classSubKey))
                    {
                        Guid actual;
                        return inst != null && Guid.TryParse(inst.GetValue("NetCfgInstanceId") as string, out actual)
                            && actual == adapterGuid && inst.GetValue("Characteristics") is int
                            && ((int)inst.GetValue("Characteristics") & 4) != 0;
                    }
                }
                catch { return false; }
            }

            public bool DriverSupportsNdisParam(string classSubKey, string paramName)
            {
                if (string.IsNullOrEmpty(classSubKey) || string.IsNullOrEmpty(paramName)) return false;
                try
                {
                    using (RegistryKey machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
                    using (RegistryKey paramKey = machine.OpenSubKey(NetClassPath + "\\" + classSubKey + "\\Ndi\\params\\" + paramName))
                    {
                        return paramKey != null;
                    }
                }
                catch
                {
                    return false;
                }
            }

            public string ReadValue(bool tcpScope, string targetKey, string valueName)
            {
                string path = (tcpScope ? TcpInterfacesPath : NetClassPath) + "\\" + targetKey;
                try
                {
                    using (RegistryKey machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
                    using (RegistryKey key = machine.OpenSubKey(path))
                    {
                        if (key == null) return null;
                        object val = key.GetValue(valueName);
                        if (val == null) return "absent";
                        RegistryValueKind kind = key.GetValueKind(valueName);
                        if (kind == RegistryValueKind.DWord && val is int)
                            return "d:" + ((int)val).ToString(CultureInfo.InvariantCulture);
                        if (kind == RegistryValueKind.String && val is string)
                            return "s:" + (string)val;
                        return null;
                    }
                }
                catch
                {
                    return null;
                }
            }

            public bool WriteValue(bool tcpScope, string targetKey, string valueName, string encodedValue)
            {
                string path = (tcpScope ? TcpInterfacesPath : NetClassPath) + "\\" + targetKey;
                try
                {
                    using (RegistryKey machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
                    using (RegistryKey key = machine.OpenSubKey(path, true))
                    {
                        if (key == null) return false;
                        if (encodedValue == "absent")
                        {
                            key.DeleteValue(valueName, false);
                        }
                        else if (encodedValue.StartsWith("d:", StringComparison.Ordinal))
                        {
                            int dword = int.Parse(encodedValue.Substring(2), CultureInfo.InvariantCulture);
                            key.SetValue(valueName, dword, RegistryValueKind.DWord);
                        }
                        else if (encodedValue.StartsWith("s:", StringComparison.Ordinal))
                        {
                            key.SetValue(valueName, encodedValue.Substring(2), RegistryValueKind.String);
                        }
                        else
                        {
                            return false;
                        }
                        key.Flush();
                        return true;
                    }
                }
                catch
                {
                    return false;
                }
            }

            public string ReadGlobalUro()
            {
                string stdout;
                if (!RunNetsh("int udp dump", out stdout)) return null;
                foreach (string rawLine in (stdout ?? "").Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    string line = rawLine.Trim();
                    if (!line.StartsWith("set global", StringComparison.OrdinalIgnoreCase)) continue;
                    if (line.IndexOf("uro=enabled", StringComparison.OrdinalIgnoreCase) >= 0) return "s:enabled";
                    if (line.IndexOf("uro=disabled", StringComparison.OrdinalIgnoreCase) >= 0) return "s:disabled";
                }
                return "unsupported";
            }

            public bool WriteGlobalUro(string encodedValue)
            {
                string state = encodedValue == "s:disabled" ? "disabled" : encodedValue == "s:enabled" ? "enabled" : null;
                if (state == null) return false;
                string stdout;
                return RunNetsh("int udp set global uro=" + state, out stdout);
            }

            private static bool RunNetsh(string arguments, out string stdout)
            {
                stdout = "";
                try
                {
                    string netsh = Path.Combine(Environment.SystemDirectory, "netsh.exe");
                    if (!File.Exists(netsh)) return false;
                    var psi = new ProcessStartInfo
                    {
                        FileName = netsh,
                        Arguments = arguments,
                        UseShellExecute = false,
                        CreateNoWindow = true,
                        WindowStyle = ProcessWindowStyle.Hidden,
                        RedirectStandardOutput = true,
                        RedirectStandardError = true
                    };
                    using (Process p = Process.Start(psi))
                    {
                        if (p == null) return false;
                        var outTask = p.StandardOutput.ReadToEndAsync();
                        var errTask = p.StandardError.ReadToEndAsync();
                        if (!p.WaitForExit(8000))
                        {
                            try { p.Kill(); } catch { }
                            return false;
                        }
                        p.WaitForExit();
                        stdout = outTask.Result ?? "";
                        string ignoredErr = errTask.Result;
                        return p.ExitCode == 0;
                    }
                }
                catch
                {
                    return false;
                }
            }

            public bool RestartAdapter(Guid adapterGuid)
            {
                try
                {
                    var env = new Dictionary<string, string> { { "PAVISE_NIC_GUID", adapterGuid.ToString("D") } };
                    string stdout;
                    return PsRunner.Run(RestartScript, "nic-low-latency-restart", 20000, env, out stdout)
                        && string.Equals((stdout ?? "").Trim(), "NIC_OK", StringComparison.Ordinal);
                }
                catch
                {
                    return false;
                }
            }
        }
    }
}
