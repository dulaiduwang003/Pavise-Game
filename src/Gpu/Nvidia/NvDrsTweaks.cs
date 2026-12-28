using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;

namespace PaviseApp
{
    internal static class NvDrsTweaks
    {
        internal const string ListKey = "NvDrsList";

        private const string SnapPrefix = "NvDrs_";

        public const string KeyPState = "pstate";

        public const string KeyFrl = "frl";

        public const string KeySmooth = "smooth";

        public const string KeyShaderCache = "shadercache";

        public const string KeyAnsel = "ansel";

        public const string KeyRebarFeat = "rebarfeat";

        public const string KeyRebarOpt = "rebaropt";

        public const string KeyRebarSize = "rebarsize";

        public const string KeyDlssOvr = "dlssovr";

        public const string KeyDlssPreset = "dlsspreset";

        public const string KeyForceP2 = "forcep2";

        public const string KeyShaderOn = "shaderon";

        public const string KeyMaxFrames = "maxframes";

        public const string KeyOglThread = "oglthread";

        internal const string OglKeepListKey = "NvOglThreadKeepV1";

        private const char AppliedSep = '~';

        internal const string DriverFailureAction = "NvDriverProfile";

        private const string InvalidJournalReason = "NVIDIA recovery journal is unreadable or invalid";

        private static readonly INvDrsDriver Driver = new NativeNvDrsDriver();

#if PAVISE_SELFTEST
        internal static Func<uint> DriverVersionForTest;
#endif

        public static readonly string[] RebarKeys = new string[3] { "rebarfeat", "rebaropt", "rebarsize" };

        public static readonly string[] DlssKeys = new string[2] { "dlssovr", "dlsspreset" };

        private static readonly object sync = GameNvNativeGate.SyncRoot;

        private static bool dlssGateLogged;

        private static readonly Dictionary<string, long> restoreRetryAt = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);

        private static readonly Dictionary<string, int> restoreFailures = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        private static readonly Dictionary<string, string> automaticPhases = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, long> automaticSessions = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        private static long automaticSession;

        internal static void BeginAutomaticSession(long session)
        {
            lock (sync)
            {
                if (session <= automaticSession) return;
                automaticSession = session;
                foreach (string name in new List<string>(automaticPhases.Keys))
                {
                    string phase = automaticPhases[name];
                    automaticPhases[name] = session + phase.Substring(phase.IndexOf(':'));
                    automaticSessions[name] = session;
                }
            }
        }

        // 同一真实游戏会话中重新访问配置时 保留该配置原有预算
        internal static void SyncAutomaticPhase(string executable, long session, int configuration)
        {
            if (string.IsNullOrEmpty(executable)) return;
            lock (sync)
            {
                if (session < automaticSession) return;
                BeginAutomaticSession(session);
                string name = Path.GetFileName(executable);
                long previous;
                if (automaticSessions.TryGetValue(name, out previous) && session < previous) return;
                automaticSessions[name] = session;
                automaticPhases[name] = session + ":" + configuration;
            }
        }

        private static void IsolateInvalidJournal(string executable)
        {
            // 隔离同一故障期间 保留最初失败及其恢复记录
            if (ActionFailureStore.IsBlocked(DriverFailureAction, executable)
                && ActionFailureStore.FailureReason(DriverFailureAction, executable) == InvalidJournalReason) return;
            ActionFailureStore.Trip(DriverFailureAction, executable, InvalidJournalReason,
                "NVIDIA DRS | GPU/driver context unavailable");
        }

        // 逐游戏「显卡最高性能」写进这款游戏的驱动配置后一直保留 只在关闭这款游戏的开关 移出游戏库 卸载或重置软件数据时恢复
        // 驱动只在游戏启动时读取这项 退局撤销会让下次启动时的写入赶不上 也会顺带撤掉用户自己设的同一值
        internal const string KeepListKey = "NvMaxPerfKeepV1";

        internal static HashSet<string> KeptExecutables()
        {
            var kept = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string name in Settings.LoadStr(KeepListKey, "").Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
                kept.Add(name.Trim());
            return kept;
        }

        private static bool SaveKept(HashSet<string> kept)
        {
            var names = new List<string>(kept);
            names.Sort(StringComparer.OrdinalIgnoreCase);
            return Settings.SaveStr(KeepListKey, string.Join(";", names.ToArray()));
        }

        internal static bool IsKept(string executable)
        {
            return !string.IsNullOrEmpty(executable) && KeptExecutables().Contains(Path.GetFileName(executable));
        }

        internal static bool KeptKey(string executable, string key)
        {
            if (key == KeyOglThread) return IsOglKept(executable);
            return (key == KeyPState || key == KeyForceP2) && IsKept(executable);
        }

        internal static HashSet<string> OglKeptExecutables()
        {
            var kept = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string name in Settings.LoadStr(OglKeepListKey, "").Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
                kept.Add(name.Trim());
            return kept;
        }

        internal static bool IsOglKept(string executable)
        {
            return !string.IsNullOrEmpty(executable) && OglKeptExecutables().Contains(Path.GetFileName(executable));
        }

        internal static bool KeepOgl(string executable)
        {
            string name = Path.GetFileName(executable ?? "");
            if (string.IsNullOrEmpty(name)) return false;
            lock (sync)
            {
                HashSet<string> kept = OglKeptExecutables();
                if (!kept.Add(name)) return true;
                var names = new List<string>(kept);
                names.Sort(StringComparer.OrdinalIgnoreCase);
                return Settings.SaveStr(OglKeepListKey, string.Join(";", names.ToArray()));
            }
        }

        internal static bool NeedsKeptOglWrite(string executable)
        {
            if (!IsOglKept(executable)) return false;
            string stored;
            Dictionary<string, string> snapshot = ParseSnapshot(Settings.LoadStr(SnapPrefix + Path.GetFileName(executable), ""));
            return !snapshot.TryGetValue(KeyOglThread, out stored) || stored.IndexOf(AppliedSep) < 0;
        }

        internal static bool WriteKeptOgl(string executablePath)
        {
            if (!IsOglKept(executablePath) || !DriverAvailable()) return false;
            bool retry;
            List<string> failed = ApplyForGame(executablePath, new NvGamePlan { MaxPerf = IsKept(executablePath), Automatic = true }, out retry);
            return failed != null && failed.Count == 0;
        }

