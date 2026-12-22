using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;

namespace PaviseApp
{
    internal partial class GameMode
    {
        private int keptNvSyncQueued;
        private string keptNvWanted = "";
#if PAVISE_SELFTEST
        internal Action<WaitCallback> KeptNvQueueForTest;
#endif

        // 逐游戏「显卡最高性能」以游戏库为准 开着的游戏写入并保留 关掉或移出游戏库的立即还原
        // 档案每次保存后在后台核对一次 不在识别循环里反复打开驱动配置
        private static Dictionary<string, string> KeptNvTargets(IList<GameProfile> list)
        {
            var targets = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (GameProfile profile in list)
            {
                string value;
                if (profile == null || string.IsNullOrEmpty(profile.ExecutablePath)) continue;
                if (!profile.Overrides.TryGetValue(PolicyCatalog.KeyGameNvMaxPerf, out value) || PolicyCatalog.Canonical(PolicyCatalog.KeyGameNvMaxPerf, value) != "1") continue;
                string name = Path.GetFileName(profile.ExecutablePath);
                if (!string.IsNullOrEmpty(name) && !targets.ContainsKey(name)) targets[name] = profile.ExecutablePath;
            }
            return targets;
        }

        // 持 sync 调用 记下想要的集合 交给后台核对
        private void QueueKeptNvSyncLocked(IList<GameProfile> list)
        {
            Dictionary<string, string> targets = KeptNvTargets(list);
            var names = new List<string>();
            foreach (KeyValuePair<string, string> target in targets) names.Add(target.Key + "|" + target.Value);
            names.Sort(StringComparer.OrdinalIgnoreCase);
            keptNvWanted = string.Join("\n", names.ToArray());
            keptOglLibrary = OglLibraryOf(list);
            if (Interlocked.Exchange(ref keptNvSyncQueued, 1) != 0) return;
            WaitCallback work = delegate { try { SyncKeptNvMaxPerf(); } catch (Exception error) { Logger.RepeatedInfo("nv-kept-sync", Logger.Format("NVIDIA 最高性能保留核对失败： {0}", "NVIDIA kept maximum performance check failed: {0}", error.Message), -1L); } };
#if PAVISE_SELFTEST
            if (KeptNvQueueForTest != null) { KeptNvQueueForTest(work); return; }
#endif
            if (!ThreadPool.QueueUserWorkItem(work)) Interlocked.Exchange(ref keptNvSyncQueued, 0);
        }

        internal void SyncKeptNvMaxPerf()
        {
            Interlocked.Exchange(ref keptNvSyncQueued, 0);
            var wanted = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            string busyActive = null, busyArmed = null, busyStaged, oglLibrary;
            lock (sync)
            {
                if (stopping) return;
                oglLibrary = keptOglLibrary;
                foreach (string line in keptNvWanted.Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    int split = line.IndexOf('|');
                    if (split > 0) wanted[line.Substring(0, split)] = line.Substring(split + 1);
                }
                if (activeDetection != null && activeDetection.Profile != null) busyActive = Path.GetFileName(activeDetection.Profile.ExecutablePath ?? "");
                string armed = armedGameName;
                if (armed != null)
                    foreach (GameProfile profile in profiles)
                        if (string.Equals(profile.Name, armed, StringComparison.OrdinalIgnoreCase)) busyArmed = Path.GetFileName(profile.ExecutablePath ?? "");
                busyStaged = preStagedNvPath == null ? null : Path.GetFileName(preStagedNvPath);
            }
            lock (driverStageGate)
            {
                foreach (string name in NvDrsTweaks.KeptExecutables())
                    if (!wanted.ContainsKey(name) && NvDrsTweaks.Release(name))
                        Logger.Info(Logger.Format("NVIDIA 最高性能优先已还原：{0}", "NVIDIA Prefer maximum performance restored: {0}", name));
                foreach (KeyValuePair<string, string> target in wanted)
                {
                    NvDrsTweaks.Keep(target.Key);
                    // 正在对局或待命预写的游戏不在这里写 免得撤掉本局的其他驱动项 下次启动照样生效
                    if (string.Equals(target.Key, busyActive, StringComparison.OrdinalIgnoreCase)
                        || string.Equals(target.Key, busyArmed, StringComparison.OrdinalIgnoreCase)
                        || string.Equals(target.Key, busyStaged, StringComparison.OrdinalIgnoreCase)
                        || !NvDrsTweaks.NeedsKeptWrite(target.Key)) continue;
                    SyncNvAutomaticPhase(target.Value, new NvGamePlan { MaxPerf = true, Automatic = true });
                    if (NvDrsTweaks.WriteKept(target.Value))
                        Logger.Info(Logger.Format("NVIDIA 最高性能优先已写入：{0}，下次启动生效", "NVIDIA Prefer maximum performance written: {0}; applies on next launch", target.Key));
                }
                SyncKeptOglThreads(oglLibrary, busyActive, busyArmed, busyStaged);
            }
        }

        // 旧版的全局开关迁移成逐游戏开关 开过的老用户给当时游戏库里的游戏逐个打开 之后不再读全局开关
        private void MigrateGlobalNvMaxPerfLocked()
        {
            bool legacy;
            if (!Settings.TryLoadStoredBool(PolicyCatalog.KeyNvMaxPerf, out legacy)) return;
            if (legacy)
            {
                List<GameProfile> next = CloneProfilesLocked();
                int changed = 0;
                foreach (GameProfile profile in next)
                    if (!string.IsNullOrEmpty(profile.ExecutablePath) && !profile.Overrides.ContainsKey(PolicyCatalog.KeyGameNvMaxPerf)
                        && PolicyResolver.SetOverride(profile, PolicyCatalog.KeyGameNvMaxPerf, "1")) changed++;
                if (changed > 0)
                {
                    if (!SaveProfileSnapshotLocked(next)) return;
                    profiles.Clear();
                    profiles.AddRange(next);
                }
                Logger.Info(Logger.Format("全局「显卡最高性能」已迁移到 {0} 款游戏的深度调优", "Global NVIDIA maximum performance moved to deep tuning for {0} games", changed));
            }
            Settings.Remove(PolicyCatalog.KeyNvMaxPerf);
        }
    }
}
