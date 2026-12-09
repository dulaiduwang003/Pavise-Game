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
        // 不接管的那几次跑纯净基线 Pavise 运行中的功能全部撤掉
        private volatile bool benchBaseline;

        // 由启动流程接上 true 停掉进程启动监视 false 重新开始
        internal Action<bool> SuspendProcessEvents;

        internal bool BenchBaselineActive { get { return benchBaseline; } }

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
            EndBenchBaseline();
            benchRunActive = false;
        }

        // 只在台架期间 且上一局已恢复完 才进入基线 期间不识别游戏 结束后一切按设置重新生效
        internal void BeginBenchBaseline()
        {
            if (!benchRunActive || benchBaseline) return;
            benchBaselineClean = false;
            benchBaselineNextTry = 0;
            benchBaseline = true;
            ApplyBenchBaselineEdge(true);
            KickGameDetectionNow();
            Logger.Info("性能台架：进入纯净基线，暂停 Pavise 全部运行中的功能", "Bench: entering clean baseline, all running Pavise features paused");
        }

        internal void EndBenchBaseline()
        {
            if (!benchBaseline) return;
            benchBaseline = false;
            benchBaselineClean = false;
            ApplyBenchBaselineEdge(false);
            KickGameDetectionNow();
            Logger.Info("性能台架：退出纯净基线，功能按设置恢复", "Bench: leaving clean baseline, features resume per settings");
        }

        // 基线里全局环境是否已经全部撤掉 台架等它为 true 再启动被测程序
        private volatile bool benchBaselineClean;
        private long benchBaselineNextTry;
        internal bool BenchBaselineClean { get { return benchBaseline && benchBaselineClean; } }

        // 主循环在基线期间调用 和关闭守护走同一条撤销路径 失败时每 3 秒重试
        private void StepBenchBaseline()
        {
            try
            {
                bool sessionLeft;
                lock (sync) sessionLeft = active || gameBoost.Count > 0;
                bool dirty = sessionLeft || EnvActive() || core.AnyWith(SuppressReason.Background);
                if (dirty && DateTime.UtcNow.Ticks >= benchBaselineNextTry)
                {
                    benchBaselineNextTry = DateTime.UtcNow.Ticks + 3 * TimeSpan.TicksPerSecond;
                    RetryDeactivate(Logger.Text("性能台架纯净基线", "bench clean baseline"));
                    lock (sync) sessionLeft = active || gameBoost.Count > 0;
                    dirty = sessionLeft || EnvActive() || core.AnyWith(SuppressReason.Background);
                }
                benchBaselineClean = !dirty;
            }
            catch { benchBaselineClean = false; }
        }

        private void ApplyBenchBaselineEdge(bool entering)
        {
            try { SyncGuardScheduling(); } catch { }
            try { SyncFrameCaptureReservation(); } catch { }
            Action<bool> suspend = SuspendProcessEvents;
            if (suspend != null) { try { suspend(entering); } catch { } }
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