        internal static bool ReleaseOgl(string executable)
        {
            string name = Path.GetFileName(executable ?? "");
            if (string.IsNullOrEmpty(name)) return false;
            lock (sync)
            {
                HashSet<string> kept = OglKeptExecutables();
                if (kept.Remove(name))
                {
                    var names = new List<string>(kept);
                    names.Sort(StringComparer.OrdinalIgnoreCase);
                    if (!Settings.SaveStr(OglKeepListKey, string.Join(";", names.ToArray()))) return false;
                }
                RestoreTarget(name, KeyOglThread);
                Dictionary<string, string> snapshot = ParseSnapshot(Settings.LoadStr(SnapPrefix + name, ""));
                return !snapshot.ContainsKey(KeyOglThread);
            }
        }

        // 有保留中的最高性能优先 退局恢复时不把这项记成已恢复
        internal static bool HasKeptMaxPerf
        {
            get
            {
                foreach (string executable in KeptExecutables())
                {
                    Dictionary<string, string> snapshot = ParseSnapshot(Settings.LoadStr(SnapPrefix + executable, ""));
                    if (snapshot.ContainsKey(KeyPState) || snapshot.ContainsKey(KeyForceP2)) return true;
                }
                return false;
            }
        }

        // 还没写过或被外部改掉 需要趁游戏没运行时补写
        internal static bool NeedsKeptWrite(string executable)
        {
            if (!IsKept(executable)) return false;
            string stored;
            Dictionary<string, string> snapshot = ParseSnapshot(Settings.LoadStr(SnapPrefix + Path.GetFileName(executable), ""));
            return !snapshot.TryGetValue(KeyPState, out stored) || stored.IndexOf(AppliedSep) < 0;
        }

        internal static bool Keep(string executable)
        {
            string name = Path.GetFileName(executable ?? "");
            if (string.IsNullOrEmpty(name)) return false;
            lock (sync)
            {
                HashSet<string> kept = KeptExecutables();
                return !kept.Add(name) || SaveKept(kept);
            }
        }

        // 只写最高性能优先 调用方保证这款游戏没有在运行或预写其他项
        internal static bool WriteKept(string executablePath)
        {
            if (!IsKept(executablePath) || !DriverAvailable()) return false;
            bool retry;
            List<string> failed = ApplyForGame(executablePath, new NvGamePlan { MaxPerf = true, Automatic = true }, out retry);
            return failed != null && failed.Count == 0;
        }

        // 关闭开关或移出游戏库 立即还原这款游戏的原值
        internal static bool Release(string executable)
        {
            string name = Path.GetFileName(executable ?? "");
            if (string.IsNullOrEmpty(name)) return false;
            lock (sync)
            {
                HashSet<string> kept = KeptExecutables();
                if (kept.Remove(name) && !SaveKept(kept)) return false;
                RestoreTarget(name, KeyPState);
                RestoreTarget(name, KeyForceP2);
                Dictionary<string, string> snapshot = ParseSnapshot(Settings.LoadStr(SnapPrefix + name, ""));
                return !snapshot.ContainsKey(KeyPState) && !snapshot.ContainsKey(KeyForceP2);
            }
        }

        // 只剩保留中的最高性能优先时不算待恢复
        public static bool HasGameResidue
        {
            get
            {
                string list = Settings.LoadStr(ListKey, "");
                if (list.Length == 0) return false;
                foreach (string executable in list.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    string raw;
                    if (!Settings.TryLoadStr(SnapPrefix + executable, out raw)) return true;
                    Dictionary<string, string> snapshot = ParseSnapshot(raw);
                    if (snapshot.Count == 0) return true;
                    foreach (string key in snapshot.Keys) if (!KeptKey(executable, key)) return true;
                }
                return false;
            }
        }

        // 重置软件数据前先还原保留的最高性能优先 否则原值记录会随设置一起清掉
        internal static bool RestoreKept()
        {
            RestoreKind(KeyPState);
            RestoreKind(KeyForceP2);
            RestoreKind(KeyOglThread);
            return !HasSnapshotFor(KeyPState) && !HasSnapshotFor(KeyForceP2) && !HasSnapshotFor(KeyOglThread);
        }

        internal static bool PlanSatisfied(string executable, NvGamePlan plan)
        {
            if (string.IsNullOrEmpty(executable) || plan == null || plan.Empty) return false;
            lock (sync)
            {
                string name = Path.GetFileName(executable);
                List<KeyValuePair<string, uint>> desired = BuildDesired(plan);
                if (IsOglKept(name)) desired.Add(new KeyValuePair<string, uint>(KeyOglThread, 1u));
                if (desired.Count == 0 || ActionFailureStore.IsBlocked(DriverFailureAction, name)) return false;
                foreach (var setting in desired) if (ActionFailureStore.IsBlocked(FailureActionFor(setting.Key), name)) return false;
                return Settings.LoadStr(SatKey(name), "") == SatSignature(desired);
            }
        }

        private static uint CurrentDriverVersion()
        {
#if PAVISE_SELFTEST
            return DriverVersionForTest == null ? 0 : DriverVersionForTest();
#endif
            return NvApi.DriverVersion();
        }

        internal static uint SettingIdOf(string key)
        {
            switch (key)
            {
            case "pstate":
                return 274197361u;
            case "frl":
                return 277041154u;
            case "smooth":
                return 2966652096u;
            case "shadercache":
                return 11306135u;
            case "ansel":
                return 271965065u;
            case "rebarfeat":
                return 983226u;
            case "rebaropt":
                return 983227u;
            case "rebarsize":
                return 983295u;
            case "dlssovr":
                return 283385345u;
            case "dlsspreset":
                return 283385331u;
            case "forcep2":
                return 1343646814u;
            case "shaderon":
                return 1675263u;
            case "maxframes":
                return 8102046u;
            case "oglthread":
                return 549528094u;
            default:
                return 0u;
            }
        }

        private static int TryGetDwordOf(IntPtr session, IntPtr profile, string key, out uint value)
        {
            uint settingId = SettingIdOf(key);
            if (settingId == 0)
            {
                value = 0u;
                return -1;
            }
            return Driver.TryGetDword(session, profile, settingId, out value);
        }

        private static bool SetDwordOf(IntPtr session, IntPtr profile, string key, uint value, out int status)
        {
            uint settingId = SettingIdOf(key);
            if (settingId == 0)
            {
                status = 0;
                return false;
            }
            return Driver.SetDword(session, profile, settingId, value, out status);
        }

        private static bool DeleteSettingOf(IntPtr session, IntPtr profile, string key)
        {
            uint settingId = SettingIdOf(key);
            if (settingId == 0)
            {
                return false;
            }
            return Driver.DeleteSetting(session, profile, settingId);
        }

