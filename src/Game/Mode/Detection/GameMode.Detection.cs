using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;

namespace PaviseApp
{
    internal partial class GameMode : IAutoAddHost, IRendererProbeHost
    {
        // 两个组件正常由构造函数创建 属性里的兜底只给测试里不走构造函数造出来的 GameMode 用
        private AutoAddCoordinator autoAdd;
        private RendererProbeCoordinator rendererProbes;
        private GameDetectionIndex detectionIndex;
        private int resetDetectionIndex;

        internal AutoAddCoordinator AutoAdd
        {
            get { return LazyInitializer.EnsureInitialized(ref autoAdd, () => new AutoAddCoordinator(this)); }
        }

        internal RendererProbeCoordinator RendererProbes
        {
            get { return LazyInitializer.EnsureInitialized(ref rendererProbes, () => new RendererProbeCoordinator(this)); }
        }

        object IAutoAddHost.Sync { get { return sync; } }
        bool IAutoAddHost.AutoAddOn { get { return autoAddOn; } }
        bool IAutoAddHost.Stopping { get { return stopping; } }
        bool IAutoAddHost.PanicRequested { get { return panicReq; } }
        bool IAutoAddHost.GuardEnabled { get { return enabled; } }
        bool IAutoAddHost.ProfileStoreSaveFailed { get { return ProfileStoreSaveFailed; } }
        bool IAutoAddHost.AutoIgnoreLoadFailed { get { return autoIgnoreLoadFailed; } }
        bool IAutoAddHost.LibraryRecoveryPending { get { return libraryIgnoreTransaction.RecoveryPending; } }
        bool IAutoAddHost.GameActive { get { return active; } }
        int IAutoAddHost.SelfPid { get { return selfPid; } }
        int IAutoAddHost.SelfSession { get { return selfSession; } }
        string IAutoAddHost.WindowsPrefix { get { return windowsPrefix; } }
        bool IAutoAddHost.IgnoredLocked(string path) { return autoAddIgnore.Contains(path); }
        bool IAutoAddHost.LibraryClaimsLocked(string path)
        {
            foreach (GameProfile profile in profiles)
            {
                if (SameLibraryPath(profile.ExecutablePath, path) || profile.ContainsPath(path))
                {
                    return true;
                }
            }
            return false;
        }
        bool IAutoAddHost.AutoDetectedCommitAllowed(string path) { return AutoDetectedCommitAllowed(path); }
        bool IAutoAddHost.AddAutoDetectedExecutable(string path, out string error, out bool persistenceFailed, Func<bool> canCommit)
        { return AddAutoDetectedExecutableCore(path, out error, out persistenceFailed, canCommit); }
        bool IAutoAddHost.TryEnterGpuSampling() { return RendererProbes.TryEnterGpuSampling(); }
        void IAutoAddHost.LeaveGpuSampling() { RendererProbes.LeaveGpuSampling(); }

