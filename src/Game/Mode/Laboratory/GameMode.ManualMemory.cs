using System;
using System.Collections.Generic;
using System.IO;

namespace PaviseApp
{
    internal partial class GameMode
    {
        // 只读查询独立于前台焦点和守护开关
        internal bool MemoryCleanupGamePresent()
        {
            try
            {
                var library = new List<GameProfile>();
                lock (sync)
                {
                    if (active || activeDetection != null || stickyDetection != null || armedAwaitingElection
                        || !string.IsNullOrEmpty(armedGameName) || ProfileStoreSaveFailed) return true;
                    library.AddRange(profiles);
                }
                if (library.Count == 0) return false;
                ProcessSnapshot snapshot = ProcessSnapshotSource.Capture(selfSession, 0);
                if (snapshot == null) return true;
                return MemoryGameRunning(library, snapshot.Entries);
            }
            catch { return true; }
        }

        // 和主界面一样按完整路径认游戏 同名但不在游戏目录里的程序不算 读不到路径时仍按名字从严处理
        internal static bool MemoryGameRunning(IList<GameProfile> library, IEnumerable<ProcEntry> processes)
        {
            HashSet<string> names = null;
            foreach (ProcEntry process in processes)
            {
                if (process == null) continue;
                if (!string.IsNullOrEmpty(process.Path))
                {
                    foreach (GameProfile profile in library)
                        if (GameSessionDetector.IsProfileEntryProcess(profile, process.Name, process.Path)) return true;
                    continue;
                }
                if (names == null)
                {
                    names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    foreach (GameProfile profile in library)
                    {
                        if (profile == null) continue;
                        AddMemoryGameName(names, profile.ExecutablePath);
                        if (profile.Entries != null) foreach (string entry in profile.Entries) AddMemoryGameName(names, entry);
                    }
                }
                if (names.Contains(Path.GetFileNameWithoutExtension(process.Name ?? ""))) return true;
            }
            return false;
        }

        private static void AddMemoryGameName(HashSet<string> names, string path)
        {
            if (string.IsNullOrEmpty(path)) return;
            string name = Path.GetFileNameWithoutExtension(path);
            if (!string.IsNullOrEmpty(name)) names.Add(name);
        }
    }
}
