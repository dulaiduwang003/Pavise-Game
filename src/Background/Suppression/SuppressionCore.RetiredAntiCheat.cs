using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Threading;

namespace PaviseApp
{
    // 恢复老版本日志里的 ac-resources 段和反作弊 Job
    // 新的逐游戏 ACE 压制不进后台日志也不建 Job 由 AceSuppression 按自己的存档管理 这里碰不到它
    internal interface IAntiCheatJobPlatform
    {
        bool Clear(IntPtr job, out string reason);
        IntPtr Open(string name, out int error);
        int Probe(int pid, long birth);
        void Close(IntPtr handle);
    }

    internal static class AntiCheatJobIdentity
    {
        internal const string Prefix = "Local\\Pavise.AntiCheat.V1.";
        internal static string Name(int pid, long birth)
        {
            if (pid <= 0 || birth <= 0) return null;
            return Prefix + pid.ToString(CultureInfo.InvariantCulture) + "." + birth.ToString(CultureInfo.InvariantCulture);
        }
        internal static bool ValidName(string name, int pid, long birth)
        { return name != null && string.Equals(name, Name(pid, birth), StringComparison.Ordinal); }
    }

    internal sealed partial class SuppressionCore
    {
        internal static IAntiCheatJobPlatform AntiCheatJobs;

        private sealed class AntiCheatResourceField
        {
            internal string Plan;
            internal int Kind, Failures, RecoveryFailures;
            internal long Original, Expected, Previous;
            internal char Phase = 'N';
            internal bool Acquired;
        }

        private sealed class AntiCheatResourceState
        {
            internal string Plan = "";
            internal bool Active = true;
            internal bool TimerSealUnavailable;
            internal int LegacyRecoveryFailures;
            internal string JobName;
            internal ulong JobMask;
            internal char JobPhase = 'N';
            internal bool JobRejected;
            internal IntPtr JobHandle;
            internal readonly List<AntiCheatResourceField> Fields = new List<AntiCheatResourceField>();
        }

        private static bool HasAntiCheatResources(Entry entry)
        { return entry != null && entry.AntiCheatResources != null; }

        private static bool OwnsAntiCheatResources(Entry entry)
        { return HasAntiCheatResources(entry) && entry.AntiCheatResources.Active; }

        private static bool AntiCheatJobNeedsRelease(AntiCheatResourceState state)
        { return state != null && (state.JobPhase == 'P' || state.JobPhase == 'A'); }

        private static bool OpenAntiCheatJob(AntiCheatResourceState state, out string reason)
        {
            reason = null;
            if (AntiCheatJobs == null) { reason = "platform"; return false; }
            if (state.JobHandle != IntPtr.Zero) return true;
            int error;
            state.JobHandle = AntiCheatJobs.Open(state.JobName, out error);
            if (state.JobHandle != IntPtr.Zero) return true;
            reason = "open:" + error;
            return false;
        }

        private static bool ClearAntiCheatJob(Entry entry, Func<bool> checkpoint)
        {
            AntiCheatResourceState state = entry.AntiCheatResources;
            if (!AntiCheatJobNeedsRelease(state))
            {
                if (state != null && state.JobHandle != IntPtr.Zero && AntiCheatJobs != null)
                { AntiCheatJobs.Close(state.JobHandle); state.JobHandle = IntPtr.Zero; }
                return true;
            }
            string reason;
            if (!OpenAntiCheatJob(state, out reason))
            {
                if (reason != "open:2" || AntiCheatJobs.Probe(entry.AntiCheatPid, entry.Creation) != 1) return false;
            }
            else
            {
                if (!AntiCheatJobs.Clear(state.JobHandle, out reason)) return false;
                AntiCheatJobs.Close(state.JobHandle);
                state.JobHandle = IntPtr.Zero;
            }
            char before = state.JobPhase;
            state.JobPhase = 'S';
            if (checkpoint != null && !checkpoint()) { state.JobPhase = before; return false; }
            return true;
        }

