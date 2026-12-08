using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Threading;
using Microsoft.Win32;

namespace PaviseApp
{
    internal static class Settings
    {
        internal const string Key = "Software\\PaviseAuto";

        internal const string GpuIdentityReceiptKey = "MonitoringGpuIdentityTraceV1";

        internal const string GpuIdentitySessionPattern = "\\APavise\\.GpuIdentity\\.[0-9]+\\.[0-9a-f]{32}\\z";

        private static readonly object writeSync = new object();

        private static bool writesSuspendedForReset;

        private static int mutationGeneration;

        private static readonly object readCacheSync = new object();

        private static readonly Dictionary<string, bool> readCache = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);

        private static int readCacheGeneration = -1;

#if PAVISE_SELFTEST
        private static Dictionary<string, object> transientValues;

        internal static void UseTransientStoreForCurrentProcess()
        {
            lock (writeSync)
            {
                transientValues = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
                writesSuspendedForReset = false;
                BumpMutationGeneration();
                lock (readCacheSync)
                {
                    readCache.Clear();
                    readCacheGeneration = -1;
                }
            }
            if (AfterTransientResetForTest != null) AfterTransientResetForTest();
        }
#endif

#if PAVISE_SELFTEST
        internal static Action<string> BeforePreferenceDeleteForTest;
        internal static Action AfterTransientResetForTest;
        internal static Action<string> BeforeStrictStringReadForTest;
        internal static Action<string> BeforeValueReadForTest;
        internal static Action<string> BeforeStrictBoolReadForTest;
        internal static Action<string> BeforeStoredNamesReadForTest;
        internal static Action<string> BeforeStringWriteForTest;
        internal static Action<string> BeforeValueWriteForTest;
        internal static Action<string> BeforeFlushForTest;
        // 自检构建默认拒绝真实注册表 只有测试已经把本进程的 HKCU 重定向到自己的实验键并核实过 才把它置位 用完马上清掉
        internal static volatile bool RegistryRootIsolatedForTest = false;
#endif

        internal static int MutationGeneration
        {
            get
            {
                return Volatile.Read(ref mutationGeneration);
            }
        }

        private static void BumpMutationGeneration()
        {
            Interlocked.Increment(ref mutationGeneration);
        }

        internal static void SuspendWritesForReset()
        {
            lock (writeSync)
            {
                writesSuspendedForReset = true;
            }
        }

        internal static bool ClearUserPreferencesForReset(Predicate<string> selected, out int removed, out string failure)
        {
            removed = 0;
            failure = null;
            if (selected == null)
            {
                failure = "Missing preference selection";
                return false;
            }
            lock (writeSync)
            {
                writesSuspendedForReset = true;
                try
                {
                    List<string> list = new List<string>();
                    try
                    {
#if PAVISE_SELFTEST
                        if (transientValues != null)
                        {
                            foreach (string name in new List<string>(transientValues.Keys))
                            {
                                if (!selected(name)) continue;
                                try
                                {
                                    if (BeforePreferenceDeleteForTest != null) BeforePreferenceDeleteForTest(name);
                                    if (transientValues.Remove(name)) removed++;
                                }
                                catch (Exception error) { list.Add(name + " (" + error.GetType().Name + ")"); }
                            }
                            failure = list.Count == 0 ? null : string.Join("; ", list.ToArray());
                            return list.Count == 0;
                        }
#endif
                        using (RegistryKey registryKey = ProfiledOpenWritable())
                        {
                            if (registryKey == null)
                            {
                                return true;
                            }
                            string[] valueNames = registryKey.GetValueNames();
                            foreach (string entryText in valueNames)
                            {
                                if (!selected(entryText))
                                {
                                    continue;
                                }
                                try
                                {
                                    registryKey.DeleteValue(entryText, false);
                                    bool valueStillPresent = false;
                                    string[] valueNames2 = registryKey.GetValueNames();
                                    foreach (string a in valueNames2)
                                    {
                                        if (string.Equals(a, entryText, StringComparison.OrdinalIgnoreCase))
                                        {
                                            valueStillPresent = true;
                                            break;
                                        }
                                    }
                                    if (valueStillPresent)
                                    {
                                        list.Add(entryText + " (still present)");
                                    }
                                    else
                                    {
                                        removed++;
                                    }
                                }
                                catch (Exception ex)
                                {
                                    list.Add(entryText + " (" + ex.GetType().Name + ")");
                                }
                            }
                            registryKey.Flush();
                        }
                    }
                    catch (Exception ex2)
                    {
                        list.Add(ex2.GetType().Name);
                    }
                    failure = ((list.Count == 0) ? null : string.Join("; ", list.ToArray()));
                    return list.Count == 0;
                }
                finally
                {
                    BumpMutationGeneration();
                }
            }
        }

