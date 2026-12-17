using System;
using System.Collections.Generic;
using System.IO;

namespace PaviseApp
{
    internal sealed class GameFamilyHistory
    {
        private struct Identity : IEquatable<Identity>
        {
            internal int Session;

            internal int Pid;

            internal long Creation;

            internal Identity(int session, int pid, long creation)
            {
                Session = session;
                Pid = pid;
                Creation = creation;
            }

            public bool Equals(Identity other)
            {
                if (Session == other.Session && Pid == other.Pid)
                {
                    return Creation == other.Creation;
                }
                return false;
            }

            public override bool Equals(object value)
            {
                if (value is Identity)
                {
                    return Equals((Identity)value);
                }
                return false;
            }

            public override int GetHashCode()
            {
                return (((Session * 397) ^ Pid) * 397) ^ Creation.GetHashCode();
            }
        }

        private sealed class Node
        {
            internal readonly Identity Key;

            internal readonly string Path;
            internal readonly string Name;

            internal int ParentPid;

            internal Identity Parent;

            internal bool HasParent;

            internal bool ParentConflicted;

            internal bool Poisoned;

            internal bool UnmatchedPath;

            internal long KeepUntilMs;

            internal Node(Identity key, string name, string path, int parentPid)
            {
                Key = key;
                Name = name;
                Path = path;
                ParentPid = parentPid;
            }
        }

        // 仅在本次建证据期间复用祖先链和路径判定 不延长历史节点或证据的有效期
        private sealed class CaptureAncestorIndex
        {
            private readonly Node[] indexedNodes;
            private readonly int[] ancestors, offsets;
            private readonly byte[] lengths, pathMatches;

            private CaptureAncestorIndex(Dictionary<Identity, Node> history, Dictionary<int, Node> live)
            {
                indexedNodes = new Node[history.Count];
                history.Values.CopyTo(indexedNodes, 0);
                var positions = new Dictionary<Node, int>(indexedNodes.Length);
                for (int index = 0; index < indexedNodes.Length; index++) positions.Add(indexedNodes[index], index);
                offsets = new int[live.Count];
                lengths = new byte[live.Count];
                pathMatches = new byte[indexedNodes.Length];
                int liveIndex = 0, ancestorCount = 0;
                foreach (Node origin in live.Values)
                {
                    offsets[liveIndex] = ancestorCount;
                    Node current = origin;
                    for (int depth = 0; depth <= MaxAncestorDepth; depth++)
                    {
                        lengths[liveIndex]++; ancestorCount++;
                        if (current.Poisoned || !current.HasParent || !history.TryGetValue(current.Parent, out current)) break;
                    }
                    liveIndex++;
                }
                ancestors = new int[ancestorCount];
                liveIndex = 0;
                foreach (Node origin in live.Values)
                {
                    Node current = origin;
                    for (int depth = 0; depth < lengths[liveIndex]; depth++)
                    {
                        ancestors[offsets[liveIndex] + depth] = positions[current];
                        if (depth + 1 < lengths[liveIndex]) current = history[current.Parent];
                    }
                    liveIndex++;
                }
            }

            internal static CaptureAncestorIndex Create(Dictionary<Identity, Node> history, Dictionary<int, Node> live, int profileCount)
            {
                // 小库和浅家族沿用直接路径 只在多配置 深链足够多时支付本轮索引成本
                if (profileCount < 16 || live.Count < 32) return null;
                int deep = 0;
                foreach (Node node in live.Values)
                {
                    Node parent;
                    if (node.HasParent && history.TryGetValue(node.Parent, out parent) && !parent.Poisoned
                        && parent.HasParent && history.ContainsKey(parent.Parent) && ++deep * 4 >= live.Count)
                        return new CaptureAncestorIndex(history, live);
                }
                return null;
            }

            internal void BeginProfile() { Array.Clear(pathMatches, 0, pathMatches.Length); }
            internal int Length(int liveIndex) { return lengths[liveIndex]; }
            internal Node At(int liveIndex, int depth, out int nodeIndex)
            {
                nodeIndex = ancestors[offsets[liveIndex] + depth];
                return indexedNodes[nodeIndex];
            }
            internal bool Owns(int nodeIndex, GameFamilyProfileKey profile, string rootPrefix)
            {
                byte found = pathMatches[nodeIndex];
                if (found == 0) pathMatches[nodeIndex] = found = profile.Owns(indexedNodes[nodeIndex].Path, rootPrefix) ? (byte)2 : (byte)1;
                return found == 2;
            }
        }

