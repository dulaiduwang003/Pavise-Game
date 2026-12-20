using System;
using System.Collections.Generic;
using System.Globalization;

namespace PaviseApp
{
    internal interface ILaboratoryPowerPlatform
    {
        long Now { get; }
        bool OnAc { get; }
        Guid ActiveManagedPlan();
        int OwnerStatus(Guid plan); // 返回值 1 为本方持有 0 为确认不存在 -1 为未知或外部持有
        uint? Read(Guid plan, Guid setting);
        bool Write(Guid plan, Guid setting, uint value);
        bool Flush(Guid plan);
        bool Load(out string receipt);
        bool Save(string receipt);
    }

    // 这是可选能力 旧平台及 V1 日志仍只管理托管计划
    internal interface ILaboratoryCurrentPowerPlatform
    {
        Guid ActivePlan();
        string DeviceIdentity { get; }
        int PlanStatus(Guid plan); // 返回值 1 为确认存在 0 为确认不存在 -1 为未知
    }

    internal static class LaboratoryPower
    {
        internal const string IdleKey = "LabCpuIdleStrategyV1";
        internal const string ReceiptKey = "LabPowerSnapshotV1";
        internal static readonly Guid Promote = new Guid("7b224883-b3cc-4d79-819f-8374152cbe7c");
        internal static readonly Guid Scaling = new Guid("6c2993b0-8f48-481f-bcc6-00dd2742aa06");
        internal static readonly Guid Disable = new Guid("5d76a2ca-e8c0-402f-a133-2158492d58ad");
        internal static readonly Guid Epp = new Guid("36687f9e-e3a5-4dbf-b1dc-15eb381c6863");
        internal static readonly Guid Epp1 = new Guid("36687f9e-e3a5-4dbf-b1dc-15eb381c6864");
        private static LaboratoryPowerController controller;
        private static LaboratoryPowerController Controller
        {
            get { return controller ?? (controller = new LaboratoryPowerController(new PowerPlan.NativeLaboratoryPower(), PowerPlan.LaboratoryGate)); }
        }
        internal static void Update(string idleStrategy)
        { lock (PowerPlan.LaboratoryGate) Controller.Update(idleStrategy); }
        internal static void Update(string idleStrategy, long session)
        { lock (PowerPlan.LaboratoryGate) if (Controller.Session == session) Controller.Update(idleStrategy); }
        internal static void BeginAutomaticCycle(long session)
        { lock (PowerPlan.LaboratoryGate) Controller.BeginAutomaticCycle(session); }
        internal static bool Restore() { lock (PowerPlan.LaboratoryGate) return Controller.Restore(); }
        internal static bool Restore(long expectedSession)
        { lock (PowerPlan.LaboratoryGate) return Controller.Session == expectedSession && Controller.Restore(); }
        internal static bool RecoveryExhausted
        { get { lock (PowerPlan.LaboratoryGate) return controller != null && controller.RecoveryExhausted; } }
        internal static string State(string key) { lock (PowerPlan.LaboratoryGate) return Controller.State(key); }
        internal static HashSet<Guid> OwnedSettings(Guid scheme)
        {
            lock (PowerPlan.LaboratoryGate)
                return controller == null ? new HashSet<Guid>() : controller.OwnedSettings(scheme);
        }
        internal static bool HasResidue
        {
            get
            {
                string raw;
                return !Settings.TryLoadStr(ReceiptKey, out raw) || !string.IsNullOrEmpty(raw);
            }
        }
    }

    internal sealed class LaboratoryPowerController
    {
        private sealed class Value
        {
            internal Guid Setting;
            internal uint Original, Wanted;
            internal bool ManagedOnly;
            internal string Text { get { return Setting.ToString("N") + ":" + Original.ToString(CultureInfo.InvariantCulture)
                + ":" + Wanted.ToString(CultureInfo.InvariantCulture); } }
        }
        private sealed class Journal
        {
            internal Guid Owner;
            internal string Device;
            internal bool Legacy;
            internal List<Value> Values = new List<Value>();
        }
        private readonly ILaboratoryPowerPlatform platform;
        private readonly object gate;
        private readonly LaboratoryFailureBudget failures = new LaboratoryFailureBudget();
        internal long Session { get; private set; }
        internal bool RecoveryExhausted { get { lock (gate) return failures.Exhausted("restore", 3); } }
        internal void BeginAutomaticCycle(long session)
        {
            lock (gate)
            {
                if (!failures.BeginSession(session)) return;
                Session = session; idleBlocked = false;
            }
        }
        private bool initialized, idleBlocked, recoveryPending;
        private string idle = "default", idleState = "等待对局";
        private Guid plan;

