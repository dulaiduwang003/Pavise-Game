using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace PaviseApp
{
    internal static class GameScan
    {
        private sealed class ShortcutDirectory
        {
            internal string Path;

            internal int Depth;
        }

        private const int ShortcutDirectoryLimit = 128;

        private const int ShortcutFileLimit = 1024;

        private const int ShortcutRootLimit = 128;

        private const int ShortcutDepthLimit = 4;

        private static readonly HashSet<string> SkipDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "windows", "programdata", "$recycle.bin", "system volume information", "recovery", "perflogs", "onedrivetemp", "node_modules", ".git", "temp",
            "tmp", "cache", "__pycache__", "easyanticheat", "easyanticheat_eos", "battleye", "tenprotect"
        };

        private static readonly HashSet<string> GenericDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "bin", "bin64", "binaries", "win64", "win32", "x64", "x86", "game", "games", "retail",
            "shipping", "engine", "content", "data", "app"
        };

        private static readonly HashSet<string> GenericDirTokens = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "bin", "bin64", "binaries", "win64", "win32", "x64", "x86", "game", "games", "retail",
            "shipping", "engine", "content", "data", "app", "client"
        };

        private static bool IsSystemWideDirName(string name)
        {
            if (string.IsNullOrEmpty(name) || name.EndsWith(":", StringComparison.Ordinal))
            {
                return true;
            }
            if (!name.Equals("program files", StringComparison.OrdinalIgnoreCase) && !name.Equals("program files (x86)", StringComparison.OrdinalIgnoreCase) && !name.Equals("common files", StringComparison.OrdinalIgnoreCase) && !name.Equals("users", StringComparison.OrdinalIgnoreCase) && !name.Equals("desktop", StringComparison.OrdinalIgnoreCase) && !name.Equals("downloads", StringComparison.OrdinalIgnoreCase))
            {
                return name.Equals("documents", StringComparison.OrdinalIgnoreCase);
            }
            return true;
        }

        internal static bool IsGenericDirName(string name)
        {
            if (string.IsNullOrEmpty(name))
            {
                return false;
            }
            if (GenericDirs.Contains(name))
            {
                return true;
            }
            string[] nameParts = name.Split('_', '-', ' ', '.');
            if (nameParts.Length < 2)
            {
                return false;
            }
            int processedCount = 0;
            string[] textEntries = nameParts;
            foreach (string entryText in textEntries)
            {
                if (entryText.Length != 0)
                {
                    if (!GenericDirTokens.Contains(entryText))
                    {
                        return false;
                    }
                    processedCount++;
                }
            }
            return processedCount >= 2;
        }

        public static List<ScanHit> RunManifests(Func<bool> canceled)
        {
            List<ScanHit> list = new List<ScanHit>();
            HashSet<string> roots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            CollectManifests(null, list, roots, canceled);
            return list;
        }

        private static void CollectManifests(string root, List<ScanHit> hits, HashSet<string> roots, Func<bool> canceled)
        {
            try
            {
                FromSteam(root, hits, roots);
            }
            catch
            {
            }
            if (Stop(canceled))
            {
                return;
            }
            try
            {
                FromEpic(root, hits, roots);
            }
            catch
            {
            }
            if (Stop(canceled))
            {
                return;
            }
            try
            {
                FromGog(root, hits, roots);
            }
            catch
            {
            }
            if (Stop(canceled))
            {
                return;
            }
            try
            {
                FromUbisoft(root, hits, roots);
            }
            catch
            {
            }
            if (Stop(canceled))
            {
                return;
            }
            try
            {
                FromRiot(root, hits, roots);
            }
            catch
            {
            }
            if (Stop(canceled))
            {
                return;
            }
            try
            {
                FromWeGameApps(root, hits, roots);
            }
            catch
            {
            }
            if (Stop(canceled))
            {
                return;
            }
            try
            {
                FromBattleNet(root, hits, roots);
            }
            catch
            {
            }
            if (Stop(canceled))
            {
                return;
            }
            try
            {
                FromEa(root, hits, roots);
            }
            catch
            {
            }
            if (Stop(canceled))
            {
                return;
            }
            try
            {
                FromXbox(root, hits, roots);
            }
            catch
            {
            }
            if (Stop(canceled))
            {
                return;
            }
            try
            {
                FromMicrosoftStore(root, hits, roots);
            }
            catch
            {
            }
            if (Stop(canceled))
            {
                return;
            }
            try
            {
                FromInstalled(root, hits, roots, canceled);
            }
            catch
            {
            }
            if (Stop(canceled))
            {
                return;
            }
            try
            {
                FromShortcuts(root, hits, roots, canceled);
            }
            catch
            {
            }
        }

        private static bool Stop(Func<bool> canceled)
        {
            if (canceled != null)
            {
                return canceled();
            }
            return false;
        }

        private static bool UnderRoot(string dir, string root)
        {
            if (string.IsNullOrEmpty(root))
            {
                return dir != null;
            }
            string value = root.TrimEnd('\\') + "\\";
            if (dir != null)
            {
                return (dir.TrimEnd('\\') + "\\").StartsWith(value, StringComparison.OrdinalIgnoreCase);
            }
            return false;
        }

        private static void AddManifestHits(string root, List<ScanHit> hits, HashSet<string> roots, string name, string dir, IList<string> exeCandidates)
        {
            dir = CleanDir(dir);
            if (dir == null || !UnderRoot(dir, root) || !Directory.Exists(dir) || roots.Contains(dir))
            {
                return;
            }
            if (string.IsNullOrEmpty(name))
            {
                name = Path.GetFileName(dir);
            }
            List<string> primary = new List<string>();
            List<string> helpers = new List<string>();
            HashSet<string> seenResolved = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (exeCandidates != null)
            {
                for (int i = 0; i < exeCandidates.Count; i++)
                {
                    string candidate = exeCandidates[i];
                    if (string.IsNullOrWhiteSpace(candidate))
                    {
                        continue;
                    }
                    try
                    {
                        string resolvedCandidate = Environment.ExpandEnvironmentVariables(candidate.Trim().Trim('"')).Replace('/', '\\');
                        if (!Path.IsPathRooted(resolvedCandidate))
                        {
                            resolvedCandidate = Path.Combine(dir, resolvedCandidate);
                        }
                        resolvedCandidate = Path.GetFullPath(resolvedCandidate);
                        if (!UnderRoot(resolvedCandidate, dir) || !string.Equals(Path.GetExtension(resolvedCandidate), ".exe", StringComparison.OrdinalIgnoreCase) || IsJunkName(resolvedCandidate))
                        {
                            continue;
                        }
                        string executablePath;
                        string error;
                        if (GameExecutableResolver.TryResolve(resolvedCandidate, out executablePath, out error) && executablePath != null && seenResolved.Add(executablePath))
                        {
                            string baseName = Path.GetFileNameWithoutExtension(executablePath);
                            if (string.Equals(baseName, "gamelaunchhelper", StringComparison.OrdinalIgnoreCase))
                            {
                                helpers.Add(executablePath);
                            }
                            else
                            {
                                primary.Add(executablePath);
                            }
                        }
                    }
                    catch
                    {
                    }
                }
            }
            List<string> chosen = primary.Count > 0 ? primary : helpers;
            if (chosen.Count > 0)
            {
                bool needsChoice = chosen.Count > 1;
                for (int i = 0; i < chosen.Count; i++)
                {
                    AddUniqueManifestEntry(hits, name, dir, chosen[i], needsChoice);
                }
                roots.Add(dir);
                return;
            }
            AddManifestHit(root, hits, roots, name, dir, null);
        }

        internal static void AddManifestHit(string root, List<ScanHit> hits, HashSet<string> roots, string name, string dir, string exePath)
        {
            dir = CleanDir(dir);
            if (dir == null || !UnderRoot(dir, root) || !Directory.Exists(dir) || roots.Contains(dir))
            {
                return;
            }
            if (string.IsNullOrEmpty(name))
            {
                name = Path.GetFileName(dir);
            }
            string executablePath = null;
            if (!string.IsNullOrWhiteSpace(exePath))
            {
                try
                {
                    string replaceResult = Environment.ExpandEnvironmentVariables(exePath.Trim().Trim('"')).Replace('/', '\\');
                    if (!Path.IsPathRooted(replaceResult))
                    {
                        replaceResult = Path.Combine(dir, replaceResult);
                    }
                    replaceResult = Path.GetFullPath(replaceResult);
                    if (UnderRoot(replaceResult, dir) && string.Equals(Path.GetExtension(replaceResult), ".exe", StringComparison.OrdinalIgnoreCase) && !IsJunkName(replaceResult))
                    {
                        string error;
                        GameExecutableResolver.TryResolve(replaceResult, out executablePath, out error);
                    }
                }
                catch
                {
                }
            }
            List<ExecutableCandidateFacts> list = null;
            if (executablePath == null)
            {
                list = ExecutableCandidateProbe.ListCandidates(dir, 24, out executablePath);
            }
            bool hasExecutable = executablePath != null;
            if (executablePath != null)
            {
                AddUniqueManifestEntry(hits, name, dir, executablePath, false);
            }
            else
            {
                foreach (ExecutableCandidateFacts item in list)
                {
                    if (ExecutableCandidateProbe.Rank(item) > 0)
                    {
                        hasExecutable = true;
                        AddUniqueManifestEntry(hits, name, dir, item.Path, true);
                    }
                }
            }
            if (hasExecutable)
            {
                roots.Add(dir);
            }
        }

        private static void AddUniqueManifestEntry(List<ScanHit> hits, string name, string dir, string exe, bool needsChoice)
        {
            foreach (ScanHit hit in hits)
            {
                if (string.Equals(hit.Exe, exe, StringComparison.OrdinalIgnoreCase))
                {
                    return;
                }
            }
            hits.Add(new ScanHit
            {
                Name = name,
                Proc = Path.GetFileNameWithoutExtension(exe),
                Root = dir,
                Exe = exe,
                NeedsChoice = needsChoice
            });
        }

        private static void FromInstalled(string root, List<ScanHit> hits, HashSet<string> roots, Func<bool> canceled)
        {
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            RegistryKey[] registryKeyItems = new RegistryKey[3]
            {
                Registry.LocalMachine,
                Registry.LocalMachine,
                Registry.CurrentUser
            };
            string[] textEntries = new string[3] { "SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\Uninstall", "SOFTWARE\\WOW6432Node\\Microsoft\\Windows\\CurrentVersion\\Uninstall", "SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\Uninstall" };
            for (int i = 0; i < registryKeyItems.Length; i++)
            {
                if (Stop(canceled))
                {
                    break;
                }
                try
                {
                    ScanUninstallHive(registryKeyItems[i], textEntries[i], root, hits, roots, seen, canceled);
                }
                catch
                {
                }
            }
        }

        internal static void ScanUninstallHive(RegistryKey hive, string path, string root, List<ScanHit> hits, HashSet<string> roots, HashSet<string> seen, Func<bool> canceled)
        {
            using (RegistryKey registryKey = hive.OpenSubKey(path))
            {
                if (registryKey == null)
                {
                    return;
                }
                string[] subKeyNames = registryKey.GetSubKeyNames();
                foreach (string name in subKeyNames)
                {
                    if (Stop(canceled))
                    {
                        break;
                    }
                    try
                    {
                        using (RegistryKey registryKey2 = registryKey.OpenSubKey(name))
                        {
                            if (registryKey2 != null && (!(registryKey2.GetValue("SystemComponent") is int) || (int)registryKey2.GetValue("SystemComponent") == 0) && registryKey2.GetValue("ParentKeyName") == null)
                            {
                                string[] candidates = InstalledDirectoryCandidates(registryKey2.GetValue("InstallLocation") as string, registryKey2.GetValue("DisplayIcon") as string, registryKey2.GetValue("UninstallString") as string, registryKey2.GetValue("InstallSource") as string);
                                ScanInstalledRecord(registryKey2.GetValue("DisplayName") as string, candidates, root, hits, roots, seen, canceled);
                            }
                        }
                    }
                    catch
                    {
                    }
                }
            }
        }

        internal static string[] InstalledDirectoryCandidates(string installLocation, string displayIcon, string uninstallString, string installSource)
        {
            List<string> list = new List<string>();
            HashSet<string> unique = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            AddInstalledDirectoryCandidate(installLocation, list, unique);
            AddInstalledCommandDirectories(displayIcon, list, unique);
            AddInstalledCommandDirectories(uninstallString, list, unique);
            AddInstalledDirectoryCandidate(installSource, list, unique);
            return list.ToArray();
        }

        private static void AddInstalledDirectoryCandidate(string value, List<string> candidates, HashSet<string> unique)
        {
            string cleanDirResult = CleanDir(value);
            if (cleanDirResult != null && unique.Add(cleanDirResult))
            {
                candidates.Add(cleanDirResult);
            }
        }

        private static void AddInstalledCommandDirectories(string command, List<string> candidates, HashSet<string> unique)
        {
            string installedCommandTargetResult = InstalledCommandTarget(command);
            if (installedCommandTargetResult != null)
            {
                AddInstalledDirectoryCandidate(InferGameRoot(installedCommandTargetResult), candidates, unique);
                AddInstalledDirectoryCandidate(Path.GetDirectoryName(installedCommandTargetResult), candidates, unique);
            }
        }

        internal static void ScanInstalledRecord(string name, string[] candidates, string root, List<ScanHit> hits, HashSet<string> roots, HashSet<string> seen, Func<bool> canceled)
        {
            if (candidates == null)
            {
                return;
            }
            foreach (string value in candidates)
            {
                if (Stop(canceled))
                {
                    break;
                }
                try
                {
                    string cleanDirResult = CleanDir(value);
                    if (cleanDirResult == null || !UnderRoot(cleanDirResult, root) || !Directory.Exists(cleanDirResult) || IsSystemOrTooBroad(cleanDirResult) || IsSystemWideDirName(Path.GetFileName(cleanDirResult)))
                    {
                        continue;
                    }
                    foreach (ScanHit hit in hits)
                    {
                        if (!string.IsNullOrEmpty(hit.Root) && UnderRoot(cleanDirResult, hit.Root))
                        {
                            return;
                        }
                    }
                    if (roots.Contains(cleanDirResult))
                    {
                        foreach (ScanHit hit2 in hits)
                        {
                            if (!string.IsNullOrEmpty(hit2.Exe) && UnderRoot(hit2.Exe, cleanDirResult))
                            {
                                return;
                            }
                        }
                    }
                    else if (seen.Add(cleanDirResult) && LooksLikeGameDir(cleanDirResult, 3))
                    {
                        AddManifestHit(root, hits, roots, name, cleanDirResult, null);
                        if (roots.Contains(cleanDirResult))
                        {
                            break;
                        }
                    }
                }
                catch
                {
                }
            }
        }

        private static string CleanDir(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return null;
            }
            try
            {
                string path = Environment.ExpandEnvironmentVariables(value.Trim().Trim('"')).Replace('/', '\\');
                if (!Path.IsPathRooted(path))
                {
                    return null;
                }
                path = Path.GetFullPath(path).TrimEnd('\\');
                return (path.Length >= 4) ? path : null;
            }
            catch
            {
                return null;
            }
        }

        private static string InstalledCommandTarget(string command)
        {
            if (string.IsNullOrEmpty(command))
            {
                return null;
            }
            try
            {
                string expandEnvironmentVariablesResult = Environment.ExpandEnvironmentVariables(command.Trim());
                if (expandEnvironmentVariablesResult.StartsWith("\""))
                {
                    int matchIndex = expandEnvironmentVariablesResult.IndexOf('"', 1);
                    if (matchIndex <= 1)
                    {
                        return null;
                    }
                    expandEnvironmentVariablesResult = expandEnvironmentVariablesResult.Substring(1, matchIndex - 1);
                }
                else
                {
                    int installedCommandTargetValue = 0;
                    while (installedCommandTargetValue < expandEnvironmentVariablesResult.Length)
                    {
                        int matchIndex2 = expandEnvironmentVariablesResult.IndexOf(".exe", installedCommandTargetValue, StringComparison.OrdinalIgnoreCase);
                        if (matchIndex2 < 0)
                        {
                            break;
                        }
                        int matchIndex2Offset = matchIndex2 + 4;
                        if (matchIndex2Offset == expandEnvironmentVariablesResult.Length || char.IsWhiteSpace(expandEnvironmentVariablesResult[matchIndex2Offset]) || expandEnvironmentVariablesResult[matchIndex2Offset] == ',')
                        {
                            expandEnvironmentVariablesResult = expandEnvironmentVariablesResult.Substring(0, matchIndex2Offset);
                            break;
                        }
                        installedCommandTargetValue = matchIndex2Offset;
                    }
                    int matchIndex3 = expandEnvironmentVariablesResult.LastIndexOf(',');
                    int result;
                    if (matchIndex3 > 0 && int.TryParse(expandEnvironmentVariablesResult.Substring(matchIndex3 + 1).Trim(), out result))
                    {
                        expandEnvironmentVariablesResult = expandEnvironmentVariablesResult.Substring(0, matchIndex3);
                    }
                }
                return CleanDir(expandEnvironmentVariablesResult);
            }
            catch
            {
                return null;
            }
        }

        private static bool IsSystemOrTooBroad(string dir)
        {
            string folderPath = null;
            string b = null;
            string b2 = null;
            string b3 = null;
            string b4 = null;
            try
            {
                folderPath = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
                b = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
                b2 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
                b3 = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
                b4 = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            }
            catch
            {
            }
            if (!string.IsNullOrEmpty(folderPath) && (Same(dir, folderPath) || UnderRoot(dir, folderPath)))
            {
                return true;
            }
            if (Same(dir, b) || Same(dir, b2) || Same(dir, b3) || Same(dir, b4))
            {
                return true;
            }
            try
            {
                string directoryName = Path.GetDirectoryName(dir.TrimEnd('\\'));
                if (string.IsNullOrEmpty(directoryName))
                {
                    return true;
                }
            }
            catch
            {
                return true;
            }
            return false;
        }

        private static bool Same(string a, string b)
        {
            if (string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b))
            {
                return false;
            }
            return string.Equals(a.TrimEnd('\\'), b.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
        }

        internal static bool LooksLikeGameDir(string dir, int depth)
        {
            string[] files;
            string[] directories;
            try
            {
                if ((File.GetAttributes(dir) & FileAttributes.ReparsePoint) != 0)
                {
                    return false;
                }
                files = Directory.GetFiles(dir);
                directories = Directory.GetDirectories(dir);
            }
            catch
            {
                return false;
            }
            if (HasGameSignals(files, directories))
            {
                return true;
            }
            if (depth <= 1)
            {
                return false;
            }
            int looksLikeGameDirValue = 0;
            string[] directoriesSnapshot = directories;
            foreach (string entryText in directoriesSnapshot)
            {
                if (++looksLikeGameDirValue > 24)
                {
                    break;
                }
                string fileName = Path.GetFileName(entryText);
                if (fileName.Length != 0 && fileName[0] != '.' && !SkipDirs.Contains(fileName) && LooksLikeGameDir(entryText, depth - 1))
                {
                    return true;
                }
            }
            return false;
        }

        private static bool HasGameSignals(string[] files, string[] subs)
        {
            bool hasChromiumFiles = false;
            bool hasNwRuntime = false;
            bool hasWebContent = false;
            foreach (string path in files)
            {
                string toLowerInvariantResult = Path.GetFileName(path).ToLowerInvariant();
                switch (toLowerInvariantResult)
                {
                case "unityplayer.dll":
                case "gameassembly.dll":
                    return true;
                case "steam_api.dll":
                case "steam_api64.dll":
                case "steam_appid.txt":
                    return true;
                case "eossdk-win64-shipping.dll":
                    return true;
                case "data.win":
                    return true;
                case "data.pck":
                    return true;
                }
                if (toLowerInvariantResult.EndsWith(".rpa"))
                {
                    return true;
                }
                if (toLowerInvariantResult.EndsWith(".vpk"))
                {
                    return true;
                }
                if (toLowerInvariantResult.StartsWith("pakchunk") && toLowerInvariantResult.EndsWith(".pak"))
                {
                    return true;
                }
                if (toLowerInvariantResult == "fna.dll" || toLowerInvariantResult == "monogame.framework.dll")
                {
                    return true;
                }
                if (toLowerInvariantResult.EndsWith("-win64-shipping.exe") || toLowerInvariantResult.EndsWith("-win32-shipping.exe"))
                {
                    return true;
                }
                if (toLowerInvariantResult.EndsWith(".dll") && (toLowerInvariantResult.StartsWith("bink") || toLowerInvariantResult.StartsWith("fmod") || toLowerInvariantResult.StartsWith("crysystem")))
                {
                    return true;
                }
                if (toLowerInvariantResult == "mss32.dll" || toLowerInvariantResult == "mss64.dll")
                {
                    return true;
                }
                if (toLowerInvariantResult.StartsWith("goggame-"))
                {
                    return true;
                }
                switch (toLowerInvariantResult)
                {
                case "steam_emu.ini":
                case "onlinefix.ini":
                case "cream_api.ini":
                    return true;
                }
                if (toLowerInvariantResult.StartsWith("tersafe"))
                {
                    return true;
                }
                if (toLowerInvariantResult == ".build.info")
                {
                    return true;
                }
                if (toLowerInvariantResult == "nw.dll")
                {
                    hasNwRuntime = true;
                }
                switch (toLowerInvariantResult)
                {
                case "icudtl.dat":
                case "chrome_100_percent.pak":
                case "v8_context_snapshot.bin":
                case "app.asar":
                    hasChromiumFiles = true;
                    break;
                }
            }
            foreach (string path2 in subs)
            {
                switch (Path.GetFileName(path2).ToLowerInvariant())
                {
                case "easyanticheat":
                case "easyanticheat_eos":
                case "battleye":
                case "tenprotect":
                    return true;
                case "renpy":
                    return true;
                case "www":
                    hasWebContent = true;
                    break;
                }
            }
            if (hasNwRuntime && hasWebContent)
            {
                return true;
            }
            if (hasChromiumFiles)
            {
                return false;
            }
            foreach (string filePath in files)
            {
                string toLowerInvariantResult2 = Path.GetFileName(filePath).ToLowerInvariant();
                if (!toLowerInvariantResult2.EndsWith(".exe") || IsJunkName(toLowerInvariantResult2))
                {
                    continue;
                }
                try
                {
                    if (new FileInfo(filePath).Length >= 209715200)
                    {
                        return true;
                    }
                }
                catch
                {
                }
            }
            return false;
        }

        internal static string InferGameRoot(string executablePath)
        {
            if (string.IsNullOrWhiteSpace(executablePath))
            {
                return null;
            }
            string fullPathSnapshot;
            try
            {
                string fullPath = Path.GetFullPath(executablePath.Trim().Trim('"'));
                fullPathSnapshot = (Directory.Exists(fullPath) ? fullPath : Path.GetDirectoryName(fullPath));
            }
            catch
            {
                return null;
            }
            if (string.IsNullOrEmpty(fullPathSnapshot))
            {
                return null;
            }
            for (int i = 0; i < 4; i++)
            {
                string fileName;
                try
                {
                    fileName = Path.GetFileName(fullPathSnapshot.TrimEnd('\\'));
                }
                catch
                {
                    break;
                }
                if (string.IsNullOrEmpty(fileName) || !IsGenericDirName(fileName))
                {
                    break;
                }
                string directoryName;
                try
                {
                    directoryName = Path.GetDirectoryName(fullPathSnapshot.TrimEnd('\\'));
                }
                catch
                {
                    break;
                }
                if (string.IsNullOrEmpty(directoryName))
                {
                    break;
                }
                fullPathSnapshot = directoryName;
            }
            return fullPathSnapshot;
        }

        private static bool IsJunkName(string name)
        {
            return GameSessionDetector.ElectionVetoed(Path.GetFileNameWithoutExtension(name ?? ""), null);
        }

        private static void FromSteam(string root, List<ScanHit> hits, HashSet<string> roots)
        {
            string getValueOffset = null;
            try
            {
                getValueOffset = Registry.GetValue("HKEY_CURRENT_USER\\Software\\Valve\\Steam", "SteamPath", null) as string;
            }
            catch
            {
            }
            if (string.IsNullOrEmpty(getValueOffset))
            {
                try
                {
                    getValueOffset = Registry.GetValue("HKEY_LOCAL_MACHINE\\SOFTWARE\\WOW6432Node\\Valve\\Steam", "InstallPath", null) as string;
                }
                catch
                {
                }
            }
            if (!string.IsNullOrEmpty(getValueOffset))
            {
                FromSteamLibraries(getValueOffset.Replace('/', '\\'), root, hits, roots);
            }
        }

        internal static void FromSteamLibraries(string steam, string root, List<ScanHit> hits, HashSet<string> roots)
        {
            HashSet<string> hashSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            hashSet.Add(steam);
            string path = Path.Combine(steam, "steamapps\\libraryfolders.vdf");
            try
            {
                if (File.Exists(path))
                {
                    foreach (Match item in Regex.Matches(File.ReadAllText(path), "\"(?:path|[0-9]+)\"\\s+\"((?:\\\\.|[^\"\\\\])*)\"", RegexOptions.IgnoreCase))
                    {
                        try
                        {
                            string replaceResult = item.Groups[1].Value.Replace("\\\\", "\\").Replace('/', '\\');
                            if (Path.IsPathRooted(replaceResult))
                            {
                                hashSet.Add(replaceResult);
                            }
                        }
                        catch
                        {
                        }
                    }
                }
            }
            catch
            {
            }
            foreach (string item2 in hashSet)
            {
                string steamappsPath;
                string[] files;
                try
                {
                    steamappsPath = Path.Combine(item2, "steamapps");
                    files = Directory.GetFiles(steamappsPath, "appmanifest_*.acf");
                }
                catch
                {
                    continue;
                }
                string[] filesSnapshot = files;
                foreach (string path2 in filesSnapshot)
                {
                    try
                    {
                        string input = File.ReadAllText(path2);
                        Match match2 = Regex.Match(input, "\"name\"\\s+\"([^\"]+)\"");
                        Match match3 = Regex.Match(input, "\"installdir\"\\s+\"([^\"]+)\"");
                        if (match3.Success)
                        {
                            string name = (match2.Success ? match2.Groups[1].Value : null);
                            AddManifestHit(root, hits, roots, name, Path.Combine(steamappsPath, "common\\" + match3.Groups[1].Value), null);
                        }
                    }
                    catch
                    {
                    }
                }
            }
        }

        internal static string JsonStr(string json, string key)
        {
            if (string.IsNullOrEmpty(json) || key == null)
            {
                return null;
            }
            for (int i = 0; i < json.Length; i++)
            {
                if (json[i] != '"')
                {
                    continue;
                }
                string value;
                if (!ReadJsonString(json, ref i, out value))
                {
                    return null;
                }
                if (!string.Equals(value, key, StringComparison.Ordinal))
                {
                    i--;
                    continue;
                }
                int j;
                for (j = i; j < json.Length && char.IsWhiteSpace(json[j]); j++)
                {
                }
                if (j >= json.Length || json[j] != ':')
                {
                    i--;
                    continue;
                }
                for (j++; j < json.Length && char.IsWhiteSpace(json[j]); j++)
                {
                }
                string value2;
                if (!ReadJsonString(json, ref j, out value2))
                {
                    return null;
                }
                return value2;
            }
            return null;
        }

        private static bool ReadJsonString(string json, ref int offset, out string value)
        {
            value = null;
            if (offset >= json.Length || json[offset] != '"')
            {
                return false;
            }
            offset++;
            StringBuilder stringBuilder = new StringBuilder();
            while (offset < json.Length)
            {
                char c = json[offset++];
                if (c == '"')
                {
                    value = stringBuilder.ToString();
                    return true;
                }
                if (c < ' ')
                {
                    return false;
                }
                if (c != '\\')
                {
                    stringBuilder.Append(c);
                    continue;
                }
                if (offset >= json.Length)
                {
                    return false;
                }
                switch (json[offset++])
                {
                case '"':
                    stringBuilder.Append('"');
                    break;
                case '\\':
                    stringBuilder.Append('\\');
                    break;
                case '/':
                    stringBuilder.Append('/');
                    break;
                case 'b':
                    stringBuilder.Append('\b');
                    break;
                case 'f':
                    stringBuilder.Append('\f');
                    break;
                case 'n':
                    stringBuilder.Append('\n');
                    break;
                case 'r':
                    stringBuilder.Append('\r');
                    break;
                case 't':
                    stringBuilder.Append('\t');
                    break;
                case 'u':
                {
                    if (json.Length - offset < 4)
                    {
                        return false;
                    }
                    int jsonStringValue = 0;
                    for (int i = 0; i < 4; i++)
                    {
                        char c2 = json[offset++];
                        int remainingC2 = ((c2 >= '0' && c2 <= '9') ? (c2 - 48) : ((c2 >= 'a' && c2 <= 'f') ? (c2 - 97 + 10) : ((c2 >= 'A' && c2 <= 'F') ? (c2 - 65 + 10) : (-1))));
                        if (remainingC2 < 0)
                        {
                            return false;
                        }
                        jsonStringValue = jsonStringValue * 16 + remainingC2;
                    }
                    stringBuilder.Append((char)jsonStringValue);
                    break;
                }
                default:
                    return false;
                }
            }
            return false;
        }

        private static void FromEpic(string root, List<ScanHit> hits, HashSet<string> roots)
        {
            string mdir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Epic\\EpicGamesLauncher\\Data\\Manifests");
            FromEpicManifests(mdir, root, hits, roots);
        }

        internal static void FromEpicManifests(string mdir, string root, List<ScanHit> hits, HashSet<string> roots)
        {
            string[] files;
            try
            {
                files = Directory.GetFiles(mdir, "*.item");
            }
            catch
            {
                return;
            }
            string[] filesSnapshot = files;
            foreach (string path in filesSnapshot)
            {
                try
                {
                    string json = File.ReadAllText(path);
                    string jsonStrResult = JsonStr(json, "InstallLocation");
                    if (jsonStrResult != null)
                    {
                        string jsonStrResult2 = JsonStr(json, "LaunchExecutable");
                        string exePath = ((jsonStrResult2 != null && jsonStrResult2.Length > 0) ? Path.Combine(jsonStrResult, jsonStrResult2.Replace('/', '\\')) : null);
                        AddManifestHit(root, hits, roots, JsonStr(json, "DisplayName"), jsonStrResult, exePath);
                    }
                }
                catch
                {
                }
            }
        }

        private static void FromGog(string root, List<ScanHit> hits, HashSet<string> roots)
        {
            string[] textEntries = new string[2] { "SOFTWARE\\WOW6432Node\\GOG.com\\Games", "SOFTWARE\\GOG.com\\Games" };
            string[] textEntries2 = textEntries;
            foreach (string name in textEntries2)
            {
                using (RegistryKey registryKey = Registry.LocalMachine.OpenSubKey(name))
                {
                    if (registryKey == null)
                    {
                        continue;
                    }
                    string[] subKeyNames = registryKey.GetSubKeyNames();
                    foreach (string name2 in subKeyNames)
                    {
                        try
                        {
                            using (RegistryKey registryKey2 = registryKey.OpenSubKey(name2))
                            {
                                if (registryKey2 != null)
                                {
                                    string dir = registryKey2.GetValue("path") as string;
                                    string exePath = registryKey2.GetValue("exe") as string;
                                    AddManifestHit(root, hits, roots, registryKey2.GetValue("gameName") as string, dir, exePath);
                                }
                            }
                        }
                        catch
                        {
                        }
                    }
                }
            }
        }

        private static void FromUbisoft(string root, List<ScanHit> hits, HashSet<string> roots)
        {
            using (RegistryKey registryKey = Registry.LocalMachine.OpenSubKey("SOFTWARE\\WOW6432Node\\Ubisoft\\Launcher\\Installs"))
            {
                if (registryKey == null)
                {
                    return;
                }
                string[] subKeyNames = registryKey.GetSubKeyNames();
                foreach (string name in subKeyNames)
                {
                    try
                    {
                        using (RegistryKey registryKey2 = registryKey.OpenSubKey(name))
                        {
                            if (registryKey2 != null)
                            {
                                AddManifestHit(root, hits, roots, null, registryKey2.GetValue("InstallDir") as string, null);
                            }
                        }
                    }
                    catch
                    {
                    }
                }
            }
        }

        private static string[] FixedDriveRoots()
        {
            List<string> list = new List<string>();
            try
            {
                DriveInfo[] drives = DriveInfo.GetDrives();
                foreach (DriveInfo driveInfo in drives)
                {
                    try
                    {
                        if (driveInfo.IsReady)
                        {
                            list.Add(driveInfo.RootDirectory.FullName);
                        }
                    }
                    catch
                    {
                    }
                }
            }
            catch
            {
            }
            return list.ToArray();
        }

        internal static string ParseGamingRootFile(string filePath)
        {
            if (string.IsNullOrEmpty(filePath) || !File.Exists(filePath))
            {
                return null;
            }
            byte[] bytes;
            try
            {
                bytes = File.ReadAllBytes(filePath);
            }
            catch
            {
                return null;
            }
            if (bytes == null || bytes.Length < 10)
            {
                return null;
            }
            if (bytes[0] != (byte)'R' || bytes[1] != (byte)'G' || bytes[2] != (byte)'B' || bytes[3] != (byte)'X')
            {
                return null;
            }
            string relative = Encoding.Unicode.GetString(bytes, 8, bytes.Length - 8);
            int nul = relative.IndexOf('\0');
            if (nul >= 0)
            {
                relative = relative.Substring(0, nul);
            }
            relative = relative.Replace('/', '\\').Trim().Trim('\\');
            return relative.Length == 0 ? null : relative;
        }

        private static List<string> ReadMicrosoftGameConfig(string configPath, string baseDir, ref string name)
        {
            List<string> exes = new List<string>();
            if (string.IsNullOrEmpty(configPath) || !File.Exists(configPath))
            {
                return exes;
            }
            string input = File.ReadAllText(configPath);
            foreach (Match match in Regex.Matches(input, "<Executable[^>]*\\bName\\s*=\\s*\"([^\"]+)\"", RegexOptions.IgnoreCase))
            {
                string combinedPath = Path.Combine(baseDir, DecodeXmlEntities(match.Groups[1].Value).Replace('/', '\\'));
                if (File.Exists(combinedPath))
                {
                    exes.Add(combinedPath);
                }
            }
            Match match2 = Regex.Match(input, "DefaultDisplayName\\s*=\\s*\"([^\"]+)\"", RegexOptions.IgnoreCase);
            if (match2.Success)
            {
                string displayName = DecodeXmlEntities(match2.Groups[1].Value).Trim();
                if (displayName.Length > 0 && !displayName.StartsWith("ms-resource", StringComparison.OrdinalIgnoreCase))
                {
                    name = displayName;
                }
            }
            return exes;
        }

        internal static void FromXboxLibraries(string root, IEnumerable<string> libraryDirs, List<ScanHit> hits, HashSet<string> roots)
        {
            if (libraryDirs == null)
            {
                return;
            }
            HashSet<string> seenLibs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string rawLib in libraryDirs)
            {
                string libDir = CleanDir(rawLib);
                if (libDir == null || !seenLibs.Add(libDir) || !Directory.Exists(libDir))
                {
                    continue;
                }
                string[] directories;
                try
                {
                    directories = Directory.GetDirectories(libDir);
                }
                catch
                {
                    continue;
                }
                for (int i = 0; i < directories.Length; i++)
                {
                    string entryText = directories[i];
                    try
                    {
                        string name = Path.GetFileName(entryText.TrimEnd('\\'));
                        string contentPath = Path.Combine(entryText, "Content");
                        string message = (Directory.Exists(contentPath) ? contentPath : entryText);
                        string configPath = Path.Combine(message, "MicrosoftGame.config");
                        if (!File.Exists(configPath) && !string.Equals(message, entryText, StringComparison.OrdinalIgnoreCase))
                        {
                            string altConfig = Path.Combine(entryText, "MicrosoftGame.config");
                            if (File.Exists(altConfig))
                            {
                                configPath = altConfig;
                            }
                        }
                        List<string> exes = ReadMicrosoftGameConfig(configPath, message, ref name);
                        AddManifestHits(root, hits, roots, name, message, exes);
                    }
                    catch
                    {
                    }
                }
            }
        }

        private static void FromXbox(string root, List<ScanHit> hits, HashSet<string> roots)
        {
            string[] fixedDriveRootsResult = FixedDriveRoots();
            List<string> libraries = new List<string>();
            foreach (string driveRoot in fixedDriveRootsResult)
            {
                libraries.Add(Path.Combine(driveRoot, "XboxGames"));
                try
                {
                    string gamingRootRel = ParseGamingRootFile(Path.Combine(driveRoot, ".GamingRoot"));
                    if (!string.IsNullOrEmpty(gamingRootRel))
                    {
                        string customLib = Path.GetFullPath(Path.Combine(driveRoot, gamingRootRel));
                        if (UnderRoot(customLib, driveRoot))
                        {
                            libraries.Add(customLib);
                        }
                    }
                }
                catch
                {
                }
            }
            FromXboxLibraries(root, libraries, hits, roots);
        }

        private static void FromMicrosoftStore(string root, List<ScanHit> hits, HashSet<string> roots)
        {
            FromPackageRepository(root, "Software\\Classes\\Local Settings\\Software\\Microsoft\\Windows\\CurrentVersion\\AppModel\\Repository\\Packages", hits, roots);
        }

        internal static void ParsePackageFolderEntry(string root, string packageRootFolder, string displayName, List<ScanHit> hits, HashSet<string> roots)
        {
            if (string.IsNullOrEmpty(packageRootFolder))
            {
                return;
            }
            string folder = packageRootFolder.Trim().TrimEnd('\\');
            bool inStoreApps = folder.IndexOf("\\WindowsApps\\", StringComparison.OrdinalIgnoreCase) >= 0
                || folder.IndexOf("\\ModifiableWindowsApps\\", StringComparison.OrdinalIgnoreCase) >= 0;
            if (!inStoreApps || (!File.Exists(Path.Combine(folder, "MicrosoftGame.config")) && !File.Exists(Path.Combine(folder, "xboxservices.config"))))
            {
                return;
            }
            string configName = displayName;
            List<string> exeCandidates = new List<string>();
            string mgConfig = Path.Combine(folder, "MicrosoftGame.config");
            if (File.Exists(mgConfig))
            {
                try
                {
                    exeCandidates.AddRange(ReadMicrosoftGameConfig(mgConfig, folder, ref configName));
                }
                catch
                {
                }
            }
            if (exeCandidates.Count == 0)
            {
                string appxPath = Path.Combine(folder, "AppxManifest.xml");
                if (File.Exists(appxPath))
                {
                    try
                    {
                        foreach (Match match2 in Regex.Matches(File.ReadAllText(appxPath), "<Application\\b[^>]*\\bExecutable\\s*=\\s*\"([^\"]+)\"", RegexOptions.IgnoreCase))
                        {
                            string combinedPath2 = Path.Combine(folder, DecodeXmlEntities(match2.Groups[1].Value).Replace('/', '\\'));
                            if (File.Exists(combinedPath2))
                            {
                                exeCandidates.Add(combinedPath2);
                            }
                        }
                    }
                    catch
                    {
                    }
                }
            }
            string finalName = (!string.IsNullOrEmpty(configName) && !configName.StartsWith("@")) ? configName : displayName;
            AddManifestHits(root, hits, roots, finalName, folder, exeCandidates);
        }

        internal static void FromPackageRepository(string root, string repoKey, List<ScanHit> hits, HashSet<string> roots)
        {
            using (RegistryKey registryKey = Registry.CurrentUser.OpenSubKey(repoKey))
            {
                if (registryKey == null)
                {
                    return;
                }
                string[] subKeyNames = registryKey.GetSubKeyNames();
                foreach (string entryKey in subKeyNames)
                {
                    try
                    {
                        using (RegistryKey registryKey2 = registryKey.OpenSubKey(entryKey))
                        {
                            if (registryKey2 == null)
                            {
                                continue;
                            }
                            string getValueOffset = registryKey2.GetValue("PackageRootFolder") as string;
                            string getValueOffset2 = registryKey2.GetValue("DisplayName") as string;
                            if (string.IsNullOrEmpty(getValueOffset2) || getValueOffset2.StartsWith("@"))
                            {
                                getValueOffset2 = PackageBaseName(entryKey);
                            }
                            ParsePackageFolderEntry(root, getValueOffset, getValueOffset2, hits, roots);
                        }
                    }
                    catch
                    {
                    }
                }
            }
        }

        private static string PackageBaseName(string packageFullName)
        {
            string packageFullNameOffset = packageFullName ?? "";
            int matchIndex = packageFullNameOffset.IndexOf('_');
            if (matchIndex > 0)
            {
                packageFullNameOffset = packageFullNameOffset.Substring(0, matchIndex);
            }
            int matchIndex2 = packageFullNameOffset.IndexOf('.');
            if (matchIndex2 >= 0 && matchIndex2 < packageFullNameOffset.Length - 1)
            {
                packageFullNameOffset = packageFullNameOffset.Substring(matchIndex2 + 1);
            }
            return packageFullNameOffset;
        }

        private static void FromRiot(string root, List<ScanHit> hits, HashSet<string> roots)
        {
            string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Riot Games\\Metadata");
            string[] directories;
            try
            {
                directories = Directory.GetDirectories(path);
            }
            catch
            {
                return;
            }
            string[] directoriesSnapshot = directories;
            foreach (string path2 in directoriesSnapshot)
            {
                try
                {
                    string[] files = Directory.GetFiles(path2, "*.yaml");
                    foreach (string path3 in files)
                    {
                        Match match = Regex.Match(File.ReadAllText(path3), "product_install_full_path:\\s*\"?([^\"\\r\\n]+?)\"?\\s*$", RegexOptions.Multiline);
                        if (match.Success)
                        {
                            string replaceResult = match.Groups[1].Value.Trim().Replace('/', '\\');
                            AddManifestHit(root, hits, roots, Path.GetFileName(replaceResult.TrimEnd('\\')), replaceResult, null);
                        }
                    }
                }
                catch
                {
                }
            }
        }

        private static void FromWeGameApps(string root, List<ScanHit> hits, HashSet<string> roots)
        {
            string[] fixedDriveRootsResult = FixedDriveRoots();
            foreach (string path in fixedDriveRootsResult)
            {
                string[] textEntries = new string[3]
                {
                    Path.Combine(path, "WeGameApps"),
                    Path.Combine(path, "Program Files\\WeGameApps"),
                    Path.Combine(path, "Program Files (x86)\\WeGameApps")
                };
                string[] textEntries2 = textEntries;
                foreach (string path2 in textEntries2)
                {
                    string[] directories;
                    try
                    {
                        directories = Directory.GetDirectories(path2);
                    }
                    catch
                    {
                        continue;
                    }
                    string[] directoriesSnapshot = directories;
                    foreach (string entryText in directoriesSnapshot)
                    {
                        try
                        {
                            string fileName = Path.GetFileName(entryText.TrimEnd('\\'));
                            if (fileName.Length != 0 && fileName[0] != '.')
                            {
                                AddManifestHit(root, hits, roots, fileName, entryText, null);
                            }
                        }
                        catch
                        {
                        }
                    }
                }
            }
        }

        private static void FromBattleNet(string root, List<ScanHit> hits, HashSet<string> roots)
        {
            string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Battle.net\\Agent\\product.db");
            if (!File.Exists(path))
            {
                return;
            }
            string @string;
            try
            {
                @string = Encoding.UTF8.GetString(File.ReadAllBytes(path));
            }
            catch
            {
                return;
            }
            foreach (Match item in Regex.Matches(@string, "[A-Za-z]:[/\\\\][^\\x00-\\x1f\"|?*<>]{2,200}"))
            {
                try
                {
                    string replaceTrimmed = item.Value.Replace('/', '\\').TrimEnd('\\');
                    if (Directory.Exists(replaceTrimmed) && File.Exists(Path.Combine(replaceTrimmed, ".build.info")))
                    {
                        AddManifestHit(root, hits, roots, Path.GetFileName(replaceTrimmed), replaceTrimmed, null);
                    }
                }
                catch
                {
                }
            }
        }

        private static string DecodeXmlEntities(string text)
        {
            if (string.IsNullOrEmpty(text) || text.IndexOf('&') < 0)
            {
                return text;
            }
            return text.Replace("&amp;", "&").Replace("&lt;", "<").Replace("&gt;", ">").Replace("&quot;", "\"").Replace("&apos;", "'");
        }

        private static bool IsEaClientDirectory(string dir, string name)
        {
            string leaf = string.IsNullOrEmpty(dir) ? "" : Path.GetFileName(dir.TrimEnd('\\'));
            if (string.Equals(leaf, "EA Desktop", StringComparison.OrdinalIgnoreCase)
                || string.Equals(leaf, "Origin", StringComparison.OrdinalIgnoreCase)
                || string.Equals(name, "EA app", StringComparison.OrdinalIgnoreCase)
                || string.Equals(name, "EA Desktop", StringComparison.OrdinalIgnoreCase)
                || string.Equals(name, "Origin", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
            return false;
        }

        private static string ReadRegistryLocalMachineValue(string subKeyPath, string valueName)
        {
            if (string.IsNullOrEmpty(subKeyPath) || string.IsNullOrEmpty(valueName))
            {
                return null;
            }
            using (RegistryKey key = Registry.LocalMachine.OpenSubKey(subKeyPath))
            {
                return key == null ? null : (key.GetValue(valueName) as string);
            }
        }

        private static string ResolveEaPathExpression(string rawValue, Func<string, string, string> regLookup, out string resolvedExe)
        {
            resolvedExe = null;
            if (string.IsNullOrWhiteSpace(rawValue))
            {
                return null;
            }
            string text = DecodeXmlEntities(rawValue.Trim()).Trim('"');
            if (text.StartsWith("[HKEY_LOCAL_MACHINE\\", StringComparison.OrdinalIgnoreCase))
            {
                int close = text.IndexOf(']');
                if (close <= "[HKEY_LOCAL_MACHINE\\".Length)
                {
                    return null;
                }
                string regPart = text.Substring("[HKEY_LOCAL_MACHINE\\".Length, close - "[HKEY_LOCAL_MACHINE\\".Length);
                int lastSlash = regPart.LastIndexOf('\\');
                if (lastSlash <= 0 || lastSlash >= regPart.Length - 1)
                {
                    return null;
                }
                string subKey = regPart.Substring(0, lastSlash);
                string valueName = regPart.Substring(lastSlash + 1);
                string baseDir = regLookup != null ? regLookup(subKey, valueName) : ReadRegistryLocalMachineValue(subKey, valueName);
                if (string.IsNullOrWhiteSpace(baseDir))
                {
                    return null;
                }
                baseDir = baseDir.Trim().Trim('"').Replace('/', '\\').TrimEnd('\\');
                string suffix = text.Substring(close + 1).Replace('/', '\\').TrimStart('\\');
                if (suffix.Length == 0)
                {
                    return baseDir;
                }
                string combined = Path.Combine(baseDir, suffix);
                if (combined.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                {
                    resolvedExe = combined;
                    return baseDir;
                }
                return combined;
            }
            text = text.Replace('/', '\\');
            if (text.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            {
                resolvedExe = text;
                try { return Path.GetDirectoryName(text); }
                catch { return null; }
            }
            return text;
        }

        private static void ScanEaRegistryKey(RegistryKey key, int depth, string root, List<ScanHit> hits, HashSet<string> roots)
        {
            if (key == null || depth > 2)
            {
                return;
            }
            string dir = (key.GetValue("Install Dir") as string)
                ?? (key.GetValue("InstallDir") as string)
                ?? (key.GetValue("InstallLocation") as string);
            if (!string.IsNullOrWhiteSpace(dir))
            {
                string displayName = (key.GetValue("DisplayName") as string) ?? (key.GetValue("GameName") as string);
                if (!IsEaClientDirectory(dir, displayName))
                {
                    AddManifestHit(root, hits, roots, displayName, dir, null);
                }
            }
            if (depth >= 2)
            {
                return;
            }
            string[] subKeyNames = key.GetSubKeyNames();
            for (int i = 0; i < subKeyNames.Length; i++)
            {
                try
                {
                    using (RegistryKey sub = key.OpenSubKey(subKeyNames[i]))
                    {
                        ScanEaRegistryKey(sub, depth + 1, root, hits, roots);
                    }
                }
                catch
                {
                }
            }
        }

        internal static void FromEaSources(string root, IEnumerable<string> eaRegistryKeys, string eaInstallDataDir,
            List<ScanHit> hits, HashSet<string> roots, Func<string, string, string> registryLookup = null)
        {
            if (eaRegistryKeys != null)
            {
                foreach (string regKeyPath in eaRegistryKeys)
                {
                    if (string.IsNullOrEmpty(regKeyPath))
                    {
                        continue;
                    }
                    try
                    {
                        using (RegistryKey rootKey = Registry.LocalMachine.OpenSubKey(regKeyPath))
                        {
                            ScanEaRegistryKey(rootKey, 0, root, hits, roots);
                        }
                    }
                    catch
                    {
                    }
                }
            }
            if (!string.IsNullOrEmpty(eaInstallDataDir) && Directory.Exists(eaInstallDataDir))
            {
                Queue<string> dirs = new Queue<string>();
                dirs.Enqueue(eaInstallDataDir);
                int inspectedFiles = 0;
                while (dirs.Count > 0 && inspectedFiles < 256)
                {
                    string currentDir = dirs.Dequeue();
                    string[] subDirs;
                    try { subDirs = Directory.GetDirectories(currentDir); }
                    catch { subDirs = null; }
                    if (subDirs != null)
                    {
                        for (int i = 0; i < subDirs.Length && dirs.Count < 256; i++)
                        {
                            dirs.Enqueue(subDirs[i]);
                        }
                    }
                    string[] files;
                    try { files = Directory.GetFiles(currentDir, "*.xml"); }
                    catch { continue; }
                    for (int i = 0; i < files.Length && inspectedFiles < 256; i++)
                    {
                        string xmlFile = files[i];
                        inspectedFiles++;
                        try
                        {
                            string xml = File.ReadAllText(xmlFile);
                            string title = null;
                            Match titleEn = Regex.Match(xml, "<gameTitle\\b[^>]*\\blocale\\s*=\\s*\"en[^\"]*\"[^>]*>([^<]+)</gameTitle>", RegexOptions.IgnoreCase);
                            if (titleEn.Success)
                            {
                                title = DecodeXmlEntities(titleEn.Groups[1].Value).Trim();
                            }
                            if (string.IsNullOrEmpty(title))
                            {
                                Match titleAny = Regex.Match(xml, "<gameTitle\\b[^>]*>([^<]+)</gameTitle>", RegexOptions.IgnoreCase);
                                if (titleAny.Success)
                                {
                                    title = DecodeXmlEntities(titleAny.Groups[1].Value).Trim();
                                }
                            }
                            string installDir = null;
                            List<string> exeCandidates = new List<string>();
                            foreach (Match tagMatch in Regex.Matches(xml, "<(installLocation|installPath|installDir|filePath)\\b[^>]*>([^<]+)</\\1>", RegexOptions.IgnoreCase))
                            {
                                string tagName = tagMatch.Groups[1].Value;
                                string rawVal = tagMatch.Groups[2].Value;
                                string resolvedExe;
                                string candidateDir = ResolveEaPathExpression(rawVal, registryLookup, out resolvedExe);
                                if (!string.IsNullOrEmpty(resolvedExe) && File.Exists(resolvedExe))
                                {
                                    exeCandidates.Add(resolvedExe);
                                }
                                if (installDir == null && !string.IsNullOrEmpty(candidateDir))
                                {
                                    if (!string.Equals(tagName, "filePath", StringComparison.OrdinalIgnoreCase) || Directory.Exists(candidateDir))
                                    {
                                        installDir = candidateDir;
                                    }
                                }
                            }
                            if (string.IsNullOrEmpty(installDir) && exeCandidates.Count > 0)
                            {
                                installDir = Path.GetDirectoryName(exeCandidates[0]);
                            }
                            if (!string.IsNullOrEmpty(installDir) && !IsEaClientDirectory(installDir, title))
                            {
                                AddManifestHits(root, hits, roots, title, installDir, exeCandidates);
                            }
                        }
                        catch
                        {
                        }
                    }
                }
            }
        }

        private static void FromEa(string root, List<ScanHit> hits, HashSet<string> roots)
        {
            string[] eaRegistryKeys = new string[]
            {
                "SOFTWARE\\EA Games",
                "SOFTWARE\\WOW6432Node\\EA Games",
                "SOFTWARE\\WOW6432Node\\Electronic Arts",
                "SOFTWARE\\Electronic Arts"
            };
            string installDataDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "EA Desktop\\InstallData");
            FromEaSources(root, eaRegistryKeys, installDataDir, hits, roots);
        }

        private static void FromShortcuts(string root, List<ScanHit> hits, HashSet<string> roots, Func<bool> canceled)
        {
            List<string> list = new List<string>();
            Environment.SpecialFolder[] specialFolderItems = new Environment.SpecialFolder[4]
            {
                Environment.SpecialFolder.DesktopDirectory,
                Environment.SpecialFolder.CommonDesktopDirectory,
                Environment.SpecialFolder.StartMenu,
                Environment.SpecialFolder.CommonStartMenu
            };
            foreach (Environment.SpecialFolder folder in specialFolderItems)
            {
                try
                {
                    string folderPath = Environment.GetFolderPath(folder);
                    if (!string.IsNullOrEmpty(folderPath))
                    {
                        list.Add(folderPath);
                    }
                }
                catch
                {
                }
            }
            ScanShortcutDirectories(list, root, hits, roots, canceled);
        }

        internal static void ScanShortcutDirectories(IEnumerable<string> locations, string root, List<ScanHit> hits, HashSet<string> roots, Func<bool> canceled)
        {
            if (locations == null || Stop(canceled))
            {
                return;
            }
            Queue<ShortcutDirectory> queue = new Queue<ShortcutDirectory>();
            HashSet<string> hashSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            HashSet<string> hashSet2 = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string location in locations)
            {
                if (!Stop(canceled) && hashSet.Count < ShortcutRootLimit)
                {
                    string cleanDirResult = CleanDir(location);
                    if (cleanDirResult != null && hashSet.Add(cleanDirResult))
                    {
                        queue.Enqueue(new ShortcutDirectory
                        {
                            Path = cleanDirResult
                        });
                    }
                    continue;
                }
                break;
            }
            int processedCount = 0;
            while (queue.Count > 0 && !Stop(canceled))
            {
                ShortcutDirectory shortcutDirectory = queue.Dequeue();
                try
                {
                    if ((File.GetAttributes(shortcutDirectory.Path) & FileAttributes.ReparsePoint) != 0)
                    {
                        continue;
                    }
                }
                catch
                {
                    continue;
                }
                try
                {
                    foreach (string item in Directory.EnumerateFiles(shortcutDirectory.Path, "*.lnk"))
                    {
                        if (Stop(canceled) || processedCount++ >= ShortcutFileLimit)
                        {
                            return;
                        }
                        try
                        {
                            if ((File.GetAttributes(item) & FileAttributes.ReparsePoint) != 0)
                            {
                                continue;
                            }
                            string shortcut = GameExecutableResolver.ResolveShortcut(item);
                            if (string.IsNullOrWhiteSpace(shortcut))
                            {
                                continue;
                            }
                            shortcut = Environment.ExpandEnvironmentVariables(shortcut.Trim().Trim('"')).Replace('/', '\\');
                            if (!Path.IsPathRooted(shortcut) || shortcut.StartsWith("\\\\", StringComparison.Ordinal) || !string.Equals(Path.GetExtension(shortcut), ".exe", StringComparison.OrdinalIgnoreCase))
                            {
                                continue;
                            }
                            shortcut = Path.GetFullPath(shortcut);
                            string executablePath;
                            string error;
                            if (!IsLocalShortcutTarget(shortcut) || !GameExecutableResolver.TryResolve(shortcut, out executablePath, out error))
                            {
                                continue;
                            }
                            string cleanDirResult2 = CleanDir(InferGameRoot(executablePath));
                            if (cleanDirResult2 == null || !UnderRoot(cleanDirResult2, root) || IsSystemOrTooBroad(cleanDirResult2) || IsSystemWideDirName(Path.GetFileName(cleanDirResult2)))
                            {
                                continue;
                            }
                            bool underLibraryRoot = false;
                            foreach (string root2 in roots)
                            {
                                if (UnderRoot(cleanDirResult2, root2))
                                {
                                    underLibraryRoot = true;
                                    break;
                                }
                            }
                            if (underLibraryRoot || hashSet2.Contains(cleanDirResult2))
                            {
                                continue;
                            }
                            if (hashSet2.Count >= ShortcutDirectoryLimit)
                            {
                                return;
                            }
                            hashSet2.Add(cleanDirResult2);
                            if (LooksLikeGameDir(cleanDirResult2, 3) && !Stop(canceled))
                            {
                                int count = hits.Count;
                                AddManifestHit(root, hits, roots, Path.GetFileName(cleanDirResult2), cleanDirResult2, null);
                                if (hits.Count == count + 1 && !hits[count].NeedsChoice && string.Equals(hits[count].Exe, executablePath, StringComparison.OrdinalIgnoreCase))
                                {
                                    hits[count].Name = Path.GetFileNameWithoutExtension(item);
                                }
                            }
                        }
                        catch
                        {
                        }
                    }
                }
                catch
                {
                }
                if (shortcutDirectory.Depth >= ShortcutDepthLimit)
                {
                    continue;
                }
                try
                {
                    foreach (string item2 in Directory.EnumerateDirectories(shortcutDirectory.Path))
                    {
                        if (!Stop(canceled) && hashSet.Count < ShortcutRootLimit)
                        {
                            string fileName = Path.GetFileName(item2);
                            if (fileName.Length != 0 && fileName[0] != '.' && !SkipDirs.Contains(fileName) && hashSet.Add(item2))
                            {
                                queue.Enqueue(new ShortcutDirectory
                                {
                                    Path = item2,
                                    Depth = shortcutDirectory.Depth + 1
                                });
                            }
                            continue;
                        }
                        break;
                    }
                }
                catch
                {
                }
            }
        }

        private static bool IsLocalShortcutTarget(string target)
        {
            try
            {
                string pathRoot = Path.GetPathRoot(target);
                if (new DriveInfo(pathRoot).DriveType == DriveType.Network)
                {
                    return false;
                }
                string substringResult = Path.GetDirectoryName(target).Substring(pathRoot.Length);
                string pathRootSnapshot = pathRoot;
                string[] substringResultParts = substringResult.Split(new char[1] { '\\' }, StringSplitOptions.RemoveEmptyEntries);
                foreach (string path in substringResultParts)
                {
                    pathRootSnapshot = Path.Combine(pathRootSnapshot, path);
                    if ((File.GetAttributes(pathRootSnapshot) & FileAttributes.ReparsePoint) != 0)
                    {
                        return false;
                    }
                }
                return (File.GetAttributes(target) & FileAttributes.ReparsePoint) == 0;
            }
            catch
            {
                return false;
            }
        }
    }
}
