using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using Microsoft.Win32;

namespace PaviseApp
{
    internal interface IRetiredNicBackend
    {
        bool AdapterMatches(Guid adapterGuid, string classSubKey);
        string ReadValue(bool tcpScope, string targetKey, string valueName);
        bool WriteValue(bool tcpScope, string targetKey, string valueName, string encodedValue);
        string ReadGlobalUro();
        bool WriteGlobalUro(string encodedValue);
        bool RestartAdapter(Guid adapterGuid);
    }

    internal sealed class RetiredNicLowLatency : RetiredAction
    {
        internal const string PreferenceKey = "NicLowLatencyV1";
        internal const string ReceiptKey = "NicLowLatencyReceiptV1";
        private const string NetClassPath = "SYSTEM\\CurrentControlSet\\Control\\Class\\{4d36e972-e325-11ce-bfc1-08002be10318}";
        private const string TcpInterfacesPath = "SYSTEM\\CurrentControlSet\\Services\\Tcpip\\Parameters\\Interfaces";
        private const string GlobalUroName = "UdpRscOffload";

        private static readonly string[] NdisNames =
        {
            "*InterruptModeration", "*PacketCoalescing", "*RscIPv4", "*RscIPv6", "*UdpRsc", "*LsoV2IPv4", "*LsoV2IPv6",
            "*EEE", "EEE", "AdvancedEEE", "GreenEthernet", "ULPMode"
        };

        private static readonly string[] TcpNames = { "TcpAckFrequency", "TCPNoDelay" };

        internal static readonly RetiredNicLowLatency Instance = new RetiredNicLowLatency();

        private static readonly IRetiredNicBackend DefaultBackend = new WindowsBackend();

#if PAVISE_SELFTEST
        internal static IRetiredNicBackend BackendForTest;
#endif

        private bool restartAdvised;

        private RetiredNicLowLatency() : base(PreferenceKey, "网卡低延迟模式", "Low-latency network adapter mode") { }

        private static IRetiredNicBackend Backend
        {
            get
            {
#if PAVISE_SELFTEST
                if (BackendForTest == null) throw new InvalidOperationException("Unmocked retired NIC backend");
                return BackendForTest;
#else
                return DefaultBackend;
#endif
            }
        }

        internal override bool Slow
        {
            get { return true; }
        }

        internal override bool RequiresRestart
        {
            get { return restartAdvised; }
        }

        internal override bool HasOwnRecord
        {
            get
            {
                string raw;
                return !Settings.TryLoadStr(ReceiptKey, out raw) || !string.IsNullOrEmpty(raw);
            }
        }

        internal override bool AcceptsTarget(string target)
        {
            return false;
        }

        internal override string Read(string target)
        {
            throw new NotSupportedException("the NIC receipt is restored as a whole");
        }

        internal override bool Write(string target, string value)
        {
            throw new NotSupportedException("the NIC receipt is restored as a whole");
        }

        internal override bool DiscardOwnRecord()
        {
            return Settings.SaveStrDurable(ReceiptKey, "");
        }

        private sealed class Item
        {
            internal bool Tcp, Uro;
            internal string Name, Original, Applied;
            internal bool Ndis { get { return !Tcp && !Uro; } }
        }

