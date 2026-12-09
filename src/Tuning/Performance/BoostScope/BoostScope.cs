using System;
using System.Globalization;
using System.Text;
using Microsoft.Win32;

namespace PaviseApp
{
    internal enum BoostScopeKind
    {
        // 只提关键线程 进程 CPU 类别不动
        Threads,
        // 进程提到高 关键线程提到最高
        Process
    }

    // 本局为什么用这个范围
    internal enum BoostScopeSource
    {
        Locked,
        Majority,
        NoVerdict,
        Reset
    }

    // 提优范围 逐游戏可固定为关键线程或整个游戏 自动时按这台电脑上这款游戏是不是 CPU 瓶颈选择 下一局生效
    internal static class BoostScope
    {
        internal const string Key = "GmBoostScopeV1";

        internal const string Auto = "auto";

        internal const string Threads = "threads";

        internal const string Process = "process";

        internal static readonly string[] Choices = new string[3] { Auto, Threads, Process };

        // 线程档位相对进程类别计算 关键线程范围下进程保持原类别
        internal const int ThreadAboveNormal = 1;

        internal const int ThreadHighest = 2;

        internal const int ThreadTimeCritical = 15;

        // 判定窗口 开局 2 到 5 分钟 每秒最多读一次全系统逐核忙闲计数 不碰游戏进程
        internal const int WindowStartSeconds = 120;

        internal const int WindowEndSeconds = 300;

        internal const int MinValidSeconds = 120;

        // 所选核心平均忙碌到这个比例算高负载秒
        internal const double HighLoadBusy = 0.80;

        // 高负载秒占有效秒的比例到这个值判为 CPU 瓶颈
        internal const double CpuBoundRatio = 0.30;

        internal const int KeptVerdicts = 3;

        // 最近三局一致后每隔这么多局复测一次
        internal const int RecheckEvery = 10;

        private static string fingerprint;

        internal static string Normalize(string value)
        {
            string trimmed = (value ?? "").Trim();
            foreach (string choice in Choices)
            {
                if (string.Equals(choice, trimmed, StringComparison.OrdinalIgnoreCase)) return choice;
            }
            return Auto;
        }

        internal static int PresentPriority(BoostScopeKind scope)
        {
            return scope == BoostScopeKind.Process ? ThreadTimeCritical : ThreadHighest;
        }

        internal static int WorkerPriority(BoostScopeKind scope)
        {
            return scope == BoostScopeKind.Process ? ThreadTimeCritical : ThreadAboveNormal;
        }

        // 渲染亲和性固定的其他线程 关键线程范围 +1 整个游戏最高
        internal static int PinnedPriority(BoostScopeKind scope)
        {
            return scope == BoostScopeKind.Process ? ThreadTimeCritical : ThreadAboveNormal;
        }

        // 逐游戏的选择和判定存在软件设置里 键带游戏编号 不进游戏库文件 旧版本读游戏库时不会遇到不认识的记录
        internal const string GameChoicePrefix = "GmBoostScopeV1_";

        internal static string GameChoiceKey(string profileId)
        {
            return GameChoicePrefix + (profileId ?? "");
        }

        // 这款游戏单独保存的选择 没有时返回空
        internal static string GameChoice(string profileId)
        {
            if (string.IsNullOrEmpty(profileId)) return null;
            string raw;
            if (!Settings.TryLoadStr(GameChoiceKey(profileId), out raw) || raw.Length == 0) return null;
            string trimmed = raw.Trim();
            foreach (string choice in Choices)
            {
                if (string.Equals(choice, trimmed, StringComparison.OrdinalIgnoreCase)) return choice;
            }
            return null;
        }

        internal static bool HasGameChoice(string profileId)
        {
            return GameChoice(profileId) != null;
        }

        internal static bool SaveGameChoice(string profileId, string value)
        {
            string choice = (value ?? "").Trim().ToLowerInvariant();
            if (string.IsNullOrEmpty(profileId) || Array.IndexOf(Choices, choice) < 0) return false;
            return Settings.SaveStr(GameChoiceKey(profileId), choice) && GameChoice(profileId) == choice;
        }

        internal static void ClearGameChoice(string profileId)
        {
            if (!string.IsNullOrEmpty(profileId)) Settings.Remove(GameChoiceKey(profileId));
        }

