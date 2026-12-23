using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace PaviseApp
{
    internal static class GameSessionDetector
    {
        private delegate bool EnumWindowsCallback(IntPtr window, IntPtr state);

        internal struct NativeRect
        {
            public int Left;

            public int Top;

            public int Right;

            public int Bottom;
        }

        private struct NativePoint
        {
            public int X;

            public int Y;
        }

        private struct MonitorInfo
        {
            public int Size;

            public NativeRect Monitor;

            public NativeRect Work;

            public uint Flags;
        }

        internal const int FullscreenCoveragePercent = 97;

        private const long VisibleCacheTtlTicks = 15000000L;

        private const uint GwOwner = 4u;

        private const int GwlStyle = -16;

        private const int GwlExStyle = -20;

        private const uint WsExToolWindow = 128u;

        private const int WsCaption = 12582912;

        private const uint DwmwaCloaked = 14u;

        private const uint MonitorDefaultToNearest = 2u;

        private static readonly string WindowsRootPrefix = CaptureWindowsRootPrefix();
        private static readonly string HostImage = typeof(GameSessionDetector).Assembly.Location;

        private static readonly object visibleCacheSync = new object();

        private static HashSet<int> visibleCacheAll;

        private static HashSet<int> visibleCacheShown;

        private static long visibleCacheAllTicks;

        private static long visibleCacheShownTicks;

        private static string CaptureWindowsRootPrefix()
        {
            try
            {
                string folderPath = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
                return string.IsNullOrEmpty(folderPath) ? null : (folderPath.TrimEnd('\\') + "\\");
            }
            catch
            {
                return null;
            }
        }

        public static GameDetection Detect(Process[] all, IList<GameProfile> profiles)
        {
            bool armed;
            return Detect(all, profiles, out armed);
        }

        public static GameDetection Detect(Process[] all, IList<GameProfile> profiles, out bool armed)
        {
            armed = false;
            int sessionId;
            try
            {
                using (Process process = Process.GetCurrentProcess())
                {
                    sessionId = process.SessionId;
                }
            }
            catch
            {
                return null;
            }
            return Detect(all, profiles, sessionId, out armed);
        }

        public static GameDetection Detect(Process[] all, IList<GameProfile> profiles, int ownerSession)
        {
            bool armed;
            return Detect(all, profiles, ownerSession, out armed);
        }

        public static GameDetection Detect(Process[] all, IList<GameProfile> profiles, int ownerSession, out bool armed)
        {
            string armedProfile;
            GameDetection result = Detect(all, profiles, ownerSession, out armedProfile);
            armed = armedProfile != null;
            return result;
        }

        public static GameDetection Detect(Process[] all, IList<GameProfile> profiles, int ownerSession, out string armedProfile)
        {
            armedProfile = null;
            if (all == null || profiles == null || profiles.Count == 0 || ownerSession < 0)
            {
                return null;
            }
            List<GameProcessSnapshot> list = new List<GameProcessSnapshot>();
            foreach (Process process in all)
            {
                try
                {
                    GameProcessSnapshot identity;
                    if (TryCaptureProcessIdentity(process.Id, ownerSession, out identity) && !AntiCheatCatalog.IsAntiCheatProcess(identity.Name, identity.Path))
                    {
                        list.Add(identity);
                    }
                }
                catch
                {
                }
            }
            string armedVia;
            return DetectSnapshot(list, profiles, out armedProfile, out armedVia, null,
                list.Count == 0 ? null : CaptureWindowEvidence());
        }

        public static GameDetection Detect(ProcessSnapshot processes, IList<GameProfile> profiles, int ownerSession, out string armedProfile)
        {
            string armedVia;
            return Detect(processes, profiles, ownerSession, out armedProfile, out armedVia);
        }

        public static GameDetection Detect(ProcessSnapshot processes, IList<GameProfile> profiles, int ownerSession, out string armedProfile, out string armedVia, GameFamilyEvidence familyEvidence = null)
        {
            armedProfile = null;
            armedVia = null;
            if (processes == null || profiles == null || profiles.Count == 0 || ownerSession < 0)
            {
                return null;
            }
            List<GameProcessSnapshot> list = new List<GameProcessSnapshot>();
            ProcEntry[] entries = processes.Entries;
            foreach (ProcEntry entry in entries)
            {
                GameProcessSnapshot identity;
                if (TryCaptureProcessIdentity(entry, ownerSession, out identity) && !AntiCheatCatalog.IsAntiCheatProcess(identity.Name, identity.Path))
                {
                    list.Add(identity);
                }
            }
            return DetectSnapshot(list, profiles, out armedProfile, out armedVia, familyEvidence,
                list.Count == 0 ? null : CaptureWindowEvidence());
        }

        internal static bool TryCaptureProcessIdentity(ProcEntry entry, int ownerSession, out GameProcessSnapshot identity)
        {
            identity = null;
            if (entry == null || entry.Pid <= 0 || ownerSession < 0)
            {
                return false;
            }
            if (entry.Creation <= 0 || entry.Session != ownerSession)
            {
                return false;
            }
            string imageNameFromVerifiedPathResult = ImageNameFromVerifiedPath(entry.Path);
            if (string.IsNullOrEmpty(imageNameFromVerifiedPathResult))
            {
                return false;
            }
            identity = new GameProcessSnapshot
            {
                Pid = entry.Pid,
                ParentPid = entry.ParentPid,
                Creation = entry.Creation,
                Name = imageNameFromVerifiedPathResult,
                Path = entry.Path
            };
            return true;
        }

        internal static GameDetection CaptureForegroundCandidate(ProcessSnapshot processes, int ownerSession, GameProfile profile, GameDetection incumbent)
        {
            if (profile == null)
            {
                return null;
            }
            return CaptureForegroundCandidate(processes, ownerSession, new GameProfile[1] { profile }, incumbent);
        }

        internal static GameDetection CaptureForegroundCandidate(ProcessSnapshot processes, int ownerSession, IList<GameProfile> profiles, GameDetection incumbent, GameFamilyEvidence familyEvidence = null, GameDetectionIndex index = null)
        {
            if (processes == null || ownerSession < 0 || profiles == null || profiles.Count == 0)
            {
                return null;
            }
            bool indexed = index != null && index.Matches(processes, profiles, ownerSession, familyEvidence);
            if (indexed && index.Candidates.Count == 0) return null;
            int foregroundPidResult = ForegroundPid();
            if (foregroundPidResult <= 0)
            {
                return null;
            }
            ProcEntry entry = processes.Find(foregroundPidResult);
            GameProcessSnapshot identity;
            if (!TryCaptureProcessIdentity(entry, ownerSession, out identity) || SameRendererIdentity(incumbent, identity))
            {
                return null;
            }
            if (!CandidateIdentityUsable(identity) || AntiCheatCatalog.IsAntiCheatProcess(identity.Name, identity.Path))
            {
                return null;
            }
            if (ElectionVetoed(identity.Name, identity.Path))
            {
                return null;
            }
            int pid;
            bool fullscreen;
            if (!TryCaptureCandidateWindow(out pid, out fullscreen) || pid != foregroundPidResult)
            {
                return null;
            }
            if (processes.ByPid.Count != processes.Count)
            {
                return null;
            }
            GameDetection gameDetection;
            if (indexed)
            {
                identity.Foreground = identity.Visible = true;
                identity.FullscreenLike = fullscreen;
                gameDetection = ElectIndexedForeground(index.ByPid, identity, index.Candidates, incumbent, familyEvidence);
            }
            else
            {
                List<GameProcessSnapshot> list = new List<GameProcessSnapshot>();
                foreach (ProcEntry entry2 in processes.Entries)
                {
                    GameProcessSnapshot identity2;
                    if (TryCaptureProcessIdentity(entry2, ownerSession, out identity2))
                    {
                        identity2.Foreground = identity2.Pid == foregroundPidResult;
                        identity2.Visible = identity2.Foreground;
                        identity2.FullscreenLike = identity2.Foreground && fullscreen;
                        list.Add(identity2);
                    }
                }
                gameDetection = FindForegroundCandidateSnapshot(list, profiles, incumbent, familyEvidence);
            }
            if (gameDetection == null)
            {
                return null;
            }
            GameProcessSnapshot identity3;
            if (!TryCaptureProcessIdentity(gameDetection.RendererPid, ownerSession, out identity3) || identity3.Creation != gameDetection.RendererCreation || !SamePath(identity3.Path, gameDetection.RendererPath) || !string.Equals(identity3.Name, gameDetection.RendererName, StringComparison.OrdinalIgnoreCase) || ForegroundPid() != gameDetection.RendererPid)
            {
                return null;
            }
            return gameDetection;
        }

        internal static GameDetection FindForegroundCandidateSnapshot(IList<GameProcessSnapshot> snapshot, GameProfile profile, GameDetection incumbent, GameFamilyEvidence familyEvidence = null)
        {
            if (profile == null)
            {
                return null;
            }
            Dictionary<int, GameProcessSnapshot> byPid;
            GameProcessSnapshot foreground;
            if (!TryIndexForegroundCandidate(snapshot, out byPid, out foreground) || SameRendererIdentity(incumbent, foreground))
            {
                return null;
            }
            return FindForegroundCandidateInProfile(byPid, foreground, profile, familyEvidence, incumbent);
        }

        internal static GameDetection FindForegroundCandidateSnapshot(IList<GameProcessSnapshot> snapshot, IList<GameProfile> profiles, GameDetection incumbent, GameFamilyEvidence familyEvidence = null)
        {
            if (profiles == null || profiles.Count == 0)
            {
                return null;
            }
            Dictionary<int, GameProcessSnapshot> byPid;
            GameProcessSnapshot foreground;
            if (!TryIndexForegroundCandidate(snapshot, out byPid, out foreground) || SameRendererIdentity(incumbent, foreground))
            {
                return null;
            }
            return ElectIndexedForeground(byPid, foreground, profiles, incumbent, familyEvidence);
        }

        private static GameDetection ElectIndexedForeground(Dictionary<int, GameProcessSnapshot> byPid, GameProcessSnapshot foreground,
            IList<GameProfile> profiles, GameDetection incumbent, GameFamilyEvidence familyEvidence)
        {
            GameDetection gameDetection = null;
            bool hasAmbiguousOwner = false;
            foreach (GameProfile profile in profiles)
            {
                if (profile == null)
                {
                    continue;
                }
                GameDetection gameDetection2 = FindForegroundCandidateInProfile(byPid, foreground, profile, familyEvidence, incumbent);
                if (gameDetection2 != null)
                {
                    int compareCandidateOwnershipResult = CompareCandidateOwnership(gameDetection2, gameDetection);
                    if (compareCandidateOwnershipResult > 0)
                    {
                        gameDetection = gameDetection2;
                        hasAmbiguousOwner = false;
                    }
                    else if (compareCandidateOwnershipResult == 0 && !SameCandidateOwner(gameDetection2.Profile, gameDetection.Profile))
                    {
                        hasAmbiguousOwner = true;
                    }
                }
            }
            if (!hasAmbiguousOwner)
            {
                return gameDetection;
            }
            return null;
        }

        private static bool TryIndexForegroundCandidate(IList<GameProcessSnapshot> snapshot, out Dictionary<int, GameProcessSnapshot> byPid, out GameProcessSnapshot foreground)
        {
            byPid = new Dictionary<int, GameProcessSnapshot>();
            foreground = null;
            if (snapshot == null)
            {
                return false;
            }
            HashSet<int> hashSet = new HashSet<int>();
            HashSet<int> hashSet2 = new HashSet<int>();
            foreach (GameProcessSnapshot item in snapshot)
            {
                if (item != null && item.Pid > 0 && !hashSet.Add(item.Pid))
                {
                    hashSet2.Add(item.Pid);
                }
            }
            foreach (GameProcessSnapshot item2 in snapshot)
            {
                if (!CandidateIdentityUsable(item2) || hashSet2.Contains(item2.Pid) || AntiCheatCatalog.IsAntiCheatProcess(item2.Name, item2.Path))
                {
                    continue;
                }
                byPid.Add(item2.Pid, item2);
                if (item2.Foreground)
                {
                    if (foreground != null)
                    {
                        return false;
                    }
                    foreground = item2;
                }
            }
            return foreground != null;
        }

        private static GameDetection FindForegroundCandidateInProfile(Dictionary<int, GameProcessSnapshot> byPid, GameProcessSnapshot foreground, GameProfile profile, GameFamilyEvidence familyEvidence, GameDetection incumbent = null)
        {
            var membership = (familyEvidence ?? GameFamilyEvidence.Empty).ForProfile(profile);
            if (ElectionVetoed(foreground.Name, foreground.Path)
                || (!IsDirectMember(profile, foreground, membership)
                    && !HasMemberAncestor(foreground, byPid, null, profile, membership)))
            {
                return null;
            }
            bool registeredExecutable = SamePath(profile.ExecutablePath, foreground.Path);
            // 现有渲染进程仍存活时 不能仅凭全屏就提升新候选 还需 GPU 证据以排除全屏网页及 SDK 覆盖层

            bool challengesLiveRenderer = !registeredExecutable && IncumbentRendererLive(incumbent, profile, foreground, byPid);
            HashSet<int> hashSet = new HashSet<int>();
            foreach (GameProcessSnapshot value in byPid.Values)
            {
                if (IsDirectMember(profile, value, membership))
                {
                    hashSet.Add(value.Pid);
                }
            }
            GameDetection gameDetection;
            if (profile.ForceTrigger && registeredExecutable)
            {
                gameDetection = ElectForced(profile, new List<GameProcessSnapshot> { foreground });
            }
            else if (!profile.ForceTrigger)
            {
                gameDetection = ElectForeground(profile, foreground, registeredExecutable, challengesLiveRenderer);
                gameDetection.RendererLinkedToEntry = LinkedToRegisteredEntry(foreground, byPid, profile, familyEvidence);
            }
            else
            {
                gameDetection = PendingGpuConfirm(profile, foreground);
                gameDetection.RendererSafetyOnly = true;
                gameDetection.RequiresGpuConfirm = false;
                gameDetection.RendererLearnable = false;
                gameDetection.Evidence = null;
            }
            foreach (GameProcessSnapshot value2 in byPid.Values)
            {
                if (hashSet.Contains(value2.Pid) || HasMemberAncestor(value2, byPid, hashSet))
                {
                    gameDetection.FamilyPids.Add(value2.Pid);
                    gameDetection.FamilyNames.Add(value2.Name);
                }
            }
            return gameDetection;
        }

        private static bool IncumbentRendererLive(GameDetection incumbent, GameProfile profile, GameProcessSnapshot foreground,
            Dictionary<int, GameProcessSnapshot> byPid)
        {
            if (incumbent == null || incumbent.Profile == null || profile == null || string.IsNullOrEmpty(profile.Id)
                || !string.Equals(incumbent.Profile.Id, profile.Id, StringComparison.OrdinalIgnoreCase)
                || !incumbent.RendererCandidateSelected || incumbent.RendererSafetyOnly || incumbent.RequiresGpuConfirm
                || incumbent.RendererPid <= 0 || incumbent.RendererCreation <= 0 || incumbent.RendererPid == foreground.Pid)
            {
                return false;
            }
            GameProcessSnapshot live;
            return byPid.TryGetValue(incumbent.RendererPid, out live) && live.Creation == incumbent.RendererCreation
                && SamePath(live.Path, incumbent.RendererPath);
        }

        private static int CompareCandidateOwnership(GameDetection candidate, GameDetection current)
        {
            if (current == null)
            {
                return 1;
            }
            int compareToResult = candidate.RendererMatchRank.CompareTo(current.RendererMatchRank);
            if (compareToResult != 0)
            {
                return compareToResult;
            }
            if (candidate.RendererMatchRank == 1)
            {
                int length = candidate.Profile.Root.TrimEnd('\\').Length;
                int length2 = current.Profile.Root.TrimEnd('\\').Length;
                return length.CompareTo(length2);
            }
            return 0;
        }

        private static bool SameCandidateOwner(GameProfile a, GameProfile b)
        {
            if (object.ReferenceEquals(a, b))
            {
                return true;
            }
            if (a != null && b != null && !string.IsNullOrEmpty(a.Id) && string.Equals(a.Id, b.Id, StringComparison.OrdinalIgnoreCase) && a.ForceTrigger == b.ForceTrigger && string.Equals(a.Root ?? "", b.Root ?? "", StringComparison.OrdinalIgnoreCase))
            {
                return string.Equals(a.ExecutablePath ?? "", b.ExecutablePath ?? "", StringComparison.OrdinalIgnoreCase);
            }
            return false;
        }

        internal static bool CandidateIdentityUsable(GameProcessSnapshot identity)
        {
            if (identity == null || identity.Pid <= 0 || identity.Creation <= 0 || string.IsNullOrEmpty(identity.Name) || string.IsNullOrEmpty(identity.Path))
            {
                return false;
            }
            try
            {
                if (!Path.IsPathRooted(identity.Path) || !SamePath(Path.GetFullPath(identity.Path), identity.Path))
                {
                    return false;
                }
            }
            catch
            {
                return false;
            }
            return string.Equals(identity.Name, ImageNameFromVerifiedPath(identity.Path), StringComparison.OrdinalIgnoreCase);
        }

        private static bool SameRendererIdentity(GameDetection incumbent, GameProcessSnapshot identity)
        {
            if (incumbent != null && identity != null && incumbent.RendererPid == identity.Pid && incumbent.RendererCreation > 0 && incumbent.RendererCreation == identity.Creation)
            {
                return SamePath(incumbent.RendererPath, identity.Path);
            }
            return false;
        }

        private static bool TryCaptureCandidateWindow(out int pid, out bool fullscreen)
        {
            pid = 0;
            fullscreen = false;
            try
            {
                IntPtr foregroundWindow = GetForegroundWindow();
                if (foregroundWindow == IntPtr.Zero || !IsWindowVisible(foregroundWindow) || IsIconic(foregroundWindow))
                {
                    return false;
                }
                uint pid2;
                pid2 = WindowOwnerPid(foregroundWindow);
                if (pid2 == 0 || pid2 > int.MaxValue)
                {
                    return false;
                }
                pid = (int)pid2;
                NativeRect rect;
                fullscreen = GetWindowRect(foregroundWindow, out rect) && IsFullscreenLikeWindow(foregroundWindow, rect);
                return true;
            }
            catch
            {
                return false;
            }
        }

        internal static GameDetection DetectSnapshot(IList<GameProcessSnapshot> snapshot, IList<GameProfile> profiles)
        {
            bool armed;
            return DetectSnapshot(snapshot, profiles, out armed);
        }

        internal static GameDetection DetectSnapshot(IList<GameProcessSnapshot> snapshot, IList<GameProfile> profiles, out bool armed)
        {
            string armedProfile;
            GameDetection result = DetectSnapshot(snapshot, profiles, out armedProfile);
            armed = armedProfile != null;
            return result;
        }

        internal static GameDetection DetectSnapshot(IList<GameProcessSnapshot> snapshot, IList<GameProfile> profiles, out string armedProfile)
        {
            string armedVia;
            return DetectSnapshot(snapshot, profiles, out armedProfile, out armedVia);
        }

        internal static GameDetection DetectSnapshot(IList<GameProcessSnapshot> snapshot, IList<GameProfile> profiles, out string armedProfile, out string armedVia, GameFamilyEvidence familyEvidence = null)
        {
            return DetectSnapshot(snapshot, profiles, out armedProfile, out armedVia, familyEvidence, null);
        }

        private static GameDetection DetectSnapshot(IList<GameProcessSnapshot> snapshot, IList<GameProfile> profiles,
            out string armedProfile, out string armedVia, GameFamilyEvidence familyEvidence, WindowEvidence windowEvidence)
        {
            armedProfile = null;
            armedVia = null;
            if (snapshot == null || profiles == null || profiles.Count == 0)
            {
                return null;
            }
            HashSet<int> hashSet = new HashSet<int>();
            HashSet<int> hashSet2 = new HashSet<int>();
            foreach (GameProcessSnapshot item in snapshot)
            {
                if (item != null && item.Pid > 0 && !hashSet.Add(item.Pid))
                {
                    hashSet2.Add(item.Pid);
                }
            }
            Dictionary<int, GameProcessSnapshot> dictionary = new Dictionary<int, GameProcessSnapshot>();
            foreach (GameProcessSnapshot item2 in snapshot)
            {
                if (CandidateIdentityUsable(item2) && !hashSet2.Contains(item2.Pid) && !ElectionVetoed(item2.Name, item2.Path))
                {
                    dictionary[item2.Pid] = item2;
                }
            }
            return ElectSnapshot(dictionary, profiles, out armedProfile, out armedVia, familyEvidence, windowEvidence);
        }

        internal static GameDetection DetectIndexed(GameDetectionIndex index, out string armedProfile, out string armedVia)
        {
            return ElectSnapshot(index.Eligible, index.Candidates, out armedProfile, out armedVia, index.Evidence,
                index.Candidates.Count == 0 || index.Eligible.Count == 0 ? null : CaptureWindowEvidence(), index);
        }

        internal static List<GameProcessSnapshot> CollectElectionMembers(Dictionary<int, GameProcessSnapshot> byPid,
            GameProfile profile, GameFamilyEvidence.Membership membership, GameDetectionIndex index = null)
        {
            HashSet<int> ids = null;
            List<GameProcessSnapshot> members = null;
            foreach (GameProcessSnapshot identity in byPid.Values)
            {
                bool direct = index == null ? IsDirectMember(profile, identity, membership)
                    : index.OwnsPath(profile, identity.Pid) || membership.Contains(identity.Pid, identity.Creation, identity.Path);
                if (!direct) continue;
                if (members == null)
                {
                    members = new List<GameProcessSnapshot>();
                    ids = new HashSet<int>();
                }
                ids.Add(identity.Pid);
                members.Add(identity);
            }
            if (members == null) return null;
            foreach (GameProcessSnapshot identity in byPid.Values)
            {
                if (ids.Contains(identity.Pid) || !HasMemberAncestor(identity, byPid, ids)) continue;
                ids.Add(identity.Pid);
                members.Add(identity);
            }
            return members;
        }

        private static GameDetection ElectSnapshot(Dictionary<int, GameProcessSnapshot> dictionary, IList<GameProfile> profiles,
            out string armedProfile, out string armedVia, GameFamilyEvidence familyEvidence, WindowEvidence windowEvidence,
            GameDetectionIndex index = null)
        {
            armedProfile = null;
            armedVia = null;
            if (dictionary.Count == 0)
            {
                return null;
            }
            GameDetection gameDetection = null;
            foreach (GameProfile profile in profiles)
            {
                if (profile == null)
                {
                    continue;
                }
                List<GameProcessSnapshot> list = index == null
                    ? CollectElectionMembers(dictionary, profile, (familyEvidence ?? GameFamilyEvidence.Empty).ForProfile(profile))
                    : index.ElectionMembers(profile);
                if (list == null) continue;
                if (windowEvidence != null)
                {
                    foreach (GameProcessSnapshot member in list)
                        windowEvidence.Observe(member);
                }
                if (armedProfile == null)
                {
                    string armedViaResult = ArmedVia(profile, list);
                    if (armedViaResult != null)
                    {
                        armedProfile = profile.Name;
                        armedVia = armedViaResult;
                    }
                }
                GameDetection gameDetection2 = Elect(profile, list);
                if (gameDetection2 == null)
                {
                    continue;
                }
                if (!profile.ForceTrigger)
                    gameDetection2.RendererLinkedToEntry = LinkedToRegisteredEntry(dictionary[gameDetection2.RendererPid], dictionary, profile, familyEvidence);
                foreach (GameProcessSnapshot item3 in list)
                {
                    gameDetection2.FamilyNames.Add(item3.Name);
                    gameDetection2.FamilyPids.Add(item3.Pid);
                }
                if (BetterHit(gameDetection2, gameDetection))
                {
                    gameDetection = gameDetection2;
                }
            }
            return gameDetection;
        }

        internal static string ArmedVia(GameProfile profile, IList<GameProcessSnapshot> members)
        {
            if (profile == null || members == null)
            {
                return null;
            }
            List<string> list = new List<string>();
            foreach (GameProcessSnapshot member in members)
            {
                if (CandidateIdentityUsable(member) && !ElectionVetoed(member.Name, member.Path))
                {
                    // 游戏关闭后 常驻启动器及平台后代继续受保护 但不能因此维持已结束的游戏会话
                    bool selected = SamePath(profile.ExecutablePath, member.Path);
                    if (!selected && ((!member.Visible && !member.Foreground) || PlatformRuntimePolicy.RuntimePlatform(member.Name) != null))
                    {
                        continue;
                    }
                    if (!list.Contains(member.Name))
                    {
                        list.Add(member.Name);
                    }
                    if (list.Count >= 3)
                    {
                        break;
                    }
                }
            }
            if (list.Count != 0)
            {
                return string.Join(" ", list.ToArray());
            }
            return null;
        }

        internal static bool IsDirectMember(GameProfile profile, GameProcessSnapshot identity, GameFamilyEvidence.Membership membership)
        {
            return SamePath(profile.ExecutablePath, identity.Path) || profile.ContainsPath(identity.Path)
                || membership.Contains(identity.Pid, identity.Creation, identity.Path);
        }

        private static bool HasMemberAncestor(GameProcessSnapshot identity, Dictionary<int, GameProcessSnapshot> byPid,
            HashSet<int> memberPids, GameProfile profile = null, GameFamilyEvidence.Membership membership = default(GameFamilyEvidence.Membership), bool registeredOnly = false)
        {
            GameProcessSnapshot gameProcessSnapshot = identity;
            HashSet<int> equalBirthPids = null;
            int processedCount = 0;
            while (gameProcessSnapshot.ParentPid > 0 && processedCount < 24)
            {
                int parentPid = gameProcessSnapshot.ParentPid;
                GameProcessSnapshot value;
                if (parentPid == identity.Pid || !byPid.TryGetValue(parentPid, out value))
                {
                    return false;
                }
                if (gameProcessSnapshot.Creation <= 0 || value.Creation <= 0 || gameProcessSnapshot.Creation < value.Creation
                    || registeredOnly && (gameProcessSnapshot.Creation == value.Creation || ElectionVetoed(value.Name, value.Path)))
                {
                    return false;
                }
                // 每跨到更早的创建时间都不可能回到已访问节点 只有同一时刻的父子边要记 PID 防环
                if (gameProcessSnapshot.Creation == value.Creation)
                {
                    if (equalBirthPids == null) equalBirthPids = new HashSet<int>();
                    equalBirthPids.Add(gameProcessSnapshot.Pid);
                    if (!equalBirthPids.Add(parentPid)) return false;
                }
                bool member = registeredOnly ? SamePath(profile.ExecutablePath, value.Path)
                    : memberPids != null ? memberPids.Contains(parentPid)
                    : IsDirectMember(profile, value, membership);
                if (member)
                {
                    return true;
                }
                gameProcessSnapshot = value;
                processedCount++;
            }
            return false;
        }

        private static bool LinkedToRegisteredEntry(GameProcessSnapshot identity, Dictionary<int, GameProcessSnapshot> byPid,
            GameProfile profile, GameFamilyEvidence familyEvidence)
        {
            if (string.IsNullOrEmpty(profile.ExecutablePath) || SamePath(profile.ExecutablePath, identity.Path)) return false;
            // 只认进程链 家族历史保留已退出的启动器 目录内成员不凭路径算作由入口拉起
            return HasMemberAncestor(identity, byPid, null, profile, registeredOnly: true)
                || (familyEvidence != null && familyEvidence.LaunchedByEntry(profile, identity.Pid, identity.Creation, identity.Path));
        }

        private static GameDetection Elect(GameProfile profile, List<GameProcessSnapshot> members)
        {
            if (profile.ForceTrigger)
            {
                return ElectForced(profile, members);
            }
            GameProcessSnapshot foreground = null;
            foreach (GameProcessSnapshot member in members)
            {
                if (member.Foreground && !ElectionVetoed(member.Name, member.Path)
                    && (foreground == null || member.Creation > foreground.Creation))
                {
                    foreground = member;
                }
            }
            return foreground == null ? null : ElectForeground(profile, foreground, SamePath(profile.ExecutablePath, foreground.Path), false);
        }

        private static GameDetection ElectForeground(GameProfile profile, GameProcessSnapshot foreground, bool registeredExecutable, bool challengesLiveRenderer)
        {
            if (foreground.FullscreenLike && !challengesLiveRenderer)
                return Elected(profile, foreground, !registeredExecutable, Lang.T("detect.fullscreen"));
            return registeredExecutable ? Elected(profile, foreground, false, Lang.T("detect.window"))
                : PendingGpuConfirm(profile, foreground);
        }

        private static GameDetection ElectForced(GameProfile profile, List<GameProcessSnapshot> members)
        {
            GameProcessSnapshot gameProcessSnapshot = null;
            foreach (GameProcessSnapshot member in members)
            {
                if (SamePath(profile.ExecutablePath, member.Path) && (gameProcessSnapshot == null || PreferForced(member, gameProcessSnapshot)))
                {
                    gameProcessSnapshot = member;
                }
            }
            if (gameProcessSnapshot == null)
            {
                return null;
            }
            GameDetection gameDetection = new GameDetection();
            gameDetection.Profile = profile.Clone();
            gameDetection.RendererPid = gameProcessSnapshot.Pid;
            gameDetection.RendererCreation = gameProcessSnapshot.Creation;
            gameDetection.RendererName = gameProcessSnapshot.Name;
            gameDetection.RendererPath = gameProcessSnapshot.Path;
            gameDetection.RendererForeground = gameProcessSnapshot.Foreground;
            gameDetection.RendererCandidateSelected = true;
            gameDetection.RendererUserSelected = true;
            gameDetection.RendererLearnable = false;
            gameDetection.RendererMatchRank = MatchRank(profile, gameProcessSnapshot.Path);
            gameDetection.Evidence = Lang.T("detect.forced");
            return gameDetection;
        }

        private static bool PreferForced(GameProcessSnapshot candidate, GameProcessSnapshot current)
        {
            if (candidate.Foreground != current.Foreground)
            {
                return candidate.Foreground;
            }
            if (candidate.Creation != current.Creation)
            {
                return candidate.Creation < current.Creation;
            }
            return candidate.Pid < current.Pid;
        }

        internal static bool ElectionVetoed(string name, string path)
        {
            if (string.IsNullOrEmpty(name))
            {
                return true;
            }
            return IsNonGameRole(name, path);
        }

        private static GameDetection Elected(GameProfile profile, GameProcessSnapshot selected, bool learnable, string evidence)
        {
            GameDetection gameDetection = new GameDetection();
            gameDetection.Profile = profile.Clone();
            gameDetection.RendererPid = selected.Pid;
            gameDetection.RendererCreation = selected.Creation;
            gameDetection.RendererName = selected.Name;
            gameDetection.RendererPath = selected.Path;
            gameDetection.RendererForeground = selected.Foreground;
            gameDetection.RendererCandidateSelected = true;
            gameDetection.RendererUserSelected = SamePath(profile.ExecutablePath, selected.Path);
            gameDetection.RendererLearnable = learnable;
            gameDetection.RendererMatchRank = MatchRank(profile, selected.Path);
            gameDetection.Evidence = evidence;
            return gameDetection;
        }

        private static GameDetection PendingGpuConfirm(GameProfile profile, GameProcessSnapshot candidate)
        {
            GameDetection gameDetection = new GameDetection();
            gameDetection.Profile = profile.Clone();
            gameDetection.RendererPid = candidate.Pid;
            gameDetection.RendererCreation = candidate.Creation;
            gameDetection.RendererName = candidate.Name;
            gameDetection.RendererPath = candidate.Path;
            gameDetection.RendererForeground = candidate.Foreground;
            gameDetection.RendererCandidateSelected = false;
            gameDetection.RendererUserSelected = false;
            gameDetection.RendererLearnable = true;
            gameDetection.RequiresGpuConfirm = true;
            gameDetection.RendererMatchRank = MatchRank(profile, candidate.Path);
            gameDetection.Evidence = Lang.T("detect.gpu.pending");
            return gameDetection;
        }

        private static int MatchRank(GameProfile profile, string path)
        {
            if (profile == null || string.IsNullOrEmpty(path))
            {
                return 0;
            }
            if (SamePath(profile.ExecutablePath, path))
            {
                return 3;
            }
            if (!profile.ContainsPath(path))
            {
                return 0;
            }
            return 1;
        }

        private static bool BetterHit(GameDetection candidate, GameDetection current)
        {
            if (candidate == null)
            {
                return false;
            }
            if (current == null)
            {
                return true;
            }
            bool candidateConfirmed = !candidate.RequiresGpuConfirm;
            bool currentConfirmed = !current.RequiresGpuConfirm;
            if (candidateConfirmed != currentConfirmed)
            {
                return candidateConfirmed;
            }
            if (candidate.RendererForeground != current.RendererForeground)
            {
                return candidate.RendererForeground;
            }
            if (candidate.RendererPid == current.RendererPid && candidate.RendererCreation == current.RendererCreation)
            {
                if (candidate.RendererMatchRank != current.RendererMatchRank)
                {
                    return candidate.RendererMatchRank > current.RendererMatchRank;
                }
                bool candidateInProfile = candidate.Profile != null && candidate.Profile.ContainsPath(candidate.RendererPath);
                bool currentInProfile = current.Profile != null && current.Profile.ContainsPath(current.RendererPath);
                if (candidateInProfile != currentInProfile)
                {
                    return candidateInProfile;
                }
                int compareStableProfileResult = CompareStableProfile(candidate.Profile, current.Profile);
                if (compareStableProfileResult != 0)
                {
                    return compareStableProfileResult < 0;
                }
            }
            if (candidate.RendererCreation != current.RendererCreation)
            {
                return candidate.RendererCreation > current.RendererCreation;
            }
            return candidate.RendererPid < current.RendererPid;
        }

        private static int CompareStableProfile(GameProfile a, GameProfile b)
        {
            if (object.ReferenceEquals(a, b))
            {
                return 0;
            }
            if (a == null)
            {
                return 1;
            }
            if (b == null)
            {
                return -1;
            }
            string[] textEntries = new string[4] { a.Id, a.Root, a.ExecutablePath, a.Name };
            string[] textEntries2 = new string[4] { b.Id, b.Root, b.ExecutablePath, b.Name };
            for (int i = 0; i < textEntries.Length; i++)
            {
                int compareResult = string.Compare(textEntries[i] ?? "", textEntries2[i] ?? "", StringComparison.OrdinalIgnoreCase);
                if (compareResult != 0)
                {
                    return compareResult;
                }
                compareResult = string.CompareOrdinal(textEntries[i] ?? "", textEntries2[i] ?? "");
                if (compareResult != 0)
                {
                    return compareResult;
                }
            }
            return 0;
        }

        internal static bool IsPaviseHostImage(string path)
        {
            return SamePath(path, HostImage);
        }

        internal static bool IsNonGameRole(string name, string path)
        {
            string trimmed = (name ?? "").Trim();
            // Pavise 自己的进程和它启动的子进程都不是游戏
            if (IsPaviseHostImage(path))
                return true;
            if (AntiCheatCatalog.IsAntiCheatProcess(trimmed, path))
            {
                return true;
            }
            if (!string.IsNullOrEmpty(WindowsRootPrefix) && !string.IsNullOrEmpty(path) && path.StartsWith(WindowsRootPrefix, StringComparison.OrdinalIgnoreCase) && (SystemProcessCatalog.IsShellProcess(trimmed) || SystemProcessCatalog.IsCoreSystemProcess(trimmed, path, WindowsRootPrefix)))
            {
                return true;
            }
            return false;
        }

        internal static bool IsLibraryCandidate(string name, string path, string windowsRoot)
        {
            if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(path))
            {
                return false;
            }
            if (ElectionVetoed(name, path))
            {
                return false;
            }
            if (GamePerformanceTargetPolicy.KnownNonGame(name, path))
            {
                return false;
            }
            if (!string.IsNullOrEmpty(windowsRoot))
            {
                return !path.StartsWith(windowsRoot, StringComparison.OrdinalIgnoreCase);
            }
            return true;
        }

        private static bool SamePath(string a, string b)
        {
            if (!string.IsNullOrEmpty(a) && !string.IsNullOrEmpty(b))
            {
                return string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
            }
            return false;
        }

        internal static bool IsProfileEntryName(GameProfile profile, string name)
        {
            if (profile != null && !string.IsNullOrEmpty(name) && profile.Entries != null)
            {
                if (!profile.Entries.Contains(name))
                {
                    return IsFallbackEntryName(Path.GetFileNameWithoutExtension(profile.ExecutablePath), name);
                }
                return true;
            }
            return false;
        }

        internal static bool IsProfileEntryProcess(GameProfile profile, string name, string path)
        {
            if (profile == null)
            {
                return false;
            }
            if (SamePath(profile.ExecutablePath, path))
            {
                return true;
            }
            return profile.ContainsPath(path);
        }

        internal static bool IsFallbackEntryName(string fileNameWithoutExtension, string name)
        {
            if (string.IsNullOrEmpty(fileNameWithoutExtension) || fileNameWithoutExtension.Length < 3)
            {
                return false;
            }
            if (string.Equals(fileNameWithoutExtension, name, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
            if (!name.StartsWith(fileNameWithoutExtension, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
            return IsBitnessOrVersionSuffix(name.Substring(fileNameWithoutExtension.Length));
        }

        private static bool IsBitnessOrVersionSuffix(string suffix)
        {
            if (string.IsNullOrEmpty(suffix))
            {
                return false;
            }
            int isBitnessOrVersionSuffixValue = ((suffix[0] == '_' || suffix[0] == '-') ? 1 : 0);
            if (isBitnessOrVersionSuffixValue >= suffix.Length)
            {
                return false;
            }
            string substringResult = suffix.Substring(isBitnessOrVersionSuffixValue);
            bool allVersionDigits = true;
            string message = substringResult;
            foreach (char c in message)
            {
                if (!char.IsDigit(c))
                {
                    allVersionDigits = false;
                    break;
                }
            }
            if (allVersionDigits)
            {
                return true;
            }
            string toLowerInvariantResult = substringResult.ToLowerInvariant();
            if (toLowerInvariantResult == "x64" || toLowerInvariantResult == "x86")
            {
                return true;
            }
            if (toLowerInvariantResult.Length >= 2 && toLowerInvariantResult[0] == 'v')
            {
                bool allSuffixDigits = true;
                for (int j = 1; j < toLowerInvariantResult.Length; j++)
                {
                    if (!char.IsDigit(toLowerInvariantResult[j]))
                    {
                        allSuffixDigits = false;
                        break;
                    }
                }
                if (allSuffixDigits)
                {
                    return true;
                }
            }
            return false;
        }

        internal static bool TryCaptureProcessIdentity(int pid, int ownerSession, out GameProcessSnapshot identity)
        {
            identity = null;
            if (pid <= 0 || ownerSession < 0)
            {
                return false;
            }
            IntPtr intPtr = Native.OpenProcess(1052672, false, pid);
            if (intPtr == IntPtr.Zero)
            {
                return false;
            }
            try
            {
                long creation;
                long exit;
                long kernel;
                long user;
                if (!GetProcessTimes(intPtr, out creation, out exit, out kernel, out user) || creation <= 0)
                {
                    return false;
                }
                string imagePathResult = Native.ImagePath(intPtr);
                string imageNameFromVerifiedPathResult = ImageNameFromVerifiedPath(imagePathResult);
                int sessionId;
                if (string.IsNullOrEmpty(imageNameFromVerifiedPathResult) || !Native.TryGetLiveProcessSessionId(intPtr, pid, out sessionId) || sessionId != ownerSession)
                {
                    return false;
                }
                identity = new GameProcessSnapshot
                {
                    Pid = pid,
                    ParentPid = Native.ParentProcessId(intPtr),
                    Creation = creation,
                    Name = imageNameFromVerifiedPathResult,
                    Path = imagePathResult
                };
                return true;
            }
            finally
            {
                Native.CloseHandle(intPtr);
            }
        }

        internal static string ImageNameFromVerifiedPath(string imagePath)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(imagePath))
                {
                    return null;
                }
                string fileName = Path.GetFileName(imagePath.Trim());
                if (string.IsNullOrWhiteSpace(fileName))
                {
                    return null;
                }
                string fileNameWithoutExtension = Path.GetFileNameWithoutExtension(fileName);
                return string.IsNullOrWhiteSpace(fileNameWithoutExtension) ? null : fileNameWithoutExtension.Trim();
            }
            catch
            {
                return null;
            }
        }

        private static WindowEvidence CaptureWindowEvidence()
        {
            int foregroundPid = ForegroundPid();
            bool fullscreen = foregroundPid > 0 && ForegroundWindowFullscreenLike(foregroundPid);
            return new WindowEvidence(foregroundPid, fullscreen, VisibleWindowPids(false), IsLiveProcessCreation);
        }

        private sealed class WindowEvidence
        {
            private readonly int foregroundPid;
            private readonly bool fullscreen;
            private readonly HashSet<int> visible;
            private readonly Func<int, long, bool> isLive;
            private readonly HashSet<KeyValuePair<int, long>> observed = new HashSet<KeyValuePair<int, long>>();

            internal WindowEvidence(int foregroundPid, bool fullscreen, HashSet<int> visible, Func<int, long, bool> isLive)
            {
                this.foregroundPid = foregroundPid;
                this.fullscreen = fullscreen;
                this.visible = visible;
                this.isLive = isLive;
            }

            internal void Observe(GameProcessSnapshot identity)
            {
                bool foreground = identity.Pid == foregroundPid;
                bool shown = visible.Contains(identity.Pid);
                if ((foreground || shown) && !observed.Add(new KeyValuePair<int, long>(identity.Pid, identity.Creation))) return;
                identity.Foreground = identity.Visible = identity.FullscreenLike = false;
                if ((foreground || shown) && isLive(identity.Pid, identity.Creation))
                {
                    identity.Foreground = foreground;
                    identity.Visible = shown;
                    identity.FullscreenLike = foreground && fullscreen;
                }
            }
        }

        private static bool IsLiveProcessCreation(int pid, long expectedCreation)
        {
            if (pid <= 0 || expectedCreation <= 0)
            {
                return false;
            }
            IntPtr intPtr = Native.OpenProcess(1052672, false, pid);
            if (intPtr == IntPtr.Zero)
            {
                return false;
            }
            try
            {
                long creation;
                long exit;
                long kernel;
                long user;
                int sessionId;
                return GetProcessTimes(intPtr, out creation, out exit, out kernel, out user) && creation == expectedCreation && Native.TryGetLiveProcessSessionId(intPtr, pid, out sessionId);
            }
            finally
            {
                Native.CloseHandle(intPtr);
            }
        }

        internal static bool TryForegroundFullscreen(out int pid)
        {
            pid = 0;
            try
            {
                IntPtr foregroundWindow = GetForegroundWindow();
                if (foregroundWindow == IntPtr.Zero)
                {
                    return false;
                }
                uint pid2;
                pid2 = WindowOwnerPid(foregroundWindow);
                if (pid2 == 0 || pid2 > int.MaxValue)
                {
                    return false;
                }
                pid = (int)pid2;
                if (!IsWindowVisible(foregroundWindow) || IsIconic(foregroundWindow))
                {
                    return false;
                }
                NativeRect rect;
                if (!GetWindowRect(foregroundWindow, out rect))
                {
                    return false;
                }
                return IsFullscreenLikeWindow(foregroundWindow, rect);
            }
            catch
            {
                return false;
            }
        }

        internal static bool TryForegroundGameWindow(out ForegroundGameWindowSnapshot snapshot)
        {
            snapshot = null;
            try
            {
                IntPtr foregroundWindow = GetForegroundWindow();
                if (foregroundWindow == IntPtr.Zero || !IsWindowVisible(foregroundWindow) || IsIconic(foregroundWindow) || ((uint)GetWindowLong(foregroundWindow, GwlExStyle) & WsExToolWindow) != 0)
                {
                    return false;
                }
                uint pid;
                pid = WindowOwnerPid(foregroundWindow);
                if (pid == 0 || pid > int.MaxValue)
                {
                    return false;
                }
                int value;
                if (DwmGetWindowAttribute(foregroundWindow, DwmwaCloaked, out value, 4) == 0 && value != 0)
                {
                    return false;
                }
                NativeRect client;
                if (!TryGetScreenClientRect(foregroundWindow, out client))
                {
                    return false;
                }
                bool fullscreenLike = IsAutoAddFullscreenWindow(foregroundWindow, client);
                if (GetForegroundWindow() != foregroundWindow || WindowOwnerPid(foregroundWindow) != pid)
                {
                    return false;
                }
                snapshot = new ForegroundGameWindowSnapshot
                {
                    Pid = (int)pid,
                    FullscreenLike = fullscreenLike
                };
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static bool ForegroundWindowFullscreenLike(int pid)
        {
            int pid2;
            if (TryForegroundFullscreen(out pid2))
            {
                return pid2 == pid;
            }
            return false;
        }

        internal static bool IsFullscreenLikeWindow(IntPtr window, NativeRect rect)
        {
            try
            {
                int windowLong = GetWindowLong(window, GwlStyle);
                if ((windowLong & WsCaption) == WsCaption)
                {
                    return false;
                }
                IntPtr intPtr = MonitorFromWindow(window, MonitorDefaultToNearest);
                if (intPtr == IntPtr.Zero)
                {
                    return false;
                }
                MonitorInfo info = default(MonitorInfo);
                info.Size = Marshal.SizeOf(typeof(MonitorInfo));
                return GetMonitorInfo(intPtr, ref info) && RectCoversMonitor(rect, info.Monitor);
            }
            catch
            {
                return false;
            }
        }

        private static bool IsAutoAddFullscreenWindow(IntPtr window, NativeRect client)
        {
            IntPtr monitor = MonitorFromWindow(window, MonitorDefaultToNearest);
            MonitorInfo info = default(MonitorInfo);
            info.Size = Marshal.SizeOf(typeof(MonitorInfo));
            return monitor != IntPtr.Zero && GetMonitorInfo(monitor, ref info)
                && IsAutoAddFullscreenGeometry(client, info.Monitor);
        }

        private static bool TryGetScreenClientRect(IntPtr window, out NativeRect rect)
        {
            rect = default(NativeRect);
            try
            {
                NativeRect rect2;
                if (!GetClientRect(window, out rect2) || !RectHasArea(rect2))
                {
                    return false;
                }
                NativePoint nativePoint = default(NativePoint);
                nativePoint.X = rect2.Left;
                nativePoint.Y = rect2.Top;
                NativePoint point = nativePoint;
                NativePoint nativePoint2 = default(NativePoint);
                nativePoint2.X = rect2.Right;
                nativePoint2.Y = rect2.Bottom;
                NativePoint point2 = nativePoint2;
                if (!ClientToScreen(window, ref point) || !ClientToScreen(window, ref point2))
                {
                    return false;
                }
                rect = new NativeRect
                {
                    Left = point.X,
                    Top = point.Y,
                    Right = point2.X,
                    Bottom = point2.Y
                };
                return RectHasArea(rect);
            }
            catch
            {
                return false;
            }
        }

        internal static bool IsAutoAddFullscreenGeometry(NativeRect clientRect, NativeRect monitor)
        {
            // 自动入库只认客户区铺满整块显示器 最大化窗口可能只铺到任务栏或留着标题栏
            return RectHasArea(monitor) && clientRect.Left == monitor.Left && clientRect.Top == monitor.Top
                && clientRect.Right == monitor.Right && clientRect.Bottom == monitor.Bottom;
        }

        private static bool RectHasArea(NativeRect rect)
        {
            if (rect.Right > rect.Left)
            {
                return rect.Bottom > rect.Top;
            }
            return false;
        }

        internal static bool RectCoversMonitor(NativeRect rect, NativeRect monitor)
        {
            if (!RectHasArea(rect) || !RectHasArea(monitor))
            {
                return false;
            }
            double scaledValue = (double)((long)monitor.Right - (long)monitor.Left) * (double)((long)monitor.Bottom - (long)monitor.Top);
            int leftLimit = Math.Max(rect.Left, monitor.Left);
            int topLimit = Math.Max(rect.Top, monitor.Top);
            int rightLimit = Math.Min(rect.Right, monitor.Right);
            int bottomLimit = Math.Min(rect.Bottom, monitor.Bottom);
            double scaledValue2 = ((rightLimit > leftLimit && bottomLimit > topLimit) ? ((double)((long)rightLimit - (long)leftLimit) * (double)((long)bottomLimit - (long)topLimit)) : 0.0);
            return scaledValue2 * 100.0 >= scaledValue * 97.0;
        }

        internal static HashSet<int> VisibleWindowPids(bool includeMinimized)
        {
            long ticks = DateTime.UtcNow.Ticks;
            lock (visibleCacheSync)
            {
                HashSet<int> hashSet = (includeMinimized ? visibleCacheAll : visibleCacheShown);
                long visibleCacheAllTicksSnapshot = (includeMinimized ? visibleCacheAllTicks : visibleCacheShownTicks);
                if (hashSet != null && ticks >= visibleCacheAllTicksSnapshot && ticks - visibleCacheAllTicksSnapshot < VisibleCacheTtlTicks)
                {
                    return hashSet;
                }
            }
            bool succeeded;
            HashSet<int> result = VisibleWindowPids(includeMinimized, out succeeded);
            if (!succeeded)
            {
                return result;
            }
            lock (visibleCacheSync)
            {
                if (includeMinimized)
                {
                    visibleCacheAll = result;
                    visibleCacheAllTicks = ticks;
                }
                else
                {
                    visibleCacheShown = result;
                    visibleCacheShownTicks = ticks;
                }
            }
            return result;
        }

        internal static HashSet<int> VisibleWindowPids(bool includeMinimized, out bool succeeded)
        {
            HashSet<int> result = new HashSet<int>();
            succeeded = false;
            try
            {
                succeeded = EnumWindows(delegate(IntPtr window, IntPtr state)
                {
                    try
                    {
                        if (!IsWindowVisible(window) || GetWindow(window, GwOwner) != IntPtr.Zero || ((uint)GetWindowLong(window, GwlExStyle) & WsExToolWindow) != 0 || (!includeMinimized && IsIconic(window)))
                        {
                            return true;
                        }
                        int value;
                        if (DwmGetWindowAttribute(window, DwmwaCloaked, out value, 4) == 0 && value != 0)
                        {
                            return true;
                        }
                        NativeRect rect;
                        if (!GetWindowRect(window, out rect) || rect.Right <= rect.Left || rect.Bottom <= rect.Top)
                        {
                            return true;
                        }
                        uint pid;
                        pid = WindowOwnerPid(window);
                        if (pid != 0 && pid <= int.MaxValue)
                        {
                            result.Add((int)pid);
                        }
                    }
                    catch
                    {
                    }
                    return true;
                }, IntPtr.Zero);
            }
            catch
            {
            }
            return result;
        }

        internal static IntPtr FindDisplayWindow(int pid, long creation, bool foregroundOnly)
        {
            if (pid <= 4 || creation <= 0) return IntPtr.Zero;
            try
            {
                IntPtr foreground = GetForegroundWindow();
                if (DisplayWindowCurrent(foreground, pid, creation, true)) return foreground;
                if (foregroundOnly) return IntPtr.Zero;
                IntPtr found = IntPtr.Zero;
                bool complete = EnumWindows(delegate(IntPtr window, IntPtr data)
                {
                    if (!IsDisplayWindow(window, pid) || GetWindow(window, GwOwner) != IntPtr.Zero) return true;
                    // 同一渲染进程的多个可见窗口不能在失焦时猜哪一个代表游戏
                    if (found != IntPtr.Zero) return false;
                    found = window;
                    return true;
                }, IntPtr.Zero);
                return complete && DisplayWindowCurrent(found, pid, creation, false) ? found : IntPtr.Zero;
            }
            catch { return IntPtr.Zero; }
        }

        internal static bool DisplayWindowCurrent(IntPtr window, int pid, long creation, bool foregroundOnly)
        {
            try
            {
                return (!foregroundOnly || GetForegroundWindow() == window) && IsDisplayWindow(window, pid)
                    && IsLiveProcessCreation(pid, creation) && (!foregroundOnly || GetForegroundWindow() == window);
            }
            catch { return false; }
        }

        private static bool IsDisplayWindow(IntPtr window, int pid)
        {
            if (window == IntPtr.Zero || pid <= 0 || WindowOwnerPid(window) != (uint)pid
                || !IsWindowVisible(window) || IsIconic(window)
                || ((uint)GetWindowLong(window, GwlExStyle) & WsExToolWindow) != 0) return false;
            int cloaked;
            if (DwmGetWindowAttribute(window, DwmwaCloaked, out cloaked, 4) == 0 && cloaked != 0) return false;
            NativeRect rect;
            return GetWindowRect(window, out rect) && rect.Right > rect.Left && rect.Bottom > rect.Top;
        }

        internal static int ForegroundPid()
        {
            try
            {
                return (int)WindowOwnerPid(GetForegroundWindow());
            }
            catch
            {
                return -1;
            }
        }

        internal static uint WindowOwnerPid(IntPtr window)
        {
            uint frame;
            if (window == IntPtr.Zero || GetWindowThreadProcessId(window, out frame) == 0) return 0;
            if (!HasWindowClass(window, "ApplicationFrameWindow")) return frame;
            uint hosted = 0;
            EnumChildWindows(window, delegate(IntPtr child, IntPtr state)
            {
                uint owner;
                if (!HasWindowClass(child, "Windows.UI.Core.CoreWindow") || GetWindowThreadProcessId(child, out owner) == 0
                    || owner == 0 || owner == frame) return true;
                hosted = owner;
                return false;
            }, IntPtr.Zero);
            return HostedWindowOwner(frame, hosted);
        }

        internal static uint HostedWindowOwner(uint frame, uint hosted)
        {
            return hosted != 0 && hosted <= int.MaxValue ? hosted : frame;
        }

        private static bool HasWindowClass(IntPtr window, string expected)
        {
            StringBuilder name = new StringBuilder(64);
            return GetClassName(window, name, name.Capacity) > 0 && string.Equals(name.ToString(), expected, StringComparison.Ordinal);
        }

        [DllImport("user32.dll")]
        private static extern bool EnumChildWindows(IntPtr parent, EnumWindowsCallback callback, IntPtr state);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetClassName(IntPtr window, StringBuilder name, int capacity);

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        private static extern bool EnumWindows(EnumWindowsCallback callback, IntPtr state);

        [DllImport("user32.dll")]
        private static extern IntPtr GetWindow(IntPtr window, uint command);

        [DllImport("user32.dll")]
        private static extern int GetWindowLong(IntPtr window, int index);

        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr window, out NativeRect rect);

        [DllImport("user32.dll")]
        private static extern bool GetClientRect(IntPtr window, out NativeRect rect);

        [DllImport("user32.dll")]
        private static extern bool ClientToScreen(IntPtr window, ref NativePoint point);

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);

        [DllImport("user32.dll")]
        private static extern bool IsWindowVisible(IntPtr hwnd);

        [DllImport("user32.dll")]
        private static extern bool IsIconic(IntPtr hwnd);

        [DllImport("user32.dll")]
        private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);

        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GetProcessTimes(IntPtr process, out long creation, out long exit, out long kernel, out long user);

        [DllImport("dwmapi.dll")]
        private static extern int DwmGetWindowAttribute(IntPtr window, uint attribute, out int value, int size);
    }
}
