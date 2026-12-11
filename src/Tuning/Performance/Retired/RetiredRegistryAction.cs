using System;
using System.Globalization;
using Microsoft.Win32;

namespace PaviseApp
{
    // 改 HKLM 单个值的已下架功能 记录里的值格式沿用旧版：absent 或 d:/q:/b: 前缀
    internal sealed class RetiredRegistryAction : RetiredAction
    {
        private const string PriorityControl = "SYSTEM\\CurrentControlSet\\Control\\PriorityControl";
        private const string FileSystem = "SYSTEM\\CurrentControlSet\\Control\\FileSystem";

        // 旧版前台时间片的各档位 低 6 位 推荐档 38（0x26）在客户端系统上与默认值 2 等效
        private static readonly int[] QuantumProfiles = { 38, 37, 36, 40, 22, 21, 20, 24 };

        internal static readonly RetiredRegistryAction ForegroundQuantum = new RetiredRegistryAction(
            "EnvQuantumProfileV1", "前台时间片", "Foreground quantum", PriorityControl, "Win32PrioritySeparation",
            value => value != null && value.StartsWith("d:", StringComparison.Ordinal) && Array.IndexOf(QuantumProfiles, ParseDword(value)) >= 0,
            "d:2");

        // 新系统按卷由系统管理 0x80000002 即 fsutil behavior set disablelastaccess 2
        internal static readonly RetiredRegistryAction NtfsLastAccess = new RetiredRegistryAction(
            "EnvNtfsLastAccessV1", "NTFS 最后访问时间", "NTFS last-access updates", FileSystem, "NtfsDisableLastAccessUpdate",
            value => value == "d:1",
            "d:" + unchecked((int)0x80000002u).ToString(CultureInfo.InvariantCulture));

        private readonly string path;
        private readonly string name;
        private readonly RetiredDefault fallback;

        private RetiredRegistryAction(string id, string chineseName, string englishName, string path, string name,
            Func<string, bool> writtenByPavise, string windowsDefault)
            : base(id, chineseName, englishName)
        {
            this.path = path;
            this.name = name;
            fallback = new RetiredDefault(Target, writtenByPavise, windowsDefault);
        }

        // 和旧版 PerformanceActionBackend.RegistryTarget 相同的写法
        internal string Target
        {
            get { return path + "\n" + name; }
        }

        internal override RetiredDefault Default
        {
            get { return fallback; }
        }

        internal override bool RequiresRestart
        {
            get { return true; }
        }

        internal override bool AcceptsTarget(string target)
        {
            return string.Equals(target, Target, StringComparison.OrdinalIgnoreCase);
        }

#if PAVISE_SELFTEST
        internal static Func<string, string> ReadForTest;
        internal static Func<string, string, bool> WriteForTest;
#endif

        internal override string Read(string target)
        {
#if PAVISE_SELFTEST
            if (ReadForTest == null) throw new InvalidOperationException("Unmocked retired registry read");
            return ReadForTest(target);
#else
            using (RegistryKey key = Registry.LocalMachine.OpenSubKey(path))
            {
                object value = key == null ? null : key.GetValue(name);
                if (value == null) return "absent";
                switch (key.GetValueKind(name))
                {
                case RegistryValueKind.DWord: return "d:" + ((int)value).ToString(CultureInfo.InvariantCulture);
                case RegistryValueKind.QWord: return "q:" + ((long)value).ToString(CultureInfo.InvariantCulture);
                case RegistryValueKind.Binary: return "b:" + Convert.ToBase64String((byte[])value);
                default: return "unsupported:" + key.GetValueKind(name);
                }
            }
#endif
        }

        internal override bool Write(string target, string value)
        {
#if PAVISE_SELFTEST
            if (WriteForTest == null) throw new InvalidOperationException("Unmocked retired registry write");
            return WriteForTest(target, value);
#else
            using (RegistryKey key = Registry.LocalMachine.CreateSubKey(path))
            {
                if (key == null) return false;
                if (value == "absent") key.DeleteValue(name, false);
                else if (value.StartsWith("d:", StringComparison.Ordinal)) key.SetValue(name, ParseDword(value), RegistryValueKind.DWord);
                else if (value.StartsWith("q:", StringComparison.Ordinal)) key.SetValue(name, long.Parse(value.Substring(2), CultureInfo.InvariantCulture), RegistryValueKind.QWord);
                else if (value.StartsWith("b:", StringComparison.Ordinal)) key.SetValue(name, Convert.FromBase64String(value.Substring(2)), RegistryValueKind.Binary);
                else return false;
                // 读回后就清记录 系统配置单元先落盘 免得断电后改动还在记录却没了
                key.Flush();
                return true;
            }
#endif
        }

        private static int ParseDword(string value)
        {
            return int.Parse(value.Substring(2), CultureInfo.InvariantCulture);
        }
    }
}
