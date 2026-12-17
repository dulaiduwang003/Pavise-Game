using System;
using System.Collections.Generic;
using System.Globalization;
using Microsoft.Win32;

namespace PaviseApp
{
    [Flags]
    internal enum MultimediaParts
    {
        None = 0,
        NetworkThrottling = 1,
        SystemResponsiveness = 2,
        GamesScheduling = 4,
        GamesGpu = 8,
        GamesDisk = 16,
        All = NetworkThrottling | SystemResponsiveness | GamesScheduling | GamesGpu | GamesDisk
    }

    // MMCSS 系统配置的 6 个值 驱动启动时读取 重启电脑才生效
    internal static class MultimediaProfile
    {
        internal const string ProfilePath = "SOFTWARE\\Microsoft\\Windows NT\\CurrentVersion\\Multimedia\\SystemProfile";

        internal const string GamesPath = ProfilePath + "\\Tasks\\Games";

        private sealed class Value
        {
            public readonly string Path;
            public readonly string Target;
            public readonly string Wanted;
            public readonly MultimediaParts Part;

            public Value(string path, string name, string wanted, MultimediaParts part)
            {
                Path = path;
                Target = PerformanceActionBackend.RegistryTarget(path, name);
                Wanted = wanted;
                Part = part;
            }
        }

        private static readonly Value[] Values =
        {
            new Value(ProfilePath, "NetworkThrottlingIndex", "d:-1", MultimediaParts.NetworkThrottling),
            new Value(ProfilePath, "SystemResponsiveness", "d:10", MultimediaParts.SystemResponsiveness),
            new Value(GamesPath, "Scheduling Category", "s:High", MultimediaParts.GamesScheduling),
            new Value(GamesPath, "Priority", "d:6", MultimediaParts.GamesScheduling),
            new Value(GamesPath, "GPU Priority", "d:8", MultimediaParts.GamesGpu),
            new Value(GamesPath, "SFIO Priority", "s:High", MultimediaParts.GamesDisk)
        };

        // Games 任务不存在时不新建 只写系统配置的两项
        internal static string[] Targets(bool profile, bool games)
        {
            var list = new List<string>();
            foreach (Value value in Values)
                if (value.Path == ProfilePath ? profile : games) list.Add(value.Target);
            return list.ToArray();
        }

        internal static bool Owns(string target)
        {
            return Wanted(target) != null;
        }

        internal static string Wanted(string target)
        {
            Value value = Find(target);
            return value == null ? null : value.Wanted;
        }

        internal static MultimediaParts Part(string target)
        {
            Value value = Find(target);
            return value == null ? MultimediaParts.None : value.Part;
        }

        private static Value Find(string target)
        {
            foreach (Value value in Values)
                if (string.Equals(target, value.Target, StringComparison.OrdinalIgnoreCase)) return value;
            return null;
        }
    }

    internal static class PerformanceActionBackend
    {
#if PAVISE_SELFTEST
        internal static Func<string, string, string> ReadForTest;
        internal static Func<string, string, string, bool> WriteForTest;
        internal static Func<string, string[]> TargetsForTest;
#endif
        internal static string Read(string id, string target)
        {
#if PAVISE_SELFTEST
            if (ReadForTest == null) throw new InvalidOperationException("Unmocked performance read");
            return ReadForTest(id, target);
#endif
            return ReadRegistry(target);
        }

        internal static bool Write(string id, string target, string value)
        {
#if PAVISE_SELFTEST
            if (WriteForTest == null) throw new InvalidOperationException("Unmocked performance write");
            return WriteForTest(id, target, value);
#endif
            return WriteRegistry(target, value);
        }

        internal static bool Apply(string id, string target, string wanted)
        {
            return PerformanceActionStore.Change(id, target, wanted, () => Read(id, target), (string value) => Write(id, target, value), (string value) => value == wanted);
        }

        internal static string ApplyFailureHint(string id, string target)
        {
            string lastChangeFailure = PerformanceActionStore.LastChangeFailure;
            switch (lastChangeFailure)
            {
            case "Recovery record ownership does not match the target":
                return PerformancePolicy.Text("恢复记录与目标不一致，未写入", lastChangeFailure);
            case "Could not save the recovery record":
                return PerformancePolicy.Text("原配置记录保存失败，本次未写入", lastChangeFailure);
            case "Could not commit the recovery record":
                return PerformancePolicy.Text("写入后的恢复记录保存失败，已保留记录", lastChangeFailure);
            case "Configuration write did not complete":
                return PerformancePolicy.Text("配置写入未完成，已保留恢复记录", lastChangeFailure);
            case "Configuration did not match the requested state after writing":
                return PerformancePolicy.Text("配置写入后复核不一致，已保留恢复记录", lastChangeFailure);
            case "Configuration changed externally; previous ownership released":
                return PerformancePolicy.Text("配置已被外部修改，已解除旧配置托管", lastChangeFailure);
            case "Configuration changed externally; recovery record could not be cleared":
                return PerformancePolicy.Text("配置已被外部修改，旧恢复记录清理未完成", lastChangeFailure);
            default:
                return lastChangeFailure ?? PerformancePolicy.Text("写入或复核未完成，已保留恢复记录", "Write or verification incomplete; recovery record retained");
            }
        }