        internal static bool IsDlssCapableName(string gpuName)
        {
            if (string.IsNullOrEmpty(gpuName))
            {
                return false;
            }
            return Regex.IsMatch(gpuName, "\\bRTX\\b", RegexOptions.IgnoreCase);
        }

        public static bool DlssGpuCapable()
        {
            try
            {
                GpuAdapter[] adapters = GpuInventory.Adapters();
                foreach (GpuAdapter gpuAdapter in adapters)
                {
                    if (gpuAdapter.Vendor == GpuVendor.Nvidia && IsDlssCapableName(gpuAdapter.Name))
                    {
                        return true;
                    }
                }
            }
            catch
            {
            }
            return false;
        }

        internal static bool DriverAvailable()
        {
            try
            {
                return Driver.Available;
            }
            catch
            {
                return false;
            }
        }

        public static bool DlssDriverSupported()
        {
            if (Driver.Available)
            {
                return CurrentDriverVersion() >= 56614;
            }
            return false;
        }

        public static bool DlssOverrideSupported()
        {
            if (DlssDriverSupported())
            {
                return DlssGpuCapable();
            }
            return false;
        }

        internal static List<KeyValuePair<string, uint>> BuildDesired(NvGamePlan plan)
        {
            List<KeyValuePair<string, uint>> list = new List<KeyValuePair<string, uint>>();
            if (plan == null)
            {
                return list;
            }
            if (plan.MaxPerf)
            {
                list.Add(new KeyValuePair<string, uint>("pstate", 1u));
                if (!plan.Automatic)
                {
                    list.Add(new KeyValuePair<string, uint>("forcep2", 0u));
                }
            }
            if (plan.Rebar)
            {
                list.Add(new KeyValuePair<string, uint>("rebarfeat", 1u));
                list.Add(new KeyValuePair<string, uint>("rebaropt", 1u));
                list.Add(new KeyValuePair<string, uint>("rebarsize", plan.RebarLarge ? NvApi.RebarSizeLarge : NvApi.RebarSizeDefault));
            }
            string dlssMode = plan.DlssMode;
            switch (dlssMode)
            {
            case "latest":
            case "j":
            case "k":
                if (DlssOverrideSupported())
                {
                    list.Add(new KeyValuePair<string, uint>("dlssovr", 1u));
                    list.Add(new KeyValuePair<string, uint>("dlsspreset", (dlssMode == "j") ? 10u : ((dlssMode == "k") ? 11u : 16777215u)));
                }
                else if (!dlssGateLogged)
                {
                    dlssGateLogged = true;
                    Logger.Log(() => (!DlssGpuCapable()) ? Lang.T("log.nvdrstweaks.5") : (Lang.T("log.nvdrstweaks.6") + FormatDriver(CurrentDriverVersion()) + Lang.T("log.nvdrstweaks.4")));
                }
                break;
            }
            return list;
        }

        internal static string FormatDriver(uint version)
        {
            if (version == 0)
            {
                return Lang.T("t.nvdrstweaks.7");
            }
            return version / 100 + "." + (version % 100).ToString("00");
        }

        private static string SatKey(string exeName)
        {
            return "NvDrsSat_" + exeName;
        }

        internal static string SnapOrig(string stored)
        {
            int matchIndex = stored.IndexOf('~');
            if (matchIndex >= 0)
            {
                return stored.Substring(0, matchIndex);
            }
            return stored;
        }

        internal static bool TrySnapApplied(string stored, out uint applied)
        {
            applied = 0u;
            int matchIndex = stored.IndexOf('~');
            if (matchIndex < 0)
            {
                return false;
            }
            string substringResult = stored.Substring(matchIndex + 1);
            int matchIndex2 = substringResult.IndexOf(',');
            return uint.TryParse((matchIndex2 < 0) ? substringResult : substringResult.Substring(0, matchIndex2), out applied);
        }

        private static bool MatchesApplied(string stored, uint current)
        {
            int matchIndex = stored.IndexOf('~');
            if (matchIndex < 0)
            {
                return false;
            }
            string[] substringParts = stored.Substring(matchIndex + 1).Split(',');
            foreach (string s in substringParts)
            {
                uint result;
                if (uint.TryParse(s, out result) && result == current)
                {
                    return true;
                }
            }
            return false;
        }

        private static string PrepareWriteReceipt(string stored, uint desired)
        {
            string desiredText = desired.ToString();
            uint applied;
            if (TrySnapApplied(stored, out applied) && applied != desired)
            {
                desiredText = desiredText + "," + applied;
            }
            return SnapOrig(stored) + '~' + desiredText;
        }

        private static string SatSignature(List<KeyValuePair<string, uint>> desired)
        {
            List<string> list = new List<string>();
            foreach (KeyValuePair<string, uint> item in desired)
            {
                list.Add(item.Key + "=" + item.Value);
            }
            list.Sort(StringComparer.Ordinal);
            return "d" + CurrentDriverVersion() + "|" + string.Join(",", list.ToArray());
        }

        public static List<string> ApplyForGame(string exePath, NvGamePlan plan)
        {
            bool retryLater;
            return ApplyForGame(exePath, plan, out retryLater);
        }

#if PAVISE_SELFTEST
        internal static Func<long> RestoreClockForTest;
        static NvDrsTweaks()
        {
            Settings.AfterTransientResetForTest += delegate
            {
                lock (sync) { restoreRetryAt.Clear(); restoreFailures.Clear(); RestoreClockForTest = null; DriverVersionForTest = null; }
            };
        }
#endif

        private static long RestoreClock()
        {
#if PAVISE_SELFTEST
            if (RestoreClockForTest != null) return RestoreClockForTest();
#endif
            return AutoCores.NowTicks;
        }

        internal static string FailureActionFor(string key)
        {
            switch (key)
            {
            case "pstate":
            case "forcep2":
                return "NvMaxPerf";
            case "shadercache":
            case "shaderon":
                return "NvShaderCache";
            case "smooth":
                return "NvSmoothMotion";
            case "rebarfeat":
            case "rebaropt":
            case "rebarsize":
                return "NvRebar";
            case "dlssovr":
            case "dlsspreset":
                return "NvDlss";
            case "oglthread":
                return "NvOglThreads";
            default:
                return "NvSetting_" + key;
            }
        }