        // 全局默认
        internal static string GlobalChoice()
        {
            return Normalize(PolicyResolver.RawGlobalValue(Key));
        }

        // 这款游戏生效的选择 单独保存过就用它 否则跟全局默认
        internal static string Choice(GameProfile profile)
        {
            return (profile == null ? null : GameChoice(profile.Id)) ?? GlobalChoice();
        }

        // 本机指纹 CPU 名称加逻辑处理器数 换 CPU 或开关超线程后旧判定作废
        internal static string Fingerprint()
        {
            string cached = fingerprint;
            if (cached != null) return cached;
            string name = "";
            try
            {
                using (RegistryKey key = Registry.LocalMachine.OpenSubKey("HARDWARE\\DESCRIPTION\\System\\CentralProcessor\\0"))
                {
                    name = key == null ? "" : (key.GetValue("ProcessorNameString") as string ?? "");
                }
            }
            catch
            {
                name = "";
            }
            cached = Fingerprint(name, Environment.ProcessorCount);
            fingerprint = cached;
            return cached;
        }

        internal static string Fingerprint(string cpuName, int logical)
        {
            ulong hash = 14695981039346656037UL;
            byte[] bytes = Encoding.UTF8.GetBytes((cpuName ?? "").Trim() + "|" + logical.ToString(CultureInfo.InvariantCulture));
            foreach (byte value in bytes)
            {
                hash ^= value;
                hash *= 1099511628211UL;
            }
            return hash.ToString("X16", CultureInfo.InvariantCulture);
        }

        // 求平均的核心 手动绑核用所绑的逻辑 CPU 已确认的大小核用性能核 其余用第 0 组全部逻辑 CPU
        internal static ulong CoreSet(ulong binding, bool hybrid, bool coreTypesConfirmed, ulong performance, ulong all)
        {
            if (all == 0) all = ulong.MaxValue;
            ulong bound = binding & all;
            if (bound != 0) return bound;
            ulong perf = performance & all;
            if (hybrid && coreTypesConfirmed && perf != 0) return perf;
            return all;
        }

        internal static ulong Binding(PolicySnapshot policy)
        {
            return policy != null && policy.AutoCoresAllowed && policy.ManualCores != null ? policy.ManualCores.GameMask : 0;
        }

        internal static ulong CoreSet(PolicySnapshot policy)
        {
            return CoreSet(Binding(policy), CpuTopology.Hybrid, CpuTopology.CoreTypesConfirmed, CpuTopology.PerfMask, CpuTopology.AllMask);
        }

        internal static BoostScopeDecision Resolve(GameProfile profile, bool ac)
        {
            PolicySnapshot policy = profile == null ? PolicyResolver.Global() : PolicyResolver.For(profile);
            return Resolve(Choice(profile), BoostScopeJudgment.Of(profile), Fingerprint(), CoreSet(policy), ac);
        }

        // 开局解析一次 整局固定 自动时按当前供电的最近判定取多数 没有结论按关键线程
        internal static BoostScopeDecision Resolve(string choice, BoostScopeJudgment stored, string fingerprintValue, ulong coreSet, bool ac)
        {
            BoostScopeDecision decision = new BoostScopeDecision();
            decision.Choice = Normalize(choice);
            decision.Ac = ac;
            decision.CoreSet = coreSet;
            decision.Fingerprint = fingerprintValue;
            if (decision.Choice != Auto)
            {
                decision.Scope = decision.Choice == Process ? BoostScopeKind.Process : BoostScopeKind.Threads;
                decision.Source = BoostScopeSource.Locked;
                return decision;
            }
            BoostScopeJudgment judgment = stored;
            bool reset = false;
            if (judgment == null || !judgment.Matches(fingerprintValue, coreSet))
            {
                reset = stored != null;
                judgment = new BoostScopeJudgment(fingerprintValue, coreSet, "", "", 0, 0);
            }
            string verdicts = judgment.Verdicts(ac);
            bool cpuBound;
            int agree;
            if (BoostScopeJudgment.Majority(verdicts, out cpuBound, out agree))
            {
                decision.Scope = cpuBound ? BoostScopeKind.Threads : BoostScopeKind.Process;
                decision.Source = BoostScopeSource.Majority;
                decision.CpuBound = cpuBound;
                decision.Agree = agree;
            }
            else
            {
                decision.Scope = BoostScopeKind.Threads;
                decision.Source = reset ? BoostScopeSource.Reset : BoostScopeSource.NoVerdict;
            }
            decision.Total = BoostScopeJudgment.Count(verdicts);
            decision.HighLoadPercent = judgment.AveragePercent(ac);
            BoostScopeJudgment next = judgment;
            if (BoostScopeJudgment.Stable(verdicts))
            {
                int since = Math.Min(judgment.Since(ac) + 1, RecheckEvery);
                decision.Measure = since >= RecheckEvery;
                next = judgment.WithSince(ac, since);
            }
            else
            {
                decision.Measure = true;
            }
            string before = stored == null ? null : stored.Encode();
            decision.Next = (stored == null && next.Empty) || next.Encode() == before ? null : next;
            decision.Judgment = next;
            return decision;
        }

