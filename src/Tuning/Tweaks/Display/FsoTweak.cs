using System;
using System.Collections.Generic;
using Microsoft.Win32;

namespace PaviseApp
{
    internal static class FsoTweak
    {
        private const string LayersKey = "Software\\Microsoft\\Windows NT\\CurrentVersion\\AppCompatFlags\\Layers";

        private const string Token = "DISABLEDXMAXIMIZEDWINDOWEDMODE";

        private const string Marker = "~";

        private const string ListKey = "FsoExeList";

        private const char ListSep = '\u001f';

        private static readonly object sync = new object();

#if PAVISE_SELFTEST
        internal static Func<string, string> ReadLayerForTest;
        internal static Action<string, string> WriteLayerForTest;
        internal static Func<string, bool> SaveTrackedForTest;
#endif
        internal static string[] TrackedExes()
        {
            lock (sync)
            {
                string value;
                if (!Settings.TryLoadStr("FsoExeList", out value))
                {
                    throw new InvalidOperationException("Cannot read the FSO recovery ledger");
                }
                return value.Split(new char[1] { ListSep }, StringSplitOptions.RemoveEmptyEntries);
            }
        }

        public static bool HasResidue()
        {
            try
            {
                return TrackedExes().Length > 0;
            }
            catch
            {
                return true;
            }
        }

        public static bool RestoreAll()
        {
            lock (sync)
            {
                try
                {
                    bool allRestored = true;
                    string[] trackedExesResult = TrackedExes();
                    foreach (string exePath in trackedExesResult)
                    {
                        if (!SetForExe(exePath, false))
                        {
                            allRestored = false;
                        }
                    }
                    return allRestored && TrackedExes().Length == 0;
                }
                catch
                {
                    return false;
                }
            }
        }

        private static bool Track(string exePath, bool disabled)
        {
            List<string> list = new List<string>();
            string[] trackedExesResult = TrackedExes();
            foreach (string entryText in trackedExesResult)
            {
                if (!string.Equals(entryText, exePath, StringComparison.OrdinalIgnoreCase))
                {
                    list.Add(entryText);
                }
            }
            if (disabled)
            {
                list.Add(exePath);
            }
            string joinResult = string.Join(ListSep.ToString(), list.ToArray());
#if PAVISE_SELFTEST
            if (SaveTrackedForTest != null)
            {
                string confirmedForTest;
                return SaveTrackedForTest(joinResult) && Settings.TryLoadStr("FsoExeList", out confirmedForTest) && confirmedForTest == joinResult;
            }
#endif
            string value;
            if (Settings.SaveStr("FsoExeList", joinResult) && Settings.TryLoadStr("FsoExeList", out value))
            {
                return value == joinResult;
            }
            return false;
        }

