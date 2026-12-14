using System;
using System.Collections.Generic;

namespace PaviseApp
{
    internal sealed class GameDetectionIndex
    {
        private const int ReconcileMs = 120000;
        private const int MaxEntries = 4096, MaxMatches = 16384;

        private sealed class Row
        {
            private readonly int pid, parent, session;
            private readonly long creation;
            private readonly string path, name;
            internal readonly GameProcessSnapshot Identity;
            internal readonly bool Eligible;
            internal readonly List<int> Owners;

            internal Row(ProcEntry entry, int ownerSession, IList<GameProfile> profiles)
            {
                pid = entry.Pid;
                parent = entry.ParentPid;
                session = entry.Session;
                creation = entry.Creation;
                path = entry.Path;
                name = entry.Name;
                GameProcessSnapshot identity;
                if (!GameSessionDetector.TryCaptureProcessIdentity(entry, ownerSession, out identity)
                    || AntiCheatCatalog.IsAntiCheatProcess(identity.Name, identity.Path)
                    || !GameSessionDetector.CandidateIdentityUsable(identity)) return;
                Identity = identity;
                Eligible = !GameSessionDetector.ElectionVetoed(identity.Name, identity.Path);
                for (int i = 0; i < profiles.Count; i++)
                {
                    if (profiles[i] == null || !GameSessionDetector.IsDirectMember(profiles[i], identity,
                        default(GameFamilyEvidence.Membership))) continue;
                    if (Owners == null) Owners = new List<int>();
                    Owners.Add(i);
                }
            }

            internal bool Same(ProcEntry entry)
            {
                return pid == entry.Pid && creation == entry.Creation && parent == entry.ParentPid
                    && session == entry.Session && path == entry.Path && name == entry.Name;
            }
        }

        internal readonly Dictionary<int, GameProcessSnapshot> ByPid = new Dictionary<int, GameProcessSnapshot>();
        internal readonly Dictionary<int, GameProcessSnapshot> Eligible = new Dictionary<int, GameProcessSnapshot>();
        internal readonly List<GameProfile> Candidates = new List<GameProfile>();
        internal GameFamilyEvidence Evidence { get; private set; }
        private Dictionary<int, Row> rows = new Dictionary<int, Row>();
        private Row[] order;
        private GameFamilyProfileKey[] keys;
        private GameProfile[] library;
        private bool[] matched;
        private readonly Dictionary<GameProfile, List<GameProcessSnapshot>> groups =
            new Dictionary<GameProfile, List<GameProcessSnapshot>>();
        private int groupMembers;
        private ProcessSnapshot source;
        private int session;
        private long reconciledAt;

        private bool SameLibrary(IList<GameProfile> profiles)
        {
            if (library == null || profiles.Count != library.Length) return false;
            for (int i = 0; i < library.Length; i++)
                if (!ReferenceEquals(profiles[i], library[i]) || (profiles[i] != null
                    && !keys[i].Equals(new GameFamilyProfileKey(profiles[i])))) return false;
            return true;
        }

        internal bool Matches(ProcessSnapshot all, IList<GameProfile> profiles, int ownerSession, GameFamilyEvidence evidence)
        {
            return source != null && ReferenceEquals(source, all) && session == ownerSession
                && ReferenceEquals(Evidence, evidence ?? GameFamilyEvidence.Empty) && SameLibrary(profiles);
        }

        private bool SameRows(ProcessSnapshot all)
        {
            if (order.Length != all.Count) return false;
            for (int i = 0; i < order.Length; i++)
                if (!order[i].Same(all.Entries[i])) return false;
            return true;
        }

        internal List<GameProcessSnapshot> ElectionMembers(GameProfile profile)
        {
            List<GameProcessSnapshot> members;
            if (groups.TryGetValue(profile, out members)) return members;
            members = GameSessionDetector.CollectElectionMembers(Eligible, profile, Evidence.ForProfile(profile), this);
            int count = members == null ? 0 : members.Count;
            if (groupMembers + count <= MaxMatches)
            {
                groups.Add(profile, members);
                groupMembers += count;
            }
            return members;
        }

