using System;
using System.Globalization;

namespace PaviseApp
{
    internal static class CpuMitigationPolicy
    {
        internal const string ExpandedPreferenceKey = "EnvCpuMitigationsExpandedV1";
        internal const string RetiredPreferenceKey = "EnvCpuMitigationsDeepV1";

        // 仅识别旧版回执。0x2000 会禁用超线程，不能据此改写用户原本设置的位。
        internal static bool IsRetiredChange(string original, string expected, bool mask)
        {
            const uint retiredBits = 0x0A802000u;
            uint before = Decode(original), after = Decode(expected);
            if ((after & retiredBits) != retiredBits || (before & retiredBits) == retiredBits) return false;
            uint baseline = mask ? before : before & ~0x48u;
            return (after & ~retiredBits) == ((baseline & ~retiredBits) | 3u);
        }

        // 按 KB4073119 设置 3/3 组合策略 清除 SSBD（0x8）和 AMD BTI（0x40）启用位 保留其余位 不据此判定所有缓解已关闭
        internal static string WantedOverride(string original)
        {
            return Encode((Decode(original) & ~0x48u) | 3u);
        }

        internal static string WantedMask(string original)
        {
            return Encode(Decode(original) | 3u);
        }

        internal static bool Supports(int build, string vendor)
        {
            return build >= 19041 && (string.Equals(vendor, "GenuineIntel", StringComparison.OrdinalIgnoreCase)
                || string.Equals(vendor, "AuthenticAMD", StringComparison.OrdinalIgnoreCase));
        }

        private static uint Decode(string value)
        {
            if (value == "absent") return 0;
            if (value == null || !value.StartsWith("d:", StringComparison.Ordinal))
                throw new FormatException("Expected a DWORD setting");
            return unchecked((uint)int.Parse(value.Substring(2), CultureInfo.InvariantCulture));
        }

        private static string Encode(uint value)
        {
            return "d:" + unchecked((int)value).ToString(CultureInfo.InvariantCulture);
        }
    }
}
