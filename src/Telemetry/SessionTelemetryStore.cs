using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace PaviseApp
{
    internal sealed class SessionTelemetryEntry
    {
        internal string Id;
        internal string Game;
        internal string ProfileId;
        internal string StartedUtc;
        internal string EndedUtc;
        internal double DurationSeconds;
        internal string Preset;
        internal int FrameSamples;
        internal double? AverageFps;
        internal double? Low1Fps;
        internal double? Low01Fps;
        internal double? MedianFrameMs;
        internal int? Stutters;
        internal long? DpcOver1MsCount;
        internal int SuppressedCount;
        internal int PausedServiceCount;
        internal double? PeakGpuTempCelsius;
        internal double? AvgGpuTempCelsius;
        internal double? PeakGpuPowerWatts;
        internal double? AvgGpuPowerWatts;
        internal double? PeakCpuTempCelsius;
        internal double? AvgCpuTempCelsius;
        internal double? PeakCpuPowerWatts;
        internal double? AvgCpuPowerWatts;
        internal bool GpuThrottled;
        internal bool GpuThermalThrottled;
        internal readonly List<string> ThrottleFlags = new List<string>();
        internal string SettingsHash;
        internal readonly Dictionary<string, string> Settings = new Dictionary<string, string>(StringComparer.Ordinal);

        internal Dictionary<string, object> ToMap()
        {
            List<object> flags = new List<object>(ThrottleFlags.Count);
            foreach (string flag in ThrottleFlags)
            {
                flags.Add(flag);
            }
            Dictionary<string, object> settingsObj = new Dictionary<string, object>(StringComparer.Ordinal);
            foreach (KeyValuePair<string, string> pair in Settings)
            {
                settingsObj[pair.Key] = pair.Value;
            }
            return new Dictionary<string, object>(StringComparer.Ordinal)
            {
                { "id", Id },
                { "game", Game },
                { "profileId", ProfileId },
                { "startedUtc", StartedUtc },
                { "endedUtc", EndedUtc },
                { "durationSeconds", Round1(DurationSeconds) },
                { "preset", Preset },
                { "frameSamples", FrameSamples },
                { "averageFps", RoundOpt(AverageFps, 1) },
                { "low1Fps", RoundOpt(Low1Fps, 1) },
                { "low01Fps", RoundOpt(Low01Fps, 1) },
                { "medianFrameMs", RoundOpt(MedianFrameMs, 2) },
                { "stutters", Stutters.HasValue ? (object)Stutters.Value : null },
                { "dpcOver1MsCount", DpcOver1MsCount.HasValue ? (object)DpcOver1MsCount.Value : null },
                { "suppressedCount", SuppressedCount },
                { "pausedServiceCount", PausedServiceCount },
                { "peakGpuTempCelsius", RoundOpt(PeakGpuTempCelsius, 1) },
                { "avgGpuTempCelsius", RoundOpt(AvgGpuTempCelsius, 1) },
                { "peakGpuPowerWatts", RoundOpt(PeakGpuPowerWatts, 1) },
                { "avgGpuPowerWatts", RoundOpt(AvgGpuPowerWatts, 1) },
                { "peakCpuTempCelsius", RoundOpt(PeakCpuTempCelsius, 1) },
                { "avgCpuTempCelsius", RoundOpt(AvgCpuTempCelsius, 1) },
                { "peakCpuPowerWatts", RoundOpt(PeakCpuPowerWatts, 1) },
                { "avgCpuPowerWatts", RoundOpt(AvgCpuPowerWatts, 1) },
                { "gpuThrottled", GpuThrottled },
                { "gpuThermalThrottled", GpuThermalThrottled },
                { "throttleFlags", flags },
                { "settingsHash", SettingsHash },
                { "settings", settingsObj }
            };
        }

        internal static SessionTelemetryEntry FromMap(Dictionary<string, object> map)
        {
            if (map == null)
            {
                return null;
            }
            SessionTelemetryEntry entry = new SessionTelemetryEntry();
            entry.Id = Str(map, "id");
            entry.Game = Str(map, "game");
            entry.ProfileId = Str(map, "profileId");
            entry.StartedUtc = Str(map, "startedUtc");
            entry.EndedUtc = Str(map, "endedUtc");
            entry.DurationSeconds = Dbl(map, "durationSeconds") ?? 0.0;
            entry.Preset = Str(map, "preset") ?? "smart";
            entry.FrameSamples = (int)(Lng(map, "frameSamples") ?? 0L);
            entry.AverageFps = Dbl(map, "averageFps");
            entry.Low1Fps = Dbl(map, "low1Fps");
            entry.Low01Fps = Dbl(map, "low01Fps");
            entry.MedianFrameMs = Dbl(map, "medianFrameMs");
            long? stutters = Lng(map, "stutters");
            entry.Stutters = stutters.HasValue ? (int?)((int)stutters.Value) : null;
            entry.DpcOver1MsCount = Lng(map, "dpcOver1MsCount");
            entry.SuppressedCount = (int)(Lng(map, "suppressedCount") ?? 0L);
            entry.PausedServiceCount = (int)(Lng(map, "pausedServiceCount") ?? 0L);
            entry.PeakGpuTempCelsius = Dbl(map, "peakGpuTempCelsius");
            entry.AvgGpuTempCelsius = Dbl(map, "avgGpuTempCelsius");
            entry.PeakGpuPowerWatts = Dbl(map, "peakGpuPowerWatts");
            entry.AvgGpuPowerWatts = Dbl(map, "avgGpuPowerWatts");
            entry.PeakCpuTempCelsius = Dbl(map, "peakCpuTempCelsius");
            entry.AvgCpuTempCelsius = Dbl(map, "avgCpuTempCelsius");
            entry.PeakCpuPowerWatts = Dbl(map, "peakCpuPowerWatts");
            entry.AvgCpuPowerWatts = Dbl(map, "avgCpuPowerWatts");
            entry.GpuThrottled = Bool(map, "gpuThrottled");
            entry.GpuThermalThrottled = Bool(map, "gpuThermalThrottled");
            object rawFlags;
            if (map.TryGetValue("throttleFlags", out rawFlags))
            {
                List<object> flagList = rawFlags as List<object>;
                if (flagList != null)
                {
                    foreach (object item in flagList)
                    {
                        string text = item as string;
                        if (!string.IsNullOrEmpty(text)) entry.ThrottleFlags.Add(text);
                    }
                }
            }
            entry.SettingsHash = Str(map, "settingsHash");
            object rawSettings;
            if (map.TryGetValue("settings", out rawSettings))
            {
                Dictionary<string, object> settingsMap = rawSettings as Dictionary<string, object>;
                if (settingsMap != null)
                {
                    foreach (KeyValuePair<string, object> pair in settingsMap)
                    {
                        if (pair.Value != null)
                        {
                            entry.Settings[pair.Key] = Convert.ToString(pair.Value, CultureInfo.InvariantCulture);
                        }
                    }
                }
            }
            return string.IsNullOrEmpty(entry.Id) ? null : entry;
        }

        private static string Str(Dictionary<string, object> map, string key)
        {
            object value;
            return map.TryGetValue(key, out value) ? value as string : null;
        }

        private static double? Dbl(Dictionary<string, object> map, string key)
        {
            object value;
            if (!map.TryGetValue(key, out value) || value == null) return null;
            if (value is double) return (double)value;
            double parsed;
            return double.TryParse(Convert.ToString(value, CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture, out parsed) ? (double?)parsed : null;
        }

        private static long? Lng(Dictionary<string, object> map, string key)
        {
            object value;
            if (!map.TryGetValue(key, out value) || value == null) return null;
            if (value is double) return (long)Math.Round((double)value);
            long parsed;
            return long.TryParse(Convert.ToString(value, CultureInfo.InvariantCulture), NumberStyles.Integer, CultureInfo.InvariantCulture, out parsed) ? (long?)parsed : null;
        }

        private static bool Bool(Dictionary<string, object> map, string key)
        {
            object value;
            return map.TryGetValue(key, out value) && value is bool && (bool)value;
        }

        internal static double Round1(double value)
        {
            return Math.Round(value, 1);
        }

        internal static object RoundOpt(double? value, int decimals)
        {
            if (!value.HasValue || double.IsNaN(value.Value) || double.IsInfinity(value.Value))
            {
                return null;
            }
            return Math.Round(value.Value, decimals);
        }
    }

    internal static class SessionTelemetryStore
    {
        internal const int MaxEntries = 20;
        internal const string FileName = "Pavise.sessions.json";
        private static readonly object gate = new object();

        internal static string PathForTest;

        private static string FilePath
        {
            get
            {
                if (PathForTest != null) return PathForTest;
                string data = Paths.Data;
                return string.IsNullOrEmpty(data) ? null : Path.Combine(data, FileName);
            }
        }

        internal static List<SessionTelemetryEntry> Load()
        {
            lock (gate)
            {
                return LoadLocked();
            }
        }

        internal static SessionTelemetryEntry Latest()
        {
            lock (gate)
            {
                List<SessionTelemetryEntry> entries = LoadLocked();
                return entries.Count > 0 ? entries[0] : null;
            }
        }

        internal static SessionTelemetryEntry Find(string id)
        {
            lock (gate)
            {
                List<SessionTelemetryEntry> entries = LoadLocked();
                if (entries.Count == 0)
                {
                    return null;
                }
                if (string.IsNullOrEmpty(id) || string.Equals(id, "latest", StringComparison.OrdinalIgnoreCase))
                {
                    return entries[0];
                }
                foreach (SessionTelemetryEntry entry in entries)
                {
                    if (string.Equals(entry.Id, id, StringComparison.Ordinal))
                    {
                        return entry;
                    }
                }
                return null;
            }
        }

        internal static bool Add(SessionTelemetryEntry entry)
        {
            if (entry == null)
            {
                return false;
            }
            lock (gate)
            {
                string path = FilePath;
                if (string.IsNullOrEmpty(path))
                {
                    return false;
                }
                List<SessionTelemetryEntry> entries = LoadLocked();
                entries.Insert(0, entry);
                if (entries.Count > MaxEntries)
                {
                    entries.RemoveRange(MaxEntries, entries.Count - MaxEntries);
                }
                return SaveLocked(path, entries);
            }
        }

        internal static void ClearForTest()
        {
            lock (gate)
            {
                string path = FilePath;
                if (!string.IsNullOrEmpty(path) && File.Exists(path))
                {
                    try { File.Delete(path); }
                    catch { }
                }
            }
        }

        private static List<SessionTelemetryEntry> LoadLocked()
        {
            List<SessionTelemetryEntry> list = new List<SessionTelemetryEntry>();
            string path = FilePath;
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
            {
                return list;
            }
            try
            {
                Dictionary<string, object> doc = McpJson.Parse(File.ReadAllText(path, Encoding.UTF8)) as Dictionary<string, object>;
                object raw;
                if (doc == null || !doc.TryGetValue("entries", out raw))
                {
                    return list;
                }
                List<object> items = raw as List<object>;
                if (items == null)
                {
                    return list;
                }
                foreach (object item in items)
                {
                    SessionTelemetryEntry parsed = SessionTelemetryEntry.FromMap(item as Dictionary<string, object>);
                    if (parsed != null)
                    {
                        list.Add(parsed);
                    }
                    if (list.Count >= MaxEntries)
                    {
                        break;
                    }
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            catch (FormatException) { }
            return list;
        }

        private static bool SaveLocked(string path, List<SessionTelemetryEntry> entries)
        {
            try
            {
                string dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                {
                    Directory.CreateDirectory(dir);
                }
                List<object> serialized = new List<object>(entries.Count);
                foreach (SessionTelemetryEntry entry in entries)
                {
                    serialized.Add(entry.ToMap());
                }
                Dictionary<string, object> document = new Dictionary<string, object>(StringComparer.Ordinal)
                {
                    { "schema", 1 },
                    { "maxEntries", MaxEntries },
                    { "entries", serialized }
                };
                return AtomicFile.WriteLines(path, new[] { McpJson.Write(document) }, "session-telemetry");
            }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }

        internal static void ComputeFrameStats(IList<double> intervalsMs,
            out int samples, out double? averageFps, out double? low1Fps, out double? low01Fps, out double? medianFrameMs, out int? stutters)
        {
            samples = 0;
            averageFps = null;
            low1Fps = null;
            low01Fps = null;
            medianFrameMs = null;
            stutters = null;
            if (intervalsMs == null || intervalsMs.Count == 0)
            {
                return;
            }
            List<double> valid = new List<double>(intervalsMs.Count);
            double totalMs = 0.0;
            for (int i = 0; i < intervalsMs.Count; i++)
            {
                double ms = intervalsMs[i];
                if (!double.IsNaN(ms) && !double.IsInfinity(ms) && ms > 0.05 && ms <= 5000.0)
                {
                    valid.Add(ms);
                    totalMs += ms;
                }
            }
            if (valid.Count == 0)
            {
                return;
            }
            double[] sorted = valid.ToArray();
            Array.Sort(sorted);
            samples = sorted.Length;
            averageFps = totalMs > 0.0 ? (samples * 1000.0 / totalMs) : 0.0;
            medianFrameMs = BenchStats.Percentile(sorted, 0.5);
            low1Fps = BenchStats.SlowestAverageFps(sorted, 0.01);
            low01Fps = BenchStats.SlowestAverageFps(sorted, 0.001);
            double stutterLimit = Math.Max(medianFrameMs.Value * BenchStats.StutterRatio, medianFrameMs.Value + BenchStats.StutterMinimumExtraMs);
            int stutterCount = 0;
            for (int i = 0; i < sorted.Length; i++)
            {
                if (sorted[i] > stutterLimit)
                {
                    stutterCount++;
                }
            }
            stutters = stutterCount;
        }

        internal static void CaptureActiveSettings(GameProfile profile, bool guardEnabled, string presetName,
            out Dictionary<string, string> settings, out string hash)
        {
            settings = new Dictionary<string, string>(StringComparer.Ordinal);
            settings["global.GameModeOn"] = guardEnabled ? "1" : "0";
            settings["global.PerformancePreset"] = string.IsNullOrEmpty(presetName) ? "smart" : presetName;
            settings["global.PowerPlan"] = PowerPlan.EffectivePlanId ?? "managed";
            settings["global.LaptopPerformance"] = Settings.Load(LaptopPerfMode.PreferenceKey, false) ? "1" : "0";
            settings["global.GameDvrOff"] = Settings.Load("GameDvrOff", false) ? "1" : "0";
            settings["global." + PolicyCatalog.KeyGlobalTimer] = PerformancePolicy.EnvironmentPreference(PolicyCatalog.KeyGlobalTimer) ? "1" : "0";
            settings["global." + PolicyCatalog.KeyStandbyCleaner] = Settings.Load(PolicyCatalog.KeyStandbyCleaner, false) ? "1" : "0";
            StandbyCleanerOptions standbyOpts;
            if (!StandbyCleanerOptions.TryParse(Settings.LoadStr("GmStandbyCleanerOptionsV1", ""), out standbyOpts))
            {
                standbyOpts = StandbyCleanerOptions.Default;
            }
            settings["global.GmStandbyCleanerOptionsV1"] = standbyOpts.Serialize();
            settings["global." + LaboratoryPower.EppKey] = Settings.Load(LaboratoryPower.EppKey, false) ? "1" : "0";
            settings["global." + LaboratoryGpu.ClockKey] = Settings.Load(LaboratoryGpu.ClockKey, false) ? "1" : "0";
            settings["global." + LaboratoryGpu.PowerKey] = Settings.Load(LaboratoryGpu.PowerKey, false) ? "1" : "0";
            settings["global." + LaboratoryPower.IdleKey] = LaboratorySelection.CanonicalIdle(Settings.LoadStr(LaboratoryPower.IdleKey, "default"));

            using (PolicyResolver.BeginReadScope())
            {
                foreach (PolicyItem item in PolicyCatalog.All)
                {
                    if (PerformancePolicy.IsRetired(item.Key)) continue;
                    if (item.Key == PolicyCatalog.KeyPreset || item.Key == PolicyCatalog.KeyPowerPlan
                        || item.Key == PolicyCatalog.KeyGlobalTimer || item.Key == PolicyCatalog.KeyStandbyCleaner) continue;
                    settings["policy." + item.Key] = PolicyResolver.RawGlobalValue(item.Key) ?? item.Fallback;
                }
            }
            if (profile != null)
            {
                if (!string.IsNullOrEmpty(profile.Id))
                {
                    settings["game.ProfileId"] = profile.Id;
                }
                settings["game.ForceTrigger"] = profile.ForceTrigger ? "1" : "0";
                foreach (KeyValuePair<string, string> pair in profile.Overrides)
                {
                    if (!string.IsNullOrEmpty(pair.Key) && pair.Value != null)
                    {
                        settings["game." + pair.Key] = pair.Value;
                    }
                }
            }
            hash = ComputeHash(settings);
        }

        internal static string ComputeHash(IDictionary<string, string> settings)
        {
            if (settings == null || settings.Count == 0)
            {
                return "";
            }
            List<string> keys = new List<string>(settings.Keys);
            keys.Sort(StringComparer.Ordinal);
            StringBuilder builder = new StringBuilder(1024);
            foreach (string key in keys)
            {
                builder.Append(key).Append('=').Append(settings[key] ?? "").Append('\n');
            }
            using (SHA256 sha = SHA256.Create())
            {
                byte[] digest = sha.ComputeHash(Encoding.UTF8.GetBytes(builder.ToString()));
                return BitConverter.ToString(digest).Replace("-", "").ToLowerInvariant();
            }
        }

        internal static Dictionary<string, object> Compare(SessionTelemetryEntry baseline, SessionTelemetryEntry candidate)
        {
            if (baseline == null || candidate == null)
            {
                throw new ArgumentException("Both baseline and candidate sessions are required");
            }
            Dictionary<string, object> metrics = new Dictionary<string, object>(StringComparer.Ordinal)
            {
                { "averageFpsDelta", OptDelta(baseline.AverageFps, candidate.AverageFps, 1) },
                { "averageFpsDeltaPercent", OptPercentDelta(baseline.AverageFps, candidate.AverageFps) },
                { "low1FpsDelta", OptDelta(baseline.Low1Fps, candidate.Low1Fps, 1) },
                { "low1FpsDeltaPercent", OptPercentDelta(baseline.Low1Fps, candidate.Low1Fps) },
                { "low01FpsDelta", OptDelta(baseline.Low01Fps, candidate.Low01Fps, 1) },
                { "low01FpsDeltaPercent", OptPercentDelta(baseline.Low01Fps, candidate.Low01Fps) },
                { "medianFrameMsDelta", OptDelta(baseline.MedianFrameMs, candidate.MedianFrameMs, 2) },
                { "stuttersDelta", baseline.Stutters.HasValue && candidate.Stutters.HasValue ? (object)(candidate.Stutters.Value - baseline.Stutters.Value) : null },
                { "dpcOver1MsDelta", baseline.DpcOver1MsCount.HasValue && candidate.DpcOver1MsCount.HasValue ? (object)(candidate.DpcOver1MsCount.Value - baseline.DpcOver1MsCount.Value) : null },
                { "suppressedCountDelta", candidate.SuppressedCount - baseline.SuppressedCount },
                { "pausedServiceCountDelta", candidate.PausedServiceCount - baseline.PausedServiceCount },
                { "peakGpuTempDeltaCelsius", OptDelta(baseline.PeakGpuTempCelsius, candidate.PeakGpuTempCelsius, 1) },
                { "peakGpuPowerDeltaWatts", OptDelta(baseline.PeakGpuPowerWatts, candidate.PeakGpuPowerWatts, 1) },
                { "peakCpuPowerDeltaWatts", OptDelta(baseline.PeakCpuPowerWatts, candidate.PeakCpuPowerWatts, 1) }
            };

            SortedSet<string> allKeys = new SortedSet<string>(StringComparer.Ordinal);
            foreach (string key in baseline.Settings.Keys) allKeys.Add(key);
            foreach (string key in candidate.Settings.Keys) allKeys.Add(key);
            List<object> settingsDelta = new List<object>();
            foreach (string key in allKeys)
            {
                string before;
                string after;
                baseline.Settings.TryGetValue(key, out before);
                candidate.Settings.TryGetValue(key, out after);
                if (!string.Equals(before, after, StringComparison.Ordinal))
                {
                    settingsDelta.Add(new Dictionary<string, object>(StringComparer.Ordinal)
                    {
                        { "key", key },
                        { "baseline", before },
                        { "candidate", after }
                    });
                }
            }
            bool settingsChanged = !string.Equals(baseline.SettingsHash, candidate.SettingsHash, StringComparison.Ordinal) || settingsDelta.Count > 0;
            return new Dictionary<string, object>(StringComparer.Ordinal)
            {
                { "baseline", baseline.ToMap() },
                { "candidate", candidate.ToMap() },
                { "metrics", metrics },
                { "settingsChanged", settingsChanged },
                { "baselineSettingsHash", baseline.SettingsHash },
                { "candidateSettingsHash", candidate.SettingsHash },
                { "settingsDelta", settingsDelta }
            };
        }

        private static object OptDelta(double? before, double? after, int decimals)
        {
            if (!before.HasValue || !after.HasValue) return null;
            return Math.Round(after.Value - before.Value, decimals);
        }

        private static object OptPercentDelta(double? before, double? after)
        {
            if (!before.HasValue || !after.HasValue || Math.Abs(before.Value) < 1e-6) return null;
            return Math.Round((after.Value - before.Value) * 100.0 / before.Value, 1);
        }
    }

    internal static class SessionTelemetryRecorder
    {
        private const int MaxFrameIntervals = 120000;
        private static readonly object gate = new object();
        private static long nextSequenceId;

        private static bool active;
        private static bool bench;
        private static string game;
        private static string profileId;
        private static string preset;
        private static DateTime startedUtc;
        private static int targetPid;
        private static long targetBirth;
        private static readonly List<double> frameIntervalsMs = new List<double>();
        private static long? dpcOver1MsCount;
        private static readonly HashSet<string> pausedServices = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private static double gpuTempSum, peakGpuTemp;
        private static int gpuTempCount;
        private static double gpuPowerSum, peakGpuPower;
        private static int gpuPowerCount;
        private static double cpuTempSum, peakCpuTemp;
        private static int cpuTempCount;
        private static double cpuPowerSum, peakCpuPower;
        private static int cpuPowerCount;
        private static bool gpuThrottled;
        private static bool gpuThermalThrottled;
        private static readonly SortedSet<string> throttleFlags = new SortedSet<string>(StringComparer.Ordinal);
        private static Dictionary<string, string> capturedSettings = new Dictionary<string, string>(StringComparer.Ordinal);
        private static string capturedSettingsHash;

        internal static void BeginSession(string gameName, string activeProfileId, int pid, long birth,
            string presetName, bool isBenchSession, Dictionary<string, string> settingsSnapshot, string settingsHash)
        {
            lock (gate)
            {
                ResetLocked();
                active = true;
                bench = isBenchSession;
                game = gameName;
                profileId = activeProfileId;
                preset = presetName ?? "smart";
                startedUtc = DateTime.UtcNow;
                targetPid = pid;
                targetBirth = birth;
                capturedSettings = settingsSnapshot ?? new Dictionary<string, string>(StringComparer.Ordinal);
                capturedSettingsHash = settingsHash ?? "";
            }
        }

        internal static void UpdateTarget(int pid, long birth)
        {
            if (pid <= 0) return;
            lock (gate)
            {
                if (!active || bench) return;
                targetPid = pid;
                targetBirth = birth;
            }
        }

        internal static void RecordFrameIntervals(int pid, long birth, IList<double> intervalsMs)
        {
            if (intervalsMs == null || intervalsMs.Count == 0) return;
            lock (gate)
            {
                if (!active || bench) return;
                if (targetPid > 0 && pid > 0 && pid != targetPid) return;
                if (targetBirth > 0 && birth > 0 && birth != targetBirth) return;
                for (int i = 0; i < intervalsMs.Count; i++)
                {
                    if (frameIntervalsMs.Count >= MaxFrameIntervals)
                    {
                        break;
                    }
                    double ms = intervalsMs[i];
                    if (!double.IsNaN(ms) && !double.IsInfinity(ms) && ms > 0.05 && ms <= 5000.0)
                    {
                        frameIntervalsMs.Add(ms);
                    }
                }
            }
        }

        internal static void RecordDpcAttribution(InterruptAttributionResult result)
        {
            if (result == null || !result.Ok || result.Incomplete || result.Lossy) return;
            long count = 0L;
            foreach (DriverInterrupt driver in result.Drivers)
            {
                if (driver != null && driver.DpcOver1Ms > 0)
                {
                    count += driver.DpcOver1Ms;
                }
            }
            lock (gate)
            {
                if (!active || bench) return;
                dpcOver1MsCount = (dpcOver1MsCount ?? 0L) + count;
            }
        }

        internal static void RecordPausedServices(IEnumerable<string> services)
        {
            if (services == null) return;
            lock (gate)
            {
                if (!active || bench) return;
                foreach (string name in services)
                {
                    if (!string.IsNullOrWhiteSpace(name))
                    {
                        pausedServices.Add(name.Trim());
                    }
                }
            }
        }

        internal static void RecordThermal(ThermalPowerSnapshot snapshot)
        {
            if (snapshot == null) return;
            lock (gate)
            {
                if (!active || bench) return;
                if (snapshot.GpuTemperatureCelsius.HasValue)
                {
                    double t = snapshot.GpuTemperatureCelsius.Value;
                    gpuTempSum += t;
                    gpuTempCount++;
                    if (gpuTempCount == 1 || t > peakGpuTemp) peakGpuTemp = t;
                }
                if (snapshot.GpuBoardPowerWatts.HasValue)
                {
                    double w = snapshot.GpuBoardPowerWatts.Value;
                    gpuPowerSum += w;
                    gpuPowerCount++;
                    if (gpuPowerCount == 1 || w > peakGpuPower) peakGpuPower = w;
                }
                if (snapshot.CpuTemperatureCelsius.HasValue)
                {
                    double t = snapshot.CpuTemperatureCelsius.Value;
                    cpuTempSum += t;
                    cpuTempCount++;
                    if (cpuTempCount == 1 || t > peakCpuTemp) peakCpuTemp = t;
                }
                if (snapshot.CpuPackagePowerWatts.HasValue)
                {
                    double w = snapshot.CpuPackagePowerWatts.Value;
                    cpuPowerSum += w;
                    cpuPowerCount++;
                    if (cpuPowerCount == 1 || w > peakCpuPower) peakCpuPower = w;
                }
                if (snapshot.GpuThrottled) gpuThrottled = true;
                if (snapshot.GpuThermalThrottled) gpuThermalThrottled = true;
                if (!string.IsNullOrEmpty(snapshot.GpuThrottleReasons))
                {
                    foreach (string flag in snapshot.GpuThrottleReasons.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
                    {
                        throttleFlags.Add(flag);
                    }
                }
            }
        }

        internal static void DiscardSession()
        {
            lock (gate)
            {
                ResetLocked();
            }
        }

        internal static SessionTelemetryEntry CompleteAndSave(string finishedGame, double durationSeconds, int suppressedCount,
            Dictionary<string, string> finalSettings, string finalSettingsHash)
        {
            SessionTelemetryEntry entry;
            lock (gate)
            {
                if (!active || bench)
                {
                    ResetLocked();
                    return null;
                }
                DateTime ended = DateTime.UtcNow;
                long seq = System.Threading.Interlocked.Increment(ref nextSequenceId);
                entry = new SessionTelemetryEntry();
                entry.Id = "sess-" + ended.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + "-" + seq.ToString(CultureInfo.InvariantCulture);
                entry.Game = string.IsNullOrEmpty(finishedGame) ? game : finishedGame;
                entry.ProfileId = profileId;
                entry.StartedUtc = startedUtc.ToString("o", CultureInfo.InvariantCulture);
                entry.EndedUtc = ended.ToString("o", CultureInfo.InvariantCulture);
                entry.DurationSeconds = Math.Max(0.0, durationSeconds);
                entry.Preset = preset;

                int samples, stuttersVal;
                double? avgFps, low1, low01, medMs;
                int? stutters;
                SessionTelemetryStore.ComputeFrameStats(frameIntervalsMs, out samples, out avgFps, out low1, out low01, out medMs, out stutters);
                entry.FrameSamples = samples;
                entry.AverageFps = avgFps;
                entry.Low1Fps = low1;
                entry.Low01Fps = low01;
                entry.MedianFrameMs = medMs;
                entry.Stutters = stutters;
                stuttersVal = stutters ?? 0;

                entry.DpcOver1MsCount = dpcOver1MsCount;
                entry.SuppressedCount = Math.Max(0, suppressedCount);
                entry.PausedServiceCount = pausedServices.Count;

                if (gpuTempCount > 0) { entry.PeakGpuTempCelsius = peakGpuTemp; entry.AvgGpuTempCelsius = gpuTempSum / gpuTempCount; }
                if (gpuPowerCount > 0) { entry.PeakGpuPowerWatts = peakGpuPower; entry.AvgGpuPowerWatts = gpuPowerSum / gpuPowerCount; }
                if (cpuTempCount > 0) { entry.PeakCpuTempCelsius = peakCpuTemp; entry.AvgCpuTempCelsius = cpuTempSum / cpuTempCount; }
                if (cpuPowerCount > 0) { entry.PeakCpuPowerWatts = peakCpuPower; entry.AvgCpuPowerWatts = cpuPowerSum / cpuPowerCount; }

                entry.GpuThrottled = gpuThrottled;
                entry.GpuThermalThrottled = gpuThermalThrottled;
                foreach (string flag in throttleFlags) entry.ThrottleFlags.Add(flag);

                Dictionary<string, string> useSettings = finalSettings != null && finalSettings.Count > 0 ? finalSettings : capturedSettings;
                entry.SettingsHash = !string.IsNullOrEmpty(finalSettingsHash) ? finalSettingsHash : capturedSettingsHash;
                foreach (KeyValuePair<string, string> pair in useSettings)
                {
                    entry.Settings[pair.Key] = pair.Value;
                }
                ResetLocked();
            }
            SessionTelemetryStore.Add(entry);
            return entry;
        }

        private static void ResetLocked()
        {
            active = false;
            bench = false;
            game = null;
            profileId = null;
            preset = null;
            startedUtc = DateTime.MinValue;
            targetPid = 0;
            targetBirth = 0L;
            frameIntervalsMs.Clear();
            dpcOver1MsCount = null;
            pausedServices.Clear();
            gpuTempSum = peakGpuTemp = 0.0;
            gpuTempCount = 0;
            gpuPowerSum = peakGpuPower = 0.0;
            gpuPowerCount = 0;
            cpuTempSum = peakCpuTemp = 0.0;
            cpuTempCount = 0;
            cpuPowerSum = peakCpuPower = 0.0;
            cpuPowerCount = 0;
            gpuThrottled = false;
            gpuThermalThrottled = false;
            throttleFlags.Clear();
            capturedSettings = new Dictionary<string, string>(StringComparer.Ordinal);
            capturedSettingsHash = null;
        }
    }
}