        internal const int MaxNodes = 4096;

        internal const int MaxAncestorDepth = 24;

        internal const int PendingEventRetentionMs = 5000;

        private const int MaxMemberships = 16384;

        private const int MaxMembershipChecks = 1048576;

        private readonly object gate = new object();

        private readonly Dictionary<Identity, Node> nodes = new Dictionary<Identity, Node>();

        private readonly Dictionary<int, Identity> lastLive = new Dictionary<int, Identity>();

        private int session = -1;

        private long lastNowMs = -1L;

        private struct CaptureRow
        {
            internal int Pid, Parent, Session;
            internal long Creation;
            internal string Name, Path;

            internal bool Matches(ProcEntry row)
            {
                return row != null && Pid == row.Pid && Parent == row.ParentPid && Session == row.Session
                    && Creation == row.Creation && Name == row.Name && Path == row.Path;
            }
        }

        private CaptureRow[] capturedRows;
        private GameFamilyProfileKey[] capturedProfiles;
        private GameFamilyEvidence capturedEvidence;
        private GameFamilyProfileKey[] pathProfiles;
        private string[] rootPrefixes;

        private static bool SameProfileKeys(GameFamilyProfileKey[] keys, IList<GameProfile> profiles)
        {
            if (keys == null || keys.Length != profiles.Count) return false;
            for (int i = 0; i < profiles.Count; i++)
                if (profiles[i] == null || !keys[i].Equals(new GameFamilyProfileKey(profiles[i]))) return false;
            return true;
        }

        private bool SameCapture(ProcessSnapshot snapshot, IList<GameProfile> profiles)
        {
            if (capturedEvidence == null || snapshot.Count != capturedRows.Length || profiles.Count != capturedProfiles.Length) return false;
            for (int i = 0; i < snapshot.Count; i++)
                if (!capturedRows[i].Matches(snapshot.Entries[i])) return false;
            return SameProfileKeys(capturedProfiles, profiles);
        }

        private void RememberCapture(ProcessSnapshot snapshot, IList<GameProfile> profiles, GameFamilyEvidence evidence)
        {
            if (nodes.Count != lastLive.Count) return;
            if (capturedRows == null || capturedRows.Length != snapshot.Count) capturedRows = new CaptureRow[snapshot.Count];
            for (int i = 0; i < snapshot.Count; i++)
            {
                ProcEntry row = snapshot.Entries[i];
                if (row == null) return;
                capturedRows[i] = new CaptureRow { Pid = row.Pid, Parent = row.ParentPid, Session = row.Session,
                    Creation = row.Creation, Name = row.Name, Path = row.Path };
            }
            if (capturedProfiles == null || capturedProfiles.Length != profiles.Count) capturedProfiles = new GameFamilyProfileKey[profiles.Count];
            for (int i = 0; i < profiles.Count; i++)
            {
                if (profiles[i] == null) return;
                capturedProfiles[i] = new GameFamilyProfileKey(profiles[i]);
            }
            capturedEvidence = evidence;
        }

        internal int RetainedNodeCount
        {
            get
            {
                lock (gate)
                {
                    return nodes.Count;
                }
            }
        }

        internal void Clear()
        {
            lock (gate)
            {
                ClearLocked();
                session = -1;
                lastNowMs = -1L;
            }
        }

