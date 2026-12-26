using System;
using System.Collections.Generic;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace PaviseApp
{
    internal static class ActionFailureStore
    {
        internal const string Prefix = "ActionFailure_";

        internal const string AttemptPrefix = "ActionAttempt_";

        private const string MigrationPrefix = "ActionFailure_Migrated_";

        internal const int RecordKeyCacheLimit = 512;

        internal const int RecordKeyCacheMaxChars = 2048;

        private static readonly object gate = new object();

        private static readonly Dictionary<string, string> recordKeys = new Dictionary<string, string>(StringComparer.Ordinal);

        private static readonly Queue<string> recordKeyOrder = new Queue<string>();

        private static readonly Dictionary<string, ActionFailureRecord> volatileFailures = new Dictionary<string, ActionFailureRecord>(StringComparer.OrdinalIgnoreCase);

        private static readonly Dictionary<string, string> admissions = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        private static readonly HashSet<string> failedCompletions = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private static readonly HashSet<string> recoveredIntents = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private static readonly HashSet<string> unconfirmedIntentClears = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        // 本进程已经从注册表读过一次的执行意图 之后只看内存 避免每轮循环都读注册表
        private static readonly HashSet<string> probedIntents = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        private static bool migrated;

#if PAVISE_SELFTEST
        static ActionFailureStore() { Settings.AfterTransientResetForTest += ReloadForTest; }
        internal static Func<string, string, bool> SaveForTest;
        internal static Func<DateTime> ClockForTest;
        internal static int AutomaticTargetCountForTest { get { lock (gate) return automaticPhases.Count; } }
        internal static int AutomaticPhaseCountForTest(string action, string target)
        { lock (gate) { Dictionary<string, AutomaticPhase> phases; return automaticPhases.TryGetValue(RecordKey(action, target), out phases) ? phases.Count : 0; } }
        internal static int RecordKeyCacheCountForTest { get { lock (gate) return recordKeys.Count; } }
        internal static void ReloadForTest()
        { lock (gate) { volatileFailures.Clear(); admissions.Clear(); failedCompletions.Clear(); recordKeys.Clear(); recordKeyOrder.Clear(); probedIntents.Clear(); migrated = false; SaveForTest = null; ClockForTest = null; } }
#endif

        private sealed class AutomaticPhase
        {
            internal int Attempts;
            internal int MaxFailures = 1;
            internal long Sequence;
            internal long FailureSequence;
        }

        private static readonly Dictionary<string, string> automaticCycles = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, Dictionary<string, AutomaticPhase>> automaticPhases = new Dictionary<string, Dictionary<string, AutomaticPhase>>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, long> automaticSessions = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        private static long automaticSequence;
        private static long wildcardFailureSequence;
        private const int AutomaticTargetLimit = 512;
        private const int AutomaticPhaseLimit = 64;
        private static int automaticTargetTrimAt = AutomaticTargetLimit;

        // cycleIdentity 由会话标识 换行符和有效配置拼成 同局切回旧配置时沿用剩余预算

        internal static bool BeginAutomaticCycle(string action, string target, string cycleIdentity, int maxFailures = 1)
        {
            if (string.IsNullOrEmpty(action) || string.IsNullOrEmpty(target) || string.IsNullOrEmpty(cycleIdentity)) return false;
            long session;
            if (!long.TryParse(SessionPart(cycleIdentity), NumberStyles.None, CultureInfo.InvariantCulture, out session) || session < 0) return false;
            if (maxFailures < 1 || maxFailures > 3) throw new ArgumentOutOfRangeException("maxFailures");
            lock (gate)
            {
                string key = RecordKey(action, target), previous;
                MigrateLegacy();
                long seenSession;
                if (automaticSessions.TryGetValue(key, out seenSession) && session < seenSession) return false;
                if (automaticCycles.TryGetValue(key, out previous) && previous == cycleIdentity) return false;
                string failureKey = BlockKey(action, target);
                if (admissions.ContainsKey(key) || (failureKey != null && admissions.ContainsValue(failureKey))) return false;
                automaticCycles[key] = cycleIdentity;
                automaticSessions[key] = session;
                Dictionary<string, AutomaticPhase> phases;
                if (!automaticPhases.TryGetValue(key, out phases)) automaticPhases[key] = phases = new Dictionary<string, AutomaticPhase>(StringComparer.Ordinal);
                if (previous != null && session > seenSession) phases.Clear();
                TrimPhases(phases, cycleIdentity);
                TrimTargets(key);
                AutomaticPhase phase;
                if (!phases.TryGetValue(cycleIdentity, out phase)) phases[cycleIdentity] = new AutomaticPhase { MaxFailures = maxFailures, Sequence = ++automaticSequence };
                return true;
            }
        }

        private static bool Unspent(AutomaticPhase phase)
        {
            return phase.Attempts == 0 && phase.FailureSequence == 0 && phase.Sequence > wildcardFailureSequence;
        }

        private static void TrimPhases(Dictionary<string, AutomaticPhase> phases, string current)
        {
            if (phases.Count < AutomaticPhaseLimit) return;
            var idle = new List<string>();
            foreach (KeyValuePair<string, AutomaticPhase> phase in phases)
                if (phase.Key != current && Unspent(phase.Value)) idle.Add(phase.Key);
            foreach (string cycle in idle) phases.Remove(cycle);
        }

        private static void TrimTargets(string current)
        {
            if (automaticPhases.Count < automaticTargetTrimAt) return;
            var idle = new List<string>();
            foreach (KeyValuePair<string, Dictionary<string, AutomaticPhase>> target in automaticPhases)
            {
                string key = target.Key;
                if (key == current || admissions.ContainsKey(key) || admissions.ContainsValue(key)
                    || failedCompletions.Contains(key) || recoveredIntents.Contains(key) || unconfirmedIntentClears.Contains(key)) continue;
                bool unspent = true;
                foreach (AutomaticPhase phase in target.Value.Values) if (!Unspent(phase)) { unspent = false; break; }
                if (unspent) idle.Add(key);
            }
            foreach (string key in idle)
            {
                automaticPhases.Remove(key);
                automaticCycles.Remove(key);
                automaticSessions.Remove(key);
                probedIntents.Remove(key);
            }
            automaticTargetTrimAt = Math.Max(AutomaticTargetLimit, automaticPhases.Count * 2);
        }

        private static string SessionPart(string identity)
        {
            int split = identity.IndexOf('\n');
            return split < 0 ? "" : identity.Substring(0, split);
        }

        private static AutomaticPhase Phase(string action, string target)
        {
            string key = RecordKey(action, target), cycle;
            if (!automaticCycles.TryGetValue(key, out cycle)) cycle = "";
            Dictionary<string, AutomaticPhase> phases;
            if (!automaticPhases.TryGetValue(key, out phases)) automaticPhases[key] = phases = new Dictionary<string, AutomaticPhase>(StringComparer.Ordinal);
            AutomaticPhase phase;
            if (!phases.TryGetValue(cycle, out phase)) phases[cycle] = phase = new AutomaticPhase { Sequence = ++automaticSequence };
            return phase;
        }

        private static bool Blocked(string action, string target, string failureKey)
        {
            if (admissions.ContainsKey(RecordKey(action, target)) || recoveredIntents.Contains(RecordKey(action, target))) return true;
            if (failureKey != null)
            {
                ActionFailureRecord failure = Read(failureKey, action, target);
                if (failure != null && failure.PersistenceFailed) return true;
            }
            AutomaticPhase phase = Phase(action, target);
            if (phase.Attempts >= phase.MaxFailures) return true;
            // 当前进程的通配失败记录也覆盖默认周期中的目标
            string cycle;
            AutomaticPhase wildcard = Phase(action, "*");
            return target != "*" && failureKey == RecordKey(action, "*") && wildcard.Attempts >= wildcard.MaxFailures
                && (!automaticCycles.TryGetValue(RecordKey(action, target), out cycle) || wildcard.FailureSequence >= phase.Sequence);
        }

        internal static string CurrentEnvironment()
        {
            return Environment.OSVersion.VersionString + " | " + (Environment.Is64BitOperatingSystem ? "x64" : "x86") + " | CPU " + Environment.ProcessorCount;
        }

        private static string Normalize(string value)
        {
            return (value ?? "").Trim().ToUpperInvariant();
        }

        internal static string RecordKey(string action, string target)
        {
            string normalizeOffset = Normalize(action) + "\n" + Normalize(target);
            lock (gate)
            {
                string value;
                if (recordKeys.TryGetValue(normalizeOffset, out value))
                {
                    return value;
                }
                value = ComputeRecordKey(normalizeOffset);
                if (normalizeOffset.Length <= 2048)
                {
                    if (recordKeys.Count >= 512)
                    {
                        recordKeys.Remove(recordKeyOrder.Dequeue());
                    }
                    recordKeys.Add(normalizeOffset, value);
                    recordKeyOrder.Enqueue(normalizeOffset);
                }
                return value;
            }
        }

        private static string ComputeRecordKey(string identity)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(identity);
            using (SHA256 sHA = SHA256.Create())
            {
                StringBuilder stringBuilder = new StringBuilder();
                byte[] hash = sHA.ComputeHash(bytes);
                foreach (byte b in hash)
                {
                    stringBuilder.Append(b.ToString("x2", CultureInfo.InvariantCulture));
                }
                return "ActionFailure_" + stringBuilder;
            }
        }

        private static string Encode(string text)
        {
            return Convert.ToBase64String(Encoding.UTF8.GetBytes(text ?? ""));
        }

        private static string Decode(string text)
        {
            return Encoding.UTF8.GetString(Convert.FromBase64String(text));
        }

        private static string IntentKey(string action, string target)
        {
            return "ActionAttempt_" + RecordKey(action, target).Substring("ActionFailure_".Length);
        }

        private static string Serialize(ActionFailureRecord record)
        {
            return "1|" + Encode(record.Action) + "|" + Encode(record.Target) + "|" + Encode(record.Environment) + "|" + record.OccurredUtc.Ticks.ToString(CultureInfo.InvariantCulture) + "|" + Encode(record.Reason);
        }

        private static ActionFailureRecord Parse(string key, string value)
        {
            try
            {
                if (value.Length > 32768)
                {
                    return null;
                }
                string[] valueParts = value.Split('|');
                long result;
                if (valueParts.Length != 6 || valueParts[0] != "1" || !long.TryParse(valueParts[4], NumberStyles.None, CultureInfo.InvariantCulture, out result))
                {
                    return null;
                }
                ActionFailureRecord actionFailureRecord = new ActionFailureRecord();
                actionFailureRecord.Key = key;
                actionFailureRecord.Action = Decode(valueParts[1]);
                actionFailureRecord.Target = Decode(valueParts[2]);
                actionFailureRecord.Environment = Decode(valueParts[3]);
                actionFailureRecord.OccurredUtc = new DateTime(result, DateTimeKind.Utc);
                actionFailureRecord.Reason = Decode(valueParts[5]);
                ActionFailureRecord actionFailureRecord2 = actionFailureRecord;
                if (string.IsNullOrEmpty(actionFailureRecord2.Action) || string.IsNullOrEmpty(actionFailureRecord2.Target) || !string.Equals(RecordKey(actionFailureRecord2.Action, actionFailureRecord2.Target), key, StringComparison.OrdinalIgnoreCase))
                {
                    return null;
                }
                return actionFailureRecord2;
            }
            catch
            {
                return null;
            }
        }

        private static bool Save(string key, string text, bool durable = true)
        {
#if PAVISE_SELFTEST
            if (SaveForTest != null)
            {
                string observedForTest;
                return SaveForTest(key, text) && Settings.TryLoadStr(key, out observedForTest) && observedForTest == (text ?? "");
            }
#endif
            string value;
            if ((string.IsNullOrEmpty(text) ? Settings.TryRemove(key, durable) : (durable ? Settings.SaveStrDurable(key, text) : Settings.SaveStr(key, text))) && Settings.TryLoadStr(key, out value))
            {
                return value == (text ?? "");
            }
            return false;
        }

        private static bool DurableIntent(string action)
        {
            return !string.Equals(action, "BackgroundSuppression", StringComparison.OrdinalIgnoreCase);
        }

        private static bool SaveIntent(string action, string target, string text)
        {
            if (!string.IsNullOrEmpty(text)) return Save(IntentKey(action, target), text, DurableIntent(action));
            string key = RecordKey(action, target);
            // 删除已发生但刷新或读回失败时 值缺失不能证明取消已耐久提交
            unconfirmedIntentClears.Add(key);
            bool saved = Save(IntentKey(action, target), text, DurableIntent(action));
            if (saved) unconfirmedIntentClears.Remove(key);
            return saved;
        }

        private static bool EmptyCancellationScopeSettled(string key)
        {
            if (admissions.ContainsKey(key) || admissions.ContainsValue(key) || recoveredIntents.Contains(key)
                || failedCompletions.Contains(key) || volatileFailures.ContainsKey(key) || unconfirmedIntentClears.Contains(key)) return false;
            Dictionary<string, AutomaticPhase> phases;
            if (automaticPhases.TryGetValue(key, out phases))
                foreach (AutomaticPhase phase in phases.Values)
                    if (phase.Attempts != 0 || phase.FailureSequence != 0) return false;
            return true;
        }

        private static bool EmptyCancellationConfirmed(string action, string target, string key, ActionFailureRecord failure)
        {
            if (failure != null || !EmptyCancellationScopeSettled(key)) return false;
            string wildcard = RecordKey(action, "*");
            if (wildcard != key && (!EmptyCancellationScopeSettled(wildcard) || Read(wildcard, action, "*") != null)) return false;
            string intent;
            // 只省略从未进入执行阶段且本次实读为空的清理 历史失败和待确认取消仍走原耐久路径
            return Settings.TryLoadStr(IntentKey(action, target), out intent) && string.IsNullOrEmpty(intent);
        }

        private static ActionFailureRecord Read(string key, string action, string target)
        {
            ActionFailureRecord value;
            if (volatileFailures.TryGetValue(key, out value))
            {
                return value;
            }
            string value2;
            if (!Settings.TryLoadStr(key, out value2))
            {
                ActionFailureRecord actionFailureRecord = new ActionFailureRecord();
                actionFailureRecord.Key = key;
                actionFailureRecord.Action = action;
                actionFailureRecord.Target = target;
                actionFailureRecord.Environment = CurrentEnvironment();
                actionFailureRecord.Reason = "Isolation record unreadable; retained";
                actionFailureRecord.PersistenceFailed = true;
                return actionFailureRecord;
            }
            if (string.IsNullOrEmpty(value2))
            {
                return null;
            }
            ActionFailureRecord actionFailureRecord2 = Parse(key, value2);
            if (actionFailureRecord2 == null)
            {
                ActionFailureRecord actionFailureRecord3 = new ActionFailureRecord();
                actionFailureRecord3.Key = key;
                actionFailureRecord3.Action = action;
                actionFailureRecord3.Target = target;
                actionFailureRecord3.Environment = CurrentEnvironment();
                actionFailureRecord3.Reason = "Isolation record invalid; retained";
                actionFailureRecord3.PersistenceFailed = true;
                actionFailureRecord3.CorruptReceipt = true;
                actionFailureRecord2 = actionFailureRecord3;
            }
            return actionFailureRecord2;
        }

        private static string BlockKey(string action, string target)
        {
            string recordKeyResult = RecordKey(action, target);
            if (!admissions.ContainsKey(recordKeyResult))
            {
                RecoverIntent(IntentKey(action, target), action, target);
            }
            if (Read(recordKeyResult, action, target) != null)
            {
                return recordKeyResult;
            }
            string recordKeyResult2 = RecordKey(action, "*");
            if (Read(recordKeyResult2, action, "*") == null)
            {
                return null;
            }
            return recordKeyResult2;
        }

        internal static bool IsBlocked(string action, string target)
        {
            lock (gate)
            {
                MigrateLegacy();
                string blockKeyResult = BlockKey(action, target);
                return Blocked(action, target, blockKeyResult);
            }
        }

        internal struct ExecutionSnapshot
        {
            internal readonly bool Blocked, Running, CorruptReceipt;
            internal readonly string FailureReason;
            internal bool Stopped { get { return Blocked && !Running; } }

            internal ExecutionSnapshot(bool blocked, bool running, string failureReason, bool corruptReceipt = false)
            { Blocked = blocked; Running = running; FailureReason = failureReason ?? ""; CorruptReceipt = corruptReceipt; }
        }

        internal static ExecutionSnapshot ReadExecutionSnapshot(string action, string target)
        {
            lock (gate)
            {
                MigrateLegacy();
                string key = RecordKey(action, target), failureKey = BlockKey(action, target);
                bool running = admissions.ContainsKey(key);
                bool blocked = Blocked(action, target, failureKey);
                ActionFailureRecord failure = failureKey == null ? null : Read(failureKey, action, target);
                string reason = failure == null ? "" : failure.Reason;
                // 完成应用会同时移除准入和失败记录 状态与原因必须在同一次加锁中取得
                if (blocked && !running && string.IsNullOrEmpty(reason))
                    reason = recoveredIntents.Contains(key) ? Logger.Text("尚有未结清的执行回执", "execution receipt still unsettled") : Logger.Text("自动执行次数已耗尽", "automatic attempts exhausted");
                return new ExecutionSnapshot(blocked, running, reason, failure != null && failure.CorruptReceipt);
            }
        }

        // Blocked() 同时拦截已准入但尚未完成的操作 调用方需区分进行中与已停用

        // 上个进程中断后留下 还没结清的执行意图 调用方确认系统已回到中性状态后用 CancelApply 结清
        // 只有恢复成功才会结清 没有残留可恢复时调用方也要走一次恢复确认 否则这项操作会被永久封锁
        internal static bool HasRecoveredIntent(string action, string target)
        {
            if (string.IsNullOrEmpty(action) || string.IsNullOrEmpty(target)) return false;
            lock (gate)
            {
                MigrateLegacy();
                string key = RecordKey(action, target);
                if (admissions.ContainsKey(key)) return false;
                if (probedIntents.Add(key)) RecoverIntent(IntentKey(action, target), action, target);
                return recoveredIntents.Contains(key);
            }
        }

        internal static bool IsRunning(string action, string target)
        {
            lock (gate)
            {
                return admissions.ContainsKey(RecordKey(action, target));
            }
        }

        internal static bool IsIsolated(string action, string target)
        {
            lock (gate)
            {
                MigrateLegacy();
                return BlockKey(action, target) != null;
            }
        }

        internal static string FailureReason(string action, string target)
        {
            lock (gate)
            {
                MigrateLegacy();
                string blockKeyResult = BlockKey(action, target);
                return (blockKeyResult == null) ? "" : Read(blockKeyResult, action, target).Reason;
            }
        }

        internal static bool TryBeginApply(string action, string target, out string reason)
        {
            reason = null;
            if (string.IsNullOrEmpty(action) || string.IsNullOrEmpty(target))
            {
                reason = "Missing action identity";
                return false;
            }
            lock (gate)
            {
                MigrateLegacy();
                string key = RecordKey(action, target);
                if (admissions.ContainsKey(key))
                {
                    reason = "Action already running";
                    return false;
                }
                string blockKeyResult = BlockKey(action, target);
                if (Blocked(action, target, blockKeyResult) || (blockKeyResult != null && admissions.ContainsValue(blockKeyResult)))
                {
                    reason = blockKeyResult == null ? "Automatic phase stopped or action already running" : Read(blockKeyResult, action, target).Reason;
                    return false;
                }
                ActionFailureRecord record = NewRecord(action, target, "Execution admitted; verified completion pending", null);
                Phase(action, target).Attempts++;
                string serializeResult = Serialize(record);
                string name = IntentKey(action, target);
                string value;
                if (!SaveIntent(action, target, serializeResult) || !Settings.TryLoadStr(name, out value) || value != serializeResult)
                {
                    Trip(action, target, "Execution intent could not be persisted; no apply attempted");
                    reason = "Execution intent could not be persisted";
                    return false;
                }
                admissions[key] = blockKeyResult;
                return true;
            }
        }

        internal static void CancelApply(string action, string target, bool retryOnNextAudit = false)
        {
            lock (gate)
            {
                string recordKeyResult = RecordKey(action, target);
                string message;
                if (failedCompletions.Remove(recordKeyResult))
                {
                    message = admissions.ContainsKey(recordKeyResult) && admissions[recordKeyResult] != null ? admissions[recordKeyResult] : recordKeyResult;
                    ActionFailureRecord actionFailureRecord = Read(message, action, target);
                    if (actionFailureRecord != null && actionFailureRecord.PersistenceFailed)
                    {
                        actionFailureRecord.PersistenceFailed = !Save(message, Serialize(actionFailureRecord));
                        volatileFailures[message] = actionFailureRecord;
                    }
                    if (actionFailureRecord != null && !actionFailureRecord.PersistenceFailed)
                    {
                        if (SaveIntent(action, target, "")) recoveredIntents.Remove(recordKeyResult);
                    }
                    admissions.Remove(recordKeyResult);
                    return;
                }
                ActionFailureRecord actionFailureRecord2 = Read(recordKeyResult, action, target);
                if (actionFailureRecord2 != null && actionFailureRecord2.PersistenceFailed && !admissions.ContainsKey(recordKeyResult))
                {
                    return;
                }
                if (EmptyCancellationConfirmed(action, target, recordKeyResult, actionFailureRecord2)) return;
                if (!SaveIntent(action, target, ""))
                {
                    Trip(action, target, "Cancelled execution intent could not be cleared");
                    return;
                }
                if (admissions.Remove(recordKeyResult) && retryOnNextAudit)
                {
                    AutomaticPhase phase = Phase(action, target);
                    phase.Attempts = Math.Max(0, phase.Attempts - 1);
                }
                recoveredIntents.Remove(recordKeyResult);
            }
        }

        internal static bool CompleteApply(string action, string target)
        {
            lock (gate)
            {
                string recordKeyResult = RecordKey(action, target);
                if (!admissions.ContainsKey(recordKeyResult))
                {
                    return false;
                }
                string value = admissions[recordKeyResult];
                bool hasRecord = value != null;
                string value2;
                if (!Settings.TryLoadStr(IntentKey(action, target), out value2) || string.IsNullOrEmpty(value2))
                {
                    PreserveCompletionFailure(action, target, hasRecord ? value : recordKeyResult, null, "Verified execution intent unreadable or missing");
                    return false;
                }
                if (hasRecord && !Save(value, ""))
                {
                    PreserveCompletionFailure(action, target, value, value2, "Verified failure record could not be cleared");
                    return false;
                }
                if (!SaveIntent(action, target, ""))
                {
                    PreserveCompletionFailure(action, target, hasRecord ? value : recordKeyResult, value2, "Verified execution intent could not be cleared");
                    return false;
                }
                admissions.Remove(recordKeyResult);
                failedCompletions.Remove(recordKeyResult);
                // 成功观测不消耗失败预算 也不退还此前的失败次数
                Phase(action, target).Attempts = Math.Max(0, Phase(action, target).Attempts - 1);
                if (hasRecord)
                {
                    volatileFailures.Remove(value);
                }
                return true;
            }
        }

        private static void PreserveCompletionFailure(string action, string target, string failureKey, string intent, string reason)
        {
            string recordKeyResult = RecordKey(action, target);
            string target2 = (string.Equals(recordKeyResult, failureKey, StringComparison.OrdinalIgnoreCase) ? target : "*");
            if (string.IsNullOrEmpty(intent))
            {
                intent = Serialize(NewRecord(action, target, "Completion could not be confirmed; recovery required", null));
            }
            SaveIntent(action, target, intent);
            ActionFailureRecord actionFailureRecord = NewRecord(action, target2, reason, null);
            actionFailureRecord.PersistenceFailed = !Save(failureKey, Serialize(actionFailureRecord));
            volatileFailures[failureKey] = actionFailureRecord;
            failedCompletions.Add(recordKeyResult);
            AutomaticPhase phase = Phase(action, target);
            phase.Attempts = Math.Max(phase.Attempts, phase.MaxFailures);
            phase.FailureSequence = ++automaticSequence;
            if (target2 == "*") wildcardFailureSequence = phase.FailureSequence;
        }

        internal static void Trip(string action, string target, string reason, string environmentContext = null)
        {
            if (string.IsNullOrEmpty(action) || string.IsNullOrEmpty(target))
            {
                return;
            }
            lock (gate)
            {
                string recordKeyResult = RecordKey(action, target);
                string target2 = target;
                string value;
                if (admissions.TryGetValue(recordKeyResult, out value) && value != null)
                {
                    if (!string.Equals(value, recordKeyResult, StringComparison.OrdinalIgnoreCase))
                    {
                        target2 = "*";
                    }
                }
                else if (target != "*" && Read(RecordKey(action, "*"), action, "*") != null)
                {
                    target2 = "*";
                }
                bool admitted = admissions.Remove(recordKeyResult);
                failedCompletions.Remove(recordKeyResult);
                recordKeyResult = RecordKey(action, target2);
                ActionFailureRecord previous;
                AutomaticPhase phase = Phase(action, target);
                // 缺少准入凭据时停止本阶段 防止重试次数失去归属

                phase.Attempts = Math.Max(admitted ? 1 : phase.MaxFailures, phase.Attempts);
                phase.FailureSequence = ++automaticSequence;
                if (target2 == "*") wildcardFailureSequence = phase.FailureSequence;
                if (!admitted && volatileFailures.TryGetValue(recordKeyResult, out previous) && previous.Reason == reason) return;
                ActionFailureRecord actionFailureRecord = NewRecord(action, target2, reason, environmentContext);
                actionFailureRecord.PersistenceFailed = !Save(recordKeyResult, Serialize(actionFailureRecord));
                volatileFailures[recordKeyResult] = actionFailureRecord;
                if (!actionFailureRecord.PersistenceFailed)
                {
                    SaveIntent(action, target, "");
                }
            }
        }

        private static ActionFailureRecord NewRecord(string action, string target, string reason, string environmentContext)
        {
            DateTime utcNow = DateTime.UtcNow;
#if PAVISE_SELFTEST
            if (ClockForTest != null) utcNow = ClockForTest().ToUniversalTime();
#endif
            ActionFailureRecord actionFailureRecord = new ActionFailureRecord();
            actionFailureRecord.Key = RecordKey(action, target);
            actionFailureRecord.Action = action;
            actionFailureRecord.Target = target;
            actionFailureRecord.Environment = CurrentEnvironment() + " | " + (string.IsNullOrEmpty(environmentContext) ? "GPU/driver context unavailable" : PsRunner.NormalizeError(environmentContext));
            actionFailureRecord.Reason = (string.IsNullOrEmpty(reason) ? "Apply or verification failed" : PsRunner.NormalizeError(reason));
            actionFailureRecord.OccurredUtc = utcNow;
            ActionFailureRecord actionFailureRecord2 = actionFailureRecord;
            if (actionFailureRecord2.Reason.Length > 4096)
            {
                actionFailureRecord2.Reason = actionFailureRecord2.Reason.Substring(0, 4096);
            }
            return actionFailureRecord2;
        }

        private static void RecoverIntent(string intentKey, string action, string target)
        {
            string value;
            if (!Settings.TryLoadStr(intentKey, out value))
            {
                if (string.IsNullOrEmpty(action) || string.IsNullOrEmpty(target))
                {
                    throw new InvalidOperationException("Unfinished execution intent unreadable: " + intentKey);
                }
                ActionFailureRecord actionFailureRecord = NewRecord(action, target, "Execution intent unreadable; apply remains isolated", null);
                actionFailureRecord.PersistenceFailed = true;
                volatileFailures[actionFailureRecord.Key] = actionFailureRecord;
            }
            else
            {
                if (string.IsNullOrEmpty(value))
                {
                    return;
                }
                string key = "ActionFailure_" + intentKey.Substring("ActionAttempt_".Length);
                if (admissions.ContainsKey(key))
                {
                    return;
                }
                ActionFailureRecord actionFailureRecord2 = Parse(key, value);
                if (actionFailureRecord2 == null)
                {
                    if (!string.IsNullOrEmpty(action) && !string.IsNullOrEmpty(target))
                    {
                        ActionFailureRecord actionFailureRecord3 = NewRecord(action, target, "Execution intent invalid; apply remains isolated", null);
                        actionFailureRecord3.PersistenceFailed = true;
                        actionFailureRecord3.CorruptReceipt = true;
                        volatileFailures[actionFailureRecord3.Key] = actionFailureRecord3;
                        return;
                    }
                    throw new InvalidOperationException("Invalid unfinished execution intent: " + intentKey);
                }
                recoveredIntents.Add(key);
                ActionFailureRecord actionFailureRecord4 = Read(key, actionFailureRecord2.Action, actionFailureRecord2.Target) ?? Read(RecordKey(actionFailureRecord2.Action, "*"), actionFailureRecord2.Action, "*");
                if (actionFailureRecord4 == null)
                {
                    actionFailureRecord4 = NewRecord(actionFailureRecord2.Action, actionFailureRecord2.Target, "Previous execution was not confirmed; recovery required", actionFailureRecord2.Environment);
                    actionFailureRecord4.PersistenceFailed = !Save(key, Serialize(actionFailureRecord4));
                    volatileFailures[key] = actionFailureRecord4;
                }
            }
        }

        internal static IList<ActionFailureRecord> Records()
        {
            lock (gate)
            {
                MigrateLegacy();
                string[] names;
                if (!Settings.TryLoadStoredNames("ActionAttempt_", out names))
                {
                    throw new InvalidOperationException("Unfinished execution intents could not be read; isolation remains active.");
                }
                string[] namesSnapshot = names;
                foreach (string intentKey in namesSnapshot)
                {
                    RecoverIntent(intentKey, null, null);
                }
                Dictionary<string, ActionFailureRecord> dictionary = new Dictionary<string, ActionFailureRecord>(StringComparer.OrdinalIgnoreCase);
                string[] names2;
                if (!Settings.TryLoadStoredNames("ActionFailure_", out names2))
                {
                    throw new InvalidOperationException("Action isolation records could not be read; isolation remains active.");
                }
                string[] names2Snapshot = names2;
                foreach (string entryText in names2Snapshot)
                {
                    if (!entryText.StartsWith(MigrationPrefix, StringComparison.OrdinalIgnoreCase))
                    {
                        ActionFailureRecord actionFailureRecord = Read(entryText, null, null);
                        if (actionFailureRecord != null)
                        {
                            dictionary[entryText] = actionFailureRecord;
                        }
                    }
                }
                foreach (KeyValuePair<string, ActionFailureRecord> volatileFailure in volatileFailures)
                {
                    dictionary[volatileFailure.Key] = volatileFailure.Value;
                }
                List<ActionFailureRecord> list = new List<ActionFailureRecord>();
                foreach (ActionFailureRecord value in dictionary.Values)
                {
                    list.Add(new ActionFailureRecord
                    {
                        Key = value.Key,
                        Action = value.Action,
                        Target = value.Target,
                        Environment = value.Environment,
                        Reason = value.Reason,
                        OccurredUtc = value.OccurredUtc,
                        PersistenceFailed = value.PersistenceFailed
                    });
                }
                list.Sort((ActionFailureRecord a, ActionFailureRecord b) => b.OccurredUtc.CompareTo(a.OccurredUtc));
                return list;
            }
        }

        private static void ImportLegacy(string oldKey, string action, bool failed)
        {
            string oldKeyOffset = MigrationPrefix + oldKey;
            string value;
            if (failed && Settings.TryLoadStr(oldKeyOffset, out value) && value != "1")
            {
                // 迁移记录只补充诊断历史 不算一次新的执行尝试
                string key = RecordKey(action, "*");
                if (Read(key, action, "*") == null)
                {
                    ActionFailureRecord imported = NewRecord(action, "*", "Legacy failure isolation | " + oldKey, null);
                    imported.PersistenceFailed = !Save(key, Serialize(imported));
                    volatileFailures[key] = imported;
                }
                ActionFailureRecord actionFailureRecord = Read(RecordKey(action, "*"), action, "*");
                if (actionFailureRecord != null && !actionFailureRecord.PersistenceFailed)
                {
                    Save(oldKeyOffset, "1");
                }
            }
        }

        private static void PruneEmptyRecords(string prefix)
        {
            string[] names;
            if (!Settings.TryLoadStoredNames(prefix, out names))
            {
                return;
            }
            string[] namesSnapshot = names;
            foreach (string name in namesSnapshot)
            {
                string value;
                if (Settings.TryLoadStr(name, out value) && value.Length == 0)
                {
                    Settings.TryRemove(name, false);
                }
            }
        }

        private static void MigrateLegacy()
        {
            if (!migrated)
            {
                migrated = true;
                PruneEmptyRecords("ActionAttempt_");
                PruneEmptyRecords("ActionFailure_");
                string[] textEntries = new string[12]
                {
                    "do", "wu", "services", "standby", "awake", "dwmboost", "amdafmf", "maint",
                    "laptopperf", "gamedvr", "pqos", "rsr"
                };
                string[] textEntries2 = new string[12]
                {
                    "GmPauseDl", "GmPauseUpdate", "GmPauseServices", "GmStandbyCleanerV2", "GmAwake", "GmDwmBoost", "AmdAfmf", "GmPauseMaintenanceV1",
                    "GmLaptopPerfV1", "GameDvrOff", "PresenceQos", "GmRsr"
                };
                for (int i = 0; i < textEntries.Length; i++)
                {
                    ImportLegacy("EnvFuse_" + textEntries[i], textEntries2[i], Settings.Load("EnvFuse_" + textEntries[i], false));
                }
                ImportLegacy("PowerPlanFailStreak", "PowerPlanOn", CounterFailed("PowerPlanFailStreak"));
                string[] textEntries3 = new string[6] { "NvMaxPerf", "NvSmoothMotion", "NvShaderCache", "NvRebar", "NvDlss", "NvAnsel" };
                string[] textEntries4 = new string[6] { "pstate", "smooth", "shadercache", "rebarfeat", "dlssovr", "ansel" };
                for (int j = 0; j < textEntries3.Length; j++)
                {
                    ImportLegacy("NvFailStreak_" + textEntries4[j], textEntries3[j], CounterFailed("NvFailStreak_" + textEntries4[j]));
                }
            }
        }

        private static bool CounterFailed(string key)
        {
            int result;
            if (int.TryParse(Settings.LoadStr(key, "0"), NumberStyles.Integer, CultureInfo.InvariantCulture, out result))
            {
                return result > 0;
            }
            return false;
        }
    }
}
