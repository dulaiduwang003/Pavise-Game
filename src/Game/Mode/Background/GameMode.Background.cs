using System;
using System.Collections.Generic;
using System.IO;

namespace PaviseApp
{
    internal partial class GameMode
    {
        private bool WideBackgroundScope(PolicySnapshot policy)
        {
            return policy != null && policy.WideBackgroundScope;
        }
        private void ClearBackgroundSqueezes()
        {
            if (core.SqueezedCount(SuppressReason.Background, false) > 0)
            {
                core.ClearSqueezes(SuppressReason.Background);
            }
            bool jobReleased = core.ReleaseAllBackgroundAffinityJobs();
            // 先按 Job 核验每个后台条目 核验不过的转入待恢复 下一行的待恢复判断要看这个结果 计数本身不用
            core.SqueezedCount(SuppressReason.Background);
            coreBackgroundPending = !jobReleased || core.SqueezedCount(SuppressReason.Background, false) > 0 || core.BackgroundAffinityPending;
            if (!coreBackgroundPending)
            {
                core.EnforceBackgroundAffinity = false;
            }
        }
        private bool RunBackgroundPolicy(int epoch, Action action)
        {
            lock (familyPolicyGate)
            {
                if (!FamilyPolicyEpochCurrent(epoch))
                {
                    return false;
                }
                action();
                return true;
            }
        }
        internal static bool RuntimeBackgroundExempt(BackgroundReleaseState state)
        {
            if (state != 0 && state != BackgroundReleaseState.Gone)
            {
                return state == BackgroundReleaseState.OtherReasonActive;
            }
            return true;
        }
        internal bool SetGameDvrSuppression(bool value)
        {
            lock (sync)
            {
                if (stopping || !Settings.Save("GameDvrOff", value))
                {
                    return false;
                }
                killGameDvr = value;
                ClearEnvFuse("gamedvr");
            }
            SyncGameDvr();
            RequestPolicyApply("SetGameDvrSuppression");
            return true;
        }
        private long nextSuppressionRetryTicks;

        // 普通后台恢复失败的条目按各自预算重试 每 8 秒检查一次 不随对局扫描节奏加快
        // 用单调时钟计时 系统时间被往回调时 墙钟会让重试停到时间追回为止
        private void RetryPendingSuppressionRestores()
        {
            long now = AutoCores.NowTicks;
            if (now < nextSuppressionRetryTicks) return;
            nextSuppressionRetryTicks = now + TimeSpan.FromSeconds(8).Ticks;
            core.RetryPending();
        }

        internal static SuppressionLevel BackgroundLevel()
        {
            return SuppressionLevel.Isolated;
        }
        // 对局中主循环约每秒一轮 进程快照最多复用 5 秒 同一份快照和同样的输入扫出来的结果完全相同
        // 只在快照、前台、白名单、策略、设置或渲染进程变化时重扫；快照至少 5 秒刷新一次 所以最多晚 5 秒跟上其他变化
        // 放开后台后再回来：切回会置首扫并换新快照，关掉再开压制会写设置，两种都会让下面的比较不相等
        private sealed class SweepInputs
        {
            internal ProcessSnapshot Snapshot;
            internal PolicySnapshot Policy;
            internal PerformancePreset Preset;
            internal int Foreground, Epoch, WhiteRevision, WhiteMembers, PlatformMask, Generation, Renderer, GameCount, GameHash;
            internal long Birth;

            internal bool Same(SweepInputs other)
            {
                return other != null && ReferenceEquals(Snapshot, other.Snapshot) && ReferenceEquals(Policy, other.Policy)
                    && Preset == other.Preset && Foreground == other.Foreground && Epoch == other.Epoch
                    && WhiteRevision == other.WhiteRevision && WhiteMembers == other.WhiteMembers && PlatformMask == other.PlatformMask
                    && Generation == other.Generation && Renderer == other.Renderer && Birth == other.Birth
                    && GameCount == other.GameCount && GameHash == other.GameHash;
            }
        }

        private SweepInputs lastSweepInputs;

        private SweepInputs CaptureSweepInputs(ProcessSnapshot all, HashSet<int> gamePids, out bool first)
        {
            int gameHash = 0;
            if (gamePids != null) foreach (int pid in gamePids) gameHash ^= pid * 16777619;
            var inputs = new SweepInputs
            {
                Snapshot = all, Policy = sessionPolicy, Preset = ActivePreset, Foreground = GameSessionDetector.ForegroundPid(),
                Epoch = FamilyPolicyEpoch, PlatformMask = PlatformRuntimePolicy.Mask, Generation = Settings.MutationGeneration,
                GameCount = gamePids == null ? -1 : gamePids.Count, GameHash = gameHash
            };
            lock (sync)
            {
                first = firstSweep;
                inputs.WhiteRevision = whiteRevision;
                inputs.WhiteMembers = whiteFamilyMembersVersion;
                inputs.Renderer = activeDetection != null ? activeDetection.RendererPid : 0;
                inputs.Birth = activeDetection != null ? activeDetection.RendererCreation : 0;
            }
            return inputs;
        }

        private void Sweep(ProcessSnapshot all, HashSet<int> gamePids)
        {
            lock (whiteEvalSync)
            {
                bool first;
                SweepInputs inputs = CaptureSweepInputs(all, gamePids, out first);
                if (!first && inputs.Same(lastSweepInputs)) return;
                lastSweepInputs = null;
                SweepWithStableWhitelist(all, gamePids, inputs);
                lastSweepInputs = inputs;
            }
        }
    }
}