        internal GameFamilyEvidence Capture(ProcessSnapshot snapshot, IList<GameProfile> profiles, int ownerSession, long nowMs)
        {
            lock (gate)
            {
                if (!SetContext(ownerSession, nowMs) || snapshot == null)
                {
                    return GameFamilyEvidence.Empty;
                }
                if (profiles == null || profiles.Count == 0 || snapshot.Count > 4096 || profiles.Count > 4096)
                {
                    ClearLocked();
                    return GameFamilyEvidence.Empty;
                }
                if (SameCapture(snapshot, profiles))
                {
                    long until = KeepUntil(nowMs);
                    foreach (Node node in nodes.Values) node.KeepUntilMs = until;
                    return capturedEvidence;
                }
                capturedEvidence = null;
                HashSet<int> hashSet = new HashSet<int>();
                Dictionary<int, ProcEntry> dictionary = new Dictionary<int, ProcEntry>(snapshot.Count);
                ProcEntry[] entries = snapshot.Entries;
                foreach (ProcEntry procEntry in entries)
                {
                    if (procEntry != null && procEntry.Pid > 4)
                    {
                        if (dictionary.ContainsKey(procEntry.Pid))
                        {
                            hashSet.Add(procEntry.Pid);
                        }
                        else
                        {
                            dictionary.Add(procEntry.Pid, procEntry);
                        }
                    }
                }
                PoisonPids(hashSet);
                lastLive.Clear();
                foreach (ProcEntry value3 in dictionary.Values)
                {
                    if (!hashSet.Contains(value3.Pid) && Usable(value3.Session, value3.Pid, value3.Creation, value3.Name, value3.Path, ownerSession))
                    {
                        lastLive[value3.Pid] = new Identity(value3.Session, value3.Pid, value3.Creation);
                    }
                }
                Prune(nowMs);
                Dictionary<int, Node> dictionary2 = new Dictionary<int, Node>(lastLive.Count);
                foreach (ProcEntry value4 in dictionary.Values)
                {
                    if (lastLive.ContainsKey(value4.Pid))
                    {
                        Node node;
                        if (!Observe(new Identity(value4.Session, value4.Pid, value4.Creation), value4.Name, value4.Path, value4.ParentPid, nowMs, out node))
                        {
                            ClearLocked();
                            return GameFamilyEvidence.Empty;
                        }
                        if (node != null && !node.Poisoned)
                        {
                            dictionary2.Add(value4.Pid, node);
                        }
                    }
                }
                foreach (Node value5 in dictionary2.Values)
                {
                    Node value;
                    ProcEntry value2;
                    if (value5.ParentPid <= 4 || hashSet.Contains(value5.ParentPid))
                    {
                        if (hashSet.Contains(value5.ParentPid))
                        {
                            BreakParent(value5);
                        }
                    }
                    else if (dictionary2.TryGetValue(value5.ParentPid, out value))
                    {
                        if (value.Key.Creation < value5.Key.Creation)
                        {
                            Link(value5, value.Key);
                        }
                    }
                    else if (value5.HasParent && dictionary.TryGetValue(value5.ParentPid, out value2) && value2.Session == ownerSession && value2.Creation > 0 && value2.Creation <= value5.Key.Creation && value2.Creation != value5.Parent.Creation)
                    {
                        BreakParent(value5);
                    }
                }
                Prune(nowMs);
                GameFamilyEvidence evidence = BuildEvidence(profiles, dictionary2);
                RememberCapture(snapshot, profiles, evidence);
                return evidence;
            }
        }