        internal override RetiredActionRestore.Outcome RestoreOwnRecord(out string reason)
        {
            reason = null;
            string raw;
            if (!Settings.TryLoadStr(ReceiptKey, out raw))
            {
                reason = Logger.Text("回执暂时读不到", "receipt could not be read");
                return RetiredActionRestore.Outcome.Pending;
            }
            if (string.IsNullOrEmpty(raw)) return RetiredActionRestore.Outcome.RecordCleared;
            Guid adapter;
            string slot;
            List<Item> items;
            if (!TryParse(raw, out adapter, out slot, out items))
            {
                reason = Logger.Text("回执格式无效 只清记录", "receipt is invalid; record cleared");
                return DiscardOwnRecord() ? RetiredActionRestore.Outcome.RecordCleared : RetiredActionRestore.Outcome.Pending;
            }
            IRetiredNicBackend backend = Backend;
            if (!backend.AdapterMatches(adapter, slot))
            {
                reason = Logger.Text("回执里的网卡暂时找不到", "the adapter in the receipt was not found");
                return RetiredActionRestore.Outcome.Pending;
            }
            string tcpKey = adapter.ToString("B");
            bool ok = true, wrote = false, ndisTouched = false, tcpWritten = false;
            var settled = new List<Item>();
            foreach (Item item in items)
            {
                if (item.Applied == item.Original) continue;
                string current = ReadItem(backend, item, tcpKey, slot);
                if (current == null) { ok = false; continue; }
                if (current != item.Applied && current != item.Original) continue;
                if (item.Ndis) ndisTouched = true;
                settled.Add(item);
                if (current == item.Original) continue;
                if (!backend.AdapterMatches(adapter, slot) || !WriteItem(backend, item, tcpKey, slot, item.Original)
                    || ReadItem(backend, item, tcpKey, slot) != item.Original)
                {
                    ok = false;
                    continue;
                }
                wrote = true;
                tcpWritten |= item.Tcp;
            }
            if (!ok)
            {
                reason = Logger.Text("部分设置写不回", "some settings could not be written back");
                return RetiredActionRestore.Outcome.Pending;
            }
            if (ndisTouched)
            {
                if (!backend.AdapterMatches(adapter, slot) || !backend.RestartAdapter(adapter) || !backend.AdapterMatches(adapter, slot))
                {
                    reason = Logger.Text("网卡重启失败", "the adapter could not be restarted");
                    return RetiredActionRestore.Outcome.Pending;
                }
                foreach (Item item in settled)
                {
                    if (ReadItem(backend, item, tcpKey, slot) != item.Original)
                    {
                        reason = Logger.Text("网卡重启后复核不一致", "values did not match after the adapter restart");
                        return RetiredActionRestore.Outcome.Pending;
                    }
                }
            }
            if (!DiscardOwnRecord())
            {
                reason = Logger.Text("回执未能清除", "receipt could not be cleared");
                return RetiredActionRestore.Outcome.Pending;
            }
            if (tcpWritten && !ndisTouched) restartAdvised = true;
            return wrote ? RetiredActionRestore.Outcome.Restored : RetiredActionRestore.Outcome.AlreadyOriginal;
        }

        private static string ReadItem(IRetiredNicBackend backend, Item item, string tcpKey, string slot)
        {
            return item.Uro ? backend.ReadGlobalUro() : backend.ReadValue(item.Tcp, item.Tcp ? tcpKey : slot, item.Name);
        }

        private static bool WriteItem(IRetiredNicBackend backend, Item item, string tcpKey, string slot, string value)
        {
            return item.Uro ? backend.WriteGlobalUro(value) : backend.WriteValue(item.Tcp, item.Tcp ? tcpKey : slot, item.Name, value);
        }

        private static bool IsClassSlot(string slot)
        {
            if (slot == null || slot.Length != 4) return false;
            foreach (char c in slot) if (c < '0' || c > '9') return false;
            return true;
        }

        private static bool IsOwnedValue(bool tcp, bool uro, string name, string original, string applied)
        {
            if (uro)
                return name == GlobalUroName && (original == "s:enabled" || original == "s:disabled") && applied == "s:disabled";
            if (Array.IndexOf(tcp ? TcpNames : NdisNames, name) < 0) return false;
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

        private static bool TryParse(string raw, out Guid adapter, out string slot, out List<Item> items)
        {
            adapter = Guid.Empty;
            slot = null;
            items = new List<Item>();
            if (raw.Length > 131072) return false;
            string[] parts = raw.Split('|');
            if (parts.Length != 4 || (parts[0] != "v1" && parts[0] != "pending-v1")
                || !Guid.TryParseExact(parts[1], "D", out adapter) || adapter == Guid.Empty || !IsClassSlot(parts[2])) return false;
            slot = parts[2];
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string entry in parts[3].Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string[] fields = entry.Split(',');
                string name, original, applied;
                if (fields.Length != 4 || (fields[0] != "tcp" && fields[0] != "ndis" && fields[0] != "uro")
                    || !FromBase64(fields[1], out name) || string.IsNullOrEmpty(name)
                    || !FromBase64(fields[2], out original) || string.IsNullOrEmpty(original)
                    || !FromBase64(fields[3], out applied) || string.IsNullOrEmpty(applied)) return false;
                bool tcp = fields[0] == "tcp", uro = fields[0] == "uro";
                if (!names.Add(name) || !IsOwnedValue(tcp, uro, name, original, applied)) return false;
                items.Add(new Item { Tcp = tcp, Uro = uro, Name = name, Original = original, Applied = applied });
            }
            return items.Count > 0;
        }

        private static bool FromBase64(string text, out string value)
        {
            value = null;
            try
            {
                value = Encoding.UTF8.GetString(Convert.FromBase64String(text));
                return true;
            }
            catch (FormatException)
            {
                return false;
            }
        }

