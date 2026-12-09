using System;
using System.Collections.Generic;
using System.Threading;

namespace PaviseApp
{
    internal enum SettleState { Pending, Settled, Failed }

    // 本局接管的就绪报告 每项会延迟生效的功能给一个结论 还在进行 已经定下来 或确定没能生效
    // 不适用的功能算已经定下来 报告只是读数 不改动任何状态
    internal sealed class SessionSettle
    {
        private readonly List<KeyValuePair<string, SettleState>> items = new List<KeyValuePair<string, SettleState>>();

        // 读取时会话已经跑完的完整轮数 同一轮里后做的步骤 比如跟着渲染线程固定的后台核心避让
        // 要等全部有结论之后再跑完一轮才算落地 调用方比较前后两次的轮数
        internal long Pass { get; set; }

        // 还没有可判断的游戏会话
        internal static SessionSettle NoSession()
        {
            var report = new SessionSettle();
            report.Add("session", SettleState.Pending);
            return report;
        }

        internal void Add(string feature, SettleState state)
        {
            items.Add(new KeyValuePair<string, SettleState>(feature, state));
        }

        internal IList<KeyValuePair<string, SettleState>> Items { get { return items.AsReadOnly(); } }

        // 没有任何一项还在进行
        internal bool Done { get { return Count(SettleState.Pending) == 0; } }

        // 全部生效或不适用
        internal bool Settled { get { return items.Count > 0 && Count(SettleState.Settled) == items.Count; } }

        internal string Pending { get { return Join(SettleState.Pending); } }
        internal string Failed { get { return Join(SettleState.Failed); } }

        private int Count(SettleState state)
        {
            int count = 0;
            foreach (KeyValuePair<string, SettleState> item in items) if (item.Value == state) count++;
            return count;
        }

        private string Join(SettleState state)
        {
            var names = new List<string>();
            foreach (KeyValuePair<string, SettleState> item in items) if (item.Value == state) names.Add(item.Key);
            return names.Count == 0 ? null : string.Join(",", names.ToArray());
        }
    }

    // 判断本局接管是否已经全部定下来 每项功能一个独立判断 只读已经公布的状态 任意线程都可以反复调用
    // 会话锁里只取一份快照 各项判断在锁外做 不和功能自己的锁嵌套
    internal partial class GameMode
    {
        // 本局第一轮完整接管跑完时的会话序号 以及进程启动以来跑完的完整轮数
        private long firstPassSerial, passCount;
        // 本局延后 20 秒的系统暂停项 下载优化 更新 维护 已经处理过时的会话序号
        private long slowEnvSerial;

        private sealed class SettleSnapshot
        {
            internal long Serial;
            internal int Pid;
            internal long Birth;
            internal string Name;
            internal PolicySnapshot Game;
            internal bool BoostDone, PriorityFailed, ThreadBoostStopped, BackgroundPending;
        }

        internal SessionSettle ReadSessionSettle()
        {
            SettleSnapshot s = TakeSettleSnapshot();
            if (s == null) return SessionSettle.NoSession();
            var report = new SessionSettle { Pass = Interlocked.Read(ref passCount) };
            report.Add("first-pass", Interlocked.Read(ref firstPassSerial) == s.Serial ? SettleState.Settled : SettleState.Pending);
            report.Add("priority", SettlePriority(s));
            report.Add("thread-boost", SettleThreadBoost(s));
            report.Add("render-affinity", SettleRenderAffinity(s));
            report.Add("auto-cores", SettleAutoCores(s));
            report.Add("background", s.BackgroundPending ? SettleState.Pending : SettleState.Settled);
            report.Add("power-plan", SettlePowerPlan());
            report.Add("laptop-mode", SettleLaptopMode());
            report.Add("slow-env", Interlocked.Read(ref slowEnvSerial) == s.Serial ? SettleState.Settled : SettleState.Pending);
            return report;
        }

        private SettleSnapshot TakeSettleSnapshot()
        {
            lock (sync)
            {
                GameDetection detection = activeDetection;
                if (!active || stopping || panicReq || gameGoneSinceTicks != 0 || detection == null || detection.Profile == null
                    || !detection.RendererCandidateSelected || criticalPreferenceSerial != gameSessionStarts) return null;
                int pid = detection.RendererPid;
                string profileId = detection.Profile.Id;
                return new SettleSnapshot
                {
                    Serial = gameSessionStarts,
                    Pid = pid,
                    Birth = detection.RendererCreation,
                    Name = detection.RendererName,
                    Game = PolicyResolver.For(CriticalPreferenceProfileLocked(profileId)),
                    BoostDone = boostStateVerified.Contains(pid) || boostHandleStripped.Contains(pid) || boostStateWarned.Contains(pid),
                    PriorityFailed = PriorityFailureMatchesLocked(priorityFailureOwner, profileId) && priorityFailureKey != null,
                    ThreadBoostStopped = PriorityFailureMatchesLocked(threadBoostFailureOwner, profileId),
                    BackgroundPending = EffSuppress && (firstSweep || Interlocked.Read(ref graceRescanAt) != 0)
                };
            }
        }