        internal static bool ClearRecordedAntiCheatJob(int pid, long birth)
        {
            if (AntiCheatJobs == null) return false;
            int error;
            IntPtr job = AntiCheatJobs.Open(AntiCheatJobIdentity.Name(pid, birth), out error);
            if (job == IntPtr.Zero) return error == 2;
            try { string reason; return AntiCheatJobs.Clear(job, out reason); }
            finally { AntiCheatJobs.Close(job); }
        }

        private static long QosValue(int control, int state)
        { return ((long)(uint)control << 32) | (uint)state; }

        private static bool AntiCheatResourceMatches(int kind, long current, long desired)
        { return kind == 3 ? (((current ^ desired) & QosValue(5, 5)) == 0) : current == desired; }

        private static bool ReadAntiCheatResource(IntPtr handle, int kind, out long value)
        {
            value = -1;
            switch (kind)
            {
            case 0: uint priority = Native.GetPriorityClass(handle); value = priority; return priority != 0;
            case 1: value = Native.QueryIoPriority(handle); return value >= 0;
            case 2: value = Native.QueryPagePriority(handle); return value >= 0;
            case 3:
                int control, state;
                if (!Native.TryQueryPowerThrottling(handle, out control, out state) || control < 0 || state < 0) return false;
                value = QosValue(control, state); return true;
            case 4: value = Native.QueryBoostDisabled(handle); return value == 0 || value == 1;
            case 5:
                int gpu;
                if (Native.D3DKMTGetProcessSchedulingPriorityClass(handle, out gpu) != 0) return false;
                value = gpu; return gpu >= 0;
            default: return false;
            }
        }

        // EcoQoS 写入后要晚一毫秒左右才读得到新值 最多再读三次
        private static bool ReadAntiCheatResourceSettled(IntPtr handle, int kind, long desired, out long value)
        {
            bool read = ReadAntiCheatResource(handle, kind, out value);
            for (int attempt = 0; kind == 3 && read && !AntiCheatResourceMatches(kind, value, desired) && attempt < 3; attempt++)
            {
                Thread.Sleep(1);
                read = ReadAntiCheatResource(handle, kind, out value);
            }
            return read;
        }

        private static bool WriteAntiCheatResource(IntPtr handle, int kind, long value)
        {
            switch (kind)
            {
            case 0: return Native.SetPriorityClass(handle, (uint)value);
            case 1: return Native.TrySetIoPriority(handle, (int)value);
            case 2: return Native.TrySetPagePriority(handle, (int)value);
            case 3: return Native.RestorePowerThrottling(handle, (int)(value >> 32), (int)value);
            case 4: return Native.TrySetBoostDisabled(handle, value == 1);
            case 5: return Native.D3DKMTSetProcessSchedulingPriorityClass(handle, (int)value) == 0;
            default: return false;
            }
        }

        private bool RestoreRecordedAntiCheatResources(IntPtr handle, Entry entry)
        {
            lock (sync)
            {
                Func<bool> checkpoint = () => SaveJournalLocked(true, true);
                bool restored;
                if (OwnsAntiCheatResources(entry))
                {
                    foreach (AntiCheatResourceField field in entry.AntiCheatResources.Fields)
                        if ((field.Phase == 'P' || field.Phase == 'A') && field.RecoveryFailures >= 8) return false;
                    restored = RestoreAntiCheatResources(handle, entry, checkpoint);
                }
                else restored = RestoreLegacyAntiCheatResources(handle, entry, checkpoint);
                return checkpoint() && restored;
            }
        }