        internal bool OwnsPath(GameProfile profile, int pid)
        {
            List<int> owners = rows[pid].Owners;
            if (owners != null)
                foreach (int owner in owners)
                    if (ReferenceEquals(library[owner], profile)) return true;
            return false;
        }

        internal bool Refresh(ProcessSnapshot all, IList<GameProfile> profiles, int ownerSession,
            GameFamilyEvidence evidence, long nowMs, out bool relevantChange)
        {
            relevantChange = false;
            bool initialized = source != null;
            source = null;
            if (all == null || ownerSession < 0 || profiles == null || profiles.Count == 0
                || all.Count != all.ByPid.Count || all.Count > MaxEntries || profiles.Count > MaxEntries) return false;
            evidence = evidence ?? GameFamilyEvidence.Empty;
            bool rebuild = !initialized || session != ownerSession || nowMs < reconciledAt
                || nowMs - reconciledAt >= ReconcileMs || !SameLibrary(profiles);
            if (rebuild)
            {
                session = ownerSession;
                library = new GameProfile[profiles.Count];
                keys = new GameFamilyProfileKey[profiles.Count];
                matched = new bool[profiles.Count];
                for (int i = 0; i < profiles.Count; i++)
                {
                    library[i] = profiles[i];
                    if (profiles[i] != null) keys[i] = new GameFamilyProfileKey(profiles[i]);
                }
                relevantChange = true;
                reconciledAt = nowMs;
            }
            bool updateRows = rebuild || !SameRows(all);
            if (updateRows)
            {
                var next = new Dictionary<int, Row>(all.Count);
                if (order == null || order.Length != all.Count) order = new Row[all.Count];
                ByPid.Clear();
                Eligible.Clear();
                Array.Clear(matched, 0, matched.Length);
                int matches = 0;
                for (int i = 0; i < all.Count; i++)
                {
                    ProcEntry entry = all.Entries[i];
                    if (!ReferenceEquals(entry, all.Find(entry.Pid))) return false;
                    Row row;
                    if (rebuild || !rows.TryGetValue(entry.Pid, out row) || !row.Same(entry))
                        row = new Row(entry, ownerSession, profiles);
                    order[i] = row;
                    next.Add(entry.Pid, row);
                    if (row.Identity == null) continue;
                    ByPid.Add(entry.Pid, row.Identity);
                    if (row.Eligible) Eligible.Add(entry.Pid, row.Identity);
                    if (row.Owners == null) continue;
                    matches += row.Owners.Count;
                    if (matches > MaxMatches) return false;
                    foreach (int owner in row.Owners) matched[owner] = true;
                }
                if (!rebuild) relevantChange = ChangedOwner(rows, next) || ChangedOwner(next, rows);
                rows = next;
            }
            if (updateRows || !ReferenceEquals(evidence, Evidence))
            {
                groups.Clear();
                groupMembers = 0;
                Candidates.Clear();
                for (int i = 0; i < profiles.Count; i++)
                {
                    GameProfile profile = profiles[i];
                    if (profile == null) continue;
                    var membership = evidence.ForProfile(profile);
                    if (matched[i] || membership.HasMembers) Candidates.Add(profile);
                    if (!relevantChange && !ReferenceEquals(evidence, Evidence)
                        && !membership.SameMembers(Evidence.ForProfile(profile))) relevantChange = true;
                }
            }
            Evidence = evidence;
            source = all;
            return true;
        }

        private static bool ChangedOwner(Dictionary<int, Row> current, Dictionary<int, Row> other)
        {
            foreach (var item in current)
            {
                Row row;
                if (other.TryGetValue(item.Key, out row) && ReferenceEquals(row, item.Value)) continue;
                row = item.Value;
                for (int depth = 0; depth <= 24 && row.Identity != null; depth++)
                {
                    if (row.Owners != null) return true;
                    if (!current.TryGetValue(row.Identity.ParentPid, out row)) break;
                }
            }
            return false;
        }
    }
}
