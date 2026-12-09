using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;

namespace PaviseApp
{
    internal partial class GameMode
    {
        internal static bool SameLibraryPath(string a, string b)
        {
            if (!string.IsNullOrEmpty(a) && !string.IsNullOrEmpty(b))
            {
                return string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
            }
            return false;
        }
        internal ProcessSnapshot RecentLibraryProcessSnapshot(out int session)
        {
            session = selfSession;
            ProcessSnapshot snapshot = latestProcessSnapshot;
            if (!enabled || stopping || session < 0 || snapshot == null)
            {
                return null;
            }
            long age = AutoCores.NowTicks - snapshot.MonotonicTicks;
            return age >= 0 && age <= 1500 * TimeSpan.TicksPerMillisecond ? snapshot : null;
        }

        private bool EnsureLibraryReadyLocked()
        {
            if (libraryIgnoreTransaction == null)
            {
                return true;
            }
            if (!libraryIgnoreTransaction.RecoveryPending && !autoIgnoreLoadFailed)
            {
                return true;
            }
            if (libraryIgnoreTransaction.TryRecover())
            {
                return LoadAutoIgnore();
            }
            return false;
        }
        private bool CommitLibraryLocked(List<GameProfile> next, HashSet<string> nextIgnore, Func<bool> canCommit = null)
        {
            bool persistenceFailed;
            return CommitLibraryLocked(next, nextIgnore, out persistenceFailed, canCommit);
        }
        private bool CommitLibraryLocked(List<GameProfile> next, HashSet<string> nextIgnore, out bool persistenceFailed, Func<bool> canCommit = null)
        {
            persistenceFailed = false;
            if (stopping || ProfileStoreSaveFailed || !EnsureLibraryReadyLocked() || (canCommit != null && !canCommit()))
            {
                return false;
            }
            bool saveProfileSnapshotLockedSucceeded;
            if (autoAddIgnore.SetEquals(nextIgnore))
            {
                saveProfileSnapshotLockedSucceeded = SaveProfileSnapshotLocked(next, out persistenceFailed, canCommit);
            }
            else
            {
                List<string> list = new List<string>();
                list.Add(Lang.T("t.autoadd.1"));
                List<string> list2 = list;
                List<string> list3 = new List<string>(nextIgnore);
                list3.Sort(StringComparer.OrdinalIgnoreCase);
                list2.AddRange(list3);
                byte[] bytes = new UTF8Encoding(false).GetBytes(string.Join(Environment.NewLine, list2.ToArray()) + Environment.NewLine);
                saveProfileSnapshotLockedSucceeded = libraryIgnoreTransaction.Commit(next, bytes, () => !stopping && (canCommit == null || canCommit()));
                if (!saveProfileSnapshotLockedSucceeded && profileStore.SaveFailed)
                {
                    SignalProfileStoreSaveFailure();
                }
            }
            if (!saveProfileSnapshotLockedSucceeded)
            {
                return false;
            }
            foreach (GameProfile item in next)
            {
                GameProfile previous = profiles.Find(value => string.Equals(value.Id, item.Id, StringComparison.OrdinalIgnoreCase));
                if (previous == null || previous.DiscoverySource != item.DiscoverySource
                    || !string.Equals(previous.DiscoverySourcePath, item.DiscoverySourcePath, StringComparison.OrdinalIgnoreCase))
                    Logger.Info(Logger.Format("游戏库来源：{0}；来源={1}；路径={2}", "Game library source: {0}; source={1}; path={2}", item.Name, item.SourceDescription(item.ExecutablePath), item.ExecutablePath));
            }
            profiles.Clear();
            profiles.AddRange(next);
            detectionProfiles = null;
            PublishGameProcessNames();
            autoAddIgnore.Clear();
            autoAddIgnore.UnionWith(nextIgnore);
            return true;
        }
        private void AddWhiteNoSave(string n)
        {
            WhitelistRule rule;
            if (WhitelistRule.TryCreate(WhitelistRuleKind.LegacyName, n, out rule))
            {
                AddWhiteRuleNoSave(rule);
            }
        }
        internal static string ResolveLibraryInstallRoot(string executablePath, string fallbackRoot)
        {
            string gameRoot = NormalizeGameRoot(fallbackRoot);
            if (gameRoot == null)
            {
                gameRoot = NormalizeGameRoot(GameScan.InferGameRoot(executablePath));
            }
            gameRoot = GameInstallScope.RestrictFallback(executablePath, gameRoot);
            string gameRoot2 = NormalizeGameRoot(GameInstallScope.Resolve(executablePath, gameRoot));
            if (gameRoot2 == null || !FamilyBoundary.UnderRoot(executablePath, gameRoot2))
            {
                return gameRoot;
            }
            return gameRoot2;
        }
        internal static bool RefreshLibraryInstallRoots(IList<GameProfile> library)
        {
            bool result = false;
            if (library == null)
            {
                return false;
            }
            foreach (GameProfile item in library)
            {
                if (item != null && !string.IsNullOrEmpty(item.ExecutablePath))
                {
                    string restrictFallbackResult = GameInstallScope.RestrictFallback(item.ExecutablePath, NormalizeGameRoot(item.Root));
                    bool rootUnavailable = !string.IsNullOrEmpty(item.Root) && restrictFallbackResult == null;
                    string rootValue = NormalizeGameRoot(GameInstallScope.Resolve(item.ExecutablePath, restrictFallbackResult));
                    if (rootValue != null && !FamilyBoundary.UnderRoot(item.ExecutablePath, rootValue))
                    {
                        rootValue = restrictFallbackResult;
                    }
                    if (!string.Equals(rootValue, item.Root, StringComparison.OrdinalIgnoreCase) && (rootUnavailable || (rootValue != null && (string.IsNullOrEmpty(item.Root) || FamilyBoundary.UnderRoot(item.Root, rootValue)))))
                    {
                        item.Root = rootValue;
                        result = true;
                    }
                }
            }
            return result;
        }
        internal bool SetProfileFullscreenOptimizations(string profileId, bool on)
        {
            return SetProfileOverride(profileId, "GameDisableFullscreenOptimizationsV1", on ? "1" : "0");
        }
        public bool AddGameExecutable(string name, string executablePath)
        {
            string error;
            return AddGameExecutableCore(name, executablePath, null, out error);
        }
        private bool StageGameExecutable(string name, string executablePath, string preferredRoot, List<GameProfile> next, HashSet<string> nextIgnore, out string error, bool manuallySelected = false)
        {
            GameProfile familyOwner;
            return StageGameExecutable(name, executablePath, preferredRoot, next, nextIgnore, out error, manuallySelected, false, out familyOwner);
        }
        // 同一个安装目录里的程序算同一个游戏 游戏库里只留一张卡 已在库里时不新建 familyOwner 带回已有的那张
        // allowSameFamily 是用户在提示里选了仍然单独添加
        private bool StageGameExecutable(string name, string executablePath, string preferredRoot, List<GameProfile> next, HashSet<string> nextIgnore, out string error,
            bool manuallySelected, bool allowSameFamily, out GameProfile familyOwner)
        {
            familyOwner = null;
            string executablePath2;
            string suggestedName;
            if (!GameExecutableResolver.TryResolve(executablePath, out executablePath2, out error, out suggestedName))
            {
                return false;
            }
            string item = StripExe(Path.GetFileName(executablePath2));
            string name2 = DisplayName(executablePath2, string.IsNullOrWhiteSpace(name) ? suggestedName : name);
            string rootValue = StagedLibraryRoot(executablePath2, preferredRoot);
            foreach (GameProfile item2 in next)
            {
                if (string.Equals(item2.ExecutablePath, executablePath2, StringComparison.OrdinalIgnoreCase))
                {
                    return manuallySelected && item2.RecordSource(executablePath2, true);
                }
                if (string.IsNullOrEmpty(item2.ExecutablePath) && item2.Entries.Contains(item))
                {
                    item2.ExecutablePath = executablePath2;
                    item2.Root = rootValue;
                    // 用户改过的名字保留 只有还是默认名或进程名时才换成程序自己的名字
                    if (NameIsDefault(item2.Name, item)) item2.Name = name2;
                    item2.RecordSource(executablePath2, manuallySelected);
                    nextIgnore.Remove(executablePath2);
                    return true;
                }
            }
            if (!allowSameFamily)
            {
                familyOwner = FamilyOwner(next, executablePath2, rootValue);
                if (familyOwner != null)
                {
                    error = string.Format(Lang.Text("「{0}」已在游戏库里，和这个程序在同一个安装目录，是同一个游戏。", "\"{0}\" is already in the library and shares this program's install folder, so it is the same game."), familyOwner.Name);
                    return false;
                }
            }
            GameProfile gameProfile = GameProfileStore.NewProfile(name2, rootValue, executablePath2);
            gameProfile.RecordSource(executablePath2, manuallySelected);
            gameProfile.Entries.Clear();
            gameProfile.Entries.Add(item);
            next.Add(gameProfile);
            nextIgnore.Remove(executablePath2);
            return true;
        }
        internal static bool NameIsDefault(string name, string entry)
        {
            if (string.IsNullOrWhiteSpace(name) || string.Equals(name.Trim(), "Game", StringComparison.OrdinalIgnoreCase)) return true;
            return !string.IsNullOrEmpty(entry) && string.Equals(StripExe(name.Trim()), entry, StringComparison.OrdinalIgnoreCase);
        }

