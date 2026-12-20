using System;
using System.Collections.Generic;
using System.Globalization;

namespace PaviseApp
{
    internal sealed class PortableGamePreset
    {
        internal const int SchemaVersion = 1;
        internal const int MaximumCharacters = 65536;

        // 明确列出能在游戏档案里独立保存的设置 隐藏的全局开关和本机范围不经过预设
        private static readonly HashSet<string> PortableKeys = new HashSet<string>(StringComparer.Ordinal)
        {
            PolicyCatalog.KeyBoost, ThreadBoostSelection.Key, PolicyCatalog.KeySuppressFamily,
            PolicyCatalog.KeyGameFullscreenOptimizations, PolicyCatalog.KeyGameRebar, PolicyCatalog.KeyGameNvMaxPerf,
            PolicyCatalog.KeyGameFrameGeneration, PolicyCatalog.KeyGameFrameMultiplier, PolicyCatalog.KeyAutoCores,
            PolicyCatalog.KeyGameScheduling, CriticalThreadRule.Key
        };

        private readonly Dictionary<string, string> values;

        private PortableGamePreset(Dictionary<string, string> values)
        { this.values = values; }

        internal static string Export(GameProfile profile)
        {
            var exported = new SortedDictionary<string, string>(StringComparer.Ordinal);
            foreach (KeyValuePair<string, string> entry in profile.Overrides)
            {
                if (entry.Key == PolicyCatalog.KeyGameScheduling && HasManualRule(profile)) continue;
                string value = Canonical(entry.Key, entry.Value);
                if (value != null) exported.Add(entry.Key, value);
            }
            return McpJson.Write(new Dictionary<string, object>
            {
                { "schemaVersion", SchemaVersion },
                { "overrides", exported }
            });
        }

        internal static bool TryParse(string json, out PortableGamePreset preset, out string error)
        {
            preset = null;
            error = "lib.portable.invalid";
            if (string.IsNullOrWhiteSpace(json) || json.Length > MaximumCharacters) return false;
            try
            {
                var document = McpJson.ParseStrict(json) as Dictionary<string, object>;
                object version;
                if (document == null) return false;
                if (!document.TryGetValue("schemaVersion", out version) || !(version is double) || (double)version != SchemaVersion)
                {
                    error = "lib.portable.version";
                    return false;
                }
                object payload;
                var raw = document.TryGetValue("overrides", out payload) ? payload as Dictionary<string, object> : null;
                if (raw == null || raw.Count > 64) return false;
                var values = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (KeyValuePair<string, object> entry in raw)
                {
                    object value = entry.Value;
                    string scalar = value as string;
                    if (value is bool) scalar = (bool)value ? "1" : "0";
                    else if (value is double) scalar = ((double)value).ToString("R", CultureInfo.InvariantCulture);
                    values.Add(entry.Key, scalar);
                }
                preset = new PortableGamePreset(values);
                error = null;
                return true;
            }
            catch (FormatException)
            {
                return false;
            }
        }

        internal bool Requests(string key)
        {
            string raw;
            string value = values.TryGetValue(key, out raw) ? Canonical(key, raw) : null;
            return value != null && value != "0";
        }

        private static string Canonical(string key, string raw)
        {
            if (!PortableKeys.Contains(key) || raw == null) return null;
            if (key == CriticalThreadRule.Key)
            {
                CriticalThreadRule rule = CriticalThreadRule.Parse(raw);
                if (rule == null) return null;
                // 手动选核和本机拓扑绑定 便携预设只携带关闭
                return rule.IsOff ? rule.Encode() : null;
            }
            PolicyItem item = PolicyCatalog.ItemOf(key);
            string value = raw.Trim();
            if (item == null) return null;
            if (item.Kind == PolicyValueKind.Bool) return value == "0" || value == "1" ? value : null;
            return item.Choices != null && Array.IndexOf(item.Choices, value) >= 0 ? value : null;
        }

        private static bool HasManualRule(GameProfile profile)
        {
            CriticalThreadRule rule = CriticalThreadRule.Parse(CriticalThreadRule.Raw(profile));
            return rule != null && rule.ManualTarget;
        }

