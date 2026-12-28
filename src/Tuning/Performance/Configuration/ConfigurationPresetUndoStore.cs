using System;
using System.Collections.Generic;
using System.IO;

namespace PaviseApp
{
    // 只记最后一批实际改动 具体系统原值仍由各自开关保管
    internal static class ConfigurationPresetUndoStore
    {
        internal const string Key = "ConfigurationPresetUndoV1";

        internal static string Encode(ConfigurationPresetKind preset, IList<ConfigurationPresetChange> changes)
        {
            if (changes.Count == 0) return "";
            using (var data = new MemoryStream())
            {
                using (var writer = new BinaryWriter(data))
                {
                    writer.Write((int)preset);
                    writer.Write(changes.Count);
                    foreach (ConfigurationPresetChange change in changes)
                    {
                        ConfigurationPresetItem applied = change.Applied;
                        writer.Write(applied.Entry.Key);
                        writer.Write(applied.GameId ?? "");
                        writer.Write(applied.GameName ?? "");
                        writer.Write(change.Original.CurrentValue);
                        writer.Write(applied.CurrentValue);
                        writer.Write(applied.Ownership);
                    }
                }
                return Convert.ToBase64String(data.ToArray());
            }
        }

        internal static List<ConfigurationPresetChange> Decode(string raw, out ConfigurationPresetKind preset)
        {
            preset = ConfigurationPresetKind.Recommended;
            if (string.IsNullOrEmpty(raw)) return new List<ConfigurationPresetChange>();
            try
            {
                using (var data = new MemoryStream(Convert.FromBase64String(raw)))
                using (var reader = new BinaryReader(data))
                {
                    preset = (ConfigurationPresetKind)reader.ReadInt32();
                    var entries = new Dictionary<string, ConfigurationPresetEntry>(StringComparer.Ordinal);
                    foreach (ConfigurationPresetEntry entry in ConfigurationPresetCatalog.For(preset)) entries.Add(entry.Key, entry);
                    int count = reader.ReadInt32();
                    if (count <= 0 || count > data.Length / 6) throw new InvalidDataException();
                    var identities = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    var changes = new List<ConfigurationPresetChange>();
                    for (int i = 0; i < count; i++)
                    {
                        string key = reader.ReadString();
                        string gameId = reader.ReadString(), name = reader.ReadString();
                        string before = reader.ReadString(), applied = reader.ReadString(), ownership = reader.ReadString();
                        // 跳过已下线的极限预设项，保留同一批其他设置的撤销记录。
                        if (key == LaboratoryGpu.ClockKey || key == LaboratoryGpu.PowerKey || key == "env.enhance.cpuDeep")
                        {
                            if (preset != ConfigurationPresetKind.Extreme || gameId.Length != 0 ||
                                before != "off" || applied != "on" || ownership.Length == 0 ||
                                !identities.Add(Identity(key, gameId))) throw new InvalidDataException();
                            continue;
                        }
                        if (key == "GameNvLowLatencyV1" || key == "LabEppYieldV1"
                            || key == PolicyCatalog.KeyNvMaxPerf || key == PolicyCatalog.KeyNvShaderCache)
                        {
                            bool perGame = key == "GameNvLowLatencyV1";
                            bool turnedOn = perGame || key == PolicyCatalog.KeyNvMaxPerf;
                            if (preset != ConfigurationPresetKind.Extreme || (gameId.Length != 0) != perGame ||
                                before != (turnedOn ? "off" : "on") || applied != (turnedOn ? "on" : "off") || ownership.Length == 0 ||
                                !identities.Add(Identity(key, gameId))) throw new InvalidDataException();
                            continue;
                        }
                        ConfigurationPresetEntry entry = entries[key];
                        Guid oldPlan;
                        bool validBefore = before == "on" || before == "off";
                        if (entry.Key == ConfigurationPresetCatalog.Power)
                            validBefore = before == "managed" || before == "off" || Guid.TryParse(before, out oldPlan);
                        if (entry.Key == PolicyCatalog.KeyPreset)
                            validBefore = before == "smart" || before == "competitive";
                        if (entry.Key == LaboratoryPower.IdleKey)
                            validBefore = before == LaboratorySelection.CanonicalIdle(before);
                        if (!validBefore || before == applied || applied != entry.Value(preset) || ownership.Length == 0
                            || ConfigurationPresetCatalog.IsPerGame(entry.Key) != (gameId.Length != 0)
                            || !identities.Add(Identity(entry.Key, gameId))) throw new InvalidDataException();
                        gameId = gameId.Length == 0 ? null : gameId;
                        name = name.Length == 0 ? null : name;
                        var originalItem = new ConfigurationPresetItem(entry, gameId, name, before, applied,
                            ConfigurationPresetItemStatus.Change, null, 0);
                        var appliedItem = new ConfigurationPresetItem(entry, gameId, name, applied, applied,
                            ConfigurationPresetItemStatus.Unchanged, null, 0, ownership);
                        changes.Add(new ConfigurationPresetChange(originalItem, appliedItem));
                    }
                    if (data.Position != data.Length) throw new InvalidDataException();
                    return changes;
                }
            }
            catch (Exception)
            {
                preset = ConfigurationPresetKind.Recommended;
                return new List<ConfigurationPresetChange>();
            }
        }

        internal static string Identity(string key, string gameId) { return gameId == null ? key : key + "\0" + gameId; }
    }
}
