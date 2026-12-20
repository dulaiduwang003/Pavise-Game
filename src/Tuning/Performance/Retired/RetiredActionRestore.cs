using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;

namespace PaviseApp
{
    // 启动时恢复已下架功能留下的系统改动 每条恢复记录按同一套规则处理：
    //   当前值仍是 Pavise 写的值 → 写回原值并复核 → 清记录
    //   当前值已是原值或被别人改过 → 不动系统 只清记录
    //   暂时读写不了 → 留着记录下次启动重试 最多 MaxAttempts 次
    // 恢复记录已经丢了的注册表项 当前值仍是 Pavise 写过的值时改回 Windows 默认 只做一次
    internal static class RetiredActionRestore
    {
        internal const string AttemptsKey = "RetiredRestoreAttemptsV1";
        internal const string DefaultsDoneKey = "RetiredRegistryDefaultsV1";
        internal const int MaxAttempts = 5;

        internal enum Outcome { Restored, AlreadyOriginal, ChangedExternally, RecordCleared, Pending, GaveUp }

        private static readonly object gate = new object();

#if PAVISE_SELFTEST
        internal static Action<ThreadStart> SlowStarterForTest;
#endif

        // 快的项同步做完再返回 旧版视觉效果记录不清掉的话 PerformanceActionStore.All 会读失败
        // 慢的项（PowerShell fsutil）放到后台线程
        internal static void RunAtStartup(Action<RetiredAction[]> onRestored = null)
        {
            HashSet<string> recordedTargets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var restored = new HashSet<RetiredAction>();
            bool slowPending = false;
            try
            {
                lock (gate)
                {
                    foreach (PerformanceActionStore.StoredRecord record in PerformanceActionStore.RetiredRecords())
                    {
                        if (record.Receipt != null) recordedTargets.Add(record.Receipt.Id + "\n" + record.Receipt.Target);
                        RetiredAction action = record.Receipt == null ? null : RetiredActionCatalog.Find(record.Receipt.Id);
                        if (action != null && action.Slow) { slowPending = true; continue; }
                        Restore(record, action, false, restored);
                    }
                    ApplyDefaults(recordedTargets, restored);
                    foreach (RetiredAction action in RetiredActionCatalog.Current)
                    {
                        if (!action.HasOwnRecord) continue;
                        if (action.Slow) { slowPending = true; continue; }
                        RestoreOwn(action, false, restored);
                    }
                }
            }
            catch (Exception error)
            {
                Logger.InfoFormat("已下架功能恢复 | 读取恢复记录失败 | {0}", "Retired feature restore | could not read recovery records | {0}", error.Message);
            }
            if (!slowPending)
            {
                Report(restored, onRestored);
                return;
            }
            ThreadStart runSlow = delegate
            {
                RunSlow(restored);
                Report(restored, onRestored);
            };
#if PAVISE_SELFTEST
            if (SlowStarterForTest != null) { SlowStarterForTest(runSlow); return; }
#endif
            Thread thread = new Thread(runSlow) { IsBackground = true, Name = "Pavise retired restore", Priority = ThreadPriority.BelowNormal };
            thread.Start();
        }

        private static void RunSlow(HashSet<RetiredAction> restored)
        {
            try
            {
                lock (gate)
                {
                    foreach (PerformanceActionStore.StoredRecord record in PerformanceActionStore.RetiredRecords())
                    {
                        RetiredAction action = record.Receipt == null ? null : RetiredActionCatalog.Find(record.Receipt.Id);
                        if (action != null && action.Slow) Restore(record, action, false, restored);
                    }
                    foreach (RetiredAction action in RetiredActionCatalog.Current)
                        if (action.Slow && action.HasOwnRecord) RestoreOwn(action, false, restored);
                }
            }
            catch (Exception error)
            {
                Logger.InfoFormat("已下架功能恢复 | 后台恢复失败 | {0}", "Retired feature restore | background restore failed | {0}", error.Message);
            }
        }

        private static void Report(HashSet<RetiredAction> restored, Action<RetiredAction[]> onRestored)
        {
            if (restored.Count == 0) return;
            var actions = new RetiredAction[restored.Count];
            restored.CopyTo(actions);
            Logger.InfoFormat("已下架功能恢复 | 本次启动已还原 {0} 项 | {1}",
                "Retired feature restore | restored {0} settings this startup | {1}",
                actions.Length, string.Join(", ", Array.ConvertAll(actions, action => action.Name)));
            if (onRestored != null) onRestored(actions);
        }