        private static bool RestoreLegacyAntiCheatResources(IntPtr handle, Entry entry, Func<bool> checkpoint)
        {
            AntiCheatResourceState state = entry.AntiCheatResources;
            if (!ClearAntiCheatJob(entry, checkpoint)) return false;
            if (state.LegacyRecoveryFailures >= 8) return false;
            state.LegacyRecoveryFailures++;
            if (checkpoint != null && !checkpoint()) return false;
            if (IdentifyJournalEntry(handle, entry) != JournalIdentity.Confirmed) return false;
            bool restored = RestoreOrdinaryEntryValues(handle, entry, CpuTopology.AllMask, checkpoint ?? (() => true));
            if (restored) state.LegacyRecoveryFailures--;
            return restored;
        }

        private static bool RestoreAntiCheatResources(IntPtr handle, Entry entry, Func<bool> checkpoint = null)
        {
            if (!OwnsAntiCheatResources(entry)) return true;
            if (!ClearAntiCheatJob(entry, checkpoint)) return false;
            foreach (AntiCheatResourceField field in entry.AntiCheatResources.Fields)
            {
                if (field.Phase == 'S' || field.Phase == 'N') continue;
                if (field.RecoveryFailures >= 8) return false;
                // 恢复先持久预扣 进程在原生调用中终止不会补满预算
                field.RecoveryFailures++;
                if (checkpoint != null && !checkpoint()) return false;
                if (Native.QueryProcessIdentityState(handle, entry.Creation) != 0) return false;
                long current;
                if (!ReadAntiCheatResource(handle, field.Kind, out current)) return false;
                if (field.Kind == 3)
                {
                    long target = current;
                    foreach (int bit in new[] { 1, 4 })
                    {
                        long pair = QosValue(bit, bit);
                        if (((current ^ field.Expected) & pair) == 0) target = (target & ~pair) | (field.Original & pair);
                    }
                    if (target != current && (!WriteAntiCheatResource(handle, 3, target)
                        || !ReadAntiCheatResourceSettled(handle, 3, target, out current) || !AntiCheatResourceMatches(3, current, target))) return false;
                    field.RecoveryFailures--; field.Phase = 'S'; field.Acquired = false; continue;
                }
                // 只恢复本方末次写入 外部之后留下的新值照原样保留
                if (current != field.Expected || current == field.Original)
                { field.RecoveryFailures--; field.Phase = 'S'; field.Acquired = false; continue; }
                if (field.Original < 0 || !WriteAntiCheatResource(handle, field.Kind, field.Original)
                    || !ReadAntiCheatResource(handle, field.Kind, out current) || current != field.Original) return false;
                field.RecoveryFailures--; field.Phase = 'S'; field.Acquired = false;
            }
            return true;
        }

        private static string EncodeAntiCheatResources(AntiCheatResourceState state)
        {
            if (state == null) return "";
            var text = new StringBuilder("ar1;");
            text.Append(Convert.ToBase64String(Encoding.UTF8.GetBytes(state.Plan))).Append(';').Append(state.Active ? '1' : '0').Append(';').Append(state.TimerSealUnavailable ? '1' : '0');
            text.Append(";r:").Append(state.LegacyRecoveryFailures);
            if (state.JobName != null || state.JobRejected)
                text.Append(";j:").Append(Convert.ToBase64String(Encoding.UTF8.GetBytes(state.JobName ?? ""))).Append(',')
                    .Append(state.JobMask.ToString("X", CultureInfo.InvariantCulture)).Append(',').Append(state.JobPhase).Append(',').Append(state.JobRejected ? '1' : '0');
            foreach (AntiCheatResourceField field in state.Fields)
                text.Append(';').Append(Convert.ToBase64String(Encoding.UTF8.GetBytes(field.Plan))).Append(',').Append(field.Kind)
                    .Append(',').Append(field.Original.ToString(CultureInfo.InvariantCulture)).Append(',').Append(field.Expected.ToString(CultureInfo.InvariantCulture))
                    .Append(',').Append(field.Previous.ToString(CultureInfo.InvariantCulture)).Append(',').Append(field.Phase)
                    .Append(',').Append(field.Acquired ? '1' : '0').Append(',').Append(field.Failures).Append(',').Append(field.RecoveryFailures);
            return Convert.ToBase64String(Encoding.UTF8.GetBytes(text.ToString()));
        }