        internal static string ChoiceLabel(string choice)
        {
            switch (Normalize(choice))
            {
            case Threads: return Lang.T("boostscope.threads");
            case Process: return Lang.T("boostscope.process");
            default: return Lang.T("boostscope.auto");
            }
        }

        internal static string ScopeLabel(BoostScopeKind scope)
        {
            return Lang.T(scope == BoostScopeKind.Process ? "boostscope.process" : "boostscope.threads");
        }

        // 深度调优里自动档下面的一行状态 固定档返回空串
        internal static string Status(string choice, BoostScopeJudgment stored, string fingerprintValue, ulong coreSet, bool ac, BoostScopeDecision running)
        {
            if (Normalize(choice) != Auto) return "";
            if (stored != null && !stored.Matches(fingerprintValue, coreSet)) return Lang.T("boostscope.status.reset");
            BoostScopeDecision next = Resolve(Auto, stored, fingerprintValue, coreSet, ac);
            BoostScopeKind scope = running != null && running.Choice == Auto ? running.Scope : next.Scope;
            string use = Lang.F(running != null && running.Choice == Auto ? "boostscope.status.thisSession" : "boostscope.status.nextSession", ScopeLabel(scope));
            if (next.Source == BoostScopeSource.Majority)
            {
                string power = Lang.T(ac ? "boostscope.power.ac" : "boostscope.power.battery");
                return Lang.F(next.CpuBound ? "boostscope.status.bound" : "boostscope.status.headroom",
                    power, next.Total, next.HighLoadPercent) + use;
            }
            int round = Math.Min(KeptVerdicts, next.Total + 1);
            return Lang.F("boostscope.status.measuring", round, KeptVerdicts);
        }
    }

    internal sealed class BoostScopeDecision
    {
        internal string Choice = BoostScope.Auto;

        internal BoostScopeKind Scope = BoostScopeKind.Threads;

        internal BoostScopeSource Source = BoostScopeSource.NoVerdict;

        internal bool CpuBound;

        internal bool Ac;

        internal int Agree;

        internal int Total;

        internal int HighLoadPercent;

        // 本局要不要量
        internal bool Measure;

        internal ulong CoreSet;

        internal string Fingerprint;

        // 解析后的判定记录 Next 不为空时要写回档案
        internal BoostScopeJudgment Judgment;

        internal BoostScopeJudgment Next;

        internal int PresentPriority
        {
            get { return BoostScope.PresentPriority(Scope); }
        }

        internal int WorkerPriority
        {
            get { return BoostScope.WorkerPriority(Scope); }
        }

        internal int PinnedPriority
        {
            get { return BoostScope.PinnedPriority(Scope); }
        }

        // 开局日志 例如 提优范围=关键线程 来源=自动 判定=CPU瓶颈 插电 最近3局 2/3
        internal string LogLine(string game)
        {
            string scope = Scope == BoostScopeKind.Process ? Logger.Text("整个游戏", "whole-game") : Logger.Text("关键线程", "key-threads");
            string power = Ac ? Logger.Text("插电", "AC") : Logger.Text("电池", "battery");
            string reason;
            switch (Source)
            {
            case BoostScopeSource.Locked:
                return Logger.Format("提优范围={0} 来源=固定 游戏={1}", "Boost scope={0} source=locked game={1}", scope, game);
            case BoostScopeSource.Majority:
                reason = Logger.Format("判定={0} {1} 最近{2}局 {3}/{2}", "verdict={0} {1} last{2} {3}/{2}",
                    CpuBound ? Logger.Text("CPU瓶颈", "cpu-bound") : Logger.Text("有余量", "headroom"), power, Total, Agree);
                break;
            case BoostScopeSource.Reset:
                reason = Logger.Format("判定=硬件或绑核已变化 {0}", "verdict=hardware-or-binding-changed {0}", power);
                break;
            default:
                reason = Logger.Format("判定=暂无结论 {0} 已有{1}局", "verdict=none {0} sessions={1}", power, Total);
                break;
            }
            return Logger.Format("提优范围={0} 来源=自动 {1} 本局采样={2} 游戏={3}", "Boost scope={0} source=auto {1} sampleThisSession={2} game={3}",
                scope, reason, Measure ? Logger.Text("是", "yes") : Logger.Text("否", "no"), game);
        }
    }