        internal static bool Restore(PerformanceActionStore.Receipt r)
        {
            return RestoreDirect(r, null);
        }

        internal static bool RestoreRetiredCpuSetting(PerformanceActionStore.Receipt receipt, Func<bool> prepare)
        {
            return receipt.Id == PerformanceActionCatalog.CpuMitigations && RestoreDirect(receipt, prepare);
        }

        internal static bool RestoreMultimedia(PerformanceActionStore.Receipt receipt, Func<bool> prepare)
        {
            if (receipt.Id != PerformanceActionCatalog.MultimediaProfile || !MultimediaProfile.Owns(receipt.Target))
                return false;
            return RestoreDirect(receipt, prepare);
        }

        private static bool RestoreDirect(PerformanceActionStore.Receipt receipt, Func<bool> prepare)
        {
            return PerformanceActionStore.Restore(receipt, () => Read(receipt.Id, receipt.Target),
                value => (prepare == null || prepare()) && Write(receipt.Id, receipt.Target, value),
                value => value == receipt.Expected);
        }

        internal static string RestoreFailureHint(PerformanceActionStore.Receipt r)
        {
            return PerformancePolicy.Text("写入或复核未完成，已保留恢复记录", "Write or verification incomplete; recovery record retained");
        }

        internal static string RegistryTarget(string path, string name)
        {
            return path + "\n" + name;
        }

        internal static string UnsupportedRegistryKind(RegistryValueKind kind)
        {
            return PerformancePolicy.Text("注册表现有值的类型是 " + kind + "，不是 DWORD、QWORD 或二进制，无法记录原值，未作修改",
                "The existing registry value is of type " + kind + ", not DWORD, QWORD or binary; its original value cannot be recorded, so it was left unchanged");
        }

        private static bool RegistryPathAllowed(string target, string path)
        {
            return path.StartsWith("SYSTEM\\", StringComparison.OrdinalIgnoreCase) || MultimediaProfile.Owns(target);
        }

        internal static string ReadRegistry(string target)
        {
            string[] targetParts = target.Split('\n');
            if (targetParts.Length != 2 || !RegistryPathAllowed(target, targetParts[0]))
            {
                throw new FormatException("Invalid registry target");
            }
            using (RegistryKey registryKey = Registry.LocalMachine.OpenSubKey(targetParts[0]))
            {
                object value = ((registryKey == null) ? null : registryKey.GetValue(targetParts[1]));
                if (value == null)
                {
                    return "absent";
                }
                RegistryValueKind kind = registryKey.GetValueKind(targetParts[1]);
                switch (kind)
                {
                case RegistryValueKind.DWord:
                    return "d:" + ((int)value).ToString(CultureInfo.InvariantCulture);
                case RegistryValueKind.QWord:
                    // 注册表接口以有符号 Int64 返回 QWORD 保留全部位及类型 恢复时不能截成 DWORD
                    return "q:" + ((long)value).ToString(CultureInfo.InvariantCulture);
                case RegistryValueKind.Binary:
                    return "b:" + Convert.ToBase64String((byte[])value);
                case RegistryValueKind.String:
                    if (!MultimediaProfile.Owns(target)) throw new InvalidOperationException(UnsupportedRegistryKind(kind));
                    return "s:" + (string)value;
                default:
        // 不支持的注册表类型无法原样恢复 保留原值并记录实际类型
                    throw new InvalidOperationException(UnsupportedRegistryKind(kind));
                }
            }
        }

        private static bool WriteRegistry(string target, string value)
        {
            string[] targetParts = target.Split('\n');
            if (targetParts.Length != 2 || !RegistryPathAllowed(target, targetParts[0]))
            {
                return false;
            }
            using (RegistryKey registryKey = Registry.LocalMachine.CreateSubKey(targetParts[0]))
            {
                if (registryKey == null)
                {
                    return false;
                }
                if (value == "absent")
                {
                    registryKey.DeleteValue(targetParts[1], false);
                }
                else if (value.StartsWith("d:", StringComparison.Ordinal))
                {
                    registryKey.SetValue(targetParts[1], int.Parse(value.Substring(2), CultureInfo.InvariantCulture), RegistryValueKind.DWord);
                }
                else if (value.StartsWith("q:", StringComparison.Ordinal))
                {
                    registryKey.SetValue(targetParts[1], long.Parse(value.Substring(2), CultureInfo.InvariantCulture), RegistryValueKind.QWord);
                }
                else if (value.StartsWith("s:", StringComparison.Ordinal) && MultimediaProfile.Owns(target))
                {
                    registryKey.SetValue(targetParts[1], value.Substring(2), RegistryValueKind.String);
                }
                else
                {
                    if (!value.StartsWith("b:", StringComparison.Ordinal))
                    {
                        return false;
                    }
                    registryKey.SetValue(targetParts[1], Convert.FromBase64String(value.Substring(2)), RegistryValueKind.Binary);
                }
                // 调用方读回后就结清回执 系统配置单元要先落盘 免得断电后改动还在回执却没了
                registryKey.Flush();
            }
            return true;
        }