        internal void ObserveEvents(ProcessChangeBatch batch, int ownerSession, long nowMs)
        {
            lock (gate)
            {
                if (!SetContext(ownerSession, nowMs) || batch == null)
                {
                    return;
                }
                capturedEvidence = null;
                if (batch.Overflowed || batch.Changes.Length > 4096)
                {
                    ClearLocked();
                    return;
                }
                Prune(nowMs);
                Dictionary<int, ProcessChange> dictionary = new Dictionary<int, ProcessChange>();
                HashSet<int> hashSet = new HashSet<int>();
                ProcessChange[] changes = batch.Changes;
                foreach (ProcessChange processChange in changes)
                {
                    if (processChange != null && processChange.Kind == ProcessChangeKind.Started && processChange.Pid > 4)
                    {
                        if (dictionary.ContainsKey(processChange.Pid))
                        {
                            hashSet.Add(processChange.Pid);
                        }
                        else
                        {
                            dictionary.Add(processChange.Pid, processChange);
                        }
                    }
                }
                PoisonPids(hashSet);
                Dictionary<int, Node> dictionary2 = new Dictionary<int, Node>();
                foreach (ProcessChange value4 in dictionary.Values)
                {
                    if (!hashSet.Contains(value4.Pid) && Usable(value4.Session, value4.Pid, value4.Creation, value4.Name, value4.Path, ownerSession))
                    {
                        Node node;
                        if (!Observe(new Identity(value4.Session, value4.Pid, value4.Creation), value4.Name, value4.Path, value4.ParentPid, nowMs, out node))
                        {
                            ClearLocked();
                            return;
                        }
                        if (node != null && !node.Poisoned)
                        {
                            dictionary2.Add(value4.Pid, node);
                        }
                    }
                }
                foreach (KeyValuePair<int, Node> item in dictionary2)
                {
                    Node value = item.Value;
                    ProcessChange processChange2 = dictionary[item.Key];
                    if (value.ParentPid <= 4 || hashSet.Contains(value.ParentPid))
                    {
                        if (hashSet.Contains(value.ParentPid))
                        {
                            BreakParent(value);
                        }
                        continue;
                    }
                    Node value2;
                    dictionary2.TryGetValue(value.ParentPid, out value2);
                    if (processChange2.ParentCreation > 0)
                    {
                        Identity identity = new Identity(ownerSession, value.ParentPid, processChange2.ParentCreation);
                        bool olderParent = value2 != null && value2.Key.Creation <= value.Key.Creation && !value2.Key.Equals(identity);
                        Identity value3;
                        if (olderParent | (lastLive.TryGetValue(value.ParentPid, out value3) && value3.Creation <= value.Key.Creation && !value3.Equals(identity)))
                        {
                            BreakParent(value);
                        }
                        else
                        {
                            Link(value, identity);
                        }
                    }
                    else if (processChange2.ParentCreation == 0 && value2 != null)
                    {
                        Link(value, value2.Key);
                    }
                }
                Prune(nowMs);
            }
        }

        private bool SetContext(int ownerSession, long nowMs)
        {
            if (ownerSession < 0 || nowMs < 0)
            {
                ClearLocked();
                session = -1;
                lastNowMs = -1L;
                return false;
            }
            if (ownerSession != session || lastNowMs > nowMs)
            {
                ClearLocked();
            }
            session = ownerSession;
            lastNowMs = nowMs;
            return true;
        }

        private void ClearLocked()
        {
            capturedEvidence = null;
            capturedRows = null;
            capturedProfiles = null;
            pathProfiles = null;
            rootPrefixes = null;
            nodes.Clear();
            lastLive.Clear();
        }

        private static long KeepUntil(long nowMs)
        {
            return nowMs > long.MaxValue - PendingEventRetentionMs ? long.MaxValue : nowMs + PendingEventRetentionMs;
        }

        private bool Observe(Identity key, string name, string path, int parentPid, long nowMs, out Node node)
        {
            if (nodes.TryGetValue(key, out node))
            {
                if (!string.Equals(node.Path, path, StringComparison.OrdinalIgnoreCase) || (node.ParentPid > 0 && parentPid > 0 && node.ParentPid != parentPid))
                {
                    node.Poisoned = true;
                }
                else if (node.ParentPid <= 0 && parentPid > 0)
                {
                    node.ParentPid = parentPid;
                }
            }
            else
            {
                if (nodes.Count >= 4096)
                {
                    node = null;
                    return false;
                }
                node = new Node(key, name, path, parentPid);
                nodes.Add(key, node);
            }
            node.KeepUntilMs = KeepUntil(nowMs);
            return true;
        }

        private void PoisonPids(HashSet<int> ambiguous)
        {
            if (ambiguous.Count == 0)
            {
                return;
            }
            foreach (Node value in nodes.Values)
            {
                if (ambiguous.Contains(value.Key.Pid))
                {
                    value.Poisoned = true;
                }
            }
        }

        private static void Link(Node child, Identity parent)
        {
            if (!child.ParentConflicted && parent.Session == child.Key.Session && parent.Pid > 4 && parent.Pid == child.ParentPid && parent.Pid != child.Key.Pid && parent.Creation > 0 && parent.Creation < child.Key.Creation)
            {
                if (child.HasParent && !child.Parent.Equals(parent))
                {
                    BreakParent(child);
                    return;
                }
                child.Parent = parent;
                child.HasParent = true;
            }
        }

        private static void BreakParent(Node child)
        {
            child.HasParent = false;
            child.ParentConflicted = true;
        }