        private static bool IsTracked(string exePath)
        {
            string[] trackedExesResult = TrackedExes();
            foreach (string a in trackedExesResult)
            {
                if (string.Equals(a, exePath, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }

        private static string ReadLayer(string exePath)
        {
#if PAVISE_SELFTEST
            if (ReadLayerForTest != null) return ReadLayerForTest(exePath);
            throw new InvalidOperationException("Missing in-memory FSO reader");
#endif
            using (RegistryKey registryKey = Registry.CurrentUser.OpenSubKey(LayersKey))
            {
                object value = ((registryKey == null) ? null : registryKey.GetValue(exePath));
                if (value != null && !(value is string))
                {
                    throw new InvalidOperationException("Unexpected FSO compatibility-layer value type");
                }
                return value as string;
            }
        }

        private static void WriteLayer(string exePath, string value)
        {
#if PAVISE_SELFTEST
            if (WriteLayerForTest != null) { WriteLayerForTest(exePath, value); return; }
            throw new InvalidOperationException("Missing in-memory FSO writer");
#endif
            using (RegistryKey registryKey = Registry.CurrentUser.CreateSubKey(LayersKey))
            {
                if (registryKey == null)
                {
                    throw new InvalidOperationException("Cannot open FSO compatibility layers");
                }
                if (value.Length == 0)
                {
                    registryKey.DeleteValue(exePath, false);
                }
                else
                {
                    registryKey.SetValue(exePath, value, RegistryValueKind.String);
                }
            }
        }

        private static void RollbackToken(string exePath)
        {
            try
            {
                string layer = ReadLayer(exePath);
                if (HasToken(layer))
                {
                    WriteLayer(exePath, RemoveToken(layer));
                }
                if (!HasToken(ReadLayer(exePath)))
                {
                    Track(exePath, false);
                }
            }
            catch
            {
            }
        }

        public static bool IsDisabledForExe(string exePath)
        {
            if (string.IsNullOrEmpty(exePath))
            {
                return false;
            }
            lock (sync)
            {
                try
                {
                    return HasToken(ReadLayer(exePath));
                }
                catch (Exception ex)
                {
                    Logger.Info(() => Lang.T("log.fso.3") + " " + ex.Message);
                    return false;
                }
            }
        }

        public static bool SetForExe(string exePath, bool disableFso)
        {
            if (string.IsNullOrEmpty(exePath))
            {
                return false;
            }
            lock (sync)
            {
                bool wasDisabled = false;
                try
                {
                    string layer = ReadLayer(exePath);
                    bool isTracked = IsTracked(exePath);
                    if (HasToken(layer) == disableFso)
                    {
                        return disableFso || !isTracked || Track(exePath, false);
                    }
                    if (disableFso && !isTracked && !Track(exePath, true))
                    {
                        return false;
                    }
                    wasDisabled = disableFso;
                    WriteLayer(exePath, disableFso ? AddToken(layer) : RemoveToken(layer));
                    if (HasToken(ReadLayer(exePath)) != disableFso)
                    {
                        throw new InvalidOperationException("FSO compatibility-layer verification failed");
                    }
                    if (disableFso && !IsTracked(exePath))
                    {
                        throw new InvalidOperationException("FSO recovery ledger changed during apply");
                    }
                    if (!disableFso && isTracked && !Track(exePath, false))
                    {
                        return false;
                    }
                    Logger.Success(() => Lang.T(disableFso ? "log.fso.1" : "log.fso.2") + " " + exePath);
                    return true;
                }
                catch (Exception ex)
                {
                    if (wasDisabled)
                    {
                        RollbackToken(exePath);
                    }
                    Logger.Info(() => Lang.T("log.fso.3") + " " + ex.Message);
                    return false;
                }
            }
        }

        private static string[] Split(string s)
        {
            if (string.IsNullOrEmpty(s))
            {
                return new string[0];
            }
            return s.Split(new char[1] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
        }

        private static bool HasToken(string s)
        {
            string[] textParts = Split(s);
            foreach (string a in textParts)
            {
                if (string.Equals(a, "DISABLEDXMAXIMIZEDWINDOWEDMODE", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }

        private static List<string> OtherTokens(string cur)
        {
            List<string> list = new List<string>();
            string[] textParts = Split(cur);
            foreach (string entryText in textParts)
            {
                if (entryText != "~" && !string.Equals(entryText, "DISABLEDXMAXIMIZEDWINDOWEDMODE", StringComparison.OrdinalIgnoreCase))
                {
                    list.Add(entryText);
                }
            }
            return list;
        }

        private static string AddToken(string cur)
        {
            List<string> list = new List<string>();
            list.Add("~");
            List<string> list2 = list;
            list2.AddRange(OtherTokens(cur));
            list2.Add("DISABLEDXMAXIMIZEDWINDOWEDMODE");
            return string.Join(" ", list2.ToArray());
        }

        private static string RemoveToken(string cur)
        {
            List<string> list = OtherTokens(cur);
            if (list.Count == 0)
            {
                return "";
            }
            List<string> list2 = new List<string>();
            list2.Add("~");
            List<string> list3 = list2;
            list3.AddRange(list);
            return string.Join(" ", list3.ToArray());
        }
    }
}
