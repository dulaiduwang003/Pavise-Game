using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Xml;
using Microsoft.Win32;

namespace PaviseApp
{
    internal static partial class GameScan
    {
        private const int GamingRootMaxBytes = 8192;
        private const int ManifestMaxCharacters = 512 * 1024;

        private static void FromXbox(string root, List<ScanHit> hits, HashSet<string> roots, Func<bool> canceled)
        {
            var libraries = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string drive in FixedDriveRoots())
            {
                if (Stop(canceled)) return;
                libraries.Add(Path.Combine(drive, "XboxGames"));
                string custom = ReadXboxLibrary(drive);
                if (custom != null) libraries.Add(custom);
            }
            foreach (string library in libraries)
            {
                if (Stop(canceled)) return;
                FromXboxLibrary(root, library, hits, roots, canceled);
            }
        }

        internal static string ReadXboxLibrary(string drive)
        {
            try
            {
                byte[] bytes;
                using (var stream = File.OpenRead(Path.Combine(drive, ".GamingRoot")))
                {
                    long size = stream.Length;
                    if (size < 12 || size > GamingRootMaxBytes || (size & 1) != 0) return null;
                    using (var reader = new BinaryReader(stream))
                        bytes = reader.ReadBytes((int)size);
                    if (bytes.Length != size) return null;
                }
                if (bytes[0] != 'R' || bytes[1] != 'G' || bytes[2] != 'B' || bytes[3] != 'X'
                    || BitConverter.ToUInt32(bytes, 4) != 1) return null;
                // .GamingRoot 在版本号之后存一条 UTF-16LE 库路径 路径只能落在同一个卷
                string relative = new UnicodeEncoding(false, false, true).GetString(bytes, 8, bytes.Length - 8);
                int end = relative.IndexOf('\0');
                if (end >= 0) relative = relative.Substring(0, end);
                relative = relative.Replace('/', '\\').Trim();
                if (relative.StartsWith("\\\\", StringComparison.Ordinal)) return null;
                relative = relative.Trim('\\');
                if (relative.Length == 0 || relative.IndexOf(':') >= 0 || Path.IsPathRooted(relative)) return null;
                string library = Path.GetFullPath(Path.Combine(drive, relative));
                return !string.Equals(library.TrimEnd('\\'), Path.GetFullPath(drive).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)
                    && UnderRoot(library, drive) ? library : null;
            }
            catch
            {
                return null;
            }
        }

        internal static void FromXboxLibrary(string root, string library, List<ScanHit> hits, HashSet<string> roots, Func<bool> canceled)
        {
            try
            {
                foreach (string titleDir in Directory.EnumerateDirectories(library))
                {
                    if (Stop(canceled)) return;
                    try
                    {
                        string name = Path.GetFileName(titleDir);
                        string content = Path.Combine(titleDir, "Content");
                        string gameDir = Directory.Exists(content) ? content : titleDir;
                        string configPath = Path.Combine(gameDir, "MicrosoftGame.config");
                        if (gameDir != titleDir && !File.Exists(configPath))
                        {
                            string alternate = Path.Combine(titleDir, "MicrosoftGame.config");
                            if (File.Exists(alternate))
                            {
                                gameDir = titleDir;
                                configPath = alternate;
                            }
                        }
                        List<string> candidates = ReadMicrosoftGameConfig(configPath, ref name);
                        AddManifestHits(root, hits, roots, name, gameDir, candidates);
                    }
                    catch
                    {
                    }
                }
            }
            catch
            {
            }
        }

        private static void FromMicrosoftStore(string root, List<ScanHit> hits, HashSet<string> roots, Func<bool> canceled)
        {
            FromPackageRepository(root, "Software\\Classes\\Local Settings\\Software\\Microsoft\\Windows\\CurrentVersion\\AppModel\\Repository\\Packages", hits, roots, canceled);
        }

        internal static void FromPackageRepository(string root, string repoKey, List<ScanHit> hits, HashSet<string> roots, Func<bool> canceled = null)
        {
            using (RegistryKey packages = Registry.CurrentUser.OpenSubKey(repoKey))
            {
                if (packages == null) return;
                foreach (string key in packages.GetSubKeyNames())
                {
                    if (Stop(canceled)) return;
                    try
                    {
                        using (RegistryKey package = packages.OpenSubKey(key))
                        {
                            if (package == null) continue;
                            string name = package.GetValue("DisplayName") as string;
                            if (string.IsNullOrEmpty(name) || name.StartsWith("@", StringComparison.Ordinal)) name = PackageBaseName(key);
                            AddStorePackage(root, package.GetValue("PackageRootFolder") as string, name, hits, roots);
                        }
                    }
                    catch
                    {
                    }
                }
            }
        }

        internal static void AddStorePackage(string root, string folder, string name, List<ScanHit> hits, HashSet<string> roots)
        {
            folder = CleanDir(folder);
            if (folder == null || folder.StartsWith("\\\\", StringComparison.Ordinal) || !UnderRoot(folder, root)) return;
            string parent = Path.GetFileName(Path.GetDirectoryName(folder));
            if (!string.Equals(parent, "WindowsApps", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(parent, "ModifiableWindowsApps", StringComparison.OrdinalIgnoreCase)) return;
            string config = Path.Combine(folder, "MicrosoftGame.config");
            if (!File.Exists(config) && !File.Exists(Path.Combine(folder, "xboxservices.config"))) return;
            List<string> candidates = ReadMicrosoftGameConfig(config, ref name);
            bool hasGame = candidates.Exists(candidate => ResolveManifestExecutable(folder, candidate) != null);
            if (!hasGame)
            {
                XmlDocument manifest = ReadLocalManifest(Path.Combine(folder, "AppxManifest.xml"));
                if (manifest != null)
                {
                    foreach (XmlElement application in manifest.SelectNodes("//*[local-name()='Application']"))
                    {
                        string executable = application.GetAttribute("Executable");
                        if (executable.Length != 0) candidates.Add(executable);
                    }
                }
            }
            AddManifestHits(root, hits, roots, name, folder, candidates);
        }

        private static List<string> ReadMicrosoftGameConfig(string path, ref string name)
        {
            var candidates = new List<string>();
            XmlDocument config = ReadLocalManifest(path);
            if (config == null) return candidates;
            foreach (XmlElement executable in config.SelectNodes("//*[local-name()='Executable']"))
            {
                string candidate = executable.GetAttribute("Name");
                if (candidate.Length != 0) candidates.Add(candidate);
            }
            XmlAttribute display = config.SelectSingleNode("//@DefaultDisplayName") as XmlAttribute;
            if (display != null)
            {
                string title = display.Value.Trim();
                if (title.Length != 0 && !title.StartsWith("ms-resource", StringComparison.OrdinalIgnoreCase))
                    name = title;
            }
            return candidates;
        }

        private static XmlDocument ReadLocalManifest(string path)
        {
            try
            {
                using (var stream = File.OpenRead(path))
                using (XmlReader reader = XmlReader.Create(stream, new XmlReaderSettings
                {
                    DtdProcessing = DtdProcessing.Prohibit,
                    XmlResolver = null,
                    MaxCharactersInDocument = ManifestMaxCharacters
                }))
                {
                    var document = new XmlDocument { XmlResolver = null };
                    document.Load(reader);
                    return document;
                }
            }
            catch
            {
                return null;
            }
        }
    }
}