    // 逐游戏判定记录 存在软件设置里 键带游戏编号 不算用户覆盖项 读不出来按没有处理 下次有效写入时覆盖
    // 格式 1|指纹|核心掩码|插电判定|电池判定|插电稳定后局数|电池稳定后局数 判定按时间先后用点分隔 每项 B 或 H 加高负载百分比
    internal sealed class BoostScopeJudgment
    {
        internal const string KeyPrefix = "GmBoostScopeJudgmentV1_";

        internal static string Key(string profileId)
        {
            return KeyPrefix + (profileId ?? "");
        }

        internal readonly string Fingerprint;

        internal readonly ulong CoreSet;

        internal readonly string Ac;

        internal readonly string Dc;

        internal readonly int AcSince;

        internal readonly int DcSince;

        internal BoostScopeJudgment(string fingerprint, ulong coreSet, string ac, string dc, int acSince, int dcSince)
        {
            Fingerprint = fingerprint ?? "";
            CoreSet = coreSet;
            Ac = ac ?? "";
            Dc = dc ?? "";
            AcSince = acSince;
            DcSince = dcSince;
        }

        internal bool Empty
        {
            get { return Ac.Length == 0 && Dc.Length == 0 && AcSince == 0 && DcSince == 0; }
        }

        internal string Verdicts(bool ac)
        {
            return ac ? Ac : Dc;
        }

        internal int Since(bool ac)
        {
            return ac ? AcSince : DcSince;
        }

        internal bool Matches(string fingerprint, ulong coreSet)
        {
            return string.Equals(Fingerprint, fingerprint, StringComparison.Ordinal) && CoreSet == coreSet;
        }

        internal BoostScopeJudgment WithVerdict(bool ac, bool cpuBound, int highLoadPercent)
        {
            string entry = (cpuBound ? "B" : "H") + Math.Max(0, Math.Min(100, highLoadPercent)).ToString(CultureInfo.InvariantCulture);
            string current = Verdicts(ac);
            string[] parts = current.Length == 0 ? new string[0] : current.Split('.');
            int keep = Math.Min(parts.Length, BoostScope.KeptVerdicts - 1);
            string[] next = new string[keep + 1];
            Array.Copy(parts, parts.Length - keep, next, 0, keep);
            next[keep] = entry;
            string joined = string.Join(".", next);
            return ac ? new BoostScopeJudgment(Fingerprint, CoreSet, joined, Dc, 0, DcSince)
                : new BoostScopeJudgment(Fingerprint, CoreSet, Ac, joined, AcSince, 0);
        }

        internal BoostScopeJudgment WithSince(bool ac, int since)
        {
            return ac ? new BoostScopeJudgment(Fingerprint, CoreSet, Ac, Dc, since, DcSince)
                : new BoostScopeJudgment(Fingerprint, CoreSet, Ac, Dc, AcSince, since);
        }

        internal int AveragePercent(bool ac)
        {
            string current = Verdicts(ac);
            if (current.Length == 0) return 0;
            string[] parts = current.Split('.');
            int sum = 0;
            foreach (string part in parts) sum += int.Parse(part.Substring(1), CultureInfo.InvariantCulture);
            return (int)Math.Round(sum / (double)parts.Length, MidpointRounding.AwayFromZero);
        }

        internal static int Count(string verdicts)
        {
            return string.IsNullOrEmpty(verdicts) ? 0 : verdicts.Split('.').Length;
        }

