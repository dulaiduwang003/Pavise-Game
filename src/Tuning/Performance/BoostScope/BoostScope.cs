using System;

namespace PaviseApp
{
    internal enum BoostScopeKind
    {
        // 只提关键线程 进程 CPU 类别不动
        Threads,
        // 进程提到高 关键线程提到最高
        Process
    }

    // 提优范围 逐游戏固定为关键线程或整个游戏 默认整个游戏 下一局生效
    internal static class BoostScope
    {
        internal const string Key = "GmBoostScopeV1";

        internal const string Threads = "threads";

        internal const string Process = "process";

        internal static readonly string[] Choices = new string[2] { Threads, Process };

        // 线程档位相对进程类别计算 关键线程范围下进程保持原类别
        internal const int ThreadAboveNormal = 1;

        internal const int ThreadHighest = 2;

        internal const int ThreadTimeCritical = 15;

        // 旧版本的自动档和认不出的值都按整个游戏
        internal static string Normalize(string value)
        {
            return string.Equals((value ?? "").Trim(), Threads, StringComparison.OrdinalIgnoreCase) ? Threads : Process;
        }

        internal static BoostScopeKind KindOf(string choice)
        {
            return Normalize(choice) == Threads ? BoostScopeKind.Threads : BoostScopeKind.Process;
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

        // 逐游戏的选择存在软件设置里 键带游戏编号 不进游戏库文件
        internal const string GameChoicePrefix = "GmBoostScopeV1_";

        internal static string GameChoiceKey(string profileId)
        {
            return GameChoicePrefix + (profileId ?? "");
        }

        // 这款游戏单独保存的选择 没有时返回空
        internal static string GameChoice(string profileId)
        {
            string choice;
            return TryReadGameChoice(profileId, out choice) ? choice : null;
        }

        internal static bool TryReadGameChoice(string profileId, out string choice)
        {
            choice = null;
            string raw;
            if (string.IsNullOrEmpty(profileId) || !Settings.TryLoadStr(GameChoiceKey(profileId), out raw)) return false;
            if (raw.Length != 0) choice = Normalize(raw);
            return true;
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

        // 检查点区分从全局继承与逐游戏明确设置 恢复后必须成功读回
        internal static bool TryRestoreGameChoice(string profileId, string choice)
        {
            if (string.IsNullOrEmpty(profileId) || (choice != null && Array.IndexOf(Choices, choice) < 0)) return false;
            string name = GameChoiceKey(profileId);
            bool saved = choice == null ? Settings.TryRemove(name, true) : Settings.SaveStrDurable(name, choice);
            string actual;
            return saved && TryReadGameChoice(profileId, out actual) && actual == choice;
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

        internal static string ChoiceLabel(string choice)
        {
            return ScopeLabel(KindOf(choice));
        }

        internal static string ScopeLabel(BoostScopeKind scope)
        {
            return Lang.T(scope == BoostScopeKind.Process ? "boostscope.process" : "boostscope.threads");
        }

        // 开局日志 例如 提优范围=整个游戏 游戏=xxx
        internal static string LogLine(BoostScopeKind scope, string game)
        {
            return Logger.Format("提优范围={0} 游戏={1}", "Boost scope={0} game={1}",
                scope == BoostScopeKind.Process ? Logger.Text("整个游戏", "whole-game") : Logger.Text("关键线程", "key-threads"), game);
        }
    }
}