        public static bool LoadCached(string name, bool def)
        {
            int mutationGenerationSnapshot = MutationGeneration;
            lock (readCacheSync)
            {
                if (readCacheGeneration != mutationGenerationSnapshot)
                {
                    readCache.Clear();
                    readCacheGeneration = mutationGenerationSnapshot;
                }
                bool value;
                if (readCache.TryGetValue(name, out value))
                {
                    return value;
                }
            }
            bool loadSucceeded = Load(name, def);
            lock (readCacheSync)
            {
                if (readCacheGeneration == mutationGenerationSnapshot)
                {
                    readCache[name] = loadSucceeded;
                }
            }
            return loadSucceeded;
        }

        internal static bool TryLoadStoredBool(string name, out bool value)
        {
            value = false;
            try
            {
                object value2 = ReadValue(name);
                if (value2 == null)
                {
                    return false;
                }
                value = Convert.ToInt32(value2) != 0;
                return true;
            }
            catch
            {
                return false;
            }
        }

        internal static bool TryLoadBool(string name, bool fallback, out bool value)
        {
            value = fallback;
            try
            {
#if PAVISE_SELFTEST
                if (BeforeStrictBoolReadForTest != null) BeforeStrictBoolReadForTest(name);
#endif
                object value2 = ReadValue(name);
                if (value2 != null)
                {
                    try
                    {
                        value = Convert.ToInt32(value2) != 0;
                    }
                    catch
                    {
                        value = fallback;
                    }
                }
                return true;
            }
            catch
            {
                value = fallback;
                return false;
            }
        }

        private static RegistryKey ProfiledOpen()
        {
#if PAVISE_SELFTEST
            if (!RegistryRootIsolatedForTest) throw new InvalidOperationException("Self-tests cannot open the real user settings registry.");
#endif
            return Registry.CurrentUser.OpenSubKey("Software\\PaviseAuto");
        }

        private static RegistryKey ProfiledCreate()
        {
#if PAVISE_SELFTEST
            if (!RegistryRootIsolatedForTest) throw new InvalidOperationException("Self-tests cannot create the real user settings registry.");
#endif
            return Registry.CurrentUser.CreateSubKey("Software\\PaviseAuto");
        }

        private static RegistryKey ProfiledOpenWritable()
        {
#if PAVISE_SELFTEST
            if (!RegistryRootIsolatedForTest) throw new InvalidOperationException("Self-tests cannot write the real user settings registry.");
#endif
            return Registry.CurrentUser.OpenSubKey("Software\\PaviseAuto", true);
        }

        private static object ReadValue(string name)
        {
#if PAVISE_SELFTEST
            lock (writeSync)
            {
                if (transientValues != null)
                {
                    if (BeforeValueReadForTest != null) BeforeValueReadForTest(name);
                    object value;
                    return transientValues.TryGetValue(name, out value) ? value : null;
                }
            }
#endif
            object storedSettingValue = null;
            for (int i = 0; i < 8; i++)
            {
                using (RegistryKey registryKey = ProfiledOpen())
                {
                    storedSettingValue = ((registryKey == null) ? null : registryKey.GetValue(name));
                }
                string valueOffset = storedSettingValue as string;
                if (valueOffset == null || valueOffset.IndexOf('\0') < 0)
                {
                    break;
                }
            }
            return storedSettingValue;
        }