        private static string RestoreKey(string exeName, string action)
        {
            string phase;
            if (!automaticPhases.TryGetValue(exeName, out phase))
            {
                phase = automaticSession + ":startup";
                automaticPhases[exeName] = phase;
                automaticSessions[exeName] = automaticSession;
            }
            return exeName + "|" + phase + "|" + action;
        }

        private static void ScheduleRestore(string exeName, string action)
        {
            string key = RestoreKey(exeName, action);
            int value;
            restoreFailures.TryGetValue(key, out value);
            value = Math.Min(value + 1, 3);
            restoreFailures[key] = value;
            restoreRetryAt[key] = RestoreClock() + TimeSpan.FromSeconds(4 << value - 1).Ticks;
            ReportRestoreSchedule(exeName, action);
            if (value == 3) Logger.ErrorFormat("NVIDIA 恢复连续失败三次后暂停： {0} / {1}；保留恢复回执", "NVIDIA recovery paused after 3 failures: {0} / {1}; recovery receipt retained", exeName, action);
        }

        private static bool RestoreExhausted(string exeName, string action)
        {
            int failures;
            return restoreFailures.TryGetValue(RestoreKey(exeName, action), out failures) && failures >= 3;
        }

        private static bool RestoreDue(string exeName, string action)
        {
            if (RestoreExhausted(exeName, action)) { ReportRestoreSchedule(exeName, action); return false; }
            long value;
            if (restoreRetryAt.TryGetValue(RestoreKey(exeName, action), out value))
            {
                if (RestoreClock() < value) { ReportRestoreSchedule(exeName, action); return false; }
            }
            return true;
        }

        private static void ReportRestoreSchedule(string executable, string action)
        {
            if (RestoreExhausted(executable, action)) { RecoveryAttemptTrace.Exhausted(); return; }
            long due;
            if (restoreRetryAt.TryGetValue(RestoreKey(executable, action), out due))
                RecoveryAttemptTrace.DeferredFor(TimeSpan.FromTicks(Math.Max(0, due - RestoreClock())));
        }

        private static bool SaveGameSnapshot(string exeName, Dictionary<string, string> snapshot)
        {
            if (!Settings.SaveStrDurable("NvDrs_" + exeName, SerializeSnapshot(snapshot)))
            {
                return false;
            }
            if (snapshot.Count > 0)
            {
                return AddToList(exeName);
            }
            List<string> list = new List<string>(Settings.LoadStr("NvDrsList", "").Split(new char[1] { ';' }, StringSplitOptions.RemoveEmptyEntries));
            list.RemoveAll((string game) => string.Equals(game, exeName, StringComparison.OrdinalIgnoreCase));
            return Settings.SaveStrDurable("NvDrsList", string.Join(";", list.ToArray()));
        }

        private static bool RestoreGameKeys(IntPtr session, IntPtr profile, string exeName, Dictionary<string, string> snapshot, List<string> keys, string action, bool force)
        {
            if (keys.Count == 0)
            {
                return true;
            }
            if (RestoreExhausted(exeName, action) || (!force && !RestoreDue(exeName, action)))
            {
                ReportRestoreSchedule(exeName, action);
                return false;
            }
            List<string> list = new List<string>();
            HashSet<string> hashSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            bool sessionChanged = false;
            bool restoreGameKeysSucceeded = true;
            try
            {
                foreach (string key in keys)
                {
                    string value;
                    if (!snapshot.TryGetValue(key, out value))
                    {
                        continue;
                    }
                    uint value2;
                    int dwordOf = TryGetDwordOf(session, profile, key, out value2);
                    if (dwordOf < 0)
                    {
                        restoreGameKeysSucceeded = false;
                        continue;
                    }
                    uint applied;
                    if (!force && TrySnapApplied(value, out applied) && (dwordOf == 0 || (dwordOf == 1 && !MatchesApplied(value, value2))))
                    {
                        list.Add(key);
                        hashSet.Add(key);
                        continue;
                    }
                    string originalSetting = SnapOrig(value);
                    bool alreadyRestored = originalSetting == "absent" ? dwordOf == 0
                        : dwordOf == 1 && value2 == ParseUInt(originalSetting);
                    if (alreadyRestored)
                    {
                        list.Add(key);
                        continue;
                    }
                    if (!force && (key == "pstate" || key == "forcep2") && !TrySnapApplied(value, out applied))
                    {
                        restoreGameKeysSucceeded = false;
                        continue;
                    }
                    bool restoreDwordSucceeded = originalSetting == "absent"
                        ? dwordOf == 0 || DeleteSettingOf(session, profile, key)
                        : RestoreDword(session, profile, key, originalSetting);
                    if (!restoreDwordSucceeded)
                    {
                        restoreGameKeysSucceeded = false;
                        continue;
                    }
                    list.Add(key);
                    sessionChanged = true;
                }
                if (sessionChanged && !Driver.SaveSession(session))
                {
                    ScheduleRestore(exeName, action);
                    return false;
                }
                List<string> list2 = new List<string>();
                foreach (string item in list)
                {
                    string stored = snapshot[item];
                    uint value3;
                    int dwordOf2 = TryGetDwordOf(session, profile, item, out value3);
                    string originalSetting = SnapOrig(stored);
                    if (!hashSet.Contains(item))
                    {
                        bool restoreConfirmed = originalSetting == "absent" ? dwordOf2 == 0
                            : dwordOf2 == 1 && value3 == ParseUInt(originalSetting);
                        if (!restoreConfirmed)
                        {
                            restoreGameKeysSucceeded = false;
                            continue;
                        }
                    }
                    list2.Add(item);
                }
                Dictionary<string, string> dictionary = new Dictionary<string, string>(snapshot, StringComparer.OrdinalIgnoreCase);
                foreach (string item2 in list2)
                {
                    dictionary.Remove(item2);
                }
                if (!SaveGameSnapshot(exeName, dictionary))
                {
                    ScheduleRestore(exeName, action);
                    return false;
                }
                foreach (string item3 in list2)
                {
                    snapshot.Remove(item3);
                }
                Settings.SaveStr(SatKey(exeName), "");
                if (restoreGameKeysSucceeded)
                {
                    if (action == DriverFailureAction ? snapshot.Count == 0 : SnapshotKeysFor(snapshot, action).Count == 0)
                    {
                        restoreFailures.Remove(RestoreKey(exeName, action));
                        restoreRetryAt.Remove(RestoreKey(exeName, action));
                    }
                }
                else
                {
                    ScheduleRestore(exeName, action);
                }
                return restoreGameKeysSucceeded;
            }
            catch
            {
                ScheduleRestore(exeName, action);
                return false;
            }
        }