        // 同一个游戏家族 新程序在已有卡片记录的安装目录里 或者已有卡片的程序在新程序的安装目录里 或者两者安装目录相同
        // 安装目录为空的卡片不参与判断 宁可漏判也不误拦
        internal static GameProfile FamilyOwner(IList<GameProfile> library, string executablePath, string executableRoot)
        {
            if (library == null || string.IsNullOrEmpty(executablePath)) return null;
            foreach (GameProfile profile in library)
            {
                if (profile == null || string.IsNullOrEmpty(profile.ExecutablePath) || SameLibraryPath(profile.ExecutablePath, executablePath)) continue;
                if (SameFamily(profile.ExecutablePath, profile.Root, executablePath, executableRoot)) return profile;
            }
            return null;
        }

        internal static bool SameFamily(string firstPath, string firstRoot, string secondPath, string secondRoot)
        {
            if (string.IsNullOrEmpty(firstPath) || string.IsNullOrEmpty(secondPath)) return false;
            if (!string.IsNullOrEmpty(firstRoot) && !string.IsNullOrEmpty(secondRoot)
                && string.Equals(firstRoot.TrimEnd('\\'), secondRoot.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) return true;
            return FamilyBoundary.UnderRoot(secondPath, firstRoot) || FamilyBoundary.UnderRoot(firstPath, secondRoot);
        }

        // 游戏库里已经重复的卡片 按家族分组 只返回两张及以上的组 保持游戏库原来的顺序
        internal static List<List<GameProfile>> DuplicateFamilies(IList<GameProfile> library)
        {
            var groups = new List<List<GameProfile>>();
            if (library == null) return groups;
            var parent = new int[library.Count];
            for (int i = 0; i < parent.Length; i++) parent[i] = i;
            Func<int, int> find = null;
            find = delegate(int x) { while (parent[x] != x) { parent[x] = parent[parent[x]]; x = parent[x]; } return x; };
            for (int i = 0; i < library.Count; i++)
                for (int j = i + 1; j < library.Count; j++)
                {
                    GameProfile a = library[i], b = library[j];
                    if (a == null || b == null || string.IsNullOrEmpty(a.ExecutablePath) || string.IsNullOrEmpty(b.ExecutablePath)) continue;
                    if (SameLibraryPath(a.ExecutablePath, b.ExecutablePath) || SameFamily(a.ExecutablePath, a.Root, b.ExecutablePath, b.Root))
                    {
                        int ra = find(i), rb = find(j);
                        if (ra != rb) parent[rb] = ra;
                    }
                }
            var byRoot = new Dictionary<int, List<GameProfile>>();
            for (int i = 0; i < library.Count; i++)
            {
                if (library[i] == null) continue;
                int r = find(i);
                List<GameProfile> group;
                if (!byRoot.TryGetValue(r, out group)) { group = new List<GameProfile>(); byRoot[r] = group; groups.Add(group); }
                group.Add(library[i]);
            }
            groups.RemoveAll(g => g.Count < 2);
            return groups;
        }

        internal List<List<GameProfile>> DuplicateFamilies()
        {
            return DuplicateFamilies(GetProfiles());
        }

        // 指定的目录包住 exe 时沿用 否则按 exe 推断安装目录
        private static string StagedLibraryRoot(string executablePath, string preferredRoot)
        {
            string rootValue = null;
            if (!string.IsNullOrEmpty(preferredRoot))
            {
                string gameRoot = NormalizeGameRoot(preferredRoot);
                if (gameRoot != null && FamilyBoundary.UnderRoot(executablePath, gameRoot))
                {
                    rootValue = gameRoot;
                }
            }
            if (rootValue == null)
            {
                rootValue = NormalizeGameRoot(GameScan.InferGameRoot(executablePath));
            }
            return ResolveLibraryInstallRoot(executablePath, rootValue);
        }
        // 原卡片换登记的 exe 编号 名称 封面和逐游戏设置都保留 来源记为手工选择 渲染观测按新文件重新确认
        internal ProfileExecutableChange SetProfileExecutable(string profileId, string selectedPath, out string error)
        {
            string executablePath;
            if (!GameExecutableResolver.TryResolve(selectedPath, out executablePath, out error))
            {
                return ProfileExecutableChange.InvalidExecutable;
            }
            string name;
            string previousPath;
            lock (sync)
            {
                if (stopping || ProfileStoreSaveFailed || !EnsureLibraryReadyLocked())
                {
                    return ProfileExecutableChange.SaveFailed;
                }
                GameProfile current = FindProfileLocked(profileId);
                if (current == null)
                {
                    return ProfileExecutableChange.NotFound;
                }
                if (SameLibraryPath(current.ExecutablePath, executablePath))
                {
                    return ProfileExecutableChange.Unchanged;
                }
                if (RendererPathClaimedLocked(current, executablePath))
                {
                    return ProfileExecutableChange.Duplicate;
                }
                previousPath = current.ExecutablePath;
                GameProfile next = current.Clone();
                next.ExecutablePath = executablePath;
                next.Root = StagedLibraryRoot(executablePath, current.Root);
                next.RecordSource(executablePath, true);
                next.Entries.Clear();
                next.Entries.Add(StripExe(Path.GetFileName(executablePath)));
                int index = profiles.IndexOf(current);
                List<GameProfile> list = new List<GameProfile>(profiles);
                list[index] = next;
                if (!SaveProfileSnapshotLocked(list))
                {
                    return ProfileExecutableChange.SaveFailed;
                }
                profiles[index] = next;
                PublishGameProcessNames();
                // 同一安装目录里的旧入口多半是启动器 记成入口 让识别能从它交接到新登记的渲染程序
                RendererObservationStore store = rendererObservations;
                if (store != null && !string.IsNullOrEmpty(previousPath) && next.Root != null && FamilyBoundary.UnderRoot(previousPath, next.Root))
                    store.MarkEntryOnly(profileId, previousPath, executablePath);
                ForgetRendererObservation(profileId);
                InvalidateStandbyCleanerWork();
                if ((activeDetection != null && activeDetection.Profile != null && string.Equals(activeDetection.Profile.Id, profileId, StringComparison.OrdinalIgnoreCase))
                    || (sessionPolicy != null && string.Equals(sessionPolicy.ProfileId, profileId, StringComparison.OrdinalIgnoreCase)))
                {
                    panicReq = true;
                }
                name = next.Name;
            }
            Logger.Success(() => Logger.Format("游戏库登记程序已更换：{0}；{1} → {2}", "Game library executable changed: {0}; {1} -> {2}", name, previousPath ?? "-", executablePath));
            KickLibraryChanged();
            ExeLaunchSettings.Sync(true, -1L);
            SyncFrameGeneration();
            return ProfileExecutableChange.Changed;
        }
        private bool PersistLibraryLocked()
        {
            return SaveProfilesLocked();
        }
        private void RaiseLibraryChanged()
        {
            SyncFrameCaptureReservation();
            NotifyCorePlacementChanged();
        }
        internal void NotifyCorePlacementChanged()
        {
            Action libraryChanged = this.LibraryChanged;
            if (libraryChanged != null)
            {
                try
                {
                    libraryChanged();
                }
                catch
                {
                }
            }
        }
        private void KickLibraryChanged()
        {
            ExeLaunchSettings.Invalidate();
            ClearFamilyDiscovery();
            InvalidateRendererHandoff();
            InvalidateFamilyPolicy();
            RequestFullGameDetection();
            RequestPolicyApply("KickLibraryChanged");
            RaiseLibraryChanged();
        }
        public bool AddGameFile(string selectedPath, out string error)
        {
            string executablePath;
            if (!GameExecutableResolver.TryResolve(selectedPath, out executablePath, out error))
            {
                return false;
            }
            if (!AddGameExecutable(null, executablePath))
            {
                error = Lang.T("t.gamemodelibrary.1");
                return false;
            }
            error = null;
            return true;
        }
        public bool SetProfileForceTrigger(string profileId, bool on)
        {
            bool profileChanged = false;
            bool activeProfileChanged = false;
            string name = null;
            lock (sync)
            {
                if (stopping)
                {
                    return false;
                }
                foreach (GameProfile profile in profiles)
                {
                    if (string.Equals(profile.Id, profileId, StringComparison.OrdinalIgnoreCase))
                    {
                        if (on && string.IsNullOrEmpty(profile.ExecutablePath))
                        {
                            return false;
                        }
                        if (profile.ForceTrigger != on)
                        {
                            profile.ForceTrigger = on;
                            name = profile.Name;
                            profileChanged = true;
                            if (!PersistLibraryLocked())
                            {
                                profile.ForceTrigger = !on;
                                return false;
                            }
                            break;
                        }
                        break;
                    }
                }
                if (profileChanged && !on)
                {
                    activeProfileChanged = activeDetection != null && activeDetection.Profile != null && string.Equals(activeDetection.Profile.Id, profileId, StringComparison.OrdinalIgnoreCase);
                }
            }
            if (!profileChanged)
            {
                return true;
            }
            if (activeProfileChanged)
            {
                panicReq = true;
            }
            Logger.Success(() => (on ? Lang.T("log.gamemodelibrary.5") : Lang.T("log.gamemodelibrary.6")) + name + (on ? Lang.T("log.gamemodelibrary.7") : Lang.T("log.gamemodelibrary.8")));
            KickLibraryChanged();
            return true;
        }
        private GameProfile FindProfileLocked(string profileId)
        {
            foreach (GameProfile profile in profiles)
            {
                if (string.Equals(profile.Id, profileId, StringComparison.OrdinalIgnoreCase))
                {
                    return profile;
                }
            }
            // 台架的临时档案不在游戏库里 识别和本局调优按档案号找回它
            if (benchProfile != null && string.Equals(benchProfile.Id, profileId, StringComparison.OrdinalIgnoreCase)) return benchProfile;
            return null;
        }
        public bool SetProfileOverride(string profileId, string key, string value)
        {
            if (key == "GameFamilyBackground")
            {
                string canonicalResult = PolicyCatalog.Canonical(key, value);
                if (canonicalResult != null)
                {
                    return SetProfileFamilySuppression(profileId, canonicalResult == "1");
                }
                return false;
            }
            bool setProfileOverrideSucceeded = false;
            lock (sync)
            {
                if (stopping)
                {
                    return false;
                }
                if (key == "PerformancePreset" && ModeSwitchLockedLocked())
                {
                    return false;
                }
                if (key == "GmStandbyCleanerV2" && PolicyCatalog.Canonical(key, value) == "1" && !standbyCleanerOptionsValid)
                {
                    return false;
                }
                GameProfile gameProfile = FindProfileLocked(profileId);
                if (gameProfile != null)
                {
                    if (key == "GmAutoCoresV2")
                    {
                        GameProfile draft = gameProfile.Clone();
                        if (!PolicyResolver.SetOverride(draft, key, value) || ValidateCriticalPreference(draft) != null) return false;
                    }
                    string value2 = null;
                    bool hasOverride = key != null && gameProfile.Overrides.TryGetValue(key, out value2);
                    InvalidateOverrideWorkLocked(key);
                    setProfileOverrideSucceeded = PolicyResolver.SetOverride(gameProfile, key, value);
                    if (setProfileOverrideSucceeded && !SaveProfilesLocked())
                    {
                        if (hasOverride)
                        {
                            gameProfile.Overrides[key] = value2;
                        }
                        else
                        {
                            gameProfile.Overrides.Remove(key);
                        }
                        setProfileOverrideSucceeded = false;
                    }
                    if (setProfileOverrideSucceeded && key == PolicyCatalog.KeyGameScheduling
                        && PolicyCatalog.Canonical(key, value) == "0" && activeDetection != null
                        && activeDetection.Profile != null && activeDetection.Profile.Id == profileId)
                    {
                        DisableSessionCriticalPreferenceLocked(profileId);
                        RevokeCriticalThreadIntent(Logger.Text("当前游戏调度关闭", "game scheduling turned off for the current game"));
                    }
                }
            }
            if (setProfileOverrideSucceeded)
            {
                if (key == ThreadBoostSelection.Key || key == PolicyCatalog.KeyGameScheduling) SyncFrameCaptureReservation();
                NotifyOverridePolicyChanged(key, PolicyCatalog.Canonical(key, value) == "1");
                if (key == AntiCheatSuppressionPolicy.Key) NotifyAntiCheatSession();
            }
            return setProfileOverrideSucceeded;
        }
        public int ClearProfileOverrides(string profileId)
        {
            int clearProfileOverridesResult = 0;
            string name = null;
            bool hadServiceOverride = false;
            bool hadMemoryOverride = false;
            lock (familyPolicyGate)
            {
                lock (sync)
                {
                    if (stopping)
                    {
                        return 0;
                    }
                    GameProfile gameProfile = FindProfileLocked(profileId);
                    if (gameProfile != null && gameProfile.Overrides.Count > 0 && !ProfileStoreSaveFailed)
                    {
                        hadMemoryOverride = gameProfile.Overrides.ContainsKey("GmStandbyCleanerV2");
                        foreach (string key in gameProfile.Overrides.Keys)
                        {
                            InvalidateOverrideWorkLocked(key);
                        }
                        GameProfile gameProfile2 = gameProfile.Clone();
                        clearProfileOverridesResult = PolicyResolver.ClearAllOverrides(gameProfile2);
                        List<GameProfile> list = new List<GameProfile>(profiles);
                        int index = profiles.IndexOf(gameProfile);
                        list[index] = gameProfile2;
                        if (!SaveProfileSnapshotLocked(list))
                        {
                            return 0;
                        }
                        profiles[index] = gameProfile2;
                        DisableSessionCriticalPreferenceLocked(profileId);
                        hadServiceOverride = gameProfile.Overrides.ContainsKey("GmPauseServices");
                        name = gameProfile.Name;
                        InvalidateFamilyPolicy();
                    }
                }
            }
            if (clearProfileOverridesResult > 0)
            {
                SyncFrameGeneration();
                NotifyOverridePolicyChanged("GameDisableFullscreenOptimizationsV1", false);
                NotifyOverridePolicyChanged(PolicyCatalog.KeyGameControlFlowGuard, false);
                NotifyOverridePolicyChanged("GameNvRebarV1", false);
                NotifyOverridePolicyChanged(PolicyCatalog.KeyGameLowLatency, false);
                if (hadServiceOverride)
                {
                    PauseServicesPolicyChanged(pauseServicesOn);
                }
                if (hadMemoryOverride)
                {
                    StandbyCleanerPolicyChanged(standbyCleanerOn);
                }
                if (!hadServiceOverride && !hadMemoryOverride)
                {
                    RequestPolicyApply("ClearProfileOverrides");
                }
                RaiseLibraryChanged();
            }
            if (name != null)
            {
                Logger.Success(() => Lang.T("log.gamemodelibrary.9") + name + Lang.T("log.gamemodelibrary.10") + clearProfileOverridesResult + Lang.T("log.gamemodelibrary.11"));
            }
            return clearProfileOverridesResult;
        }
        internal bool RestoreProfileCheckpoint(string profileId, IDictionary<string, string> targetOverrides, bool targetForceTrigger, out string failure)
        {
            failure = null;
            if (string.IsNullOrEmpty(profileId))
            {
                failure = "Missing profile id";
                return false;
            }
            Dictionary<string, string> desired = new Dictionary<string, string>(StringComparer.Ordinal);
            if (targetOverrides != null)
            {
                foreach (KeyValuePair<string, string> pair in targetOverrides)
                {
                    if (!string.IsNullOrEmpty(pair.Key) && pair.Value != null)
                    {
                        desired[pair.Key] = pair.Value;
                    }
                }
            }
            bool changed = false;
            bool forceChanged = false;
            bool forceDisabledWhileActive = false;
            bool hadServiceOverride = false;
            bool hadMemoryOverride = false;
            bool clearCriticalSession = false;
            HashSet<string> affectedKeys = new HashSet<string>(StringComparer.Ordinal);
            Dictionary<string, string> restoredBoolStates = new Dictionary<string, string>(StringComparer.Ordinal);
            string profileName = null;
            lock (familyPolicyGate)
            {
                lock (sync)
                {
                    if (stopping || ProfileStoreSaveFailed)
                    {
                        failure = stopping ? "GameMode is stopping" : "Profile store save failed";
                        return false;
                    }
                    GameProfile current = FindProfileLocked(profileId);
                    if (current == null || current.Transient)
                    {
                        failure = "Game profile not found";
                        return false;
                    }
                    profileName = current.Name;
                    GameProfile next = current.Clone();
                    foreach (string key in current.Overrides.Keys)
                    {
                        string nextVal;
                        if (!desired.TryGetValue(key, out nextVal) || !string.Equals(current.Overrides[key], nextVal, StringComparison.Ordinal))
                        {
                            affectedKeys.Add(key);
                            changed = true;
                        }
                    }
                    foreach (string key in desired.Keys)
                    {
                        string curVal;
                        if (!current.Overrides.TryGetValue(key, out curVal) || !string.Equals(curVal, desired[key], StringComparison.Ordinal))
                        {
                            affectedKeys.Add(key);
                            changed = true;
                        }
                    }
                    next.Overrides.Clear();
                    foreach (KeyValuePair<string, string> pair in desired)
                    {
                        next.Overrides[pair.Key] = pair.Value;
                    }
                    string validationConflict = ValidateCriticalPreference(next);
                    if (validationConflict != null)
                    {
                        failure = validationConflict;
                        return false;
                    }
                    if (next.ForceTrigger != targetForceTrigger)
                    {
                        if (targetForceTrigger && string.IsNullOrEmpty(next.ExecutablePath))
                        {
                            failure = "Missing executable for force trigger";
                            return false;
                        }
                        next.ForceTrigger = targetForceTrigger;
                        forceChanged = true;
                    }
                    if (changed)
                    {
                        foreach (string key in affectedKeys)
                        {
                            InvalidateOverrideWorkLocked(key);
                            string val;
                            restoredBoolStates[key] = next.Overrides.TryGetValue(key, out val) ? val : PolicyResolver.RawGlobalValue(key);
                        }
                        List<GameProfile> list = new List<GameProfile>(profiles);
                        int index = profiles.IndexOf(current);
                        if (index < 0)
                        {
                            failure = "Game profile not found in library";
                            return false;
                        }
                        list[index] = next;
                        bool committed = forceChanged ? SaveProfileSnapshotAndLibraryLocked(list) : SaveProfileSnapshotLocked(list);
                        if (!committed)
                        {
                            failure = "Saving profile checkpoint failed";
                            return false;
                        }
                        profiles[index] = next;
                        if (affectedKeys.Contains(PolicyCatalog.KeyGameScheduling) && PolicyResolver.For(next).GameSchedulingOn == false)
                        {
                            clearCriticalSession = true;
                        }
                        hadServiceOverride = affectedKeys.Contains("GmPauseServices");
                        hadMemoryOverride = affectedKeys.Contains("GmStandbyCleanerV2");
                        InvalidateFamilyPolicy();
                    }
                    if (forceChanged && !targetForceTrigger)
                    {
                        forceDisabledWhileActive = activeDetection != null && activeDetection.Profile != null
                            && string.Equals(activeDetection.Profile.Id, profileId, StringComparison.OrdinalIgnoreCase);
                    }
                }
            }
            if (forceChanged && !changed)
            {
                if (!SetProfileForceTrigger(profileId, targetForceTrigger))
                {
                    failure = "Saving force trigger failed";
                    return false;
                }
            }
            if (!changed)
            {
                return true;
            }
            if (clearCriticalSession)
            {
                lock (sync)
                {
                    DisableSessionCriticalPreferenceLocked(profileId);
                }
                RevokeCriticalThreadIntent(Logger.Text("检查点恢复游戏设置", "checkpoint restored game setting"));
            }
            if (forceDisabledWhileActive)
            {
                panicReq = true;
            }
            SyncFrameGeneration();
            SyncFrameCaptureReservation();
            foreach (KeyValuePair<string, string> pair in restoredBoolStates)
            {
                NotifyOverridePolicyChanged(pair.Key, PolicyCatalog.Canonical(pair.Key, pair.Value) == "1");
            }
            if (affectedKeys.Contains(AntiCheatSuppressionPolicy.Key)) NotifyAntiCheatSession();
            if (hadServiceOverride) PauseServicesPolicyChanged(pauseServicesOn);
            if (hadMemoryOverride) StandbyCleanerPolicyChanged(standbyCleanerOn);
            if (!hadServiceOverride && !hadMemoryOverride) RequestPolicyApply("RestoreProfileCheckpoint");
            RaiseLibraryChanged();
            return true;
        }
        private bool SaveProfileSnapshotAndLibraryLocked(List<GameProfile> next)
        {
            if (!SaveProfileSnapshotLocked(next))
            {
                return false;
            }
            if (!PersistLibraryLocked())
            {
                return false;
            }
            return true;
        }
        public bool RenameProfile(string profileId, string name)
        {
            string nameValue = (name ?? "").Trim();
            if (nameValue.Length == 0)
            {
                return false;
            }
            string nameValue2 = null;
            lock (sync)
            {
                if (stopping)
                {
                    return false;
                }
                GameProfile gameProfile = FindProfileLocked(profileId);
                if (gameProfile == null)
                {
                    return false;
                }
                if (string.Equals(gameProfile.Name, nameValue, StringComparison.Ordinal))
                {
                    return true;
                }
                nameValue2 = gameProfile.Name;
                gameProfile.Name = nameValue;
                if (!SaveProfilesLocked())
                {
                    gameProfile.Name = nameValue2;
                    return false;
                }
            }
            Logger.Success(() => Lang.T("log.gamemodelibrary.14") + nameValue2 + Lang.T("log.gamemodelibrary.15") + nameValue + Lang.T("log.gamemodelibrary.16"));
            RaiseLibraryChanged();
            return true;
        }
        public void RemoveProfile(string profileId)
        {
            lock (sync)
            {
                if (stopping || ProfileStoreSaveFailed || !EnsureLibraryReadyLocked())
                {
                    return;
                }
                HashSet<string> hashSet = new HashSet<string>(autoAddIgnore, StringComparer.OrdinalIgnoreCase);
                foreach (GameProfile profile in profiles)
                {
                    if (string.Equals(profile.Id, profileId, StringComparison.OrdinalIgnoreCase))
                    {
                        if (!string.IsNullOrEmpty(profile.ExecutablePath))
                        {
                            hashSet.Add(profile.ExecutablePath);
                        }
                    }
                }
                List<GameProfile> list = GetProfiles();
                if (list.RemoveAll((GameProfile p) => string.Equals(p.Id, profileId, StringComparison.OrdinalIgnoreCase)) == 0 || !CommitLibraryLocked(list, hashSet))
                {
                    return;
                }
                ModeLockGame.ClearForProfileLocked(profileId);
                ExeLaunchSettings.Invalidate();
                InvalidateStandbyCleanerWork();
                ClearFamilyDiscovery();
                ForgetRendererObservation(profileId);
                if ((activeDetection != null && activeDetection.Profile != null && string.Equals(activeDetection.Profile.Id, profileId, StringComparison.OrdinalIgnoreCase)) || (sessionPolicy != null && string.Equals(sessionPolicy.ProfileId, profileId, StringComparison.OrdinalIgnoreCase)))
                {
                    panicReq = true;
                }
                InvalidateRendererHandoff();
            }
            ExeLaunchSettings.Sync(true, -1L);
            RequestFullGameDetection();
            RequestPolicyApply("RemoveProfile");
            SyncFrameGeneration();
            RaiseLibraryChanged();
        }
        private bool SaveWhite(IList<WhitelistRule> rules)
        {
            lock (sync)
            {
                if (stopping)
                {
                    return false;
                }
                try
                {
                    List<string> list = new List<string>();
                    list.Add(Lang.T("t.gamemodelibrary.23"));
                    list.Add(Lang.T("t.gamemodelibrary.24"));
                    list.Add(Lang.T("t.gamemodelibrary.25"));
                    list.Add(WhitelistRule.Header);
                    if (rules != null)
                    {
                        foreach (WhitelistRule rule in rules)
                        {
                            list.Add(rule.Serialize());
                        }
                    }
                    list.Add(BuildWhitelistFooter(rules));
                    return AtomicFile.WriteLines(whitePath, list.ToArray(), Lang.T("nav.white"));
                }
                catch (Exception error)
                {
                    Logger.LogFailure(Lang.T("log.gamemodelibrary.26"), error);
                    return false;
                }
            }
        }
        public List<GameProfile> GetProfiles()
        {
            lock (sync)
            {
                return CloneProfilesLocked();
            }
        }
        private List<GameProfile> CloneProfilesLocked()
        {
            var copy = new List<GameProfile>(profiles.Count);
            foreach (GameProfile profile in profiles) copy.Add(profile.Clone());
            return copy;
        }

        // 只供识别循环读取 档案写入都在 sync 下提交 读者可以继续用手上的旧副本
        private List<GameProfile> detectionProfiles;
        private List<GameProfile> DetectionProfilesLocked()
        {
            return detectionProfiles ?? (detectionProfiles = AppendBenchProfileLocked(CloneProfilesLocked()));
        }
        private bool SaveProfilesLocked()
        {
            return SaveProfileSnapshotLocked(profiles);
        }
        private bool SaveProfileSnapshotLocked(IList<GameProfile> next, Func<bool> canCommit = null)
        {
            bool persistenceFailed;
            return SaveProfileSnapshotLocked(next, out persistenceFailed, canCommit);
        }
        private bool SaveProfileSnapshotLocked(IList<GameProfile> next, out bool persistenceFailed, Func<bool> canCommit = null)
        {
            persistenceFailed = false;
            if (stopping || ProfileStoreSaveFailed || !EnsureLibraryReadyLocked())
            {
                return false;
            }
            if (profileStore.Save(next, () => !stopping && (canCommit == null || canCommit())))
            {
                detectionProfiles = null;
                return true;
            }
            persistenceFailed = !profileStore.SaveCanceled && (profileStore.RetryableSaveFailure || profileStore.SaveFailed);
            SignalProfileStoreSaveFailure(profileStore.RetryableSaveFailure);
            return false;
        }
        private void SignalProfileStoreSaveFailure(bool retryableProfileSave = false)
        {
            if (ProfileStoreSaveFailed) FrameGenerationService.Request(null, 0, 0);
            if (((retryableProfileSave || profileStore.SaveCanceled) && !profileStore.SaveFailed) || Interlocked.Exchange(ref profileSaveFailureSignaled, 1) != 0)
            {
                return;
            }
            InvalidateStandbyCleanerWork();
            InvalidateRendererHandoff();
            Action profileStoreSaveFailure = this.ProfileStoreSaveFailure;
            if (profileStoreSaveFailure == null)
            {
                return;
            }
            try
            {
                profileStoreSaveFailure();
            }
            catch
            {
            }
        }
        public List<string> LibraryExecutablePaths()
        {
            List<string> list = new List<string>();
            lock (sync)
            {
                foreach (GameProfile profile in profiles)
                {
                    if (!string.IsNullOrEmpty(profile.ExecutablePath))
                    {
                        list.Add(profile.ExecutablePath);
                    }
                }
                return list;
            }
        }
        internal static bool SameReportedProfile(string sessionProfileId, string detectedProfileId)
        {
            if (!string.IsNullOrEmpty(sessionProfileId) && !string.IsNullOrEmpty(detectedProfileId))
            {
                return string.Equals(sessionProfileId, detectedProfileId, StringComparison.OrdinalIgnoreCase);
            }
            return false;
        }
        private bool AddWhiteRuleNoSave(WhitelistRule rule)
        {
            if (rule == null || !whiteRuleKeys.Add(rule.Key))
            {
                return false;
            }
            whiteRules.Add(rule);
            whiteRevision++;
            if (RuleProtectsFamily(rule))
            {
                Interlocked.Exchange(ref whiteHasFamilyRules, 1);
            }
            return true;
        }
    }

    internal enum ProfileExecutableChange { Changed, Unchanged, NotFound, InvalidExecutable, Duplicate, SaveFailed }
}