        internal static void NoteExternalMutation()
        {
            BumpMutationGeneration();
        }

        public static bool Load(string name, bool def)
        {
            try
            {
                object value = ReadValue(name);
                return (value == null) ? def : (Convert.ToInt32(value) != 0);
            }
            catch
            {
                return def;
            }
        }

        public static bool Save(string name, bool val)
        {
            return SaveBool(name, val, false);
        }

        // 原值与代次随写入一起取得 防止后续并发写入被归入本次操作
        internal static bool SaveGameSchedulingMaster(bool value, out bool original, out int writtenGeneration)
        {
            lock (writeSync)
            {
                original = Load("GmGameSchedulingV1", true);
                bool saved = Save("GmGameSchedulingV1", value);
                writtenGeneration = MutationGeneration;
                return saved;
            }
        }

        // 外层调度开启后若逐游戏保存失败 只撤回本次仍未被后续修改的全局开启值
        internal static bool RestoreGameSchedulingMasterIfUnchanged(int expectedGeneration, bool expectedWritten, bool original, out bool superseded)
        {
            lock (writeSync)
            {
                superseded = MutationGeneration != expectedGeneration;
                if (superseded) return false;
                bool current;
                if (!TryLoadStoredBool("GmGameSchedulingV1", out current)) return false;
                if (current != expectedWritten) { superseded = true; return false; }
                return Save("GmGameSchedulingV1", original);
            }
        }

        public static void Remove(string name)
        {
            if (RecoveryRecordKeys.Contains(name))
            {
                SaveString(name, "", true);
                return;
            }
            lock (writeSync)
            {
                try
                {
                    if (writesSuspendedForReset)
                    {
                        return;
                    }
#if PAVISE_SELFTEST
                    if (BeforeValueWriteForTest != null) BeforeValueWriteForTest(name);
#endif
#if PAVISE_SELFTEST
                    if (transientValues != null)
                    {
                        transientValues.Remove(name);
                        return;
                    }
#endif
                    try
                    {
                        using (RegistryKey registryKey = ProfiledOpenWritable())
                        {
                            if (registryKey != null && registryKey.GetValue(name) != null)
                            {
                                registryKey.DeleteValue(name, false);
                            }
                        }
                    }
                    catch
                    {
                    }
                }
                finally
                {
                    BumpMutationGeneration();
                }
            }
        }

        internal static bool TryRemove(string name, bool durable)
        {
            if (string.IsNullOrEmpty(name) || RecoveryRecordKeys.Contains(name))
            {
                return false;
            }
            lock (writeSync)
            {
                try
                {
                    if (writesSuspendedForReset)
                    {
                        return false;
                    }
#if PAVISE_SELFTEST
                    if (BeforeValueWriteForTest != null) BeforeValueWriteForTest(name);
#endif
#if PAVISE_SELFTEST
                    if (transientValues != null)
                    {
                        transientValues.Remove(name);
                        return true;
                    }
#endif
                    try
                    {
                        using (RegistryKey registryKey = ProfiledOpenWritable())
                        {
                            if (registryKey == null)
                            {
                                return ReadValue(name) == null;
                            }
                            registryKey.DeleteValue(name, false);
                            if (durable)
                            {
#if PAVISE_SELFTEST
                                if (BeforeFlushForTest != null) BeforeFlushForTest(name);
#endif
                                registryKey.Flush();
                            }
                        }
                        return ReadValue(name) == null;
                    }
                    catch (Exception error)
                    {
                        Logger.LogFailure(Lang.T("log.settings.2") + name, error);
                        return false;
                    }
                }
                finally
                {
                    if (!BookkeepingKey(name)) BumpMutationGeneration();
                }
            }
        }

