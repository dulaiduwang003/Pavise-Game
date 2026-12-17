using System;
using System.Collections.Generic;

namespace PaviseApp
{
    internal sealed class GpuDriverBinding
    {
        internal readonly string InstanceId, SoftwareKey;
        internal GpuDriverBinding(string instanceId, string softwareKey)
        { InstanceId = instanceId; SoftwareKey = softwareKey; }
    }

    // 将当前显示实例映射到各自设备的驱动键 型号编号不能充当设备身份
    internal static class GpuInventoryDiscovery
    {
        internal const string DisplayClass = "{4d36e968-e325-11ce-bfc1-08002be10318}";

        internal static bool TrySoftwareKey(string driver, out string softwareKey)
        {
            softwareKey = null;
            string prefix = DisplayClass + "\\";
            if (driver == null || driver.Length != prefix.Length + 4
                || !driver.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return false;
            for (int i = prefix.Length; i < driver.Length; i++)
                if (driver[i] < '0' || driver[i] > '9') return false;
            softwareKey = driver.Substring(prefix.Length);
            return true;
        }

        internal static bool TryMapPresent(IEnumerable<string> instances,
            Func<string, string> readDriver, out GpuDriverBinding[] bindings)
        {
            bindings = new GpuDriverBinding[0];
            if (instances == null || readDriver == null) return false;
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var mapped = new List<GpuDriverBinding>();
            try
            {
                foreach (string instance in instances)
                {
                    if (string.IsNullOrEmpty(instance) || instance.Length > 4096) return false;
                    // 软件 远程及根枚举显示设备不是功耗与频率控制所需的物理 PCI 目标

                    if (!instance.StartsWith("PCI\\", StringComparison.OrdinalIgnoreCase)) continue;
                    int separator = instance.IndexOf('\\', 4);
                    if (separator <= 4 || separator == instance.Length - 1 || PciModelKey(instance) == null) return false;
                    if (!seen.Add(instance)) continue;
                    string softwareKey;
                    if (!TrySoftwareKey(readDriver(instance), out softwareKey)) return false;
                    mapped.Add(new GpuDriverBinding(instance, softwareKey));
                }
            }
            catch { return false; }
            bindings = mapped.ToArray();
            return true;
        }

        internal static bool MatchesInstance(string instance, string matchingDeviceId)
        {
            string first = PciModelKey(instance), second = PciModelKey(matchingDeviceId);
            return first != null && second != null && first == second;
        }

        // 更新驱动时软件键可能被重新分配。只读取当前实例，两次核对绑定，
        // 不从历史安装中按型号查找，也不拿已修改的设备显示名代替驱动名。
        internal static bool TryReadInstalledDriver(GpuDriverBinding binding, Func<string, string> readKey,
            Func<string, string> readMatch, Func<string, string> readDescription, out string hardwareId, out string name)
        {
            hardwareId = name = null;
            string id = binding.InstanceId;
            string key;
            if (!TrySoftwareKey(readKey(id), out key) || key != binding.SoftwareKey) return false;
            string match = readMatch(id);
            if (!MatchesInstance(id, match)) return false;
            string description = readDescription(id);
            if (string.IsNullOrWhiteSpace(description) || !TrySoftwareKey(readKey(id), out key)
                || key != binding.SoftwareKey) return false;
            hardwareId = match;
            name = description.Trim();
            return true;
        }

        private static string PciModelKey(string value)
        {
            if (value == null || !value.StartsWith("PCI\\", StringComparison.OrdinalIgnoreCase)) return null;
            int end = value.IndexOf('\\', 4);
            string hardware = end < 0 ? value.Substring(4) : value.Substring(4, end - 4);
            string vendor = HexPart(hardware, "VEN_"), device = HexPart(hardware, "DEV_");
            return vendor == null || device == null ? null : vendor + ":" + device;
        }

        private static string HexPart(string hardware, string prefix)
        {
            int offset = hardware.IndexOf(prefix, StringComparison.OrdinalIgnoreCase);
            if (offset < 0 || (offset > 0 && hardware[offset - 1] != '&')) return null;
            int start = offset + prefix.Length;
            if (start + 4 > hardware.Length || (start + 4 < hardware.Length && hardware[start + 4] != '&')) return null;
            for (int i = start; i < start + 4; i++)
            {
                char c = hardware[i];
                if (!((c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F'))) return null;
            }
            return hardware.Substring(start, 4).ToUpperInvariant();
        }
    }
}