        object IRendererProbeHost.Sync { get { return sync; } }
        bool IRendererProbeHost.Stopping { get { return stopping; } }
        bool IRendererProbeHost.PanicRequested { get { return panicReq; } }
        bool IRendererProbeHost.GuardEnabled { get { return enabled; } }
        bool IRendererProbeHost.ProfileStoreSaveFailed { get { return ProfileStoreSaveFailed; } }
        RendererObservationStore IRendererProbeHost.RendererObservations { get { return rendererObservations; } }
        RendererHandoffTracker IRendererProbeHost.Handoff { get { return Handoff; } }
        int IRendererProbeHost.RendererHandoffEpoch { get { return Volatile.Read(ref rendererHandoffEpoch); } }
        GameDetection IRendererProbeHost.ActiveDetection { get { return activeDetection; } }
        bool IRendererProbeHost.RendererEpochCurrent(int epoch) { return RendererEpochCurrent(epoch); }
        bool IRendererProbeHost.VerifyRendererCandidate(GameDetection candidate) { return VerifyRendererCandidate(candidate); }
        int IRendererProbeHost.RendererForegroundPid() { return RendererForegroundPid(); }
        long IRendererProbeHost.RendererNowMs() { return RendererNowMs(); }
        bool IRendererProbeHost.RendererGpuProofRequired(GameDetection candidate) { return RendererGpuProofRequired(candidate); }
        bool IRendererProbeHost.HasRendererObservation(GameProfile profile) { return HasRendererObservation(profile); }
        GameProfile IRendererProbeHost.FindProfileLocked(string profileId) { return FindProfileLocked(profileId); }
        List<GameProfile> IRendererProbeHost.GetProfiles() { return GetProfiles(); }
        void IRendererProbeHost.RaiseLibraryChanged() { RaiseLibraryChanged(); }
        void IRendererProbeHost.TraceRendererObservation(GameDetection target, string reason, string detail) { TraceRendererObservation(target, reason, detail); }
        void IRendererProbeHost.KickProcessScan()
        {
            Interlocked.Exchange(ref urgentProcessScan, 1);
            Interlocked.Exchange(ref processSetDirty, 1);
            try
            {
                kick.Set();
            }
            catch
            {
            }
        }
        public List<string> GetAutoAddIgnoredPaths()
        {
            List<string> list;
            lock (sync)
            {
                list = new List<string>(autoAddIgnore);
            }
            list.Sort(StringComparer.OrdinalIgnoreCase);
            return list;
        }
        public bool RemoveAutoAddIgnoredPath(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                return false;
            }
            string pathTrimmed = path.Trim();
            lock (sync)
            {
                if (stopping || ProfileStoreSaveFailed || !EnsureLibraryReadyLocked() || !autoAddIgnore.Contains(pathTrimmed))
                {
                    return false;
                }
                HashSet<string> hashSet = new HashSet<string>(autoAddIgnore, StringComparer.OrdinalIgnoreCase);
                hashSet.Remove(pathTrimmed);
                if (!CommitLibraryLocked(GetProfiles(), hashSet))
                {
                    return false;
                }
                AutoAdd.ResetPathLocked(pathTrimmed);
            }
            KickGameDetectionNow();
            RaiseLibraryChanged();
            return true;
        }
        private bool AddAutoDetectedExecutableCore(string executablePath, out string error, Func<bool> canCommit = null)
        {
            bool persistenceFailed;
            return AddAutoDetectedExecutableCore(executablePath, out error, out persistenceFailed, canCommit);
        }
        private bool AddAutoDetectedExecutableCore(string executablePath, out string error, out bool persistenceFailed, Func<bool> canCommit = null)
        {
            error = null;
            persistenceFailed = false;
            lock (sync)
            {
                if (!AutoDetectedCommitAllowed(executablePath) || (canCommit != null && !canCommit()) || !EnsureLibraryReadyLocked())
                {
                    return false;
                }
                List<GameProfile> next = GetProfiles();
                HashSet<string> nextIgnore = new HashSet<string>(autoAddIgnore, StringComparer.OrdinalIgnoreCase);
                if (!StageGameExecutable(null, executablePath, null, next, nextIgnore, out error) || !CommitLibraryLocked(next, nextIgnore, out persistenceFailed, () => AutoDetectedCommitAllowed(executablePath) && (canCommit == null || canCommit())))
                {
                    return false;
                }
            }
            KickLibraryChanged();
            return true;
        }
        private bool AutoDetectedCommitAllowed(string path)
        {
            if (!stopping && !panicReq && enabled && autoAddOn && !active && !ProfileStoreSaveFailed && !autoIgnoreLoadFailed)
            {
                return !autoAddIgnore.Contains(path);
            }
            return false;
        }
        private bool VerifyRendererIdentity(IntPtr h, int pid, BoostPass pass, out long currentCreation)
        {
            string actualName = Native.ImageName(h);
            if (!Native.TryGetProcessCreation(h, out currentCreation))
            {
                Logger.RepeatedInfo("boost-identity", Logger.Format("{0}{1} 进程编号 {2}{3}", "{0}{1} pid {2}{3}", Lang.T("log.gamemodeboost.5"), pass.RendererName, pid, Lang.T("log.gamemodeboost.6")));
                return false;
            }
            if (!RendererIdentityMatches(pass.RendererPid, pass.RendererCreation, pass.RendererName, pid, currentCreation, actualName))
            {
                Logger.Log(() => Lang.T("log.gamemodeboost.7") + pid + Lang.T("log.gamemodeboost.8"));
                return false;
            }
            return true;
        }
        internal static bool RendererIdentityMatches(int expectedPid, long expectedCreation, string expectedName, int actualPid, long actualCreation, string actualName)
        {
            if (expectedPid > 0 && expectedPid == actualPid && expectedCreation > 0 && expectedCreation == actualCreation && !string.IsNullOrEmpty(expectedName) && !string.IsNullOrEmpty(actualName))
            {
                return string.Equals(expectedName, actualName, StringComparison.OrdinalIgnoreCase);
            }
            return false;
        }
        private static bool SameCriticalThreadDetection(GameDetection left, GameDetection right)
        {
            if (left == null || right == null)
            {
                return left == right;
            }
            if (left.RendererPid == right.RendererPid && left.RendererCreation == right.RendererCreation && left.RendererCandidateSelected == right.RendererCandidateSelected && left.RendererSafetyOnly == right.RendererSafetyOnly && left.RequiresGpuConfirm == right.RequiresGpuConfirm && string.Equals(left.RendererPath, right.RendererPath, StringComparison.OrdinalIgnoreCase) && left.Profile != null && right.Profile != null)
            {
                return left.Profile.Id == right.Profile.Id;
            }
            return false;
        }
        internal bool TryLearnConfirmedRenderer(GameDetection hit)
        {
            return TryLearnConfirmedRenderer(hit, null);
        }
        private bool TryLearnConfirmedRenderer(GameDetection hit, Func<bool> stillCurrent)
        {
            if (hit == null || hit.Profile == null || hit.Profile.ForceTrigger || !hit.RendererCandidateSelected || !hit.RendererLearnable
                || hit.RendererSafetyOnly || hit.RequiresGpuConfirm || !RendererPresentProofCurrent(hit) || !VerifyRendererCandidate(hit))
            {
                return false;
            }
            return TryLearnRendererCore(hit, stillCurrent);
        }
        private bool TryLearnRendererCore(GameDetection observed, Func<bool> stillCurrent)
        {
            GameProfile observedProfile = observed.Profile;
            string profileId = observedProfile.Id;
            string rendererPath = observed.RendererPath;
            string rendererName = observed.RendererName;
            if (string.IsNullOrWhiteSpace(profileId) || string.IsNullOrWhiteSpace(rendererPath) || string.IsNullOrWhiteSpace(rendererName))
            {
                return false;
            }
            string trimTrimmed = rendererPath.Trim().Trim('"');
            string executablePathValue = GameProfileStore.NormalizePath(trimTrimmed);
            if (executablePathValue == null || !Path.IsPathRooted(trimTrimmed))
            {
                return false;
            }
            string pathRoot = Path.GetPathRoot(trimTrimmed);
            if (string.IsNullOrEmpty(pathRoot) || pathRoot.Length < 3 || (!pathRoot.EndsWith("\\", StringComparison.Ordinal) && !pathRoot.EndsWith("/", StringComparison.Ordinal)))
            {
                return false;
            }
            string fileNameWithoutExtension = Path.GetFileNameWithoutExtension(executablePathValue);
            if (string.IsNullOrEmpty(fileNameWithoutExtension) || !string.Equals(fileNameWithoutExtension, StripExe(rendererName), StringComparison.OrdinalIgnoreCase) || !GameSessionDetector.IsLibraryCandidate(fileNameWithoutExtension, executablePathValue, windowsPrefix))
            {
                return false;
            }
            if (observed.RendererPresentProofFile == null || !observed.RendererPresentProofFile.Same(RendererFileStamp.Read(executablePathValue)))
                return false;
            string rootValue = ResolveLibraryInstallRoot(executablePathValue, GameScan.InferGameRoot(executablePathValue));
            if (rootValue != null && !FamilyBoundary.UnderRoot(executablePathValue, rootValue))
            {
                rootValue = null;
            }
            string name;
            string sourceDescription;
            lock (sync)
            {
                if (stopping || ProfileStoreSaveFailed || !RendererPresentProofCurrent(observed)
                    || (stillCurrent != null && !stillCurrent()))
                {
                    return false;
                }
                GameProfile gameProfile = FindProfileLocked(profileId);
                if (!RendererHandoffTracker.SameProfile(gameProfile, observedProfile) || gameProfile.ForceTrigger
                    || RendererPathClaimedLocked(gameProfile, executablePathValue))
                {
                    return false;
                }
                string restrictFallbackResult = GameInstallScope.RestrictFallback(gameProfile.ExecutablePath, NormalizeGameRoot(gameProfile.Root));
                if (restrictFallbackResult != null && FamilyBoundary.UnderRoot(executablePathValue, restrictFallbackResult))
                {
                    rootValue = restrictFallbackResult;
                }
                bool valuesEqual = string.Equals(gameProfile.ExecutablePath, executablePathValue, StringComparison.OrdinalIgnoreCase);
                if (RegisteredRendererProtected(gameProfile, executablePathValue) && !observed.RendererLinkedToEntry)
                {
                    return false;
                }
                if (valuesEqual && string.Equals(gameProfile.Root, rootValue, StringComparison.OrdinalIgnoreCase) && gameProfile.Entries.Count == 1 && gameProfile.Entries.Contains(fileNameWithoutExtension))
                {
                    return true;
                }
                GameProfile gameProfile2 = gameProfile.Clone();
                gameProfile2.ExecutablePath = executablePathValue;
                // 自动换路径不能沿用另一文件的人工来源 同路径确认也不猜测旧库来源
                if (!valuesEqual) gameProfile2.RecordSource(executablePathValue, false);
                gameProfile2.Root = rootValue;
                gameProfile2.Entries.Clear();
                gameProfile2.Entries.Add(fileNameWithoutExtension);
                int index = profiles.IndexOf(gameProfile);
                List<GameProfile> list = new List<GameProfile>(profiles);
                list[index] = gameProfile2;
                if (stillCurrent != null && !stillCurrent())
                {
                    return false;
                }
                if (!SaveProfileSnapshotLocked(list, stillCurrent))
                {
                    return false;
                }
                profiles[index] = gameProfile2;
                PublishGameProcessNames();
                if (!valuesEqual)
                {
                    RendererObservationStore store = rendererObservations;
                    if (store != null && !string.IsNullOrEmpty(gameProfile.ExecutablePath))
                        store.MarkEntryOnly(profileId, gameProfile.ExecutablePath, executablePathValue);
                    ForgetRendererObservation(profileId);
                }
                name = gameProfile2.Name;
                sourceDescription = gameProfile2.SourceDescription(executablePathValue);
            }
            Logger.Success(() => Logger.Format("{0}{1}{2}{3}{4}{5}；来源={6}", "{0}{1}{2}{3}{4}{5}; source={6}", Lang.T("log.gamemodelibrary.2"), name, Lang.T("log.gamemodelibrary.3"), fileNameWithoutExtension, Lang.T("log.gamemodelibrary.4"), executablePathValue, sourceDescription));
            ExeLaunchSettings.Invalidate();
            RequestFullGameDetection();
            RaiseLibraryChanged();
            return true;
        }
        // 已确认的渲染进程不被同目录候选替换 启动器也可能提交画面并占用 GPU
        private bool RegisteredRendererProtected(GameProfile profile, string candidatePath)
        {
            RendererObservationStore store = rendererObservations;
            return store != null && profile != null && !string.IsNullOrEmpty(profile.ExecutablePath) && !string.IsNullOrEmpty(candidatePath)
                && !string.Equals(profile.ExecutablePath, candidatePath, StringComparison.OrdinalIgnoreCase)
                && store.KnowsPresentProof(profile.Id, profile.ExecutablePath) && File.Exists(profile.ExecutablePath);
        }
        // 替换已确认的渲染进程须有 GPU 3D 证据 未确认的启动器仍按普通候选处理
        // 曾被纠正取代的入口进程同样要过 GPU 门槛 大厅里的启动器过不了 真在渲染的仍能入场
        internal bool RendererGpuProofRequired(GameDetection candidate)
        {
            return candidate != null && (RegisteredRendererProtected(candidate.Profile, candidate.RendererPath)
                || candidate.Profile != null && !candidate.Profile.ForceTrigger && EntryOnlyRenderer(candidate));
        }
        // 只凭 GPU 的入场不能顶掉本卡片正在对局里的渲染进程
        private bool GpuOnlyWouldReplaceRenderer(GameDetection selected)
        {
            lock (sync)
            {
                GameDetection active = activeDetection;
                return active != null && active.Profile != null && string.Equals(active.Profile.Id, selected.Profile.Id, StringComparison.OrdinalIgnoreCase)
                    && !RendererHandoffTracker.SameIdentity(active, selected);
            }
        }
        private bool EntryOnlyRenderer(GameDetection candidate)
        {
            RendererObservationStore store = rendererObservations;
            return store != null && store.IsEntryOnly(candidate.Profile.Id, candidate.RendererPath);
        }
        // 只认 Pavise 自己用画面提交和 GPU 3D 取证过的登记 exe 且文件未变 用户选的 exe 本身不算
        internal bool VerifiedGameExecutable(GameDetection candidate)
        {
            RendererObservationStore store = rendererObservations;
            GameProfile profile = candidate == null ? null : candidate.Profile;
            string path = candidate == null ? null : candidate.RendererPath;
            return store != null && profile != null && !string.IsNullOrEmpty(path)
                && string.Equals(path, profile.ExecutablePath, StringComparison.OrdinalIgnoreCase)
                && store.HasUnchangedPresentProof(profile.Id, path);
        }
        // 普通候选须同时取得画面提交和 GPU 3D 证据 前台 全屏及入库本身不构成入场依据
        // 强制触发和本局已确认的渲染进程除外 避免加载或菜单低负载反复启停会话
        internal GameDetection RequireEntryProof(GameDetection candidate)
        {
            if (candidate == null || !candidate.RendererCandidateSelected || candidate.RequiresGpuConfirm || candidate.RendererSafetyOnly
                || (candidate.Profile != null && candidate.Profile.ForceTrigger) || RendererHandoffTracker.SameIdentity(candidate, stickyDetection))
            {
                return candidate;
            }
            // 取证过的游戏本体直接入场 不等加载画面过去再取证
            if (VerifiedGameExecutable(candidate))
            {
                candidate.Evidence = Lang.T("detect.learned");
                return candidate;
            }
            if (candidate.RendererLearnable)
            {
                candidate.RendererUserSelected = false;
            }
            candidate.RendererCandidateSelected = false;
            candidate.RequiresGpuConfirm = true;
            candidate.Evidence = Lang.T("detect.gpu.pending");
            return candidate;
        }
        internal const int EntryProofWindows = 2;
        // 入场证据须连续两窗成立 首窗失败即结束 返回最后一窗供调用方核验
        internal static void ObserveEntryWindows(GameDetection candidate, bool gpuRequired, Func<bool> canceled,
            Func<KeyValuePair<IDictionary<int, double>, PresentActivitySample>> sampleWindow,
            out IDictionary<int, double> utilization, out PresentActivitySample presents)
        {
            bool consecutivePresentProof;
            ObserveEntryWindowsWithProof(candidate, gpuRequired, canceled, sampleWindow, out utilization, out presents, out consecutivePresentProof);
        }