        // 写入代次用来让偏好读取缓存失效 这些键只是执行记录 不是偏好 没有缓存读它们
        // 后台压制每次执行都要写两次执行意向 以前每次都会让偏好缓存失效 还会逼后台重扫一整轮
        private static bool BookkeepingKey(string name)
        {
            return name == FrameCaptureReservation.ReceiptKey
                || (name != null && name.StartsWith(ActionFailureStore.AttemptPrefix, StringComparison.Ordinal));
        }

        private static bool TryLoadRawNames(string prefix, out string[] names)
        {
            names = new string[0];
            if (prefix == null)
            {
                return false;
            }
#if PAVISE_SELFTEST
            try
            {
                if (BeforeStoredNamesReadForTest != null) BeforeStoredNamesReadForTest(prefix);
            }
            catch
            {
                return false;
            }
#endif
#if PAVISE_SELFTEST
            lock (writeSync)
            {
                if (transientValues != null)
                {
                    List<string> storedNames = new List<string>();
                    foreach (string name in transientValues.Keys)
                        if (name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) storedNames.Add(name);
                    storedNames.Sort(StringComparer.OrdinalIgnoreCase);
                    names = storedNames.ToArray();
                    return true;
                }
            }
#endif
            Exception failure;
            if (ReadNamesBounded(delegate
            {
                using (RegistryKey registryKey = ProfiledOpen())
                {
                    return registryKey == null ? new string[0] : registryKey.GetValueNames();
                }
            }, prefix, out names, out failure))
            {
                return true;
            }
            Logger.RepeatedError("settings-names", Logger.Format("设置项名称读取失败，已原地重读 {0} 次： {1}", "Setting name read failed, reread in place {0} times: {1}", NameReadAttempts, (failure == null ? Logger.Text("原因未知", "unknown reason") : failure.GetType().Name + " " + failure.Message)));
            return false;
        }

        internal const int NameReadAttempts = 3;