        // 还原全部 卸载 重置时用 这是最后一次机会 做不了也清记录
        internal static bool RestoreForUninstall(PerformanceActionStore.Receipt receipt)
        {
            lock (gate)
            {
                Outcome outcome = Restore(PerformanceActionStore.RecordOf(receipt), RetiredActionCatalog.Find(receipt.Id), true);
                return outcome != Outcome.Pending;
            }
        }

        internal static bool RestoreOwnForUninstall(RetiredAction action)
        {
            lock (gate)
            {
                return !action.HasOwnRecord || RestoreOwn(action, true, null) != Outcome.Pending;
            }
        }

        private static Outcome RestoreOwn(RetiredAction action, bool lastChance, HashSet<RetiredAction> restored)
        {
            string slot = "own:" + action.Id;
            string reason;
            Outcome outcome;
            try { outcome = action.RestoreOwnRecord(out reason); }
            catch (Exception error) { outcome = Outcome.Pending; reason = error.Message; }
            if (outcome == Outcome.Pending)
            {
                int attempts = Attempts(slot) + 1;
                bool discarded = false;
                if (lastChance || attempts >= MaxAttempts)
                {
                    try { discarded = action.DiscardOwnRecord(); } catch { }
                }
                if (!discarded)
                {
                    SaveAttempts(slot, attempts);
                    LogOwn(Outcome.Pending, action, reason);
                    return Outcome.Pending;
                }
                outcome = Outcome.GaveUp;
            }
            SaveAttempts(slot, 0);
            if (outcome == Outcome.Restored && restored != null) restored.Add(action);
            LogOwn(outcome, action, reason);
            return outcome;
        }

        private static void LogOwn(Outcome outcome, RetiredAction action, string reason)
        {
            switch (outcome)
            {
            case Outcome.Restored:
                Logger.InfoFormat("已下架功能恢复 | {0} | 已按回执恢复原值", "Retired feature restore | {0} | original values restored from the receipt", action.Name);
                break;
            case Outcome.Pending:
                Logger.InfoFormat("已下架功能恢复 | {0} | 暂时无法恢复 下次启动重试 | {1}", "Retired feature restore | {0} | could not restore now; retrying next start | {1}", action.Name, reason);
                break;
            case Outcome.GaveUp:
                Logger.InfoFormat("已下架功能恢复 | {0} | 无法恢复 已放弃并清回执 | {1}", "Retired feature restore | {0} | gave up; receipt cleared | {1}", action.Name, reason);
                break;
            default:
                Logger.InfoFormat("已下架功能恢复 | {0} | 已是原值或已被改过 只清回执", "Retired feature restore | {0} | already original or changed by someone else; receipt cleared", action.Name);
                break;
            }
        }

        private static Outcome Restore(PerformanceActionStore.StoredRecord record, RetiredAction action, bool lastChance,
            HashSet<RetiredAction> restored = null)
        {
            lastChance |= record.LegacyFormat;
            PerformanceActionStore.Receipt receipt = record.Receipt;
            // 解析不了的 只清记录的 旧版已恢复完的 不合法目标的 都只清记录
            if (action == null || action is RetiredRecordOnly || record.AlreadyRestored || !action.AcceptsTarget(receipt.Target))
                return Finish(record, Outcome.RecordCleared, null);
            string current;
            try
            {
                current = action.Read(receipt.Target);
                if (current == receipt.Original) return Finish(record, Outcome.AlreadyOriginal, action);
                if (current != receipt.Expected) return Finish(record, Outcome.ChangedExternally, action);
                if (action.Write(receipt.Target, receipt.Original) && action.Read(receipt.Target) == receipt.Original)
                {
                    // 写回成功即计入 清记录失败会另行重试
                    if (restored != null) restored.Add(action);
                    return Finish(record, Outcome.Restored, action);
                }
                return Retry(record, action, lastChance, Logger.Text("写回后复核不一致", "value did not match after writing"));
            }
            catch (Exception error)
            {
                return Retry(record, action, lastChance, error.Message);
            }
        }

        private static Outcome Retry(PerformanceActionStore.StoredRecord record, RetiredAction action, bool lastChance, string reason)
        {
            int attempts = Attempts(record.Key) + 1;
            if (lastChance || attempts >= MaxAttempts)
            {
                Log(Outcome.GaveUp, action, record.Receipt, reason);
                return Finish(record, Outcome.GaveUp, null);
            }
            SaveAttempts(record.Key, attempts);
            Log(Outcome.Pending, action, record.Receipt, reason);
            return Outcome.Pending;
        }

