using System;
using System.Collections.Generic;

namespace PaviseApp
{
    // 性能台架的接管 台架子进程用一份临时档案 和游戏库里的游戏走同一套识别与调优
    // 临时档案不进 profiles 不保存 不出现在游戏库和 MCP 里 只认启动时记下的进程号和创建时间
    // 子进程退出后立即结束这一局 不等退出宽限 恢复是否完成由 BenchRestoreSettled 判断
    internal partial class GameMode
    {
        internal const string BenchProfilePrefix = "pavise-bench-";

        private GameProfile benchProfile;
        private volatile bool benchSessionEnding;
        private volatile bool benchRunActive;

        internal static bool IsBenchProfileId(string id)
        {
            return id != null && id.StartsWith(BenchProfilePrefix, StringComparison.OrdinalIgnoreCase);
        }

        // 整个台架期间为 true 期间不自动添加前台游戏 不预先写显卡驱动配置
        internal bool BenchRunActive { get { return benchRunActive; } }

        internal void BeginBenchRun() { benchRunActive = true; }

        internal void EndBenchRun()
        {
            EndBenchTakeover();
            benchRunActive = false;
        }

        // 现在能否接管台架 不能时给出原因
        internal bool CanTakeOverBench(out string reason)
        {
            lock (sync)
            {
                if (!enabled) { reason = "guard-off"; return false; }
                if (panicReq || stopping) { reason = "guard-busy"; return false; }
                if (ProfileStoreSaveFailed) { reason = "library-unavailable"; return false; }
                if (active && (activeDetection == null || activeDetection.Profile == null || !activeDetection.Profile.Transient)) { reason = "game-running"; return false; }
            }
            reason = null;
            return true;
        }

        internal bool TryBeginBenchTakeover(int pid, long creation, string executablePath, out string reason)
        {
            if (pid <= 0 || creation <= 0 || string.IsNullOrEmpty(executablePath)) { reason = "bad-process"; return false; }
            if (!CanTakeOverBench(out reason)) return false;
            GameProfile profile = GameProfileStore.NewProfile("Pavise Bench", null, executablePath);
            profile.Id = BenchProfilePrefix + Guid.NewGuid().ToString("N");
            profile.Root = null;
            profile.ForceTrigger = true;
            profile.Transient = true;
            profile.PinnedPid = pid;
            profile.PinnedCreation = creation;
            lock (sync)
            {
                benchProfile = profile;
                detectionProfiles = null;
                benchSessionEnding = false;
            }
            KickGameDetectionNow();
            return true;
        }

        // 子进程已退出或要放弃接管 清掉临时档案 下一轮识别就结束这一局
        internal void EndBenchTakeover()
        {
            bool had;
            lock (sync)
            {
                had = benchProfile != null || (activeDetection != null && activeDetection.Profile != null && activeDetection.Profile.Transient);
                benchProfile = null;
                detectionProfiles = null;
                if (had) benchSessionEnding = true;
            }
            if (had) KickGameDetectionNow();
        }

        // 台架这一局是否已经开始 进入了 Pavise 的接管
        internal bool BenchSessionActive
        {
            get
            {
                lock (sync) return active && activeDetection != null && activeDetection.Profile != null && activeDetection.Profile.Transient;
            }
        }

        // 上一局已经结束且恢复完成 可以开始下一次运行
        internal bool BenchRestoreSettled
        {
            get
            {
                lock (sync)
                {
                    if (active) return false;
                    string state;
                    if (automationEvidence.TryGetValue("session", out state) && state != "restored") return false;
                }
                return !SessionRecoveryPending;
            }
        }

        private bool ActiveDetectionTransientLocked()
        {
            return activeDetection != null && activeDetection.Profile != null && activeDetection.Profile.Transient;
        }

        private List<GameProfile> AppendBenchProfileLocked(List<GameProfile> list)
        {
            if (benchProfile == null) return list;
            var copy = new List<GameProfile>(list.Count + 1);
            copy.AddRange(list);
            copy.Add(benchProfile.Clone());
            return copy;
        }

        private static List<GameProfile> WithoutTransient(List<GameProfile> list)
        {
            bool any = false;
            foreach (GameProfile profile in list) if (profile.Transient) { any = true; break; }
            if (!any) return list;
            var copy = new List<GameProfile>(list.Count);
            foreach (GameProfile profile in list) if (!profile.Transient) copy.Add(profile);
            return copy;
        }
    }
}