        private static AntiCheatResourceState ParseAntiCheatResources(string value)
        {
            try
            {
                if (value == null || value.Length > 262144) return null;
                string[] rows = Encoding.UTF8.GetString(Convert.FromBase64String(value)).Split(';');
                if (rows.Length < 4 || rows.Length > 262 || rows[0] != "ar1" || (rows[2] != "0" && rows[2] != "1") || (rows[3] != "0" && rows[3] != "1")) return null;
                var state = new AntiCheatResourceState { Plan = Encoding.UTF8.GetString(Convert.FromBase64String(rows[1])), Active = rows[2] == "1", TimerSealUnavailable = rows[3] == "1" };
                int firstField = 4;
                if (rows.Length > 4 && rows[4].StartsWith("r:", StringComparison.Ordinal))
                {
                    if (!int.TryParse(rows[4].Substring(2), NumberStyles.None, CultureInfo.InvariantCulture, out state.LegacyRecoveryFailures) || state.LegacyRecoveryFailures < 0 || state.LegacyRecoveryFailures > 8) return null;
                    firstField++;
                }
                if (rows.Length > firstField && rows[firstField].StartsWith("j:", StringComparison.Ordinal))
                {
                    string[] job = rows[firstField++].Substring(2).Split(',');
                    if (job.Length != 4 || job[2].Length != 1 || (job[3] != "0" && job[3] != "1")) return null;
                    state.JobName = Encoding.UTF8.GetString(Convert.FromBase64String(job[0]));
                    if (state.JobName.Length == 0) state.JobName = null;
                    if (!ulong.TryParse(job[1], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out state.JobMask)) return null;
                    state.JobPhase = job[2][0]; state.JobRejected = job[3] == "1";
                    if (state.JobPhase != 'N' && state.JobPhase != 'P' && state.JobPhase != 'A' && state.JobPhase != 'S') return null;
                    if ((state.JobPhase == 'P' || state.JobPhase == 'A') && state.JobName == null) return null;
                }
                var keys = new HashSet<string>(StringComparer.Ordinal);
                for (int i = firstField; i < rows.Length; i++)
                {
                    string[] fields = rows[i].Split(',');
                    if (fields.Length != 9) return null;
                    var field = new AntiCheatResourceField { Plan = Encoding.UTF8.GetString(Convert.FromBase64String(fields[0])), Kind = int.Parse(fields[1], CultureInfo.InvariantCulture),
                        Original = long.Parse(fields[2], CultureInfo.InvariantCulture), Expected = long.Parse(fields[3], CultureInfo.InvariantCulture), Previous = long.Parse(fields[4], CultureInfo.InvariantCulture),
                        Phase = fields[5].Length == 1 ? fields[5][0] : '?', Acquired = fields[6] == "1", Failures = int.Parse(fields[7], CultureInfo.InvariantCulture), RecoveryFailures = int.Parse(fields[8], CultureInfo.InvariantCulture) };
                    if (field.Kind < 0 || field.Kind > 5 || field.Failures < 0 || field.Failures > 3 || field.RecoveryFailures < 0 || field.RecoveryFailures > 8 || field.Plan.Length > 128
                        || !keys.Add(field.Plan + "/" + field.Kind) || (field.Phase != 'N' && field.Phase != 'P' && field.Phase != 'A' && field.Phase != 'S')
                        || (fields[6] != "0" && fields[6] != "1") || field.Original < -1 || field.Expected < 0 || field.Previous < 0
                        || (field.Phase != 'N' && field.Original < 0)) return null;
                    state.Fields.Add(field);
                }
                return state;
            }
            catch { return null; }
        }
    }
}
