using System;
using System.Collections.Generic;

namespace PaviseApp
{
    internal sealed class GameFamilyEvidence
    {
        internal sealed class Member
        {
            internal readonly long Creation;

            internal readonly string Path;

            // 进程链上能追到登记 exe 已退出的祖先也算 目录内成员不凭路径算作由入口拉起
            internal readonly bool LaunchedByEntry;

            internal Member(long creation, string path, bool launchedByEntry = false)
            {
                Creation = creation;
                Path = path;
                LaunchedByEntry = launchedByEntry;
            }
        }

        private readonly Dictionary<GameFamilyProfileKey, Dictionary<int, Member>> profiles;

        internal static readonly GameFamilyEvidence Empty = new GameFamilyEvidence(new Dictionary<GameFamilyProfileKey, Dictionary<int, Member>>());

        internal GameFamilyEvidence(Dictionary<GameFamilyProfileKey, Dictionary<int, Member>> source)
        {
            profiles = new Dictionary<GameFamilyProfileKey, Dictionary<int, Member>>();
            foreach (KeyValuePair<GameFamilyProfileKey, Dictionary<int, Member>> item in source)
            {
                profiles.Add(item.Key, new Dictionary<int, Member>(item.Value));
            }
        }

        internal struct Membership
        {
            private readonly Dictionary<int, Member> members;

            internal Membership(Dictionary<int, Member> members) { this.members = members; }

            internal bool HasMembers { get { return members != null && members.Count != 0; } }

            internal bool SameMembers(Membership other)
            {
                if (ReferenceEquals(members, other.members)) return true;
                if (!HasMembers || !other.HasMembers) return HasMembers == other.HasMembers;
                if (members.Count != other.members.Count) return false;
                foreach (var item in members)
                {
                    Member previous;
                    if (!other.members.TryGetValue(item.Key, out previous) || previous.Creation != item.Value.Creation
                        || previous.Path != item.Value.Path || previous.LaunchedByEntry != item.Value.LaunchedByEntry) return false;
                }
                return true;
            }

            internal bool Contains(int pid, long creation, string path)
            {
                Member member;
                return members != null && pid > 4 && creation > 0 && !string.IsNullOrEmpty(path)
                    && members.TryGetValue(pid, out member) && member.Creation == creation
                    && string.Equals(member.Path, path, StringComparison.OrdinalIgnoreCase);
            }
        }

        internal Membership ForProfile(GameProfile profile)
        {
            Dictionary<int, Member> members;
            return profile != null && !string.IsNullOrEmpty(profile.Id)
                && profiles.TryGetValue(new GameFamilyProfileKey(profile), out members)
                ? new Membership(members) : default(Membership);
        }

        internal bool Contains(GameProfile profile, int pid, long creation, string path)
        {
            return ForProfile(profile).Contains(pid, creation, path);
        }

        internal bool LaunchedByEntry(GameProfile profile, int pid, long creation, string path)
        {
            if (profile == null || string.IsNullOrEmpty(profile.Id) || pid <= 4 || creation <= 0 || string.IsNullOrEmpty(path)) return false;
            Dictionary<int, Member> value;
            Member member;
            return profiles.TryGetValue(new GameFamilyProfileKey(profile), out value) && value.TryGetValue(pid, out member)
                && member.Creation == creation && member.LaunchedByEntry && string.Equals(member.Path, path, StringComparison.OrdinalIgnoreCase);
        }

        internal HashSet<int> MatchingProcesses(IList<GameProfile> configured, ProcessSnapshot snapshot,
            int selfPid, int ownerSession, bool forceFamilyProtection, ProcEntry[] entries = null)
        {
            var result = new HashSet<int>();
            if (configured == null || snapshot == null || ownerSession < 0) return result;
            var byPid = new Dictionary<int, List<Member>>();
            var seen = new HashSet<GameFamilyProfileKey>();
            foreach (GameProfile profile in configured)
            {
                if (profile == null || string.IsNullOrEmpty(profile.Id)
                    || !forceFamilyProtection && !FamilyBoundary.FamilyExemptFor(profile)) continue;
                var key = new GameFamilyProfileKey(profile);
                Dictionary<int, Member> members;
                if (!seen.Add(key) || !profiles.TryGetValue(key, out members)) continue;
                foreach (KeyValuePair<int, Member> entry in members)
                {
                    List<Member> candidates;
                    if (!byPid.TryGetValue(entry.Key, out candidates))
                        byPid.Add(entry.Key, candidates = new List<Member>());
                    candidates.Add(entry.Value);
                }
            }
            // 只为本次不可变证据建立索引 每个成员仍匹配同一快照中的创建时间 路径和会话
            foreach (ProcEntry process in entries ?? snapshot.Entries)
            {
                if (process.Pid <= 4 || process.Pid == selfPid || process.Session != ownerSession
                    || process.Creation <= 0 || string.IsNullOrEmpty(process.Path)) continue;
                List<Member> candidates;
                if (!byPid.TryGetValue(process.Pid, out candidates)) continue;
                foreach (Member member in candidates)
                    if (member.Creation == process.Creation
                        && string.Equals(member.Path, process.Path, StringComparison.OrdinalIgnoreCase))
                    { result.Add(process.Pid); break; }
            }
            return result;
        }
    }
}
