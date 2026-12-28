using System;
using System.Diagnostics;
using System.IO;
using System.Windows.Forms;
using Microsoft.Win32;

namespace PaviseApp
{
    internal static class AutostartFallback
    {
        internal const string Argument = "--autostart-fallback";
        private const string SessionKey = "Software\\PaviseAuto\\AutostartSession";

        internal static bool Used { get; private set; }

#if PAVISE_SELFTEST
        internal static Func<bool> StartedForTest;
        internal static Action MarkForTest;
        internal static Func<string, bool> UsableForTest;
#endif

        internal static bool Requested(string[] args)
        {
            return args != null && Array.Exists(args, a => string.Equals(a, Argument, StringComparison.OrdinalIgnoreCase));
        }

        internal static bool Admit(string[] args, bool successor)
        {
            if (!Program.IsAutostart(args)) return true;
            bool requested = Requested(args);
            if (!successor)
            {
                if (requested && AlreadyStarted()) return false;
                MarkStarted();
            }
            Used = requested;
            return true;
        }

        internal static string Resolve(string managedRoot, params string[] candidates)
        {
            foreach (string candidate in candidates)
                if (Usable(candidate, managedRoot)) return Path.GetFullPath(candidate);
            return null;
        }

        private static bool Usable(string path, string managedRoot)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(path) || path.Length < 4 || path[1] != ':' || path[2] != '\\' ||
                    !path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ||
                    StartupPayload.IsManagedExecutable(path, managedRoot) || StartupPayload.IsLegacyManagedExecutable(path) || !File.Exists(path)) return false;
#if PAVISE_SELFTEST
                return UsableForTest != null && UsableForTest(path);
#else
                if (TaskHelper.IsVolatileAutostartPath(path) || new DriveInfo(path.Substring(0, 1)).DriveType != DriveType.Fixed) return false;
                FileVersionInfo own = FileVersionInfo.GetVersionInfo(Application.ExecutablePath);
                FileVersionInfo other = FileVersionInfo.GetVersionInfo(path);
                return string.Equals(own.CompanyName, other.CompanyName, StringComparison.Ordinal)
                    && string.Equals(own.ProductName, other.ProductName, StringComparison.Ordinal)
                    && string.Equals(own.FileVersion, other.FileVersion, StringComparison.Ordinal);
#endif
            }
            catch { return false; }
        }

        private static bool AlreadyStarted()
        {
#if PAVISE_SELFTEST
            return StartedForTest != null && StartedForTest();
#else
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(SessionKey)) return key != null;
            }
            catch { return true; }
#endif
        }

        private static void MarkStarted()
        {
#if PAVISE_SELFTEST
            if (MarkForTest != null) MarkForTest();
#else
            try
            {
                using (Registry.CurrentUser.CreateSubKey(SessionKey, RegistryKeyPermissionCheck.ReadWriteSubTree, RegistryOptions.Volatile)) { }
            }
            catch { }
#endif
        }
    }
}