        internal static void ObserveEntryWindowsWithProof(GameDetection candidate, bool gpuRequired, Func<bool> canceled,
            Func<KeyValuePair<IDictionary<int, double>, PresentActivitySample>> sampleWindow,
            out IDictionary<int, double> utilization, out PresentActivitySample presents, out bool consecutivePresentProof)
        {
            bool consecutiveGpuOnly;
            ObserveEntryWindowsWithEvidence(candidate, gpuRequired, canceled, sampleWindow, out utilization, out presents, out consecutivePresentProof, out consecutiveGpuOnly);
        }

        // 两窗都拿到画面提交证据 或者两窗的画面提交采集都用不了而 GPU 证据成立 后者只给本局
        internal static void ObserveEntryWindowsWithEvidence(GameDetection candidate, bool gpuRequired, Func<bool> canceled,
            Func<KeyValuePair<IDictionary<int, double>, PresentActivitySample>> sampleWindow,
            out IDictionary<int, double> utilization, out PresentActivitySample presents, out bool consecutivePresentProof, out bool consecutiveGpuOnly)
        {
            utilization = null;
            presents = null;
            consecutivePresentProof = consecutiveGpuOnly = false;
            bool presentStreak = true, gpuStreak = true;
            for (int window = 1; window <= EntryProofWindows && !canceled(); window++)
            {
                KeyValuePair<IDictionary<int, double>, PresentActivitySample> sample = sampleWindow();
                utilization = sample.Key;
                presents = sample.Value;
                double gpu, fps;
                RendererProof proof = RendererHandoffTracker.ResolveEvidence(candidate, utilization, presents, gpuRequired, out gpu, out fps);
                presentStreak &= proof == RendererProof.Present;
                gpuStreak &= proof == RendererProof.Gpu && (presents == null || presents.ChannelUnavailable);
                if (!presentStreak && !gpuStreak)
                {
                    break;
                }
                if (window == EntryProofWindows && !canceled())
                {
                    consecutivePresentProof = presentStreak;
                    consecutiveGpuOnly = gpuStreak;
                }
            }
        }
        // 只读记录游戏由谁拉起 同目录启动器是否是游戏的直接父进程 决定能否在游戏出生前安排核心范围
        internal static string DescribeRendererOrigin(GameDetection detection, ProcessSnapshot snapshot)
        {
            ProcEntry game;
            if (detection == null || detection.Profile == null || snapshot == null || !snapshot.ByPid.TryGetValue(detection.RendererPid, out game)
                || game.Creation != detection.RendererCreation)
            {
                return null;
            }
            string text = Logger.Text("游戏进程来源 ", "Game process origin ") + detection.RendererName + Logger.Text(" 进程编号=", " pid=") + detection.RendererPid;
            ProcEntry parent;
            // 父进程退出后编号可能被复用 创建时间晚于游戏的不是真正的父进程
            if (game.ParentPid <= 4 || !snapshot.ByPid.TryGetValue(game.ParentPid, out parent) || parent.Creation <= 0 || parent.Creation > game.Creation)
            {
                return text + Logger.Text(" 父进程=已退出或不可见", " parent=exited-or-invisible");
            }
            return text + Logger.Text(" 父进程=", " parent=") + parent.Name + Logger.Text(" 父进程编号=", " parentPid=") + parent.Pid + Logger.Text(" 同游戏目录=", " sameGameFolder=")
                + (string.IsNullOrEmpty(parent.Path) ? Logger.Text("未知", "unknown") : (detection.Profile.ContainsPath(parent.Path) ? Logger.Text("是", "yes") : Logger.Text("否", "no")));
        }
        private void NoteRegisteredRendererKept(GameProfile profile, GameDetection candidate)
        {
            string key = profile.Id + "|" + candidate.RendererPath;
            lock (rendererKeptNoted)
            {
                if (rendererKeptNoted.Count >= 64)
                {
                    rendererKeptNoted.Clear();
                }
                if (!rendererKeptNoted.Add(key))
                {
                    return;
                }
            }
            Logger.Info(Logger.Format("游戏库保持不变：{0} 登记的 {1} 已确认为渲染进程，{2} 仅作为本次候选，不写入游戏库", "Game library unchanged: {1} registered for {0} is confirmed as the renderer; {2} is only this time's candidate and is not written to the library", profile.Name, Path.GetFileName(profile.ExecutablePath), candidate.RendererName));
        }
        private bool RendererPathClaimedLocked(GameProfile self, string resolved)
        {
            foreach (GameProfile profile in profiles)
            {
                if (!object.ReferenceEquals(profile, self))
                {
                    if (string.Equals(profile.ExecutablePath, resolved, StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }
                }
            }
            return false;
        }
        public void KickGameDetectionNow()
        {
            RequestFullGameDetection();
            try
            {
                kick.Set();
            }
            catch
            {
            }
        }
        private bool ShouldRunFullGameDetection()
        {
            long ticks = DateTime.UtcNow.Ticks;
            long lastFullGameDetectionTicksSnapshot = Interlocked.Read(ref lastFullGameDetectionTicks);
            int shouldRunFullGameDetectionValue = (ProcessEventsAvailable ? 20000 : 4000);
            if (armedAwaitingElection)
            {
                shouldRunFullGameDetectionValue = 4000;
            }
            bool detectionDue = lastFullGameDetectionTicksSnapshot <= 0 || ticks < lastFullGameDetectionTicksSnapshot || ticks - lastFullGameDetectionTicksSnapshot >= (long)shouldRunFullGameDetectionValue * 10000L;
            if (Interlocked.Exchange(ref gameDetectionDirty, 0) != 0 || detectionDue)
            {
                Interlocked.Exchange(ref lastFullGameDetectionTicks, ticks);
                return true;
            }
            return false;
        }
        private void RequestFullGameDetection()
        {
            Interlocked.Exchange(ref gameDetectionDirty, 1);
            Interlocked.Exchange(ref urgentProcessScan, 1);
            Interlocked.Exchange(ref processSetDirty, 1);
        }
        private static long RendererNowMs()
        {
            long timestamp = Stopwatch.GetTimestamp();
            long frequency = Stopwatch.Frequency;
            return timestamp / frequency * 1000 + timestamp % frequency * 1000 / frequency;
        }
#if PAVISE_SELFTEST
        internal Func<int> RendererTestForeground;
        internal Func<GameDetection, bool> RendererTestIdentity;
#endif
        private int RendererForegroundPid()
        {
#if PAVISE_SELFTEST
            if (RendererTestForeground != null) return RendererTestForeground();
#endif
            return GameSessionDetector.ForegroundPid();
        }
        private void ObserveRendererForegroundChange()
        {
            int rendererForegroundPidResult = RendererForegroundPid();
            if (rendererForegroundPidResult != rendererObservedForeground)
            {
                rendererObservedForeground = rendererForegroundPidResult;
                rendererForegroundSinceMs = RendererNowMs();
                Interlocked.Exchange(ref gameDetectionDirty, 1);
            }
        }
        private long RendererForegroundHeldMs(int pid)
        {
            if (pid <= 0 || pid != rendererObservedForeground || RendererForegroundPid() != pid)
            {
                return 0L;
            }
            long remainingRendererNowMs = RendererNowMs() - rendererForegroundSinceMs;
            if (remainingRendererNowMs >= 0)
            {
                return remainingRendererNowMs;
            }
            return 0L;
        }
        private void InvalidateRendererHandoff()
        {
            lock (sync)
            {
                Interlocked.Increment(ref rendererHandoffEpoch);
                Volatile.Write(ref threadCaptureForeground, null);
                RendererHandoffTracker rendererHandoffTracker = rendererHandoff;
                if (rendererHandoffTracker != null)
                {
                    rendererHandoffTracker.Clear();
                }
                rendererDirectPending = null;
            }
        }
        private bool RendererEpochCurrent(int epoch)
        {
            if (epoch == Volatile.Read(ref rendererHandoffEpoch) && enabled && !stopping && !panicReq)
            {
                return !ProfileStoreSaveFailed;
            }
            return false;
        }
        private bool VerifyRendererCandidate(GameDetection candidate)
        {
            if (candidate == null || candidate.RendererPid <= 0 || candidate.RendererCreation <= 0)
                return false;
#if PAVISE_SELFTEST
            if (RendererTestIdentity != null) return RendererTestIdentity(candidate);
#endif
            GameProcessSnapshot identity;
            if (GameSessionDetector.TryCaptureProcessIdentity(candidate.RendererPid, selfSession, out identity) && identity.Creation == candidate.RendererCreation && string.Equals(identity.Name, candidate.RendererName, StringComparison.OrdinalIgnoreCase))
            {
                return string.Equals(identity.Path, candidate.RendererPath, StringComparison.OrdinalIgnoreCase);
            }
            return false;
        }
        private static GameProfile RendererProfile(IList<GameProfile> library, string id)
        {
            if (library == null || string.IsNullOrEmpty(id))
            {
                return null;
            }
            foreach (GameProfile item in library)
            {
                if (item != null && string.Equals(item.Id, id, StringComparison.OrdinalIgnoreCase))
                {
                    return item;
                }
            }
            return null;
        }
        private GameDetection CaptureRendererChallenger(ProcessSnapshot all, IList<GameProfile> library, GameDetection incumbent)
        {
            return RequireEntryProof(GameSessionDetector.CaptureForegroundCandidate(all, selfSession, library, incumbent, FamilyEvidence, detectionIndex));
        }
        private BackgroundReleaseState ReleaseRendererBackground(GameDetection candidate)
        {
            BackgroundReleaseState backgroundReleaseState = core.ReleaseBackgroundForRenderer(candidate.RendererPid, candidate.RendererCreation, candidate.RendererName);
            if (backgroundReleaseState == BackgroundReleaseState.IdentityMismatch && VerifyRendererCandidate(candidate) && core.DiscardReusedRendererTracking(candidate.RendererPid, candidate.RendererCreation, candidate.RendererName))
            {
                backgroundReleaseState = core.ReleaseBackgroundForRenderer(candidate.RendererPid, candidate.RendererCreation, candidate.RendererName);
            }
            if (backgroundReleaseState == BackgroundReleaseState.Ready || backgroundReleaseState == BackgroundReleaseState.Gone)
            {
                ReportUntrack(candidate.RendererPid);
            }
            return backgroundReleaseState;
        }
        private GameDetection ResolveRendererHandoff(ProcessSnapshot all, IList<GameProfile> library, GameDetection raw, out int epoch)
        {
            epoch = Volatile.Read(ref rendererHandoffEpoch);
            if (!enabled || stopping || panicReq || ProfileStoreSaveFailed)
            {
                InvalidateRendererHandoff();
                return null;
            }
            long nowMs = RendererNowMs();
            GameDetection gameDetection = stickyDetection;
            if (gameDetection != null && gameDetection.Profile != null
                && !RendererHandoffTracker.SameProfile(gameDetection.Profile, RendererProfile(library, gameDetection.Profile.Id)))
            {
                ClearSticky();
                InvalidateRendererHandoff();
                gameDetection = null;
                epoch = Volatile.Read(ref rendererHandoffEpoch);
            }
            GameDetection current = Handoff.Current;
            if (current != null && (current.Profile == null
                || !RendererHandoffTracker.SameProfile(current.Profile, RendererProfile(library, current.Profile.Id))))
            {
                Handoff.Clear();
            }
            GameDetection gameDetection2 = CaptureRendererChallenger(all, library, gameDetection);
            GameDetection gameDetection3 = gameDetection2;
            if (gameDetection3 == null && raw != null && !raw.RendererForeground && raw.RendererCandidateSelected && !raw.RequiresGpuConfirm && !RendererHandoffTracker.SameIdentity(raw, gameDetection))
            {
                gameDetection3 = raw;
            }
            lock (sync)
            {
                if (!RendererEpochCurrent(epoch))
                {
                    return null;
                }
                if (gameDetection3 != null && gameDetection3.Profile != null && RendererHandoffTracker.SameProfile(gameDetection3.Profile, FindProfileLocked(gameDetection3.Profile.Id)))
                {
                    Handoff.Offer(gameDetection3, nowMs);
                }
            }
            current = Handoff.Current;
            if (current != null)
            {
                bool identityValid = RendererHandoffTracker.SameProfile(current.Profile, RendererProfile(library, current.Profile.Id)) && VerifyRendererCandidate(current);
                Handoff.Refresh(identityValid, RendererForegroundPid() == current.RendererPid, nowMs);
                current = Handoff.Current;
                if (current != null)
                {
                    BackgroundReleaseState backgroundReleaseState = ReleaseRendererBackground(current);
                    if ((backgroundReleaseState == BackgroundReleaseState.Gone || backgroundReleaseState == BackgroundReleaseState.IdentityMismatch) && !VerifyRendererCandidate(current))
                    {
                        Handoff.Clear();
                    }
                    else
                    {
                        Handoff.Recovery(current, backgroundReleaseState == BackgroundReleaseState.Ready);
                        RendererProbes.TryStartHandoffProbe(epoch);
                        if (Handoff.TakeUncertainNotice(nowMs))
                        {
                            Logger.Info(() => Lang.T("log.renderer.unconfirmed") + current.RendererName);
                        }
                    }
                }
            }
            GameDetection gameDetection4 = Handoff.Confirmed(RendererNowMs());
            if (gameDetection4 != null && VerifyRendererCandidate(gameDetection4) && (!gameDetection4.RendererForeground || RendererForegroundPid() == gameDetection4.RendererPid) && RendererEpochCurrent(epoch))
            {
                return gameDetection4;
            }
            GameDetection gameDetection5 = ((raw != null && raw.RendererCandidateSelected && !raw.RendererForeground && !raw.RequiresGpuConfirm && !raw.RendererSafetyOnly) ? raw : rendererDirectPending);
            if (gameDetection5 != null && !RendererHandoffTracker.SameIdentity(gameDetection5, gameDetection))
            {
                if (gameDetection5.Profile != null && RendererHandoffTracker.SameProfile(gameDetection5.Profile, RendererProfile(library, gameDetection5.Profile.Id)) && VerifyRendererCandidate(gameDetection5) && (!gameDetection5.RendererForeground || RendererForegroundPid() == gameDetection5.RendererPid))
                {
                    if (ReleaseRendererBackground(gameDetection5) == BackgroundReleaseState.Ready && RendererEpochCurrent(epoch))
                    {
                        rendererDirectPending = null;
                        return gameDetection5;
                    }
                    lock (sync)
                    {
                        if (!RendererEpochCurrent(epoch))
                        {
                            return null;
                        }
                        rendererDirectPending = (VerifyRendererCandidate(gameDetection5) ? RendererHandoffTracker.Copy(gameDetection5) : null);
                    }
                }
                else
                {
                    rendererDirectPending = null;
                }
            }
            else
            {
                rendererDirectPending = null;
            }
            if (!RendererEpochCurrent(epoch))
            {
                return null;
            }
            if (raw == null || !raw.RendererCandidateSelected || raw.RequiresGpuConfirm || raw.RendererSafetyOnly || !RendererHandoffTracker.SameIdentity(raw, gameDetection))
            {
                return null;
            }
            return raw;
        }
        internal static RendererProbeTicket TryBeginRendererProbe(ProcessActionFailureBudget budget, RendererHandoffTracker tracker,
            GameDetection candidate, long nowMs)
        {
            // GPU 数据是两种入场证明的共同前提 画面提交通道用尽时仍可只凭 GPU 给本局入场
            if (candidate == null || !budget.Allowed(candidate.RendererPid, candidate.RendererCreation, candidate.RendererPath, "gpu")
                || !budget.Allowed(candidate.RendererPid, candidate.RendererCreation, candidate.RendererPath, "probe")) return null;
            return tracker.BeginProbe(nowMs);
        }
        internal static PresentActivityCapture TryStartRendererPresent(ProcessActionFailureBudget budget, GameDetection candidate, out string failure)
        {
            if (!budget.Allowed(candidate.RendererPid, candidate.RendererCreation, candidate.RendererPath, "present"))
            {
                failure = "budget-exhausted";
                return null;
            }
            return PresentActivityCapture.TryStart(out failure);
        }
        internal static void WaitRendererPresentWindow(Stopwatch observed, Func<bool> canceled)
        {
            const int windowMs = GpuEvidence.BurstRounds * GpuEvidence.BurstIntervalMs;
            while (!canceled())
            {
                long remaining = windowMs - observed.ElapsedMilliseconds;
                if (remaining <= 0) return;
                Thread.Sleep((int)Math.Min(50, remaining));
            }
        }
        private bool FinalizeRendererSelection(GameDetection selected, int expectedEpoch)
        {
            if (selected == null || selected.Profile == null || !selected.RendererCandidateSelected || selected.RequiresGpuConfirm || selected.RendererSafetyOnly || stopping || !enabled || panicReq || ProfileStoreSaveFailed || expectedEpoch != Volatile.Read(ref rendererHandoffEpoch) || !VerifyRendererCandidate(selected) || !RendererCommitEvidenceCurrent(selected, expectedEpoch)
                || selected.RendererGpuOnlyConfirmed && GpuOnlyWouldReplaceRenderer(selected))
            {
                return false;
            }
            GameProfile gameProfile2;
            lock (sync)
            {
                GameProfile gameProfile = FindProfileLocked(selected.Profile.Id);
                gameProfile2 = ((gameProfile == null) ? null : gameProfile.Clone());
            }
            if (!RendererHandoffTracker.SameProfile(selected.Profile, gameProfile2))
            {
                return false;
            }
            bool registeredKept = RegisteredRendererProtected(gameProfile2, selected.RendererPath) && !selected.RendererLinkedToEntry;
            if (registeredKept)
            {
                NoteRegisteredRendererKept(gameProfile2, selected);
            }
            if (!registeredKept && !gameProfile2.ForceTrigger && selected.RendererLearnable && selected.RendererPresentConfirmed)
            {
                if (!TryLearnConfirmedRenderer(selected, () => RendererCommitEvidenceCurrent(selected, expectedEpoch)))
                {
                    return false;
                }
                lock (sync)
                {
                    GameProfile gameProfile3 = FindProfileLocked(selected.Profile.Id);
                    gameProfile2 = ((gameProfile3 == null) ? null : gameProfile3.Clone());
                }
                if (gameProfile2 == null)
                {
                    return false;
                }
                selected.RendererLearnable = false;
                selected.RendererUserSelected = true;
            }
            selected.Profile = gameProfile2;
            return RendererCommitEvidenceCurrent(selected, expectedEpoch);
        }
        private bool RendererCommitEvidenceCurrent(GameDetection selected, int epoch)
        {
            if (!RendererEpochCurrent(epoch) || !VerifyRendererCandidate(selected))
            {
                return false;
            }
            lock (sync)
            {
                if (selected.Profile == null || !RendererHandoffTracker.SameProfile(selected.Profile, FindProfileLocked(selected.Profile.Id)))
                {
                    return false;
                }
            }
            GameDetection gameDetection = stickyDetection;
            if (RendererHandoffTracker.SameIdentity(gameDetection, selected))
            {
                return RendererEpochCurrent(epoch);
            }
            bool explicitlyForced = selected.Profile.ForceTrigger && selected.RendererUserSelected
                && string.Equals(selected.Profile.ExecutablePath, selected.RendererPath, StringComparison.OrdinalIgnoreCase);
            if (!explicitlyForced && !VerifiedGameExecutable(selected))
            {
                if (!selected.RendererPresentConfirmed && !selected.RendererGpuOnlyConfirmed || selected.RendererGpuProofExpiresMs <= 0) return false;
                long rendererNowMsResult = RendererNowMs();
                GameDetection confirmed = Handoff.Confirmed(rendererNowMsResult);
                if (rendererNowMsResult > selected.RendererGpuProofExpiresMs || !RendererHandoffTracker.SameIdentity(confirmed, selected)
                    || !confirmed.RendererPresentConfirmed && !confirmed.RendererGpuOnlyConfirmed)
                {
                    return false;
                }
            }
            if (selected.RendererForeground && RendererForegroundPid() != selected.RendererPid)
            {
                return false;
            }
            if (gameDetection != null && gameDetection.Profile != null && selected.Profile != null && string.Equals(gameDetection.Profile.Id, selected.Profile.Id, StringComparison.OrdinalIgnoreCase) && VerifyRendererCandidate(gameDetection) && !FreshRendererMayReplaceSticky(selected, selected.RendererName, selected.RendererCreation, gameDetection.RendererCreation, RendererForegroundHeldMs(selected.RendererPid)))
            {
                return false;
            }
            return RendererEpochCurrent(epoch);
        }
        private bool RendererPresentProofCurrent(GameDetection selected)
        {
            return selected.RendererPresentConfirmed && RendererForegroundPid() == selected.RendererPid
                && Handoff.HasCurrentPresentProof(selected, RendererNowMs());
        }
        private void CompleteRendererSelection(GameDetection selected)
        {
            GameDetection current = Handoff.Current;
            if (RendererHandoffTracker.SameIdentity(current, selected))
            {
                if (current.RequiresGpuConfirm)
                {
                    Logger.Info(() => Logger.Format("{0}{1} / {2} 进程编号 {3} / {4}", "{0}{1} / {2} pid {3} / {4}", Lang.T("log.renderer.confirmed"), selected.Profile.Name, selected.RendererName, selected.RendererPid, selected.Evidence));
                }
                Handoff.Clear();
            }
            if (RendererHandoffTracker.SameIdentity(rendererDirectPending, selected))
            {
                rendererDirectPending = null;
            }
        }
        private bool IsRendererHandoffProtected(int pid, long creation, string path)
        {
            if (!enabled || stopping || panicReq || ProfileStoreSaveFailed)
            {
                return false;
            }
            RendererHandoffTracker rendererHandoffTracker = rendererHandoff;
            if (rendererHandoffTracker != null && rendererHandoffTracker.Protects(pid, creation, path, RendererNowMs()))
            {
                return true;
            }
            GameDetection gameDetection = rendererDirectPending;
            if (gameDetection != null && pid == gameDetection.RendererPid && creation > 0 && creation == gameDetection.RendererCreation)
            {
                return string.Equals(path, gameDetection.RendererPath, StringComparison.OrdinalIgnoreCase);
            }
            return false;
        }
        private readonly HashSet<string> rendererKeptNoted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private void InitializeRendererObservations()
        {
            rendererObservations = new RendererObservationStore(dataDir);
        }
        public bool HasRendererObservation(GameProfile profile)
        {
            RendererObservationStore rendererObservationStore = rendererObservations;
            if (rendererObservationStore == null || profile == null)
            {
                return false;
            }
            if (!stopping && (profile.ForceTrigger || rendererObservationStore.KnowsPresentProof(profile.Id, profile.ExecutablePath))
                && rendererObservationStore.NeedsValidation(profile.Id, profile.ExecutablePath, DateTime.UtcNow.Ticks))
            {
                RendererProbes.QueueObservationValidation();
            }
            return profile.ForceTrigger ? rendererObservationStore.Has(profile.Id, profile.ExecutablePath)
                : rendererObservationStore.HasPresentProof(profile.Id, profile.ExecutablePath);
        }
        private void ForgetRendererObservation(string profileId)
        {
            if (stopping || rendererObservations == null)
            {
                return;
            }
            rendererObservations.Forget(profileId);
            try
            {
                ThreadPool.QueueUserWorkItem(delegate
                {
                    if (!stopping)
                    {
                        rendererObservations.Persist();
                    }
                });
            }
            catch
            {
            }
        }
        private void TraceRendererObservation(GameDetection target, string reason, string detail)
        {
            try
            {
                string item = SeverityTagFor(reason) + Lang.F("lib.render.observation.trace", target.RendererName, target.RendererPid, Lang.T("lib.render.observation." + reason)) + " [reason=" + reason + "] profile=" + target.Profile.Id + (string.IsNullOrEmpty(detail) ? "" : (" " + detail));
                RendererObservationTrace.Enqueue(item);
            }
            catch
            {
            }
        }
        // 正常由构造函数创建 这里的兜底只给测试里不走构造函数造出来的 GameMode 用
        internal BackgroundLogQueue RendererObservationTrace
        {
            get { return LazyInitializer.EnsureInitialized(ref rendererObservationTrace, () => new BackgroundLogQueue(8)); }
        }
        private void SetActiveDetectionLocked(GameDetection detection)
        {
            string previousProfileId = activeDetection == null || activeDetection.Profile == null ? null : activeDetection.Profile.Id;
            string nextProfileId = detection == null || detection.Profile == null ? null : detection.Profile.Id;
            bool samePowerProfile = string.Equals(previousProfileId, nextProfileId, StringComparison.OrdinalIgnoreCase);
            bool samePowerIdentity = object.ReferenceEquals(activeDetection, detection)
                || (activeDetection != null && detection != null && activeDetection.RendererPid == detection.RendererPid
                    && activeDetection.RendererCreation == detection.RendererCreation
                    && string.Equals(activeDetection.RendererPath, detection.RendererPath, StringComparison.OrdinalIgnoreCase)
                    && samePowerProfile);
            if (!samePowerIdentity)
            {
                Volatile.Write(ref threadCaptureForeground, null);
                if (!samePowerProfile)
                {
                    powerSessionEnding = true;
                }
                InvalidatePowerPlanSession();
            }
            if (!SameCriticalThreadDetection(activeDetection, detection))
            {
                RevokeCriticalThreadIntent("SetActiveDetectionLocked");
            }
            if (detection != null && (activeDetection == null || !samePowerProfile))
            {
                Interlocked.Increment(ref gameSessionStarts);
            }
            activeDetection = detection;
        }
        private string FindRunningGame(ProcessSnapshot all, out HashSet<int> gamePids)
        {
            gamePids = new HashSet<int>();
            List<GameProfile> list;
            GameDetection registeredGame;
            lock (sync)
            {
                registeredGame = standaloneGame;
                list = registeredGame == null ? DetectionProfilesLocked() : null;
                if (list != null) CaptureGameFamily(all, list);
            }
            if (registeredGame != null) return FindStandaloneGame(registeredGame, gamePids);
            ObserveRendererForegroundChange();
            string armedProfile = null;
            string armedVia = null;
            GameDetection raw = null;
            if (Interlocked.Exchange(ref resetDetectionIndex, 0) != 0) detectionIndex = null;
            GameFamilyEvidence evidence = FamilyEvidence;
            bool relevantChange = false;
            bool wasIndexed = detectionIndex != null;
            if (list.Count != 0 && !wasIndexed) detectionIndex = new GameDetectionIndex();
            if (detectionIndex != null && !detectionIndex.Refresh(all, list, selfSession, evidence, RendererNowMs(), out relevantChange))
            {
                detectionIndex = null;
                relevantChange = wasIndexed;
            }
            bool shouldRunFullGameDetection = ShouldRunFullGameDetection() || relevantChange;
            if (shouldRunFullGameDetection)
            {
                raw = RequireEntryProof(detectionIndex == null
                    ? GameSessionDetector.Detect(all, list, selfSession, out armedProfile, out armedVia, evidence)
                    : GameSessionDetector.DetectIndexed(detectionIndex, out armedProfile, out armedVia));
            }
            int epoch;
            GameDetection gameDetection = ResolveRendererHandoff(all, list, raw, out epoch);
            if (gameDetection != null && !FinalizeRendererSelection(gameDetection, epoch))
            {
                gameDetection = null;
            }
            if (epoch != Volatile.Read(ref rendererHandoffEpoch) || stopping || !enabled || panicReq || ProfileStoreSaveFailed)
            {
                return null;
            }
            GameDetection gameDetection2 = ApplyStickiness(gameDetection);
            if (gameDetection2 != null && !stickyGraceOnly && !VerifyRendererCandidate(gameDetection2))
            {
                ClearSticky();
                RequestFullGameDetection();
                return null;
            }
            if (gameDetection != null && RendererHandoffTracker.SameIdentity(gameDetection, gameDetection2))
            {
                CompleteRendererSelection(gameDetection2);
            }
            if (shouldRunFullGameDetection)
            {
                armedAwaitingElection = armedProfile != null && gameDetection2 == null;
                UpdateArmedStatus((gameDetection2 == null) ? armedProfile : null, armedVia, gameDetection2 != null);
                if (gameDetection2 == null && armedProfile != null)
                {
                    PreStageDriverTuning(list, armedProfile);
                }
            }
            else if (gameDetection2 != null && armedAwaitingElection)
            {
                armedAwaitingElection = false;
                UpdateArmedStatus(null, null, true);
            }
            NoteEntryStandby(all);
            if (gameDetection2 == null)
            {
                return null;
            }
            if (stickyGraceOnly)
            {
                return null;
            }
            foreach (int familyPid in gameDetection2.FamilyPids)
            {
                gamePids.Add(familyPid);
            }
            lock (sync)
            {
                if (!RendererEpochCurrent(epoch) || gameDetection2.Profile == null || !RendererHandoffTracker.SameProfile(gameDetection2.Profile, FindProfileLocked(gameDetection2.Profile.Id)))
                {
                    return null;
                }
                if (ShouldRearmLauncherTransition(activeDetection, gameDetection2))
                {
                    transitionProbeRendererPid = 0;
                    transitionProbeRendererCreation = 0L;
                }
                SetActiveDetectionLocked(gameDetection2);
            }
            ExeLaunchSettings.Sync(true, -1L);
            NotifyExtensionSession(true);
            RendererProbes.MaybeObserveActivity(gameDetection2);
            return gameDetection2.Profile.Name;
        }
        private readonly EntryStandbyNotes entryStandbyNotes = new EntryStandbyNotes();

        // 待命诊断仅读取现有状态 记录次数由 EntryStandbyNotes 限制
        private void NoteEntryStandby(ProcessSnapshot all)
        {
            string standby = armedAwaitingElection ? armedGameName : null;
            long waited, stalled;
            long now = RendererNowMs();
            EntryStandbyNotes.Decision decision = entryStandbyNotes.Tick(standby, now, out waited, out stalled);
            if (decision == EntryStandbyNotes.Decision.None) return;
            try
            {
                if (decision == EntryStandbyNotes.Decision.Stall)
                {
                    Logger.Info(Logger.Format("游戏识别待命期间识别循环停顿 target={0} 停顿={1}秒 已待命={2}秒", "Game detection loop stalled during standby target={0} stalled={1}s waited={2}s", standby, stalled / 1000, waited / 1000));
                    return;
                }
                int foreground = RendererForegroundPid();
                ProcEntry entry = foreground > 0 && all != null ? all.Find(foreground) : null;
                Logger.Info(Logger.Format("游戏识别待命未入场 target={0} 已待命={1}秒 前台={2} 候选={3} 探测占用={4}", "Game detection standby not entered target={0} waited={1}s foreground={2} candidate={3} probeBusy={4}", standby, waited / 1000, (foreground <= 0 ? Logger.Text("无", "none") : (entry == null ? Logger.Text("未知", "unknown") : entry.Name) + "(" + foreground + ")"), Handoff.Describe(now), (RendererProbes.GpuSamplingBusy ? Logger.Text("是", "yes") : Logger.Text("否", "no"))));
            }
            catch { }
        }
        internal static bool FreshRendererMayReplaceSticky(GameDetection fresh, string verifiedName, long verifiedCreation, long stickyCreation, long foregroundHeldMs)
        {
            if (fresh == null || fresh.RendererPid <= 0 || string.IsNullOrEmpty(fresh.RendererName) || string.IsNullOrEmpty(verifiedName) || verifiedCreation <= 0 || stickyCreation <= 0 || (fresh.RendererCreation > 0 && fresh.RendererCreation != verifiedCreation) || !string.Equals(verifiedName, fresh.RendererName, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
            if (verifiedCreation > stickyCreation)
            {
                return true;
            }
            if (fresh.RendererForeground)
            {
                if (fresh.RendererGpuProofExpiresMs <= 0)
                {
                    return foregroundHeldMs >= 10000;
                }
                return true;
            }
            return false;
        }
    }
}