        internal PortablePresetPlan Preview(GameProfile profile, Func<string, string, string> blocked)
        {
            var rows = new List<PortablePresetChange>();
            var wanted = new SortedDictionary<string, string>(StringComparer.Ordinal);
            foreach (KeyValuePair<string, string> entry in new SortedDictionary<string, string>(values, StringComparer.Ordinal))
            {
                string key = entry.Key;
                string value = Canonical(key, entry.Value);
                string reason = null;
                if (!PortableKeys.Contains(key)) reason = "lib.portable.unsupported";
                else if (value == null) reason = "lib.portable.badValue";
                else if ((key == PolicyCatalog.KeyGameScheduling || key == CriticalThreadRule.Key) && HasManualRule(profile))
                    reason = "lib.portable.manual";
                else if (blocked != null) reason = blocked(key, value);
                if (reason == null) wanted.Add(key, value);
                else rows.Add(new PortablePresetChange(key, null, null, reason));
            }

            string enabled, ruleText;
            if (wanted.TryGetValue(PolicyCatalog.KeyGameScheduling, out enabled) && enabled == "1")
            {
                if (wanted.TryGetValue(CriticalThreadRule.Key, out ruleText))
                {
                    if (CriticalThreadRule.Parse(ruleText).IsOff)
                    {
                        wanted.Remove(PolicyCatalog.KeyGameScheduling);
                        rows.Add(new PortablePresetChange(PolicyCatalog.KeyGameScheduling, null, null, "lib.portable.inconsistent"));
                    }
                }
                else if (values.ContainsKey(CriticalThreadRule.Key))
                {
                    wanted.Remove(PolicyCatalog.KeyGameScheduling);
                    rows.Add(new PortablePresetChange(PolicyCatalog.KeyGameScheduling, null, null, "lib.portable.inconsistent"));
                }
                else
                {
                    // 没有可用的手动选核时开关不导入
                    CriticalThreadRule stored = PolicyResolver.StoredSchedulingRule(profile);
                    if (stored == null || !stored.PinsRenderThread)
                    {
                        wanted.Remove(PolicyCatalog.KeyGameScheduling);
                        rows.Add(new PortablePresetChange(PolicyCatalog.KeyGameScheduling, null, null, "lib.portable.inconsistent"));
                    }
                }
            }

            int changes = 0;
            foreach (KeyValuePair<string, string> entry in wanted)
            {
                string before;
                profile.Overrides.TryGetValue(entry.Key, out before);
                string after = entry.Key == PolicyCatalog.KeySuppressFamily && entry.Value == "0" ? null : entry.Value;
                if (before == after) continue;
                rows.Add(new PortablePresetChange(entry.Key, before, after, null));
                changes++;
            }
            return new PortablePresetPlan(profile.Clone(), rows, changes);
        }
    }

    internal sealed class PortablePresetChange
    {
        internal readonly string Key, Before, After, Reason;

        internal PortablePresetChange(string key, string before, string after, string reason)
        { Key = key; Before = before; After = after; Reason = reason; }
    }

    internal sealed class PortablePresetPlan
    {
        internal readonly GameProfile Baseline;
        internal readonly IList<PortablePresetChange> Rows;
        internal readonly int ChangeCount;

        internal PortablePresetPlan(GameProfile baseline, List<PortablePresetChange> rows, int changeCount)
        {
            Baseline = baseline;
            Rows = rows.AsReadOnly();
            ChangeCount = changeCount;
        }

        internal bool Matches(GameProfile current)
        {
            if (current == null || Baseline.Id != current.Id || Baseline.ExecutablePath != current.ExecutablePath
                || Baseline.ForceTrigger != current.ForceTrigger || Baseline.Overrides.Count != current.Overrides.Count) return false;
            foreach (KeyValuePair<string, string> pair in Baseline.Overrides)
            {
                string value;
                if (!current.Overrides.TryGetValue(pair.Key, out value) || value != pair.Value) return false;
            }
            return true;
        }
    }
}