        internal static uint Dword(string value)
        {
            if (value == "absent")
            {
                return 0u;
            }
            if (value == null || !value.StartsWith("d:", StringComparison.Ordinal))
            {
                throw new FormatException("Expected a DWORD setting");
            }
            return (uint)int.Parse(value.Substring(2), CultureInfo.InvariantCulture);
        }

        internal static string WantedRegistry(string id, string original)
        {
            switch (id)
            {
            case "EnvCpuMitigationsV1":
                return "d:" + ((int)(Dword(original) | 3)).ToString(CultureInfo.InvariantCulture);
            case "EnvAudioIdleV1":
                if (original == null || !original.StartsWith("b:", StringComparison.Ordinal) || Convert.FromBase64String(original.Substring(2)).Length != 4)
                {
                    throw new FormatException("Expected a four-byte audio idle setting");
                }
                return "b:" + Convert.ToBase64String(new byte[4]);
            default:
                Dword(original);
                return "d:1";
            }
        }

        internal static string WantedRegistry(string id, string target, string original)
        {
            if (id == PerformanceActionCatalog.CpuMitigations && PerformanceTuning.CpuMitigationsExpanded)
            {
                if (target != null && target.EndsWith("\nFeatureSettingsOverride", StringComparison.OrdinalIgnoreCase))
                    return CpuMitigationPolicy.WantedOverride(original);
                if (target != null && target.EndsWith("\nFeatureSettingsOverrideMask", StringComparison.OrdinalIgnoreCase))
                    return CpuMitigationPolicy.WantedMask(original);
            }
            if (id == PerformanceActionCatalog.MultimediaProfile && MultimediaProfile.Owns(target))
                return MultimediaProfile.Wanted(target);
            return WantedRegistry(id, original);
        }

        internal static string[] EnvironmentTargets(string id)
        {
#if PAVISE_SELFTEST
            if (TargetsForTest == null) throw new InvalidOperationException("Unmocked performance target discovery");
            return TargetsForTest(id);
#endif
            switch (id)
            {
            case "EnvCpuMitigationsV1":
                return new string[2]
                {
                    RegistryTarget("SYSTEM\\CurrentControlSet\\Control\\Session Manager\\Memory Management", "FeatureSettingsOverride"),
                    RegistryTarget("SYSTEM\\CurrentControlSet\\Control\\Session Manager\\Memory Management", "FeatureSettingsOverrideMask")
                };
            case PerformanceActionCatalog.MultimediaProfile:
                return MultimediaProfile.Targets(KeyExists(MultimediaProfile.ProfilePath), KeyExists(MultimediaProfile.GamesPath));
            default:
            {
                List<string> list = new List<string>();
                if (id == "EnvAudioIdleV1")
                {
                    using (RegistryKey registryKey = Registry.LocalMachine.OpenSubKey("SYSTEM\\CurrentControlSet\\Control\\Class\\{4d36e96c-e325-11ce-bfc1-08002be10318}"))
                    {
                        if (registryKey != null)
                        {
                            string[] subKeyNames = registryKey.GetSubKeyNames();
                            foreach (string entryKey in subKeyNames)
                            {
                                string message = "SYSTEM\\CurrentControlSet\\Control\\Class\\{4d36e96c-e325-11ce-bfc1-08002be10318}\\" + entryKey + "\\PowerSettings";
                                using (RegistryKey registryKey2 = Registry.LocalMachine.OpenSubKey(message))
                                {
                                    if (registryKey2 != null && registryKey2.GetValue("PerformanceIdleTime") is byte[] && ((byte[])registryKey2.GetValue("PerformanceIdleTime")).Length == 4)
                                    {
                                        list.Add(RegistryTarget(message, "PerformanceIdleTime"));
                                    }
                                }
                            }
                        }
                    }
                }
                return list.ToArray();
            }
            }
        }

        private static bool KeyExists(string path)
        {
            using (RegistryKey key = Registry.LocalMachine.OpenSubKey(path)) return key != null;
        }
    }
}
