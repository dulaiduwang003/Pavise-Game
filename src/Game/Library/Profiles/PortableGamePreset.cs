using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace PaviseApp
{
    internal sealed class PortablePresetSkippedItem
    {
        public string Key;
        public string Reason;
        public string Message;
    }

    internal sealed class PortablePresetDiffItem
    {
        public string Key;
        public string Action;
        public string Before;
        public string After;
        public string Reason;
        public string Message;
    }

    internal sealed class PortablePresetTemplate
    {
        public string Id;
        public string TitleKey;
        public string NotesKey;
        public Dictionary<string, string> Overrides;
    }

    internal sealed class PortablePresetImportPlan
    {
        public PortableGamePreset Preset;
        public Dictionary<string, string> OverridesToApply;
        public List<string> Removals;
        public List<string> PortableEntries;
        public List<PortablePresetDiffItem> Diff;
        public List<PortablePresetSkippedItem> Warnings;
        public bool HasChanges;
    }

    internal sealed class PortableGamePreset
    {
        public const int CurrentSchemaVersion = 1;

        public sealed class HardwareChecks
        {
            public bool NvidiaDriverAvailable;
            public string RebarBlockReason;
            public bool FrameGenOsSupported;

            public static HardwareChecks Live()
            {
                return new HardwareChecks
                {
                    NvidiaDriverAvailable = NvDrsTweaks.DriverAvailable(),
                    RebarBlockReason = RebarProbe.NvidiaEnableBlockReason(),
                    FrameGenOsSupported = FrameGenerationService.OsSupported
                };
            }
        }

        private static readonly HashSet<string> MachineLocalTopLevelKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "id",
            "root",
            "executablepath",
            "discoverysource",
            "discoverysourcepath",
            "forcetrigger",
            "transient",
            "pinnedpid",
            "pinnedcreation",
            "addedutc"
        };

        public int SchemaVersion;
        public string Name;
        public string Notes;
        public List<string> Entries = new List<string>();
        public Dictionary<string, string> Overrides = new Dictionary<string, string>(StringComparer.Ordinal);
        public List<PortablePresetSkippedItem> ExportStripped = new List<PortablePresetSkippedItem>();

        public static IList<PortablePresetTemplate> BuiltinTemplates()
        {
            var esports = new Dictionary<string, string>(StringComparer.Ordinal);
            esports[PolicyCatalog.KeyBoost] = "1";
            esports[PolicyCatalog.KeyGameCpuPriorityClass] = "high";
            esports[ThreadBoostSelection.Key] = ThreadBoostSelection.On;
            esports[PolicyCatalog.KeyGameScheduling] = "1";
            esports[CriticalThreadRule.Key] = CriticalThreadRule.UnifiedDefault().Encode();
            esports[PolicyCatalog.KeyGameLowLatency] = "1";
            esports[PolicyCatalog.KeyGameFullscreenOptimizations] = "1";

            var x3d = new Dictionary<string, string>(StringComparer.Ordinal);
            x3d[PolicyCatalog.KeyBoost] = "1";
            x3d[PolicyCatalog.KeyGameCpuPriorityClass] = "high";
            x3d[ThreadBoostSelection.Key] = ThreadBoostSelection.On;
            x3d[PolicyCatalog.KeyGameScheduling] = "1";
            x3d[CriticalThreadRule.Key] = CriticalThreadRule.UnifiedStrategy(SchedulingStrategy.RenderCore, true).Encode();
            x3d[PolicyCatalog.KeyGameFullscreenOptimizations] = "0";

            var handheld = new Dictionary<string, string>(StringComparer.Ordinal);
            handheld[PolicyCatalog.KeyBoost] = "1";
            handheld[PolicyCatalog.KeyGameCpuPriorityClass] = "high";
            handheld[ThreadBoostSelection.Key] = ThreadBoostSelection.On;
            handheld[PolicyCatalog.KeyAutoCores] = "0";
            handheld[PolicyCatalog.KeyGameScheduling] = "0";
            handheld[CriticalThreadRule.Key] = CriticalThreadRule.UnifiedOff().Encode();
            handheld[PolicyCatalog.KeyGameLowLatency] = "0";
            handheld[PolicyCatalog.KeyGameRebar] = "0";
            handheld[PolicyCatalog.KeyGameFrameGeneration] = "0";
            handheld[PolicyCatalog.KeyGameFullscreenOptimizations] = "0";
            handheld[PolicyCatalog.KeyGameControlFlowGuard] = "0";

            return new PortablePresetTemplate[]
            {
                new PortablePresetTemplate
                {
                    Id = "esports-low-latency",
                    TitleKey = "lib.preset.template.esports",
                    NotesKey = "lib.preset.template.esports.notes",
                    Overrides = esports
                },
                new PortablePresetTemplate
                {
                    Id = "x3d-cache-priority",
                    TitleKey = "lib.preset.template.x3d",
                    NotesKey = "lib.preset.template.x3d.notes",
                    Overrides = x3d
                },
                new PortablePresetTemplate
                {
                    Id = "laptop-handheld-balanced",
                    TitleKey = "lib.preset.template.handheld",
                    NotesKey = "lib.preset.template.handheld.notes",
                    Overrides = handheld
                }
            };
        }

        public static PortablePresetTemplate FindTemplate(string templateId)
        {
            if (string.IsNullOrWhiteSpace(templateId)) return null;
            string trimmed = templateId.Trim();
            foreach (PortablePresetTemplate template in BuiltinTemplates())
            {
                if (string.Equals(template.Id, trimmed, StringComparison.OrdinalIgnoreCase))
                {
                    return template;
                }
            }
            return null;
        }

        public static PortableGamePreset FromTemplate(string templateId)
        {
            PortablePresetTemplate template = FindTemplate(templateId);
            if (template == null) return null;
            var preset = new PortableGamePreset
            {
                SchemaVersion = CurrentSchemaVersion,
                Name = Lang.T(template.TitleKey),
                Notes = Lang.T(template.NotesKey)
            };
            foreach (KeyValuePair<string, string> pair in template.Overrides)
            {
                preset.Overrides[pair.Key] = pair.Value;
            }
            return preset;
        }

        public static PortableGamePreset Export(GameProfile profile, string notes = null)
        {
            if (profile == null) throw new ArgumentNullException("profile");
            var preset = new PortableGamePreset
            {
                SchemaVersion = CurrentSchemaVersion,
                Name = string.IsNullOrWhiteSpace(profile.Name) ? null : profile.Name.Trim(),
                Notes = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim()
            };

            if (profile.Entries != null)
            {
                var seenEntries = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (string entry in profile.Entries)
                {
                    string cleanEntry = SanitizeEntryName(entry);
                    if (!string.IsNullOrEmpty(cleanEntry) && seenEntries.Add(cleanEntry))
                    {
                        preset.Entries.Add(cleanEntry);
                    }
                }
            }

            if (profile.Overrides != null)
            {
                var keys = new List<string>(profile.Overrides.Keys);
                keys.Sort(StringComparer.Ordinal);
                foreach (string key in keys)
                {
                    string rawValue = profile.Overrides[key];
                    if (IsRetiredKey(key))
                    {
                        preset.ExportStripped.Add(new PortablePresetSkippedItem
                        {
                            Key = key,
                            Reason = "retired",
                            Message = Lang.T("lib.preset.skip.retired")
                        });
                        continue;
                    }
                    if (IsMachineLocalOverrideKey(key))
                    {
                        preset.ExportStripped.Add(new PortablePresetSkippedItem
                        {
                            Key = key,
                            Reason = "machine-local",
                            Message = Lang.T("lib.preset.skip.local")
                        });
                        continue;
                    }
                    if (key == CriticalThreadRule.Key)
                    {
                        CriticalThreadRule parsedRule = CriticalThreadRule.Parse(rawValue);
                        if (parsedRule == null)
                        {
                            preset.ExportStripped.Add(new PortablePresetSkippedItem
                            {
                                Key = key,
                                Reason = "invalid-value",
                                Message = Lang.T("lib.preset.skip.invalid")
                            });
                            continue;
                        }
                        if (HasMachineLocalCriticalMask(parsedRule))
                        {
                            preset.ExportStripped.Add(new PortablePresetSkippedItem
                            {
                                Key = key,
                                Reason = "machine-local",
                                Message = Lang.T("lib.preset.skip.local")
                            });
                            continue;
                        }
                        if (parsedRule.IsRetiredStrategy || parsedRule.IsRetiredAutomatic)
                        {
                            preset.ExportStripped.Add(new PortablePresetSkippedItem
                            {
                                Key = key,
                                Reason = "retired",
                                Message = Lang.T("lib.preset.skip.retired")
                            });
                            continue;
                        }
                        preset.Overrides[key] = parsedRule.Encode();
                        continue;
                    }
                    if (!IsPortableOverrideKey(key))
                    {
                        preset.ExportStripped.Add(new PortablePresetSkippedItem
                        {
                            Key = key,
                            Reason = "unsupported-key",
                            Message = Lang.T("lib.preset.skip.unsupported")
                        });
                        continue;
                    }
                    string canonical;
                    string reason;
                    if (TryCanonicalizePortableOverride(key, rawValue, out canonical, out reason))
                    {
                        preset.Overrides[key] = canonical;
                    }
                    else
                    {
                        preset.ExportStripped.Add(new PortablePresetSkippedItem
                        {
                            Key = key,
                            Reason = reason,
                            Message = ReasonMessage(reason)
                        });
                    }
                }
            }

            return preset;
        }

        public string ToJson()
        {
            return ToJson(this);
        }

        public static string ToJson(PortableGamePreset preset)
        {
            if (preset == null) throw new ArgumentNullException("preset");
            var sb = new StringBuilder();
            sb.AppendLine("{");
            sb.Append("  \"schemaVersion\": ");
            sb.Append(CurrentSchemaVersion.ToString(CultureInfo.InvariantCulture));
            if (!string.IsNullOrWhiteSpace(preset.Name))
            {
                sb.AppendLine(",");
                sb.Append("  \"name\": ");
                sb.Append(McpJson.Write(preset.Name.Trim()));
            }
            if (!string.IsNullOrWhiteSpace(preset.Notes))
            {
                sb.AppendLine(",");
                sb.Append("  \"notes\": ");
                sb.Append(McpJson.Write(preset.Notes.Trim()));
            }
            if (preset.Entries != null && preset.Entries.Count > 0)
            {
                var cleanEntries = new List<string>();
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (string entry in preset.Entries)
                {
                    string clean = SanitizeEntryName(entry);
                    if (!string.IsNullOrEmpty(clean) && seen.Add(clean))
                    {
                        cleanEntries.Add(clean);
                    }
                }
                if (cleanEntries.Count > 0)
                {
                    sb.AppendLine(",");
                    sb.Append("  \"entries\": [");
                    for (int i = 0; i < cleanEntries.Count; i++)
                    {
                        if (i > 0) sb.Append(", ");
                        sb.Append(McpJson.Write(cleanEntries[i]));
                    }
                    sb.Append("]");
                }
            }
            sb.AppendLine(",");
            sb.Append("  \"overrides\": {");
            if (preset.Overrides != null && preset.Overrides.Count > 0)
            {
                var sortedKeys = new List<string>(preset.Overrides.Keys);
                sortedKeys.Sort(StringComparer.Ordinal);
                sb.AppendLine();
                for (int i = 0; i < sortedKeys.Count; i++)
                {
                    string key = sortedKeys[i];
                    sb.Append("    ");
                    sb.Append(McpJson.Write(key));
                    sb.Append(": ");
                    sb.Append(McpJson.Write(preset.Overrides[key]));
                    if (i + 1 < sortedKeys.Count) sb.Append(",");
                    sb.AppendLine();
                }
                sb.Append("  }");
            }
            else
            {
                sb.Append("}");
            }
            sb.AppendLine();
            sb.Append("}");
            return sb.ToString();
        }

        public static bool ParseJson(string json, out PortableGamePreset preset, out string error)
        {
            preset = null;
            error = null;
            if (string.IsNullOrWhiteSpace(json))
            {
                error = Lang.T("lib.preset.err.json");
                return false;
            }
            object parsed;
            try
            {
                parsed = McpJson.Parse(json);
            }
            catch (Exception)
            {
                error = Lang.T("lib.preset.err.json");
                return false;
            }
            var root = parsed as Dictionary<string, object>;
            if (root == null)
            {
                error = Lang.T("lib.preset.err.json");
                return false;
            }
            object schemaRaw;
            int schemaVersion;
            if (!root.TryGetValue("schemaVersion", out schemaRaw) || !TryReadInt(schemaRaw, out schemaVersion) || schemaVersion != CurrentSchemaVersion)
            {
                error = Lang.T("lib.preset.err.schema");
                return false;
            }
            object overridesRaw;
            var overridesObj = root.TryGetValue("overrides", out overridesRaw) ? (overridesRaw as Dictionary<string, object>) : null;
            if (overridesObj == null)
            {
                error = Lang.T("lib.preset.err.overrides");
                return false;
            }

            var result = new PortableGamePreset
            {
                SchemaVersion = CurrentSchemaVersion
            };
            object nameRaw;
            if (root.TryGetValue("name", out nameRaw) && nameRaw != null)
            {
                string nameStr = nameRaw as string;
                if (nameStr == null)
                {
                    error = Lang.T("lib.preset.err.json");
                    return false;
                }
                if (!string.IsNullOrWhiteSpace(nameStr))
                {
                    result.Name = nameStr.Trim();
                }
            }
            object notesRaw;
            if (root.TryGetValue("notes", out notesRaw) && notesRaw != null)
            {
                string notesStr = notesRaw as string;
                if (notesStr == null)
                {
                    error = Lang.T("lib.preset.err.json");
                    return false;
                }
                if (!string.IsNullOrWhiteSpace(notesStr))
                {
                    result.Notes = notesStr.Trim();
                }
            }
            object entriesRaw;
            if (root.TryGetValue("entries", out entriesRaw) && entriesRaw != null)
            {
                var list = entriesRaw as List<object>;
                if (list == null)
                {
                    error = Lang.T("lib.preset.err.json");
                    return false;
                }
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (object item in list)
                {
                    string rawEntry = item as string;
                    string cleanEntry = SanitizeEntryName(rawEntry);
                    if (!string.IsNullOrEmpty(cleanEntry) && seen.Add(cleanEntry))
                    {
                        result.Entries.Add(cleanEntry);
                    }
                }
            }

            foreach (KeyValuePair<string, object> pair in root)
            {
                if (MachineLocalTopLevelKeys.Contains(pair.Key))
                {
                    result.ExportStripped.Add(new PortablePresetSkippedItem
                    {
                        Key = pair.Key,
                        Reason = "machine-local",
                        Message = Lang.T("lib.preset.skip.local")
                    });
                }
            }

            var sortedKeys = new List<string>(overridesObj.Keys);
            sortedKeys.Sort(StringComparer.Ordinal);
            foreach (string key in sortedKeys)
            {
                object valueObj = overridesObj[key];
                string strVal;
                if (valueObj is string)
                {
                    strVal = (string)valueObj;
                }
                else if (valueObj is bool)
                {
                    strVal = ((bool)valueObj) ? "1" : "0";
                }
                else if (valueObj is double)
                {
                    strVal = Convert.ToString(valueObj, CultureInfo.InvariantCulture);
                }
                else
                {
                    strVal = null;
                }
                result.Overrides[key] = strVal;
            }

            preset = result;
            return true;
        }

        public static PortablePresetImportPlan BuildImportPlan(
            PortableGamePreset preset,
            GameProfile target,
            HardwareChecks hardware = null,
            Func<GameProfile, string> validateCriticalPreference = null,
            bool replaceExisting = false)
        {
            if (preset == null) throw new ArgumentNullException("preset");
            HardwareChecks hw = hardware ?? HardwareChecks.Live();
            var plan = new PortablePresetImportPlan
            {
                Preset = preset,
                OverridesToApply = new Dictionary<string, string>(StringComparer.Ordinal),
                Removals = new List<string>(),
                PortableEntries = new List<string>(),
                Diff = new List<PortablePresetDiffItem>(),
                Warnings = new List<PortablePresetSkippedItem>(),
                HasChanges = false
            };

            if (preset.ExportStripped != null)
            {
                foreach (PortablePresetSkippedItem stripped in preset.ExportStripped)
                {
                    plan.Warnings.Add(stripped);
                }
            }

            if (preset.Entries != null)
            {
                var seenEntries = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (string entry in preset.Entries)
                {
                    string clean = SanitizeEntryName(entry);
                    if (!string.IsNullOrEmpty(clean) && seenEntries.Add(clean))
                    {
                        plan.PortableEntries.Add(clean);
                    }
                }
            }

            var keys = new List<string>();
            if (preset.Overrides != null)
            {
                foreach (string k in preset.Overrides.Keys) keys.Add(k);
                keys.Sort(StringComparer.Ordinal);
            }

            foreach (string key in keys)
            {
                string rawValue = preset.Overrides[key];
                string before = null;
                if (target != null && target.Overrides != null)
                {
                    target.Overrides.TryGetValue(key, out before);
                }

                if (IsRetiredKey(key))
                {
                    AddSkipped(plan, key, before, "retired", Lang.T("lib.preset.skip.retired"));
                    continue;
                }
                if (IsMachineLocalOverrideKey(key))
                {
                    AddSkipped(plan, key, before, "machine-local", Lang.T("lib.preset.skip.local"));
                    continue;
                }
                if (!IsPortableOverrideKey(key))
                {
                    AddSkipped(plan, key, before, "unsupported-key", Lang.T("lib.preset.skip.unsupported"));
                    continue;
                }

                string canonical;
                string valueReason;
                if (!TryCanonicalizePortableOverride(key, rawValue, out canonical, out valueReason))
                {
                    AddSkipped(plan, key, before, valueReason, ReasonMessage(valueReason));
                    continue;
                }

                string compatReason;
                string compatMessage;
                if (!CheckCompatibility(key, canonical, target, hw, validateCriticalPreference, out compatReason, out compatMessage))
                {
                    AddSkipped(plan, key, before, compatReason, compatMessage);
                    continue;
                }

                plan.OverridesToApply[key] = canonical;
                string action;
                if (before == null)
                {
                    action = "add";
                    plan.HasChanges = true;
                }
                else if (string.Equals(before, canonical, StringComparison.Ordinal))
                {
                    action = "unchanged";
                }
                else
                {
                    action = "update";
                    plan.HasChanges = true;
                }
                plan.Diff.Add(new PortablePresetDiffItem
                {
                    Key = key,
                    Action = action,
                    Before = before,
                    After = canonical
                });
            }

            if (replaceExisting && target != null && target.Overrides != null)
            {
                var existingKeys = new List<string>(target.Overrides.Keys);
                existingKeys.Sort(StringComparer.Ordinal);
                foreach (string existingKey in existingKeys)
                {
                    if (plan.OverridesToApply.ContainsKey(existingKey)) continue;
                    if (IsMachineLocalOverrideKey(existingKey)) continue;
                    if (existingKey == PolicyCatalog.KeyAutoCores) continue;
                    string beforeVal = target.Overrides[existingKey];
                    plan.Removals.Add(existingKey);
                    plan.HasChanges = true;
                    plan.Diff.Add(new PortablePresetDiffItem
                    {
                        Key = existingKey,
                        Action = "remove",
                        Before = beforeVal,
                        After = null
                    });
                }
            }

            if (validateCriticalPreference != null && target != null && plan.OverridesToApply.Count > 0)
            {
                GameProfile draft = target.Clone();
                foreach (string removeKey in plan.Removals)
                {
                    draft.Overrides.Remove(removeKey);
                }
                foreach (KeyValuePair<string, string> pair in plan.OverridesToApply)
                {
                    if (pair.Key == CriticalThreadRule.Key || pair.Key == PolicyCatalog.KeyGameScheduling)
                    {
                        string canon = PolicyCatalog.Canonical(pair.Key, pair.Value);
                        if (canon != null) draft.Overrides[pair.Key] = canon;
                    }
                    else
                    {
                        PolicyResolver.SetOverride(draft, pair.Key, pair.Value);
                    }
                }
                string conflict = validateCriticalPreference(draft);
                if (!string.IsNullOrEmpty(conflict))
                {
                    foreach (string schedKey in new string[] { PolicyCatalog.KeyAutoCores, PolicyCatalog.KeyGameScheduling, CriticalThreadRule.Key })
                    {
                        if (plan.OverridesToApply.ContainsKey(schedKey))
                        {
                            plan.OverridesToApply.Remove(schedKey);
                            string prev = null;
                            if (target.Overrides != null) target.Overrides.TryGetValue(schedKey, out prev);
                            ReplaceDiffWithSkipped(plan, schedKey, prev, "conflict", conflict);
                        }
                    }
                    plan.HasChanges = false;
                    foreach (PortablePresetDiffItem d in plan.Diff)
                    {
                        if (d.Action == "add" || d.Action == "update" || d.Action == "remove")
                        {
                            plan.HasChanges = true;
                            break;
                        }
                    }
                }
            }

            return plan;
        }

        private static void ReplaceDiffWithSkipped(PortablePresetImportPlan plan, string key, string before, string reason, string message)
        {
            for (int i = 0; i < plan.Diff.Count; i++)
            {
                if (string.Equals(plan.Diff[i].Key, key, StringComparison.Ordinal))
                {
                    plan.Diff[i].Action = "skipped";
                    plan.Diff[i].Before = before;
                    plan.Diff[i].After = null;
                    plan.Diff[i].Reason = reason;
                    plan.Diff[i].Message = message;
                    plan.Warnings.Add(new PortablePresetSkippedItem
                    {
                        Key = key,
                        Reason = reason,
                        Message = message
                    });
                    return;
                }
            }
        }

        private static void AddSkipped(PortablePresetImportPlan plan, string key, string before, string reason, string message)
        {
            plan.Diff.Add(new PortablePresetDiffItem
            {
                Key = key,
                Action = "skipped",
                Before = before,
                After = null,
                Reason = reason,
                Message = message
            });
            plan.Warnings.Add(new PortablePresetSkippedItem
            {
                Key = key,
                Reason = reason,
                Message = message
            });
        }

        private static bool CheckCompatibility(
            string key,
            string canonical,
            GameProfile target,
            HardwareChecks hw,
            Func<GameProfile, string> validateCriticalPreference,
            out string reason,
            out string message)
        {
            reason = null;
            message = null;

            if (key == PolicyCatalog.KeyGameLowLatency && canonical == "1" && !hw.NvidiaDriverAvailable)
            {
                reason = "incompatible-hardware";
                message = Lang.T("lib.rebar.driver");
                return false;
            }
            if (key == PolicyCatalog.KeyGameRebar && (canonical == "1" || canonical == "2") && !string.IsNullOrEmpty(hw.RebarBlockReason))
            {
                reason = "incompatible-hardware";
                message = Lang.T(hw.RebarBlockReason);
                return false;
            }
            if (key == PolicyCatalog.KeyGameFrameGeneration && canonical == "1" && !hw.FrameGenOsSupported)
            {
                reason = "incompatible-hardware";
                message = Lang.T("lib.framegen.os");
                return false;
            }
            if (key == PolicyCatalog.KeySuppressFamily && canonical == "1" && (target == null || !FamilyBoundary.SupportsLolOptimization(target.ExecutablePath)))
            {
                reason = "incompatible-target";
                message = Lang.T("lib.preset.skip.lol");
                return false;
            }
            if (key == PolicyCatalog.KeyAutoCores && canonical == "1")
            {
                ManualCorePlan existingPlan = target == null ? null : ManualCorePlan.Parse(ManualCorePlan.Raw(target));
                if (existingPlan == null)
                {
                    reason = "requires-local-core-range";
                    message = Lang.T("lib.preset.skip.corerange");
                    return false;
                }
                if (validateCriticalPreference != null)
                {
                    GameProfile draft = target.Clone();
                    PolicyResolver.SetOverride(draft, key, canonical);
                    string conflict = validateCriticalPreference(draft);
                    if (!string.IsNullOrEmpty(conflict))
                    {
                        reason = "conflict";
                        message = conflict;
                        return false;
                    }
                }
            }
            return true;
        }

        private static bool TryCanonicalizePortableOverride(string key, string rawValue, out string canonical, out string reason)
        {
            canonical = null;
            reason = null;
            if (rawValue == null)
            {
                reason = "invalid-value";
                return false;
            }
            if (key == CriticalThreadRule.Key)
            {
                CriticalThreadRule rule = CriticalThreadRule.Parse(rawValue);
                if (rule == null)
                {
                    reason = "invalid-value";
                    return false;
                }
                if (HasMachineLocalCriticalMask(rule))
                {
                    reason = "machine-local";
                    return false;
                }
                if (rule.IsRetiredStrategy || rule.IsRetiredAutomatic)
                {
                    reason = "retired";
                    return false;
                }
                canonical = rule.Encode();
                return true;
            }
            PolicyItem item = PolicyCatalog.ItemOf(key);
            if (item == null)
            {
                reason = "unsupported-key";
                return false;
            }
            string trimmed = rawValue.Trim();
            if (item.Kind == PolicyValueKind.Bool)
            {
                if (trimmed == "1" || string.Equals(trimmed, "true", StringComparison.OrdinalIgnoreCase) || string.Equals(trimmed, "on", StringComparison.OrdinalIgnoreCase))
                {
                    canonical = "1";
                    return true;
                }
                if (trimmed == "0" || string.Equals(trimmed, "false", StringComparison.OrdinalIgnoreCase) || string.Equals(trimmed, "off", StringComparison.OrdinalIgnoreCase))
                {
                    canonical = "0";
                    return true;
                }
                reason = "invalid-value";
                return false;
            }
            if (item.Choices != null && item.Choices.Length > 0)
            {
                foreach (string choice in item.Choices)
                {
                    if (string.Equals(choice, trimmed, StringComparison.OrdinalIgnoreCase))
                    {
                        canonical = PolicyCatalog.Canonical(key, choice);
                        return canonical != null;
                    }
                }
                reason = "invalid-value";
                return false;
            }
            canonical = PolicyCatalog.Canonical(key, trimmed);
            if (canonical == null)
            {
                reason = "invalid-value";
                return false;
            }
            return true;
        }

        internal static bool HasMachineLocalCriticalMask(CriticalThreadRule rule)
        {
            if (rule == null) return false;
            if (rule.IsManualPin || rule.ManualTarget) return true;
            if (!rule.IsOff && !rule.IsComparison && (!rule.Automatic || (!string.IsNullOrEmpty(rule.Topology) && rule.Topology != CriticalThreadRule.AutomaticTopology)))
            {
                return true;
            }
            return false;
        }

        internal static bool IsMachineLocalOverrideKey(string key)
        {
            return string.Equals(key, ManualCorePlan.Key, StringComparison.Ordinal);
        }

        internal static bool IsRetiredKey(string key)
        {
            return string.IsNullOrEmpty(key)
                || GameProfile.IsRetiredOverrideKey(key)
                || PerformancePolicy.IsRetired(key)
                || string.Equals(key, PolicyCatalog.KeyPreset, StringComparison.Ordinal)
                || string.Equals(key, PolicyCatalog.KeyStandbyCleaner, StringComparison.Ordinal);
        }

        internal static bool IsPortableOverrideKey(string key)
        {
            if (string.IsNullOrEmpty(key) || IsRetiredKey(key) || IsMachineLocalOverrideKey(key)) return false;
            return PerformancePolicy.IsIntent(key)
                || string.Equals(key, PolicyCatalog.KeyBoost, StringComparison.Ordinal)
                || string.Equals(key, ThreadBoostSelection.Key, StringComparison.Ordinal)
                || string.Equals(key, PolicyCatalog.KeyGameScheduling, StringComparison.Ordinal)
                || string.Equals(key, CriticalThreadRule.Key, StringComparison.Ordinal);
        }

        internal static string SanitizeEntryName(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return null;
            string s = raw.Trim();
            if (s.IndexOf('\0') >= 0) return null;
            int slash = Math.Max(s.LastIndexOf('\\'), s.LastIndexOf('/'));
            if (slash >= 0)
            {
                s = s.Substring(slash + 1);
            }
            int colon = s.IndexOf(':');
            if (colon >= 0) return null;
            s = s.Trim();
            if (s.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            {
                s = s.Substring(0, s.Length - 4);
            }
            s = s.Trim().ToLowerInvariant();
            if (string.IsNullOrEmpty(s) || s == "." || s == "..") return null;
            return s;
        }

        private static string ReasonMessage(string reason)
        {
            switch (reason)
            {
            case "retired": return Lang.T("lib.preset.skip.retired");
            case "machine-local": return Lang.T("lib.preset.skip.local");
            case "unsupported-key": return Lang.T("lib.preset.skip.unsupported");
            default: return Lang.T("lib.preset.skip.invalid");
            }
        }

        private static bool TryReadInt(object raw, out int value)
        {
            value = 0;
            if (raw is int) { value = (int)raw; return true; }
            if (raw is long)
            {
                long l = (long)raw;
                if (l < int.MinValue || l > int.MaxValue) return false;
                value = (int)l;
                return true;
            }
            if (raw is double)
            {
                double d = (double)raw;
                if (double.IsNaN(d) || double.IsInfinity(d) || Math.Floor(d) != d) return false;
                if (d < int.MinValue || d > int.MaxValue) return false;
                value = (int)d;
                return true;
            }
            return false;
        }
    }
}
