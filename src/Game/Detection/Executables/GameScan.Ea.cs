using System;
using System.Collections.Generic;
using System.IO;
using System.Xml;
using Microsoft.Win32;

namespace PaviseApp
{
    internal static partial class GameScan
    {
        private const int EaManifestLimit = 256;
        private static readonly string[] EaRegistryRoots = { "SOFTWARE\\EA Games", "SOFTWARE\\Electronic Arts" };
        private static readonly RegistryView[] EaRegistryViews = { RegistryView.Registry64, RegistryView.Registry32 };
        private static readonly string[] EaInstallValues = { "Install Dir", "InstallDir", "InstallLocation", "Install Path", "InstallPath" };
        private static readonly HashSet<string> EaClients = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "EA app", "EA Desktop", "EA Client", "EALauncher", "Origin", "Origin Client"
        };

        private static void FromEa(string root, List<ScanHit> hits, HashSet<string> roots, Func<bool> canceled)
        {
            foreach (RegistryView view in EaRegistryViews)
            {
                if (Stop(canceled)) return;
                try
                {
                    using (RegistryKey machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view))
                    {
                        foreach (string keyPath in EaRegistryRoots)
                        {
                            if (Stop(canceled)) return;
                            using (RegistryKey key = machine.OpenSubKey(keyPath))
                                ScanEaRegistry(root, key, hits, roots, canceled, 0);
                        }
                    }
                }
                catch
                {
                }
            }
            string data = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
            if (data.Length != 0)
                FromEaInstallData(root, Path.Combine(data, "EA Desktop", "InstallData"), hits, roots, canceled, ReadEaInstallValue);
        }

        private static void ScanEaRegistry(string root, RegistryKey key, List<ScanHit> hits, HashSet<string> roots, Func<bool> canceled, int depth)
        {
            if (key == null || Stop(canceled)) return;
            foreach (string value in EaInstallValues)
            {
                string dir = CleanDir(key.GetValue(value) as string);
                if (dir == null) continue;
                string name = key.GetValue("DisplayName") as string ?? key.GetValue("GameName") as string;
                if (IsEaGameDirectory(dir, name)) AddManifestHit(root, hits, roots, name, dir, null);
                break;
            }
            if (depth >= 2) return;
            foreach (string subkey in key.GetSubKeyNames())
            {
                if (Stop(canceled)) return;
                try
                {
                    using (RegistryKey nested = key.OpenSubKey(subkey))
                        ScanEaRegistry(root, nested, hits, roots, canceled, depth + 1);
                }
                catch
                {
                }
            }
        }

        internal static void FromEaInstallData(string root, string installData, List<ScanHit> hits, HashSet<string> roots, Func<bool> canceled,
            Func<string, string, string> readRegistry)
        {
            var dirs = new Queue<string>();
            dirs.Enqueue(installData);
            int inspectedDirs = 0;
            int inspectedFiles = 0;
            while (dirs.Count != 0 && inspectedFiles < EaManifestLimit && !Stop(canceled))
            {
                string dir = dirs.Dequeue();
                inspectedDirs++;
                try
                {
                    foreach (string file in Directory.EnumerateFiles(dir, "*.xml"))
                    {
                        if (Stop(canceled) || inspectedFiles >= EaManifestLimit) return;
                        inspectedFiles++;
                        if ((File.GetAttributes(file) & FileAttributes.ReparsePoint) == 0)
                            AddEaManifest(root, file, hits, roots, readRegistry);
                    }
                    foreach (string child in Directory.EnumerateDirectories(dir))
                    {
                        if (dirs.Count + inspectedDirs >= EaManifestLimit) break;
                        if (Stop(canceled)) return;
                        if ((File.GetAttributes(child) & FileAttributes.ReparsePoint) == 0) dirs.Enqueue(child);
                    }
                }
                catch
                {
                }
            }
        }

        private static void AddEaManifest(string root, string file, List<ScanHit> hits, HashSet<string> roots,
            Func<string, string, string> readRegistry)
        {
            XmlDocument manifest = ReadLocalManifest(file);
            if (manifest == null) return;
            const string gameTitle = "//*[local-name()='gameTitle']";
            XmlNode title = manifest.SelectSingleNode(gameTitle + "[starts-with(@locale,'en')]") ?? manifest.SelectSingleNode(gameTitle);
            string name = title == null ? null : title.InnerText.Trim();
            string dir = null;
            var candidates = new List<string>();
            foreach (XmlElement node in manifest.SelectNodes("//*[local-name()='installLocation' or local-name()='installPath' or local-name()='installDir' or local-name()='filePath']"))
            {
                string path = ResolveEaManifestPath(node.InnerText, readRegistry);
                if (path == null) continue;
                if (string.Equals(Path.GetExtension(path), ".exe", StringComparison.OrdinalIgnoreCase))
                    candidates.Add(path);
                else if (dir == null && Directory.Exists(path))
                    dir = path;
            }
            if (dir == null)
            {
                string existing = candidates.Find(File.Exists);
                if (existing != null) dir = Path.GetDirectoryName(existing);
            }
            if (IsEaGameDirectory(dir, name)) AddManifestHits(root, hits, roots, name, dir, candidates);
        }

        private static string ResolveEaManifestPath(string value, Func<string, string, string> readRegistry)
        {
            const string machineKey = "[HKEY_LOCAL_MACHINE\\";
            string path = value.Trim().Trim('"').Replace('/', '\\');
            if (!path.StartsWith(machineKey, StringComparison.OrdinalIgnoreCase)) return CleanEaPath(path);
            int close = path.IndexOf(']');
            if (readRegistry == null || close <= machineKey.Length) return null;
            string reference = path.Substring(machineKey.Length, close - machineKey.Length);
            int delimiter = reference.LastIndexOf('\\');
            if (delimiter <= 0 || delimiter == reference.Length - 1) return null;
            string key = reference.Substring(0, delimiter);
            string keyForValidation = key.StartsWith("SOFTWARE\\WOW6432Node\\", StringComparison.OrdinalIgnoreCase)
                ? "SOFTWARE\\" + key.Substring("SOFTWARE\\WOW6432Node\\".Length) : key;
            string name = reference.Substring(delimiter + 1);
            if (!Array.Exists(EaRegistryRoots, candidate => string.Equals(candidate, keyForValidation, StringComparison.OrdinalIgnoreCase)
                || keyForValidation.StartsWith(candidate + "\\", StringComparison.OrdinalIgnoreCase))
                || !Array.Exists(EaInstallValues, candidate => string.Equals(candidate, name, StringComparison.OrdinalIgnoreCase))) return null;
            string dir = CleanEaPath(readRegistry(key, name));
            if (dir == null) return null;
            string suffix = path.Substring(close + 1).TrimStart('\\');
            if (suffix.Length == 0) return dir;
            if (Path.IsPathRooted(suffix) || suffix.IndexOf(':') >= 0) return null;
            string resolved = CleanEaPath(Path.Combine(dir, suffix));
            return UnderRoot(resolved, dir) ? resolved : null;
        }

        private static string CleanEaPath(string path)
        {
            string clean = CleanDir(path);
            return clean != null && clean.Length > 3 && clean[1] == ':' && clean[2] == '\\' ? clean : null;
        }

        private static string ReadEaInstallValue(string path, string name)
        {
            foreach (RegistryView view in EaRegistryViews)
            {
                try
                {
                    using (RegistryKey machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view))
                    using (RegistryKey key = machine.OpenSubKey(path))
                    {
                        string value = key == null ? null : key.GetValue(name) as string;
                        if (!string.IsNullOrWhiteSpace(value)) return value;
                    }
                }
                catch
                {
                }
            }
            return null;
        }

        private static bool IsEaGameDirectory(string dir, string name)
        {
            return dir != null && !EaClients.Contains(name) && !EaClients.Contains(Path.GetFileName(dir)) && !IsSystemOrTooBroad(dir);
        }
    }
}