        // 至少两局时取多数 两局要一致 三局要至少两局相同
        internal static bool Majority(string verdicts, out bool cpuBound, out int agree)
        {
            cpuBound = false;
            agree = 0;
            if (string.IsNullOrEmpty(verdicts)) return false;
            string[] parts = verdicts.Split('.');
            if (parts.Length < 2) return false;
            int bound = 0;
            foreach (string part in parts) if (part[0] == 'B') bound++;
            int headroom = parts.Length - bound;
            if (bound >= 2 && bound > headroom) { cpuBound = true; agree = bound; return true; }
            if (headroom >= 2 && headroom > bound) { agree = headroom; return true; }
            return false;
        }

        // 最近三局结论相同
        internal static bool Stable(string verdicts)
        {
            if (string.IsNullOrEmpty(verdicts)) return false;
            string[] parts = verdicts.Split('.');
            if (parts.Length < BoostScope.KeptVerdicts) return false;
            foreach (string part in parts) if (part[0] != parts[0][0]) return false;
            return true;
        }

        internal string Encode()
        {
            return "1|" + Fingerprint + "|" + CoreSet.ToString("X", CultureInfo.InvariantCulture) + "|" + Ac + "|" + Dc + "|"
                + AcSince.ToString(CultureInfo.InvariantCulture) + "|" + DcSince.ToString(CultureInfo.InvariantCulture);
        }

        internal static BoostScopeJudgment Parse(string text)
        {
            if (string.IsNullOrEmpty(text) || text.Length > 200) return null;
            string[] parts = text.Split('|');
            if (parts.Length != 7 || parts[0] != "1" || parts[1].Length != 16 || !UpperHex(parts[1])) return null;
            ulong mask;
            if (parts[2].Length == 0 || parts[2].Length > 16 || !UpperHex(parts[2])
                || !ulong.TryParse(parts[2], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out mask) || mask == 0) return null;
            if (!ValidVerdicts(parts[3]) || !ValidVerdicts(parts[4])) return null;
            int acSince, dcSince;
            if (!SinceValue(parts[5], out acSince) || !SinceValue(parts[6], out dcSince)) return null;
            return new BoostScopeJudgment(parts[1], mask, parts[3], parts[4], acSince, dcSince);
        }

        internal static BoostScopeJudgment Of(GameProfile profile)
        {
            return profile == null ? null : Of(profile.Id);
        }

        internal static BoostScopeJudgment Of(string profileId)
        {
            string raw;
            return !string.IsNullOrEmpty(profileId) && Settings.TryLoadStr(Key(profileId), out raw) ? Parse(raw) : null;
        }

        // 空值表示清空
        internal static bool Save(string profileId, BoostScopeJudgment judgment)
        {
            if (string.IsNullOrEmpty(profileId)) return false;
            if (judgment == null)
            {
                Settings.Remove(Key(profileId));
                string left;
                return Settings.TryLoadStr(Key(profileId), out left) && left.Length == 0;
            }
            string encoded = judgment.Encode();
            string check;
            return Settings.SaveStr(Key(profileId), encoded) && Settings.TryLoadStr(Key(profileId), out check) && check == encoded;
        }

        private static bool UpperHex(string text)
        {
            foreach (char c in text)
            {
                if (!((c >= '0' && c <= '9') || (c >= 'A' && c <= 'F'))) return false;
            }
            return true;
        }

        private static bool SinceValue(string text, out int value)
        {
            value = 0;
            if (text.Length == 0 || text.Length > 2 || (text.Length > 1 && text[0] == '0')) return false;
            foreach (char c in text) if (c < '0' || c > '9') return false;
            value = int.Parse(text, CultureInfo.InvariantCulture);
            return value <= BoostScope.RecheckEvery;
        }

        private static bool ValidVerdicts(string text)
        {
            if (text.Length == 0) return true;
            string[] parts = text.Split('.');
            if (parts.Length > BoostScope.KeptVerdicts) return false;
            foreach (string part in parts)
            {
                if (part.Length < 2 || part.Length > 4 || (part[0] != 'B' && part[0] != 'H')) return false;
                string digits = part.Substring(1);
                if (digits.Length > 1 && digits[0] == '0') return false;
                foreach (char c in digits) if (c < '0' || c > '9') return false;
                if (int.Parse(digits, CultureInfo.InvariantCulture) > 100) return false;
            }
            return true;
        }
    }
}