        internal LaboratoryPowerController(ILaboratoryPowerPlatform value, object sync)
        { platform = value; gate = sync; }
        internal HashSet<Guid> OwnedSettings(Guid scheme)
        {
            lock (gate)
            {
                Journal journal;
                if (!Load(out journal)) return null;
                var result = new HashSet<Guid>();
                if (journal.Values.Count == 0 || journal.Owner != scheme) return result;
                if (!JournalAuthorized(journal)) return null;
                foreach (Value value in journal.Values) result.Add(value.Setting);
                return result;
            }
        }
        internal string State(string key)
        {
            lock (gate)
            {
                string value = key == LaboratoryPower.IdleKey ? idleState : "等待对局";
#if PAVISE_LAB_POWER_ISOLATED
                return value;
#else
                return PerformancePolicy.Text(value, EnglishState(value));
#endif
            }
        }
        private static string EnglishState(string value)
        {
            switch (value)
            {
                case "等待对局": return "Waiting for a game session";
                case "操作失败，等待恢复": return "Operation failed; recovery is pending";
                case "恢复未完成": return "Recovery is pending";
                case "原设置已恢复，本次会话停止试探": return "Original settings restored; trials stopped for this session";
                case "需要交流供电和可读取的当前电源方案": return "Requires AC power and an accessible current power plan";
                case "跟随原电源策略": return "Following the original power policy";
                case "检测到外部修改，本次会话已让出": return "External modification detected; yielded for this session";
                case "设置不支持或应用失败": return "Setting is unsupported or could not be applied";
                case "已禁止 CPU 空闲": return "CPU idle has been disabled";
                case "已提高深层空闲门槛": return "Deep-idle promotion threshold has been raised";
                case "电源方案已包含禁止 CPU 空闲": return "The power plan already disables CPU idle";
                case "电源方案已包含提高深层空闲门槛": return "The power plan already includes raised deep-idle thresholds";
                default: return "Waiting for policy state";
            }
        }

        internal void Update(string wantedIdle)
        {
            lock (gate)
            {
                try { UpdateCore(NormalizeIdle(wantedIdle)); }
                catch { idleState = "操作失败，等待恢复"; RestoreCore(); idleBlocked = true; }
            }
        }

        // 禁止 CPU 空闲只适合手动超频 全核锁定固定频率的平台 和提高门槛一样插电才写 切档 换计划或退局恢复
        private static string NormalizeIdle(string value)
        { return value == "threshold" || value == "disabled" ? value : "default"; }

        private void UpdateCore(string wantedIdle)
        {
            if (recoveryPending)
            {
                if (!RestoreCore()) { idleState = "恢复未完成"; return; }
                recoveryPending = false;
                idleBlocked = true;
                idleState = "原设置已恢复，本次会话停止试探";
            }
            if (!initialized)
            {
                if (!RestoreCore()) { idleState = "恢复未完成"; return; }
                initialized = true;
            }
            Guid current = ActiveIdlePlan();
            if (!platform.OnAc || current == Guid.Empty)
            {
                bool restored = Restore();
                idleState = restored ? "需要交流供电和可读取的当前电源方案" : "恢复未完成";
                return;
            }
            if (plan != Guid.Empty && plan != current)
            {
                if (!Restore()) return;
            }
            plan = current;
            if (idle != wantedIdle)
            {
                if (!RestoreBeforeIdleChange()) return;
                idle = wantedIdle; idleBlocked = false;
            }
            if (idle == "default") idleState = "跟随原电源策略";
            else if (!idleBlocked)
            {
                bool already;
                if (!OwnedValuesMatch(out already))
                {
                    if (!RestoreBeforeIdleChange()) return;
                    idleBlocked = true; idleState = "检测到外部修改，本次会话已让出";
                }
                else if (!already)
                {
                    var wanted = new Dictionary<Guid, uint>();
                    if (idle == "disabled") wanted[LaboratoryPower.Disable] = 1;
                    else
                    {
                        wanted[LaboratoryPower.Disable] = 0;
                        wanted[LaboratoryPower.Promote] = 100;
                        wanted[LaboratoryPower.Scaling] = 0;
                    }
                    bool included;
                    if (!Apply(wanted, out included)) { idleBlocked = true; idleState = "设置不支持或应用失败"; }
                    else idleState = included
                        ? idle == "disabled" ? "电源方案已包含禁止 CPU 空闲" : "电源方案已包含提高深层空闲门槛"
                        : idle == "disabled" ? "已禁止 CPU 空闲" : "已提高深层空闲门槛";
                }
            }
        }

        private bool RestoreBeforeIdleChange()
        {
            if (!RestoreCore()) { idleState = "恢复未完成"; return false; }
            return true;
        }

        internal bool Restore()
        {
            lock (gate)
            {
                bool ok;
                try { ok = RestoreCore(); } catch { ok = false; }
                plan = Guid.Empty; idle = "default";
                initialized = ok; recoveryPending = !ok; idleBlocked = false;
                idleState = ok ? "等待对局" : "恢复未完成";
                return ok;
            }
        }