        private sealed class WindowsBackend : IRetiredNicBackend
        {
            private const string RestartScript = @"
$ErrorActionPreference = 'Stop'
$guid = [guid]$env:PAVISE_NIC_GUID
$adapter = @(Get-NetAdapter -Physical -ErrorAction Stop | Where-Object { [guid]$_.InterfaceGuid -eq $guid })
if ($adapter.Count -ne 1) { throw 'Physical adapter not found or ambiguous' }
Restart-NetAdapter -InputObject $adapter[0] -Confirm:$false -ErrorAction Stop | Out-Null
'NIC_OK'
";

            public bool AdapterMatches(Guid adapterGuid, string classSubKey)
            {
                if (!IsClassSlot(classSubKey) || adapterGuid == Guid.Empty) return false;
                try
                {
                    using (RegistryKey machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
                    using (RegistryKey instance = machine.OpenSubKey(NetClassPath + "\\" + classSubKey))
                    {
                        Guid actual;
                        return instance != null && Guid.TryParse(instance.GetValue("NetCfgInstanceId") as string, out actual)
                            && actual == adapterGuid && instance.GetValue("Characteristics") is int
                            && ((int)instance.GetValue("Characteristics") & 4) != 0;
                    }
                }
                catch { return false; }
            }

            public string ReadValue(bool tcpScope, string targetKey, string valueName)
            {
                try
                {
                    using (RegistryKey machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
                    using (RegistryKey key = machine.OpenSubKey((tcpScope ? TcpInterfacesPath : NetClassPath) + "\\" + targetKey))
                    {
                        if (key == null) return null;
                        object value = key.GetValue(valueName);
                        if (value == null) return "absent";
                        RegistryValueKind kind = key.GetValueKind(valueName);
                        if (kind == RegistryValueKind.DWord && value is int) return "d:" + ((int)value).ToString(CultureInfo.InvariantCulture);
                        if (kind == RegistryValueKind.String && value is string) return "s:" + (string)value;
                        return null;
                    }
                }
                catch { return null; }
            }

            public bool WriteValue(bool tcpScope, string targetKey, string valueName, string encodedValue)
            {
                try
                {
                    using (RegistryKey machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
                    using (RegistryKey key = machine.OpenSubKey((tcpScope ? TcpInterfacesPath : NetClassPath) + "\\" + targetKey, true))
                    {
                        if (key == null) return false;
                        if (encodedValue == "absent") key.DeleteValue(valueName, false);
                        else if (encodedValue.StartsWith("d:", StringComparison.Ordinal))
                            key.SetValue(valueName, int.Parse(encodedValue.Substring(2), CultureInfo.InvariantCulture), RegistryValueKind.DWord);
                        else if (encodedValue.StartsWith("s:", StringComparison.Ordinal))
                            key.SetValue(valueName, encodedValue.Substring(2), RegistryValueKind.String);
                        else return false;
                        key.Flush();
                        return true;
                    }
                }
                catch { return false; }
            }

            public string ReadGlobalUro()
            {
                string stdout;
                if (!RunNetsh("int udp dump", out stdout)) return null;
                foreach (string rawLine in stdout.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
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
                string stdout;
                return state != null && RunNetsh("int udp set global uro=" + state, out stdout);
            }

            private static bool RunNetsh(string arguments, out string stdout)
            {
                stdout = "";
                try
                {
                    string netsh = Path.Combine(Environment.SystemDirectory, "netsh.exe");
                    if (!File.Exists(netsh)) return false;
                    var start = new ProcessStartInfo
                    {
                        FileName = netsh,
                        Arguments = arguments,
                        UseShellExecute = false,
                        CreateNoWindow = true,
                        WindowStyle = ProcessWindowStyle.Hidden,
                        RedirectStandardOutput = true,
                        RedirectStandardError = true
                    };
                    using (Process process = Process.Start(start))
                    {
                        if (process == null) return false;
                        var output = process.StandardOutput.ReadToEndAsync();
                        var error = process.StandardError.ReadToEndAsync();
                        if (!process.WaitForExit(8000))
                        {
                            try { process.Kill(); } catch { }
                            return false;
                        }
                        process.WaitForExit();
                        stdout = output.Result ?? "";
                        string ignored = error.Result;
                        return process.ExitCode == 0;
                    }
                }
                catch { return false; }
            }

            public bool RestartAdapter(Guid adapterGuid)
            {
                try
                {
                    var environment = new Dictionary<string, string> { { "PAVISE_NIC_GUID", adapterGuid.ToString("D") } };
                    string stdout;
                    return PsRunner.Run(RestartScript, "retired-nic-restart", 20000, environment, out stdout)
                        && string.Equals((stdout ?? "").Trim(), "NIC_OK", StringComparison.Ordinal);
                }
                catch { return false; }
            }
        }
    }
}