        // 进程优先级 读回核验过 或者确定被拒绝
        private static SettleState SettlePriority(SettleSnapshot s)
        {
            if (!s.Game.BoostGame && !s.Game.ThreadBoostOn) return SettleState.Settled;
            if (s.PriorityFailed) return SettleState.Failed;
            return s.BoostDone ? SettleState.Settled : SettleState.Pending;
        }

        // 线程提优 要识别到提交线程并提优 开局复查和主逻辑线程追加也做完才算定下来
        // 被测窗口不在前台时不会开始识别 一直算在进行 识别用尽后改由备用提优接手 接上了也算没能生效 它不是识别确认的提优
        private SettleState SettleThreadBoost(SettleSnapshot s)
        {
            if (!s.Game.ThreadBoostOn) return SettleState.Settled;
            if (s.ThreadBoostStopped) return SettleState.Failed;
            switch (FrameCoordination.PhaseFor(s.Pid, s.Birth, s.Name))
            {
            case FrameCoordination.Phase.Settled:
            case FrameCoordination.Phase.NoChange:
                return SettleState.Settled;
            case FrameCoordination.Phase.Pending:
            case FrameCoordination.Phase.Confirming:
                return SettleState.Pending;
            case FrameCoordination.Phase.Exhausted:
                return LaneEligible && RenderLane.StateFor(s.Pid, s.Birth) == LaneState.Trying ? SettleState.Pending : SettleState.Failed;
            default:
                return SettleState.Failed;
            }
        }

        // 渲染线程亲和性 逐游戏开启 结论按本局本进程发布的状态判断
        private SettleState SettleRenderAffinity(SettleSnapshot s)
        {
            if (!s.Game.GameSchedulingOn) return SettleState.Settled;
            CriticalThreadUiState render = criticalThreadUi;
            if (render == null || render.GameSerial != s.Serial || render.TargetPid != s.Pid || render.TargetBirth != s.Birth || render.Pending)
                return SettleState.Pending;
            switch (render.State)
            {
            case "active": case "off": return SettleState.Settled;
            case "unsupported": return SettleState.Failed;
            case "conflict": return render.LibraryFailureKey != null ? SettleState.Failed : SettleState.Pending;
            default: return SettleState.Pending;
            }
        }

        // 核心调度里的手动核心规划走自动核心 只观察 不限制 或亲和性已读回都算定下来 被拦下算没能生效
        private static SettleState SettleAutoCores(SettleSnapshot s)
        {
            AutoCoreStatus cores = AutoCores.Status;
            if (cores == null || cores.GameSerial != s.Serial) return SettleState.Pending;
            if (cores.ObservationOnly || cores.Unrestricted || cores.AffinityVerified) return SettleState.Settled;
            return cores.Blocked != null ? SettleState.Failed : SettleState.Pending;
        }

        private SettleState SettlePowerPlan()
        {
            switch (PowerPlanExecutionState)
            {
            case "applied": case "unchanged": return SettleState.Settled;
            case "stopped": case "restore-failed": return SettleState.Failed;
            default: return SettleState.Pending;
            }
        }

        // 笔记本厂商性能档 切换在工作线程上做 还在切或在等电源计划时算在进行
        private SettleState SettleLaptopMode()
        {
            LaptopPerformanceCoordinator laptop = LaptopPerformance;
            if (laptop == null || !laptop.Enabled) return SettleState.Settled;
            return laptop.WorkerBusy || laptop.State == "waiting-power" ? SettleState.Pending : SettleState.Settled;
        }

        // 会话循环每跑完一轮完整接管调用一次
        private void MarkPassDone()
        {
            Interlocked.Exchange(ref firstPassSerial, Interlocked.Read(ref gameSessionStarts));
            Interlocked.Increment(ref passCount);
        }

        private void MarkSlowEnvDone()
        {
            Interlocked.Exchange(ref slowEnvSerial, Interlocked.Read(ref gameSessionStarts));
        }
    }
}