        private void Prune(long nowMs)
        {
            // 保留期内的每个节点都会被 KeepChain 自身保留。没有过期节点时无需重建祖先集合。
            bool expired = false;
            foreach (Node node in nodes.Values)
            {
                if (node.KeepUntilMs < nowMs) { expired = true; break; }
            }
            if (!expired) return;
            HashSet<Identity> hashSet = new HashSet<Identity>();
            foreach (Identity value in lastLive.Values)
            {
                KeepChain(value, hashSet);
            }
            foreach (Node value2 in nodes.Values)
            {
                if (value2.KeepUntilMs >= nowMs)
                {
                    KeepChain(value2.Key, hashSet);
                }
            }
            List<Identity> list = new List<Identity>();
            foreach (Identity key in nodes.Keys)
            {
                if (!hashSet.Contains(key))
                {
                    list.Add(key);
                }
            }
            foreach (Identity item in list)
            {
                nodes.Remove(item);
            }
        }

        private void KeepChain(Identity key, HashSet<Identity> keep)
        {
            for (int i = 0; i <= 24; i++)
            {
                Node value;
                if (!nodes.TryGetValue(key, out value))
                {
                    break;
                }
                keep.Add(key);
                if (!value.HasParent)
                {
                    break;
                }
                key = value.Parent;
            }
        }

        private bool ReuseUnmatchedPaths(IList<GameProfile> configured)
        {
            if (SameProfileKeys(pathProfiles, configured)) return true;
            pathProfiles = null;
            rootPrefixes = null;
            if (configured.Count < 2) return false;
            var keys = new GameFamilyProfileKey[configured.Count];
            var unique = new HashSet<GameFamilyProfileKey>();
            for (int i = 0; i < configured.Count; i++)
            {
                if (configured[i] == null || string.IsNullOrEmpty(configured[i].Id)) return false;
                keys[i] = new GameFamilyProfileKey(configured[i]);
                if (!unique.Add(keys[i])) return false;
            }
            // 只复用已验证的配置目录。库、顺序或身份变化时与路径判定一起失效。
            var prefixes = new string[keys.Length];
            for (int i = 0; i < keys.Length; i++) prefixes[i] = keys[i].CreateRootPrefix();
            foreach (Node node in nodes.Values) node.UnmatchedPath = false;
            rootPrefixes = prefixes;
            pathProfiles = keys;
            return false;
        }

        private int UnmatchedChainLength(Node current)
        {
            for (int length = 1; ; length++)
            {
                if (current.Poisoned || !current.UnmatchedPath) return 0;
                if (length == MaxAncestorDepth + 1 || !current.HasParent
                    || !nodes.TryGetValue(current.Parent, out current)) return length;
            }
        }