        private static bool IsEpp(Guid setting) { return setting == LaboratoryPower.Epp || setting == LaboratoryPower.Epp1; }
        private static bool IsKnown(Guid setting)
        { return IsEpp(setting) || setting == LaboratoryPower.Promote || setting == LaboratoryPower.Scaling || setting == LaboratoryPower.Disable; }
        private static uint Limit(Guid setting)
        { return setting == LaboratoryPower.Disable || setting == LaboratoryPower.Scaling ? 1u : 100u; }
        private Guid ActiveIdlePlan()
        {
            var current = platform as ILaboratoryCurrentPowerPlatform;
            return current == null ? platform.ActiveManagedPlan() : current.ActivePlan();
        }
        private static bool NormalizeDevice(string value, out string normalized)
        {
            Guid device;
            normalized = null;
            if (!Guid.TryParse(value, out device) || device == Guid.Empty) return false;
            normalized = device.ToString("N"); return true;
        }
        private bool Load(out Journal journal)
        {
            journal = new Journal(); string receiptValue;
            if (!platform.Load(out receiptValue) || receiptValue == null) return false;
            if (receiptValue.Length == 0) return true;
            string[] header = receiptValue.Split('|'); string encoded;
            if (header.Length == 3 && header[0] == "1")
            {
                journal.Legacy = true;
                if (!Guid.TryParse(header[1], out journal.Owner)) return false;
                encoded = header[2];
            }
            else if (header.Length == 4 && header[0] == "2")
            {
                var current = platform as ILaboratoryCurrentPowerPlatform; string device;
                if (current == null || !NormalizeDevice(current.DeviceIdentity, out device)
                    || !NormalizeDevice(header[1], out journal.Device) || journal.Device != device
                    || !Guid.TryParse(header[2], out journal.Owner)) return false;
                encoded = header[3];
            }
            else return false;
            if (journal.Owner == Guid.Empty) return false;
            var seen = new HashSet<Guid>();
            foreach (string part in encoded.Split(';'))
            {
                string[] fields = part.Split(':'); Guid setting; uint original, wanted;
                if (fields.Length != (journal.Legacy ? 3 : 4) || !Guid.TryParse(fields[0], out setting)
                    || !IsKnown(setting) || !seen.Add(setting)
                    || !uint.TryParse(fields[1], NumberStyles.None, CultureInfo.InvariantCulture, out original)
                    || !uint.TryParse(fields[2], NumberStyles.None, CultureInfo.InvariantCulture, out wanted)
                    || original > Limit(setting) || wanted > Limit(setting)) return false;
                bool managed = journal.Legacy || fields[3] == "m";
                if (!journal.Legacy && fields[3] != "m" && fields[3] != "c" || IsEpp(setting) && !managed) return false;
                journal.Values.Add(new Value { Setting = setting, Original = original, Wanted = wanted, ManagedOnly = managed });
            }
            return journal.Values.Count > 0;
        }
        private bool Save(Journal journal, List<Value> values)
        {
            var current = platform as ILaboratoryCurrentPowerPlatform;
            string device = null;
            // 任意电源计划的记录必须匹配确切所有权 不能只按电脑显示名称判断
            if (!journal.Legacy && values.Count > 0 && (current == null || !NormalizeDevice(current.DeviceIdentity, out device)
                || journal.Device != null && journal.Device != device)) return false;
            if (!journal.Legacy && device != null) journal.Device = device;
            var list = new List<string>();
            foreach (Value value in values)
                list.Add(value.Text + (journal.Legacy ? "" : value.ManagedOnly ? ":m" : ":c"));
            string encoded = list.Count == 0 ? "" : journal.Legacy
                ? "1|" + journal.Owner.ToString("N") + "|" + string.Join(";", list.ToArray())
                : "2|" + device + "|" + journal.Owner.ToString("N") + "|" + string.Join(";", list.ToArray());
            if (!platform.Save(encoded)) return false;
            string read; return platform.Load(out read) && read == encoded;
        }
        private bool JournalAuthorized(Journal journal)
        {
            if (journal.Legacy) return platform.OwnerStatus(journal.Owner) == 1;
            var current = platform as ILaboratoryCurrentPowerPlatform; string device;
            return current != null && NormalizeDevice(current.DeviceIdentity, out device)
                && (journal.Device == null || journal.Device == device) && current.PlanStatus(journal.Owner) == 1;
        }
        private bool OwnedValuesMatch(out bool any)
        {
            any = false; Journal journal;
            if (!Load(out journal) || journal.Values.Count != 0 && journal.Owner != plan) return false;
            foreach (Value value in journal.Values)
            {
                if (IsEpp(value.Setting)) continue;
                any = true;
                if (value.ManagedOnly && platform.OwnerStatus(journal.Owner) != 1) return false;
                if (platform.Read(journal.Owner, value.Setting) != value.Wanted) return false;
            }
            return true;
        }
        private bool Apply(Dictionary<Guid, uint> requested, out bool included)
        {
            var settings = new List<string>();
            foreach (KeyValuePair<Guid, uint> value in requested) settings.Add(value.Key.ToString("N") + ":" + value.Value.ToString(CultureInfo.InvariantCulture));
            settings.Sort(StringComparer.Ordinal);
            string identity = "apply|" + plan.ToString("N") + "|" + string.Join(";", settings.ToArray());
            included = false;
            if (!failures.CanAttempt(identity, platform.Now, 1)) return false;
            bool ok = false;
            try { ok = ApplyCore(requested, out included); return ok; }
            finally { if (!ok) failures.Failed(identity, platform.Now, 1, "power"); }
        }
        private bool ApplyCore(Dictionary<Guid, uint> requested, out bool included)
        {
            included = true;
            Journal journal;
            if (!Load(out journal) || journal.Values.Count > 0 && journal.Owner != plan) return false;
            if (journal.Values.Count == 0)
            {
                journal.Owner = plan;
                journal.Legacy = !(platform is ILaboratoryCurrentPowerPlatform);
            }
            if (!JournalAuthorized(journal)) return false;
            List<Value> values = journal.Values;
            var added = new List<Value>();
            foreach (KeyValuePair<Guid, uint> request in requested)
            {
                uint? original = platform.Read(plan, request.Key);
                if (!original.HasValue || original.Value > Limit(request.Key) || request.Value > Limit(request.Key)) return false;
                if (original.Value != request.Value) included = false;
                // 空闲策略即使无需修改也要记入日志 防止后续外部改动被静默重新接管
                foreach (Value saved in values) if (saved.Setting == request.Key) return false;
                var value = new Value { Setting = request.Key, Original = original.Value, Wanted = request.Value, ManagedOnly = journal.Legacy };
                added.Add(value); values.Add(value);
            }
            if (added.Count == 0) return true;
            if (!Save(journal, values)) return false;
            bool ok = true;
            foreach (Value value in added)
            {
                // 不能覆盖快照与应用之间发生的修改
                if (ActiveIdlePlan() != plan || !platform.OnAc || !JournalAuthorized(journal)
                    || value.ManagedOnly && (platform.ActiveManagedPlan() != plan || platform.OwnerStatus(plan) != 1)
                    || platform.Read(plan, value.Setting) != value.Original
                    || value.Original != value.Wanted && !platform.Write(plan, value.Setting, value.Wanted)
                    || platform.Read(plan, value.Setting) != value.Wanted) { ok = false; break; }
            }
            if (ok && platform.Flush(plan)) return true;
            RestoreCore(); return false;
        }
        private bool RestoreCore()
        {
            const string identity = "restore";
            if (!failures.CanAttempt(identity, platform.Now, 3)) { recoveryPending = true; failures.ReportRecovery(identity, 3); return false; }
            bool ok = false;
            try
            {
                ok = RestoreJournal();
                if (ok)
                {
                    Journal remaining;
                    if (Load(out remaining) && remaining.Values.Count == 0) failures.Neutral(identity);
                }
                return ok;
            }
            finally
            {
                if (!ok) { recoveryPending = true; failures.Failed(identity, platform.Now, 3, "power"); failures.ReportRecovery(identity, 3); }
            }
        }
        private bool RestoreJournal()
        {
            Journal journal;
            if (!Load(out journal)) return false;
            List<Value> values = journal.Values; Guid owner = journal.Owner;
            if (values.Count == 0) return true;
            var currentPlatform = platform as ILaboratoryCurrentPowerPlatform;
            int status = journal.Legacy ? platform.OwnerStatus(owner) : currentPlatform.PlanStatus(owner);
            if (status == 0) return Save(journal, new List<Value>());
            if (status != 1) return false;
            var pending = new List<Value>();
            bool ok = true;
            foreach (Value value in values)
            {
                if (value.ManagedOnly && platform.OwnerStatus(owner) != 1)
                { pending.Add(value); ok = false; continue; }
                if (!JournalAuthorized(journal)) { pending.Add(value); ok = false; continue; }
                uint? current = platform.Read(owner, value.Setting);
                if (!current.HasValue) { pending.Add(value); ok = false; continue; }
                if (current.Value == value.Original) continue;
                if (current.Value != value.Wanted) continue;
                if (!platform.Write(owner, value.Setting, value.Original)
                    || platform.Read(owner, value.Setting) != value.Original) { pending.Add(value); ok = false; }
            }
            // 激活失败时保留完整记录 即使参数索引已经恢复
            if (!platform.Flush(owner)) return false;
            return Save(journal, pending) && ok;
        }
    }
}