        // 并发增删注册表值可能使枚举中断 仅按固定次数重读 耗尽后由调用方处理
        internal static bool ReadNamesBounded(Func<string[]> read, string prefix, out string[] names, out Exception failure)
        {
            names = new string[0];
            failure = null;
            for (int attempt = 0; attempt < NameReadAttempts; attempt++)
            {
                try
                {
                    List<string> list = new List<string>();
                    foreach (string entryText in read() ?? new string[0])
                    {
                        if (entryText != null && entryText.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                        {
                            list.Add(entryText);
                        }
                    }
                    list.Sort(StringComparer.OrdinalIgnoreCase);
                    names = list.ToArray();
                    failure = null;
                    return true;
                }
                catch (Exception error)
                {
                    failure = error;
                }
            }
            return false;
        }

        internal static bool TryLoadStoredNames(string prefix, out string[] names)
        {
            names = new string[0];
            if (string.IsNullOrEmpty(prefix))
            {
                return false;
            }
            return TryLoadRawNames(prefix, out names);
        }

        private static bool TryLoadRawStr(string name, out string value)
        {
            bool present;
            return TryLoadRawStr(name, out value, out present);
        }

        private static bool TryLoadRawStr(string name, out string value, out bool present)
        {
            value = "";
            present = false;
            try
            {
#if PAVISE_SELFTEST
                if (BeforeStrictStringReadForTest != null) BeforeStrictStringReadForTest(name);
#endif
                object value2 = ReadValue(name);
                if (value2 == null)
                {
                    return true;
                }
                if (!(value2 is string))
                {
                    return false;
                }
                value = (string)value2;
                present = true;
                return true;
            }
            catch
            {
                return false;
            }
        }

        internal static bool TryLoadStr(string name, out string value)
        {
            return TryLoadRawStr(name, out value);
        }

        public static string LoadStr(string name, string def)
        {
            if (RecoveryRecordKeys.Contains(name))
            {
                string value;
                bool present;
                if (!TryLoadRawStr(name, out value, out present))
                {
                    return "!unreadable-recovery-record!";
                }
                if (!present)
                {
                    return def;
                }
                return value;
            }
            try
            {
                object value2 = ReadValue(name);
                return (value2 == null) ? def : value2.ToString();
            }
            catch
            {
                return def;
            }
        }

        public static bool SaveStr(string name, string val)
        {
            return SaveString(name, val, false);
        }

        internal const string PresentProbeReceiptKey = FrameCoordinationTrace.PresentProbeReceiptKey;

        internal const string PresentProbeSessionPattern = FrameCoordinationTrace.PresentProbeSessionPattern;

        // ETW 回执写入不能推进用户设置的乐观变更代次
        internal static bool SavePresentProbeReceipt(string value)
        {
            string valueOffset = value ?? "";
            if (valueOffset.Length != 0 && !Regex.IsMatch(valueOffset, PresentProbeSessionPattern))
            {
                return false;
            }
            lock (writeSync)
            {
                if (writesSuspendedForReset)
                {
                    return false;
                }
                try
                {
                    string existing;
                    if (!TryLoadRawStr(PresentProbeReceiptKey, out existing))
                    {
                        return false;
                    }
#if PAVISE_SELFTEST
                    if (transientValues != null)
                    {
                        transientValues[PresentProbeReceiptKey] = valueOffset;
                        return true;
                    }
#endif
                    using (RegistryKey registryKey = ProfiledCreate())
                    {
                        if (registryKey == null)
                        {
                            return false;
                        }
                        registryKey.SetValue(PresentProbeReceiptKey, valueOffset, RegistryValueKind.String);
                    }
                    string readBack;
                    return TryLoadRawStr(PresentProbeReceiptKey, out readBack) && readBack == valueOffset;
                }
                catch (Exception error)
                {
                    Logger.LogFailure(Lang.T("log.settings.2") + PresentProbeReceiptKey, error);
                    return false;
                }
            }
        }

        internal static bool SaveGpuIdentityReceipt(string value)
        {
            string valueOffset = value ?? "";
            if (valueOffset.Length == 0 || Regex.IsMatch(valueOffset, "\\APavise\\.GpuIdentity\\.[0-9]+\\.[0-9a-f]{32}\\z"))
            {
                lock (writeSync)
                {
                    if (!writesSuspendedForReset)
                    {
                        try
                        {
#if PAVISE_SELFTEST
                            if (BeforeStringWriteForTest != null) BeforeStringWriteForTest(GpuIdentityReceiptKey);
#endif
                            string value2;
                            if (!TryLoadRawStr("MonitoringGpuIdentityTraceV1", out value2))
                            {
                                return false;
                            }
#if PAVISE_SELFTEST
                            if (transientValues != null)
                            {
                                transientValues[GpuIdentityReceiptKey] = valueOffset;
                                return true;
                            }
#endif
                            using (RegistryKey registryKey = ProfiledCreate())
                            {
                                if (registryKey == null)
                                {
                                    return false;
                                }
                                registryKey.SetValue("MonitoringGpuIdentityTraceV1", valueOffset, RegistryValueKind.String);
                            }
                            string value3;
                            return TryLoadRawStr("MonitoringGpuIdentityTraceV1", out value3) && value3 == valueOffset;
                        }
                        catch (Exception error)
                        {
                            Logger.LogFailure(Lang.T("log.settings.2") + "MonitoringGpuIdentityTraceV1", error);
                            return false;
                        }
                    }
                    return false;
                }
            }
            return false;
        }

        internal static bool SaveStrDurable(string name, string val)
        {
            return SaveString(name, val, true);
        }

        private static bool SaveString(string name, string val, bool durable)
        {
            lock (writeSync)
            {
                // 值没变就不写 也不让各处读缓存失效（持久写和恢复记录照旧写入并落盘）
                bool unchanged = false;
                try
                {
                    if (writesSuspendedForReset)
                    {
                        return false;
                    }
                    string value = val ?? "";
                    try
                    {
#if PAVISE_SELFTEST
                        if (BeforeStringWriteForTest != null) BeforeStringWriteForTest(name);
#endif
                        string value2;
                        if (RecoveryRecordKeys.Contains(name) && !TryLoadRawStr(name, out value2))
                        {
                            return false;
                        }
#if PAVISE_SELFTEST
                        if (transientValues != null)
                        {
                            transientValues[name] = value;
                            return true;
                        }
#endif
                        using (RegistryKey registryKey = ProfiledCreate())
                        {
                            if (registryKey == null)
                            {
                                throw new InvalidOperationException(Lang.T("t.settings.1"));
                            }
                            if (!durable && !RecoveryRecordKeys.Contains(name) && StoredStringEquals(registryKey, name, value))
                            {
                                unchanged = true;
                                return true;
                            }
                            registryKey.SetValue(name, value, RegistryValueKind.String);
                            if (durable || RecoveryRecordKeys.Contains(name))
                            {
#if PAVISE_SELFTEST
                                if (BeforeFlushForTest != null) BeforeFlushForTest(name);
#endif
                                registryKey.Flush();
                            }
                        }
                        return true;
                    }
                    catch (Exception error)
                    {
                        Logger.LogFailure(Lang.T("log.settings.2") + name, error);
                        return false;
                    }
                }
                finally
                {
                    if (!unchanged && !BookkeepingKey(name)) BumpMutationGeneration();
                }
            }
        }

        internal static bool SaveDurable(string name, bool val)
        {
            return SaveBool(name, val, true);
        }

        private static bool SaveBool(string name, bool val, bool durable)
        {
            lock (writeSync)
            {
                bool unchanged = false;
                try
                {
                    if (writesSuspendedForReset)
                    {
                        return false;
                    }
#if PAVISE_SELFTEST
                    if (BeforeValueWriteForTest != null) BeforeValueWriteForTest(name);
#endif
#if PAVISE_SELFTEST
                    if (transientValues != null)
                    {
                        transientValues[name] = val ? 1 : 0;
                        return true;
                    }
#endif
                    try
                    {
                        using (RegistryKey registryKey = ProfiledCreate())
                        {
                            if (registryKey == null)
                            {
                                throw new InvalidOperationException(Lang.T("t.settings.1"));
                            }
                            if (!durable && StoredDwordEquals(registryKey, name, val ? 1 : 0))
                            {
                                unchanged = true;
                                return true;
                            }
                            registryKey.SetValue(name, val ? 1 : 0, RegistryValueKind.DWord);
#if PAVISE_SELFTEST
                            if (durable && BeforeFlushForTest != null) BeforeFlushForTest(name);
#endif
                            if (durable) registryKey.Flush();
                        }
                        return true;
                    }
                    catch (Exception error)
                    {
                        Logger.LogFailure(Lang.T("log.settings.2") + name, error);
                        return false;
                    }
                }
                finally
                {
                    if (!unchanged) BumpMutationGeneration();
                }
            }
        }

        private static bool StoredStringEquals(RegistryKey key, string name, string value)
        {
            try
            {
                string current = key.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames) as string;
                return current != null && string.Equals(current, value, StringComparison.Ordinal) && key.GetValueKind(name) == RegistryValueKind.String;
            }
            catch { return false; }
        }

        private static bool StoredDwordEquals(RegistryKey key, string name, int value)
        {
            try
            {
                object current = key.GetValue(name, null);
                return current is int && (int)current == value && key.GetValueKind(name) == RegistryValueKind.DWord;
            }
            catch { return false; }
        }
    }
}