        private static List<string> SnapshotKeysFor(Dictionary<string, string> snapshot, string action)
        {
            List<string> list = new List<string>();
            foreach (string key in snapshot.Keys)
            {
                if (FailureActionFor(key) == action)
                {
                    list.Add(key);
                }
            }
            return list;
        }

        private static bool TryReadGameSnapshot(string exeName, out Dictionary<string, string> snapshot)
        {
            snapshot = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            string value;
            if (!Settings.TryLoadStr("NvDrs_" + exeName, out value) || value == null || value.Length > 262144)
            {
                return false;
            }
            string[] valueParts = value.Split(new char[1] { ';' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (string entryText in valueParts)
            {
                int matchIndex = entryText.IndexOf('=');
                if (matchIndex <= 0 || matchIndex == entryText.Length - 1)
                {
                    return false;
                }
                string key = entryText.Substring(0, matchIndex);
                string substringResult = entryText.Substring(matchIndex + 1);
                // 窗口 VRR 补充项没有对应设置 旧日志里出现时直接丢弃
                if (key == "vrrapp") continue;
                // 游戏低延迟的三项同样没有对应设置 旧日志里出现时丢弃 驱动里的现值保持不变 同一日志里的其他项照常恢复
                if (key == "prerender" || key == "ullenable" || key == "lowlatcpl") continue;
                uint result;
                if (snapshot.ContainsKey(key) || SettingIdOf(key) == 0 || (SnapOrig(substringResult) != "absent" && !uint.TryParse(SnapOrig(substringResult), out result)) || (substringResult.IndexOf('~') >= 0 && !TrySnapApplied(substringResult, out result)))
                {
                    return false;
                }
                if (substringResult.IndexOf('~') >= 0)
                {
                    string[] substringParts = substringResult.Substring(substringResult.IndexOf('~') + 1).Split(',');
                    if (substringParts.Length > 2)
                    {
                        return false;
                    }
                    string[] textEntries = substringParts;
                    foreach (string s in textEntries)
                    {
                        if (!uint.TryParse(s, out result))
                        {
                            return false;
                        }
                    }
                }
                snapshot[key] = substringResult;
            }
            return true;
        }

        public static List<string> ApplyForGame(string exePath, NvGamePlan plan, out bool retryLater)
        {
            retryLater = false;
            if (string.IsNullOrEmpty(exePath))
            {
                return null;
            }
            string fileName = Path.GetFileName(exePath);
            if (string.IsNullOrEmpty(fileName))
            {
                return null;
            }
            lock (sync)
            {
                if (!RestoreDue(fileName, DriverFailureAction)) { retryLater = !RestoreExhausted(fileName, DriverFailureAction); return null; }
                try
                {
                    if (!Driver.Available)
                    {
                        string raw;
                        bool ownsRecovery = !Settings.TryLoadStr(SnapPrefix + fileName, out raw) || raw.Length > 0;
                        if (ownsRecovery) ScheduleRestore(fileName, DriverFailureAction);
                        retryLater = ownsRecovery || !NvidiaAbsent();
                        return null;
                    }
                }
                catch
                {
                    string raw;
                    if (!Settings.TryLoadStr(SnapPrefix + fileName, out raw) || raw.Length > 0) ScheduleRestore(fileName, DriverFailureAction);
                    throw;
                }
                List<KeyValuePair<string, uint>> list = ((plan == null || plan.Empty) ? new List<KeyValuePair<string, uint>>() : BuildDesired(plan));
                if (IsOglKept(fileName)) list.Add(new KeyValuePair<string, uint>(KeyOglThread, 1u));
                Dictionary<string, string> snapshot;
                if (!TryReadGameSnapshot(fileName, out snapshot))
                {
                    IsolateInvalidJournal(fileName);
                    ScheduleRestore(fileName, DriverFailureAction);
                    retryLater = true;
                    return null;
                }
                if (list.Count == 0 && snapshot.Count == 0)
                {
                    return null;
                }
                Dictionary<string, List<KeyValuePair<string, uint>>> dictionary = new Dictionary<string, List<KeyValuePair<string, uint>>>(StringComparer.OrdinalIgnoreCase);
                foreach (KeyValuePair<string, uint> item in list)
                {
                    string key = FailureActionFor(item.Key);
                    List<KeyValuePair<string, uint>> value;
                    if (!dictionary.TryGetValue(key, out value))
                    {
                        value = (dictionary[key] = new List<KeyValuePair<string, uint>>());
                    }
                    value.Add(item);
                }
                uint driverVersion = CurrentDriverVersion();
                string environmentContext = "NVIDIA DRS | " + ((driverVersion == 0) ? "GPU/driver context unavailable" : ("driver " + FormatDriver(driverVersion)));
                bool driverAllowed = !ActionFailureStore.IsBlocked("NvDriverProfile", fileName);
                bool hasEligibleSetting = false;
                foreach (string key4 in dictionary.Keys)
                {
                    hasEligibleSetting |= !ActionFailureStore.IsBlocked(key4, fileName);
                }
                string configurationSignature = SatSignature(list);
                bool allSettingsEligible = driverAllowed;
                foreach (string key5 in dictionary.Keys)
                {
                    allSettingsEligible &= !ActionFailureStore.IsBlocked(key5, fileName);
                }
                if (list.Count > 0 && allSettingsEligible && Settings.LoadStr(SatKey(fileName), "") == configurationSignature)
                {
                    return new List<string>();
                }
                bool canApply = driverAllowed && hasEligibleSetting;
                bool applyStarted = false;
                bool recoverySettled = true;
                string reason;
                if (canApply)
                {
                    applyStarted = ActionFailureStore.TryBeginApply("NvDriverProfile", fileName, out reason);
                }
                if (canApply && !applyStarted)
                {
                    canApply = false;
                }
                if (!canApply && snapshot.Count == 0)
                {
                    return null;
                }
                if (!canApply)
                {
                    bool recoveryDue = false;
                    foreach (string key in snapshot.Keys) recoveryDue |= RestoreDue(fileName, FailureActionFor(key));
                    if (!recoveryDue) return null;
                }
                IntPtr session = IntPtr.Zero;
                try
                {
                    if (!Driver.TryOpenSession(out session))
                    {
                        ScheduleRestore(fileName, DriverFailureAction);
                        if (applyStarted)
                        {
                            ActionFailureStore.Trip("NvDriverProfile", fileName, "NVIDIA driver session could not be opened", environmentContext);
                        }
                        else if (snapshot.Count > 0)
                        {
                            ActionFailureStore.Trip("NvDriverProfile", fileName, "NVIDIA recovery could not open the driver session", environmentContext);
                        }
                        retryLater = true;
                        return null;
                    }
                    IntPtr profile;
                    if (!Driver.FindOrCreateAppProfile(session, fileName, out profile))
                    {
                        ScheduleRestore(fileName, DriverFailureAction);
                        if (applyStarted || snapshot.Count > 0)
                        {
                            ActionFailureStore.Trip("NvDriverProfile", fileName, "NVIDIA game profile could not be opened", environmentContext);
                        }
                        retryLater = true;
                        return null;
                    }
                    List<string> failedSettings = new List<string>();
                    HashSet<string> hashSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    foreach (KeyValuePair<string, uint> item2 in list)
                    {
                        if (canApply && !ActionFailureStore.IsBlocked(FailureActionFor(item2.Key), fileName))
                        {
                            hashSet.Add(item2.Key);
                        }
                    }
                    Dictionary<string, List<string>> storedSettingGroups = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
                    foreach (string key6 in snapshot.Keys)
                    {
                        if (!hashSet.Contains(key6))
                        {
                            string key2 = FailureActionFor(key6);
                            List<string> storedGroup;
                            if (!storedSettingGroups.TryGetValue(key2, out storedGroup))
                            {
                                storedGroup = (storedSettingGroups[key2] = new List<string>());
                            }
                            storedGroup.Add(key6);
                        }
                    }
                    foreach (KeyValuePair<string, List<string>> item3 in storedSettingGroups)
                    {
                        bool restoreDueSucceeded = RestoreDue(fileName, item3.Key);
                        if (!RestoreGameKeys(session, profile, fileName, snapshot, item3.Value, item3.Key, false))
                        {
                            if (restoreDueSucceeded)
                            {
                                ActionFailureStore.Trip(item3.Key, fileName, "NVIDIA stale setting recovery remains incomplete", environmentContext);
                            }
                            failedSettings.AddRange(item3.Value);
                            retryLater = true;
                        }
                        else
                        {
                            ActionFailureStore.CancelApply(item3.Key, fileName);
                        }
                    }
                    foreach (KeyValuePair<string, List<KeyValuePair<string, uint>>> item4 in dictionary)
                    {
                        string key3 = item4.Key;
                        if (!canApply || ActionFailureStore.IsBlocked(key3, fileName))
                        {
                            foreach (KeyValuePair<string, uint> item5 in item4.Value)
                            {
                                if (!failedSettings.Contains(item5.Key))
                                {
                                    failedSettings.Add(item5.Key);
                                }
                            }
                            continue;
                        }
                        if (!ActionFailureStore.TryBeginApply(key3, fileName, out reason))
                        {
                            foreach (KeyValuePair<string, uint> item7 in item4.Value)
                            {
                                if (!failedSettings.Contains(item7.Key))
                                {
                                    failedSettings.Add(item7.Key);
                                }
                            }
                            continue;
                        }
                        bool settingFailed = false;
                        bool settingChanged = false;
                        bool settingApplied = false;
                        bool force = false;
                        string message = "";
                        HashSet<string> confirmedSettings = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                        try
                        {
                            foreach (KeyValuePair<string, uint> item8 in item4.Value)
                            {
                                if (!snapshot.ContainsKey(item8.Key))
                                {
                                    uint value3;
                                    int dwordOf = TryGetDwordOf(session, profile, item8.Key, out value3);
                                    if (dwordOf < 0)
                                    {
                                        settingFailed = true;
                                        message = "NVIDIA original setting could not be read: " + item8.Key;
                                        break;
                                    }
                                    snapshot[item8.Key] = ((dwordOf == 1) ? value3.ToString() : "absent");
                                }
                            }
                            if (!settingFailed && !SaveGameSnapshot(fileName, snapshot))
                            {
                                ActionFailureStore.Trip("NvDriverProfile", fileName, "NVIDIA recovery journal could not be saved", environmentContext);
                                ActionFailureStore.CancelApply(key3, fileName);
                                RestoreGameKeys(session, profile, fileName, snapshot, SnapshotKeysFor(snapshot, key3), key3, false);
                                canApply = false;
                                retryLater = true;
                                foreach (KeyValuePair<string, uint> item9 in item4.Value)
                                {
                                    if (!failedSettings.Contains(item9.Key))
                                    {
                                        failedSettings.Add(item9.Key);
                                    }
                                }
                                continue;
                            }
                            if (!settingFailed)
                            {
                                foreach (KeyValuePair<string, uint> item10 in item4.Value)
                                {
                                    uint value4;
                                    int dwordOf2 = TryGetDwordOf(session, profile, item10.Key, out value4);
                                    if (dwordOf2 < 0)
                                    {
                                        settingFailed = true;
                                        message = "NVIDIA current setting became unreadable: " + item10.Key;
                                        break;
                                    }
                                    if (dwordOf2 == 1 && value4 == item10.Value)
                                    {
                                        continue;
                                    }
                                    snapshot[item10.Key] = PrepareWriteReceipt(snapshot[item10.Key], item10.Value);
                                    if (!SaveGameSnapshot(fileName, snapshot))
                                    {
                                        throw new IOException("NVIDIA write-ahead receipt could not be saved: " + item10.Key);
                                    }
                                    force = true;
                                    int status;
                                    if (SetDwordOf(session, profile, item10.Key, item10.Value, out status))
                                    {
                                        settingChanged = true;
                                        continue;
                                    }
                                    if (status == -160)
                                    {
                                        confirmedSettings.Add(item10.Key);
                                        continue;
                                    }
                                    settingFailed = true;
                                    message = "NVIDIA setting write failed: " + item10.Key + " (" + status + ")";
                                    break;
                                }
                            }
                            if (!settingFailed && settingChanged && !Driver.SaveSession(session))
                            {
                                ActionFailureStore.Trip("NvDriverProfile", fileName, "NVIDIA driver session could not be saved", environmentContext);
                                if (RestoreGameKeys(session, profile, fileName, snapshot, SnapshotKeysFor(snapshot, key3), key3, true))
                                {
                                    ActionFailureStore.CancelApply(key3, fileName);
                                }
                                else
                                {
                                    ActionFailureStore.Trip(key3, fileName, "NVIDIA driver save failed and action rollback remains incomplete", environmentContext);
                                    recoverySettled = false;
                                }
                                canApply = false;
                                retryLater = true;
                                foreach (KeyValuePair<string, uint> item11 in item4.Value)
                                {
                                    if (!failedSettings.Contains(item11.Key))
                                    {
                                        failedSettings.Add(item11.Key);
                                    }
                                }
                                continue;
                            }
                            if (!settingFailed)
                            {
                                foreach (KeyValuePair<string, uint> item12 in item4.Value)
                                {
                                    uint value5;
                                    if (!confirmedSettings.Contains(item12.Key) && (TryGetDwordOf(session, profile, item12.Key, out value5) != 1 || value5 != item12.Value))
                                    {
                                        settingFailed = true;
                                        message = "NVIDIA setting verification failed: " + item12.Key;
                                    }
                                }
                            }
                            if (!settingFailed && confirmedSettings.Count == item4.Value.Count)
                            {
                                settingApplied = true;
                            }
                            if (!settingFailed && !settingApplied)
                            {
                                foreach (KeyValuePair<string, uint> item13 in item4.Value)
                                {
                                    string value6;
                                    if (!confirmedSettings.Contains(item13.Key) && snapshot.TryGetValue(item13.Key, out value6))
                                    {
                                        snapshot[item13.Key] = SnapOrig(value6) + '~' + item13.Value;
                                    }
                                }
                                if (!SaveGameSnapshot(fileName, snapshot))
                                {
                                    settingFailed = true;
                                    message = "NVIDIA verified setting receipt could not be saved";
                                }
                            }
                        }
                        catch (NotSupportedException)
                        {
                            settingApplied = true;
                        }
                        catch (OperationCanceledException)
                        {
                            settingApplied = true;
                        }
                        catch (Exception ex3)
                        {
                            settingFailed = true;
                            message = ex3.GetType().Name + ": " + ex3.Message;
                        }
                        if (settingFailed)
                        {
                            ActionFailureStore.Trip(key3, fileName, message, environmentContext);
                            if (RestoreGameKeys(session, profile, fileName, snapshot, SnapshotKeysFor(snapshot, key3), key3, force))
                            {
                                ActionFailureStore.CancelApply(key3, fileName);
                            }
                            else
                            {
                                ActionFailureStore.Trip(key3, fileName, message + "; rollback remains incomplete", environmentContext);
                            }
                            foreach (KeyValuePair<string, uint> item14 in item4.Value)
                            {
                                if (!failedSettings.Contains(item14.Key))
                                {
                                    failedSettings.Add(item14.Key);
                                }
                            }
                            Logger.Info(key3 + " | " + fileName + " | " + message);
                            retryLater = true;
                        }
                        else if (settingApplied)
                        {
                            if (RestoreGameKeys(session, profile, fileName, snapshot, SnapshotKeysFor(snapshot, key3), key3, force))
                            {
                                ActionFailureStore.CancelApply(key3, fileName);
                            }
                            else
                            {
                                ActionFailureStore.Trip(key3, fileName, "NVIDIA recovery after skip or cancellation remains incomplete", environmentContext);
                            }
                            foreach (KeyValuePair<string, uint> item15 in item4.Value)
                            {
                                if (!failedSettings.Contains(item15.Key))
                                {
                                    failedSettings.Add(item15.Key);
                                }
                            }
                        }
                        else if (!ActionFailureStore.CompleteApply(key3, fileName))
                        {
                            if (RestoreGameKeys(session, profile, fileName, snapshot, SnapshotKeysFor(snapshot, key3), key3, true))
                            {
                                ActionFailureStore.CancelApply(key3, fileName);
                            }
                            else
                            {
                                ActionFailureStore.Trip(key3, fileName, "NVIDIA completion could not be persisted and rollback remains incomplete", environmentContext);
                            }
                            foreach (KeyValuePair<string, uint> item16 in item4.Value)
                            {
                                if (!failedSettings.Contains(item16.Key))
                                {
                                    failedSettings.Add(item16.Key);
                                }
                            }
                            retryLater = true;
                        }
                        foreach (string item17 in confirmedSettings)
                        {
                            if (!failedSettings.Contains(item17))
                            {
                                failedSettings.Add(item17);
                            }
                        }
                    }
                    if (applyStarted && canApply && !ActionFailureStore.CompleteApply("NvDriverProfile", fileName))
                    {
                        canApply = false;
                        retryLater = true;
                        recoverySettled = RestoreGameKeys(session, profile, fileName, snapshot, new List<string>(snapshot.Keys), "NvDriverProfile", false);
                        if (!recoverySettled)
                        {
                            ActionFailureStore.Trip("NvDriverProfile", fileName, "NVIDIA session completion could not be persisted and rollback remains incomplete", environmentContext);
                        }
                    }
                    bool configurationSatisfied = failedSettings.Count == 0 && list.Count > 0 && canApply;
                    Settings.SaveStr(SatKey(fileName), configurationSatisfied ? configurationSignature : "");
                    return failedSettings;
                }
                catch (NotSupportedException)
                {
                    ScheduleRestore(fileName, DriverFailureAction);
                    if (applyStarted)
                    {
                        ActionFailureStore.CancelApply("NvDriverProfile", fileName);
                    }
                    return null;
                }
                catch (OperationCanceledException)
                {
                    ScheduleRestore(fileName, DriverFailureAction);
                    if (applyStarted)
                    {
                        ActionFailureStore.CancelApply("NvDriverProfile", fileName);
                    }
                    return null;
                }
                catch (Exception ex6)
                {
                    ScheduleRestore(fileName, DriverFailureAction);
                    if (applyStarted)
                    {
                        ActionFailureStore.Trip("NvDriverProfile", fileName, ex6.GetType().Name + ": " + ex6.Message, environmentContext);
                    }
                    retryLater = true;
                    return null;
                }
                finally
                {
                    if (applyStarted && recoverySettled)
                    {
                        ActionFailureStore.CancelApply("NvDriverProfile", fileName);
                    }
                    if (session != IntPtr.Zero)
                    {
                        try
                        {
                            Driver.CloseSession(session);
                        }
                        catch
                        {
                        }
                    }
                }
            }
        }

        internal static bool ContainsAny(List<string> list, string[] keys)
        {
            foreach (string item in keys)
            {
                if (list.Contains(item))
                {
                    return true;
                }
            }
            return false;
        }

        public static void RestoreKind(string key)
        {
            lock (sync)
            {
                string rawList;
                if (!Settings.TryLoadStr(ListKey, out rawList) || string.IsNullOrEmpty(rawList)) return;
                foreach (string executable in rawList.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
                    RestoreTarget(executable, key);
            }
        }

        private static bool RestoreTarget(string executable, string onlyKey)
        {
            if (!RestoreDue(executable, DriverFailureAction)) return false;
            Dictionary<string, string> snapshot;
            if (!TryReadGameSnapshot(executable, out snapshot))
            {
                IsolateInvalidJournal(executable);
                ScheduleRestore(executable, DriverFailureAction);
                return false;
            }
            if (snapshot.Count == 0)
            {
                if (SaveGameSnapshot(executable, snapshot))
                {
                    restoreFailures.Remove(RestoreKey(executable, DriverFailureAction));
                    restoreRetryAt.Remove(RestoreKey(executable, DriverFailureAction));
                    return true;
                }
                ScheduleRestore(executable, DriverFailureAction);
                return false;
            }
            var groups = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            bool due = false;
            foreach (string key in snapshot.Keys)
            {
                if (onlyKey != null && key != onlyKey) continue;
                if (onlyKey == null && KeptKey(executable, key))
                {
                    // 保留的项下一局照常读回核对 被外部改掉时重新写入
                    Settings.SaveStr(SatKey(executable), "");
                    continue;
                }
                string action = FailureActionFor(key);
                List<string> keys;
                if (!groups.TryGetValue(action, out keys)) groups[action] = keys = new List<string>();
                keys.Add(key);
                due |= RestoreDue(executable, action);
            }
            if (groups.Count == 0) return true;
            // 预算耗尽或延后的记录不能反复打开原生会话
            if (!due) return false;
            IntPtr session = IntPtr.Zero;
            try
            {
                IntPtr profile;
                if (!Driver.Available || !Driver.TryOpenSession(out session)
                    || !Driver.FindOrCreateAppProfile(session, executable, out profile))
                {
                    ActionFailureStore.Trip(DriverFailureAction, executable, "NVIDIA recovery driver/profile unavailable");
                    ScheduleRestore(executable, DriverFailureAction);
                    return false;
                }
                bool restored = true;
                foreach (var group in groups)
                {
                    bool admitted = RestoreDue(executable, group.Key);
                    if (RestoreGameKeys(session, profile, executable, snapshot, group.Value, group.Key, false))
                    {
                        if (SnapshotKeysFor(snapshot, group.Key).Count == 0) ActionFailureStore.CancelApply(group.Key, executable);
                    }
                    else
                    {
                        restored = false;
                        if (admitted) ActionFailureStore.Trip(group.Key, executable, "NVIDIA action recovery remains incomplete");
                    }
                }
                if (snapshot.Count == 0)
                {
                    ActionFailureStore.CancelApply(DriverFailureAction, executable);
                    restoreFailures.Remove(RestoreKey(executable, DriverFailureAction));
                    restoreRetryAt.Remove(RestoreKey(executable, DriverFailureAction));
                }
                return restored;
            }
            catch (Exception error)
            {
                ActionFailureStore.Trip(DriverFailureAction, executable, error.GetType().Name + ": " + error.Message);
                ScheduleRestore(executable, DriverFailureAction);
                return false;
            }
            finally
            {
                if (session != IntPtr.Zero) try { Driver.CloseSession(session); } catch { }
            }
        }

        public static void RestoreKinds(string[] keys)
        {
            foreach (string key in keys)
            {
                RestoreKind(key);
            }
        }

        public static bool HasSnapshotFor(string key)
        {
            lock (sync)
            {
                string rawList;
                if (!Settings.TryLoadStr(ListKey, out rawList)) return true;
                if (string.IsNullOrEmpty(rawList)) return false;
                string[] loadStrParts = rawList.Split(new char[1] { ';' }, StringSplitOptions.RemoveEmptyEntries);
                string[] textEntries = loadStrParts;
                foreach (string entryText in textEntries)
                {
                    if (ParseSnapshot(Settings.LoadStr("NvDrs_" + entryText, "")).ContainsKey(key))
                    {
                        return true;
                    }
                }
                return false;
            }
        }

        public static bool RestoreAllGames()
        {
            lock (sync)
            {
                string rawList;
                if (!Settings.TryLoadStr(ListKey, out rawList)) return false;
                if (string.IsNullOrEmpty(rawList)) return true;
                bool restored = true;
                foreach (string executable in rawList.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
                    restored &= RestoreTarget(executable, null);
                return restored;
            }
        }

        private static bool NvidiaAbsent()
        {
            GpuAdapter[] adapters = GpuInventory.Adapters();
            if (adapters == null || adapters.Length == 0)
            {
                return false;
            }
            GpuAdapter[] gpuAdapterItems = adapters;
            foreach (GpuAdapter gpuAdapter in gpuAdapterItems)
            {
                if (gpuAdapter.Vendor == GpuVendor.Nvidia)
                {
                    return false;
                }
            }
            return true;
        }

        private static bool RestoreDword(IntPtr session, IntPtr profile, string key, string orig)
        {
            int status;
            if (!SetDwordOf(session, profile, key, ParseUInt(orig), out status))
            {
                return status == -160;
            }
            return true;
        }

        private static uint ParseUInt(string value)
        {
            uint result;
            if (!uint.TryParse(value, out result))
            {
                return 0u;
            }
            return result;
        }

        internal static Dictionary<string, string> ParseSnapshot(string raw)
        {
            Dictionary<string, string> dictionary = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrEmpty(raw))
            {
                return dictionary;
            }
            string[] rawParts = raw.Split(new char[1] { ';' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (string entryText in rawParts)
            {
                int matchIndex = entryText.IndexOf('=');
                if (matchIndex > 0)
                {
                    dictionary[entryText.Substring(0, matchIndex)] = entryText.Substring(matchIndex + 1);
                }
            }
            return dictionary;
        }

        internal static string SerializeSnapshot(Dictionary<string, string> map)
        {
            List<string> list = new List<string>();
            foreach (KeyValuePair<string, string> item in map)
            {
                list.Add(item.Key + "=" + item.Value);
            }
            list.Sort(StringComparer.OrdinalIgnoreCase);
            return string.Join(";", list.ToArray());
        }

        private static bool AddToList(string exeName)
        {
            List<string> list = new List<string>(Settings.LoadStr("NvDrsList", "").Split(new char[1] { ';' }, StringSplitOptions.RemoveEmptyEntries));
            foreach (string item in list)
            {
                if (string.Equals(item, exeName, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            list.Add(exeName);
            return Settings.SaveStrDurable("NvDrsList", string.Join(";", list.ToArray()));
        }
    }
}