        private GameFamilyEvidence BuildEvidence(IList<GameProfile> configured, Dictionary<int, Node> live)
        {
            int evidenceValue = 0;
            if (ReuseUnmatchedPaths(configured))
            {
                var pending = new Dictionary<int, Node>();
                foreach (var process in live)
                {
                    int length = UnmatchedChainLength(process.Value);
                    if (length == 0) pending.Add(process.Key, process.Value);
                    else
                    {
                        evidenceValue += length * configured.Count;
                        if (evidenceValue > MaxMembershipChecks) return GameFamilyEvidence.Empty;
                    }
                }
                if (pending.Count == 0) return GameFamilyEvidence.Empty;
                live = pending;
            }
            Dictionary<GameFamilyProfileKey, Dictionary<int, GameFamilyEvidence.Member>> dictionary = new Dictionary<GameFamilyProfileKey, Dictionary<int, GameFamilyEvidence.Member>>();
            CaptureAncestorIndex ancestors = CaptureAncestorIndex.Create(nodes, live, configured.Count);
            int evidenceValue2 = 0;
            for (int profileIndex = 0; profileIndex < configured.Count; profileIndex++)
            {
                GameProfile item = configured[profileIndex];
                if (item == null || string.IsNullOrEmpty(item.Id))
                {
                    continue;
                }
                // pathProfiles 只在整组键都唯一时建立，未通过检查的库仍按原顺序处理重复项。
                GameFamilyProfileKey key = pathProfiles == null ? new GameFamilyProfileKey(item) : pathProfiles[profileIndex];
                if (pathProfiles == null && dictionary.ContainsKey(key))
                {
                    continue;
                }
                string rootPrefix = rootPrefixes == null ? key.CreateRootPrefix() : rootPrefixes[profileIndex];
                Dictionary<int, GameFamilyEvidence.Member> membersForProfile = null;
                if (ancestors != null) ancestors.BeginProfile();
                int liveIndex = 0;
                foreach (Node value2 in live.Values)
                {
                    Node value = value2;
                    for (int i = 0; i <= 24; i++)
                    {
                        int nodeIndex = -1;
                        if (ancestors != null) value = ancestors.At(liveIndex, i, out nodeIndex);
                        // 缓存只减少重复计算 重复祖先和被污染节点仍逐项占用原逻辑预算
                        if (++evidenceValue > 1048576)
                        {
                            return GameFamilyEvidence.Empty;
                        }
                        if (value.Poisoned)
                        {
                            break;
                        }
                        if (ancestors == null ? key.Owns(value.Path, rootPrefix) : ancestors.Owns(nodeIndex, key, rootPrefix))
                        {
                            if (++evidenceValue2 > 16384)
                            {
                                return GameFamilyEvidence.Empty;
                            }
                            if (membersForProfile == null) membersForProfile = new Dictionary<int, GameFamilyEvidence.Member>();
                            membersForProfile.Add(value2.Key.Pid, new GameFamilyEvidence.Member(value2.Key.Creation, value2.Path, LaunchedByEntry(value2, item.ExecutablePath)));
                            break;
                        }
                        if (ancestors != null ? i + 1 >= ancestors.Length(liveIndex)
                            : !value.HasParent || !nodes.TryGetValue(value.Parent, out value))
                        {
                            break;
                        }
                    }
                    liveIndex++;
                }
                if (membersForProfile != null)
                {
                    dictionary.Add(key, membersForProfile);
                }
            }
            if (pathProfiles != null)
            {
                foreach (Node node in live.Values) node.UnmatchedPath = true;
                foreach (var members in dictionary.Values)
                    foreach (int pid in members.Keys) live[pid].UnmatchedPath = false;
            }
            if (dictionary.Count != 0)
            {
                return new GameFamilyEvidence(dictionary);
            }
            return GameFamilyEvidence.Empty;
        }

        // 不占成员额度 工作量受成员上限乘深度上限约束
        private bool LaunchedByEntry(Node origin, string entryPath)
        {
            if (string.IsNullOrEmpty(entryPath) || string.Equals(origin.Path, entryPath, StringComparison.OrdinalIgnoreCase)) return false;
            Node current = origin;
            for (int depth = 0; depth < MaxAncestorDepth; depth++)
            {
                if (current.Poisoned || !current.HasParent || !nodes.TryGetValue(current.Parent, out current) || current.Poisoned) return false;
                if (string.Equals(current.Path, entryPath, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        private bool Usable(int sessionId, int pid, long creation, string name, string path, int ownerSession)
        {
            if (sessionId != ownerSession || creation <= 0) return false;
            // 已验证节点只复用相同映像字符串的判断 父子关系和身份冲突仍在每轮 Observe 核对
            Node known;
            if (nodes.TryGetValue(new Identity(sessionId, pid, creation), out known)
                && string.Equals(known.Name, name, StringComparison.Ordinal)
                && string.Equals(known.Path, path, StringComparison.Ordinal)) return true;
            return ImageIdentityUsable(name, path);
        }

        private static bool ImageIdentityUsable(string name, string path)
        {
            if (!string.IsNullOrEmpty(name) && CanonicalPath(path) && string.Equals(name, Path.GetFileNameWithoutExtension(path), StringComparison.OrdinalIgnoreCase))
            {
                return !GameSessionDetector.ElectionVetoed(name, path);
            }
            return false;
        }

        internal static bool CanonicalPath(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                return false;
            }
            try
            {
                string pathRoot = Path.GetPathRoot(path);
                return Path.IsPathRooted(path) && !string.IsNullOrEmpty(pathRoot) && pathRoot.EndsWith("\\", StringComparison.Ordinal) && !string.IsNullOrEmpty(Path.GetFileName(path)) && string.Equals(Path.GetFullPath(path), path, StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                return false;
            }
        }
    }
}