        private static Outcome Finish(PerformanceActionStore.StoredRecord record, Outcome outcome, RetiredAction action)
        {
            if (!PerformanceActionStore.ClearRecord(record))
            {
                Log(Outcome.Pending, action, record.Receipt, Logger.Text("恢复记录未能清除", "recovery record could not be cleared"));
                return Outcome.Pending;
            }
            SaveAttempts(record.Key, 0);
            if (action != null) Log(outcome, action, record.Receipt, null);
            return outcome;
        }

        // 恢复记录早已被丢弃（3.3.2.2 启动时直接丢弃过）的注册表项 只做一次
        private static void ApplyDefaults(HashSet<string> recordedTargets, HashSet<RetiredAction> restored)
        {
            if (Settings.LoadStr(DefaultsDoneKey, "") == "1") return;
            bool done = true;
            foreach (RetiredAction action in RetiredActionCatalog.Current)
            {
                RetiredDefault fallback = action.Default;
                if (fallback == null || recordedTargets.Contains(action.Id + "\n" + fallback.Target)) continue;
                try
                {
                    string current = action.Read(fallback.Target);
                    if (current == fallback.WindowsDefault || !fallback.WrittenByPavise(current)) continue;
                    if (action.Write(fallback.Target, fallback.WindowsDefault) && action.Read(fallback.Target) == fallback.WindowsDefault)
                    {
                        restored.Add(action);
                        Logger.InfoFormat("已下架功能恢复 | {0} | 没有恢复记录 当前值 {1} 是 Pavise 写过的值 已改回 Windows 默认 {2}",
                            "Retired feature restore | {0} | no recovery record; current value {1} matches a value Pavise wrote; set back to the Windows default {2}",
                            action.Name, current, fallback.WindowsDefault);
                    }
                    else done = false;
                }
                catch (Exception error)
                {
                    done = false;
                    Logger.InfoFormat("已下架功能恢复 | {0} | 改回默认失败 下次启动重试 | {1}", "Retired feature restore | {0} | could not set the default; retrying next start | {1}", action.Name, error.Message);
                }
            }
            if (done) Settings.SaveStrDurable(DefaultsDoneKey, "1");
        }

        private static void Log(Outcome outcome, RetiredAction action, PerformanceActionStore.Receipt receipt, string reason)
        {
            string name = action == null ? receipt.Id : action.Name;
            string target = receipt.Target.Replace("\n", "\\");
            switch (outcome)
            {
            case Outcome.Restored:
                Logger.InfoFormat("已下架功能恢复 | {0} | {1} | 已恢复原值 {2}", "Retired feature restore | {0} | {1} | restored the original value {2}", name, target, receipt.Original);
                break;
            case Outcome.AlreadyOriginal:
                Logger.InfoFormat("已下架功能恢复 | {0} | {1} | 已是原值 只清记录", "Retired feature restore | {0} | {1} | already the original value; record cleared", name, target);
                break;
            case Outcome.ChangedExternally:
                Logger.InfoFormat("已下架功能恢复 | {0} | {1} | 已被其他程序或用户改过 不动 只清记录", "Retired feature restore | {0} | {1} | changed by someone else; left as is, record cleared", name, target);
                break;
            case Outcome.Pending:
                Logger.InfoFormat("已下架功能恢复 | {0} | {1} | 暂时无法恢复 下次启动重试 | {2}", "Retired feature restore | {0} | {1} | could not restore now; retrying next start | {2}", name, target, reason);
                break;
            case Outcome.GaveUp:
                Logger.InfoFormat("已下架功能恢复 | {0} | {1} | 无法恢复 已放弃并清记录 | {2}", "Retired feature restore | {0} | {1} | gave up; record cleared | {2}", name, target, reason);
                break;
            }
        }

        // 每条记录的重试次数 存成 slot=n;slot=n
        private static int Attempts(string key)
        {
            int count;
            return ReadAttempts().TryGetValue(key, out count) ? count : 0;
        }

        private static void SaveAttempts(string key, int count)
        {
            Dictionary<string, int> all = ReadAttempts();
            if (count <= 0 && !all.Remove(key)) return;
            if (count > 0) all[key] = count;
            var parts = new List<string>();
            foreach (KeyValuePair<string, int> item in all) parts.Add(item.Key + "=" + item.Value.ToString(CultureInfo.InvariantCulture));
            Settings.SaveStr(AttemptsKey, string.Join(";", parts.ToArray()));
        }

        private static Dictionary<string, int> ReadAttempts()
        {
            var all = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (string part in Settings.LoadStr(AttemptsKey, "").Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
            {
                int split = part.IndexOf('=');
                int count;
                if (split > 0 && int.TryParse(part.Substring(split + 1), NumberStyles.None, CultureInfo.InvariantCulture, out count)) all[part.Substring(0, split)] = count;
            }
            return all;
        }
    }
}
