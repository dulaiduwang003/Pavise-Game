using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;

namespace PaviseApp
{
    internal sealed class GameProfileStore
    {
        private sealed class ProfileCommitBusyException : IOException
        {
            internal ProfileCommitBusyException(IOException inner)
                : base("Profile commit busy", inner)
            {
            }
        }

        internal const string FileName = "Pavise.profiles.dat";

        private const string HeaderV5 = "PAVISE_PROFILES_V5";

        private const string LolOptimizationStorageKey = "GameLolOptimizationV1";

        private static readonly bool UseLolOptimizationStorage = new Version(App.Version) >= new Version(3, 3, 1, 7);

        private static readonly Encoding StrictUtf8 = new UTF8Encoding(false, true);

        private readonly string path;

        private readonly object saveSync = new object();

        private bool loadFailed;

        private bool readLegacyRendererRecords;

        private int saveFailed;

        private int retryableSaveFailure;

        private int saveCanceled;

        public bool LoadFailed
        {
            get
            {
                return loadFailed;
            }
        }

        // 文件被别的程序占着或暂时没权限 重试后仍读不到 内容未必坏 不能当损坏去重置用户数据
        private bool readUnavailable;

        internal bool ReadUnavailable
        {
            get
            {
                return readUnavailable;
            }
        }

        // 内容读得到但认不出来 只有这种情况才问用户要不要换新库
        internal bool Unreadable
        {
            get
            {
                return loadFailed && !readUnavailable;
            }
        }

        internal const string UnreadableSuffix = ".unreadable-";

        // 挪开不删 未完成的事务记录对不上新库 要一起挪
        internal static void SetAside(string dir)
        {
            string suffix = UnreadableSuffix + DateTime.Now.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture);
            foreach (string name in new[] { LibraryIgnoreTransaction.ReceiptFileName, FileName })
            {
                string file = Path.Combine(dir, name);
                if (File.Exists(file)) File.Move(file, file + suffix);
            }
        }

        internal static bool IsSetAside(string name)
        {
            return name.StartsWith(FileName + UnreadableSuffix, StringComparison.OrdinalIgnoreCase)
                || name.StartsWith(LibraryIgnoreTransaction.ReceiptFileName + UnreadableSuffix, StringComparison.OrdinalIgnoreCase);
        }

        private sealed class ProfileReadUnavailableException : IOException
        {
            internal ProfileReadUnavailableException(Exception inner) : base("Profile file is temporarily unreadable", inner) { }
        }

        private static string[] ReadAllLinesWithRetry(string file, System.Text.Encoding encoding)
        {
            for (int attempt = 1; ; attempt++)
            {
                try
                {
                    return File.ReadAllLines(file, encoding);
                }
                catch (FileNotFoundException)
                {
                    throw;
                }
                catch (DirectoryNotFoundException)
                {
                    throw;
                }
                catch (Exception error)
                {
                    if (!(error is IOException) && !(error is UnauthorizedAccessException)) throw;
                    if (attempt >= 5) throw new ProfileReadUnavailableException(error);
                    Thread.Sleep(200);
                }
            }
        }

        // 本次读档读到过旧的渲染进程记录 调用方据此保存一次 档案里就不再留那种记录
        internal bool ReadLegacyRendererRecords
        {
            get
            {
                return readLegacyRendererRecords;
            }
        }

        public bool SaveFailed
        {
            get
            {
                return Interlocked.CompareExchange(ref saveFailed, 0, 0) != 0;
            }
        }

        internal bool RetryableSaveFailure
        {
            get
            {
                return Volatile.Read(ref retryableSaveFailure) != 0;
            }
        }

        internal bool SaveCanceled
        {
            get
            {
                return Volatile.Read(ref saveCanceled) != 0;
            }
        }

        public GameProfileStore(string dir)
        {
            path = Path.Combine(dir, "Pavise.profiles.dat");
        }

        public List<GameProfile> LoadProfiles()
        {
            return LoadProfiles(true);
        }

        internal List<GameProfile> LoadProfiles(bool allowWrite)
        {
            lock (saveSync)
            {
                bool migratedOverrides;
                List<GameProfile> list = Load(out migratedOverrides);
                if (loadFailed)
                {
                    SaveCore(list, null);
                    return new List<GameProfile>();
                }
                if (allowWrite && (migratedOverrides || !File.Exists(path)))
                {
                    SaveCore(list, null);
                }
                return list;
            }
        }

        public bool Save(IList<GameProfile> profiles)
        {
            return Save(profiles, null);
        }

        internal bool Save(IList<GameProfile> profiles, Func<bool> canCommit)
        {
            lock (saveSync)
            {
                return SaveCore(profiles, canCommit);
            }
        }

        private bool SaveCore(IList<GameProfile> profiles, Func<bool> canCommit)
        {
            if (SaveFailed)
            {
                return false;
            }
            Interlocked.Exchange(ref retryableSaveFailure, 0);
            Interlocked.Exchange(ref saveCanceled, 0);
            if (loadFailed)
            {
                Logger.Error(() => Lang.T("log.gameprofiles.1"));
                Interlocked.Exchange(ref saveFailed, 1);
                return false;
            }
            try
            {
                byte[] snapshot = SnapshotBytes(profiles);
                if (!CommitStrict(snapshot, canCommit))
                {
                    Interlocked.Exchange(ref saveCanceled, 1);
                    return false;
                }
                return true;
            }
            catch (ProfileCommitBusyException ex)
            {
                Interlocked.Exchange(ref retryableSaveFailure, 1);
                Logger.LogFailure(Lang.T("log.gameprofiles.busy"), ex.InnerException);
                return false;
            }
            catch (Exception error)
            {
                MarkSaveFailed(error);
                return false;
            }
        }

        internal void MarkSaveFailed(Exception error)
        {
            Interlocked.Exchange(ref saveFailed, 1);
            Logger.LogFailure(Lang.T("log.gameprofiles.3"), error);
        }

        internal static byte[] SnapshotBytes(IList<GameProfile> profiles)
        {
            ValidateProfiles(profiles);
            List<string> list = new List<string>();
            List<string> list3 = new List<string>();
            List<string> list4 = new List<string>();
            list.Add(HeaderV5);
            foreach (GameProfile profile in profiles)
            {
                list.Add("P|" + B64(profile.Id) + "|" + B64(profile.Name) + "|" + B64(profile.Root) + "|" + B64(profile.ExecutablePath) + "|" + B64(Join(profile.Entries)));
                if (profile.ForceTrigger)
                {
                    list3.Add("F|" + B64(profile.Id));
                }
                if (profile.DiscoverySource != null)
                {
                    list3.Add("D|" + B64(profile.Id) + "|" + B64(profile.DiscoverySource) + "|" + B64(profile.DiscoverySourcePath));
                }
                foreach (KeyValuePair<string, string> @override in profile.Overrides)
                {
                    string key = UseLolOptimizationStorage && @override.Key == PolicyCatalog.KeySuppressFamily ? LolOptimizationStorageKey : @override.Key;
                    list4.Add("O|" + B64(profile.Id) + "|" + B64(key) + "|" + B64(@override.Value));
                }
            }
            list.AddRange(list3);
            list.AddRange(list4);
            return StrictUtf8.GetBytes(string.Join(Environment.NewLine, list.ToArray()) + Environment.NewLine);
        }

        private static bool CommitAllowed(Func<bool> canCommit)
        {
            if (canCommit == null)
            {
                return true;
            }
            try
            {
                return canCommit();
            }
            catch (Exception ex)
            {
                Logger.Info(Logger.Format("配置提交资格检查失败： {0}", "Profile commit eligibility check failed: {0}", ex.Message));
                return false;
            }
        }

        internal static bool IsRetryableReplaceError(IOException error)
        {
            uint hResult = (uint)error.HResult;
            if ((hResult & 0xFFFF0000u) != 2147942400u)
            {
                return false;
            }
            uint hResultMask = hResult & 0xFFFFu;
            if (hResultMask != 32 && hResultMask != 33)
            {
                return hResultMask == 1175;
            }
            return true;
        }

#if PAVISE_SELFTEST
        internal Action<int> BeforeReplaceForTest;
        internal Action<int> RetryWaitForTest;
#endif

        private bool CommitStrict(byte[] snapshot, Func<bool> canCommit)
        {
            string sourceFileName = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                if (!CommitAllowed(canCommit))
                {
                    return false;
                }
                using (FileStream fileStream = new FileStream(sourceFileName, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    fileStream.Write(snapshot, 0, snapshot.Length);
                    fileStream.Flush(true);
                }
                if (!File.Exists(path))
                {
                    if (!CommitAllowed(canCommit))
                    {
                        return false;
                    }
                    File.Move(sourceFileName, path);
                }
                else
                {
                    int[] integerValues = new int[4] { 25, 50, 100, 200 };
                    int processedCount = 0;
                    while (true)
                    {
                        try
                        {
#if PAVISE_SELFTEST
                            if (BeforeReplaceForTest != null) BeforeReplaceForTest(processedCount);
#endif
                            if (!CommitAllowed(canCommit))
                            {
                                return false;
                            }
                            File.Replace(sourceFileName, path, null);
                        }
                        catch (IOException ex)
                        {
                            if (!IsRetryableReplaceError(ex) || !File.Exists(sourceFileName) || !File.Exists(path))
                            {
                                throw;
                            }
                            if (processedCount == integerValues.Length)
                            {
                                throw new ProfileCommitBusyException(ex);
                            }
#if PAVISE_SELFTEST
                            if (RetryWaitForTest != null) RetryWaitForTest(processedCount);
                            else
#endif
                            Thread.Sleep(integerValues[processedCount]);
                            processedCount++;
                            continue;
                        }
                        break;
                    }
                }
                return true;
            }
            finally
            {
                try
                {
                    if (File.Exists(sourceFileName))
                    {
                        File.Delete(sourceFileName);
                    }
                }
                catch
                {
                }
            }
        }

        private static void ValidateProfiles(IList<GameProfile> profiles)
        {
            if (profiles == null)
            {
                throw new FormatException("profiles null");
            }
            HashSet<string> hashSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            HashSet<string> hashSet2 = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (GameProfile profile in profiles)
            {
                if (profile == null || string.IsNullOrWhiteSpace(profile.Id) || string.IsNullOrWhiteSpace(profile.Name))
                {
                    throw new FormatException("profile identity missing");
                }
                if (!hashSet.Add(profile.Id))
                {
                    throw new FormatException("duplicate profile id");
                }
                string item = IdentityKey(profile.Id, profile.Root, profile.ExecutablePath);
                if (!hashSet2.Add(item))
                {
                    throw new FormatException("duplicate profile identity");
                }
                ValidateRootPath(profile.Root);
                ValidateExecutablePath(profile.ExecutablePath);
                ValidateDiscoverySource(profile.DiscoverySource, profile.DiscoverySourcePath);
                if (profile.ForceTrigger && string.IsNullOrEmpty(profile.ExecutablePath))
                {
                    throw new FormatException("forced profile has no executable");
                }
                foreach (string entry in profile.Entries)
                {
                    if (string.IsNullOrWhiteSpace(entry) || entry.IndexOf('\r') >= 0 || entry.IndexOf('\n') >= 0)
                    {
                        throw new FormatException("invalid profile entry");
                    }
                }
                foreach (KeyValuePair<string, string> @override in profile.Overrides)
                {
                    if (GameProfile.IsRetiredOverrideKey(@override.Key))
                    {
                        throw new FormatException("retired override key in live profile");
                    }
                    string canonicalResult = PolicyCatalog.Canonical(@override.Key, @override.Value);
                    if (canonicalResult == null || !string.Equals(canonicalResult, @override.Value, StringComparison.Ordinal))
                    {
                        throw new FormatException("invalid profile override");
                    }
                }
            }
        }

        private static void ValidateRootPath(string value)
        {
            if (value != null)
            {
                string root = NormalizeRoot(value);
                if (root == null || !string.Equals(root, value, StringComparison.Ordinal))
                {
                    throw new FormatException("invalid profile root");
                }
            }
        }

        private static void ValidateDiscoverySource(string source, string executablePath)
        {
            if (source == null && executablePath == null) return;
            if ((source != "manual" && source != "automatic") || string.IsNullOrEmpty(executablePath))
                throw new FormatException("invalid profile discovery source");
            ValidateExecutablePath(executablePath);
        }

        private static void ValidateExecutablePath(string value)
        {
            if (value != null)
            {
                string path2 = NormalizePath(value);
                if (path2 == null || !string.Equals(path2, value, StringComparison.Ordinal))
                {
                    throw new FormatException("invalid profile executable path");
                }
            }
        }

        private static string IdentityKey(string id, string root, string executablePath)
        {
            if (!string.IsNullOrEmpty(executablePath))
            {
                return "E|" + executablePath;
            }
            if (!string.IsNullOrEmpty(root))
            {
                return "R|" + root;
            }
            return "I|" + id;
        }

        private List<GameProfile> Load(out bool migratedOverrides)
        {
            List<GameProfile> list = new List<GameProfile>();
            readLegacyRendererRecords = false;
            migratedOverrides = false;
            try
            {
                if (!File.Exists(path))
                {
                    return list;
                }
                string[] allLines = ReadAllLinesWithRetry(path, StrictUtf8);
                if (allLines.Length == 0 || allLines[0] != HeaderV5)
                {
                    throw new FormatException("invalid profile header");
                }
                Dictionary<string, GameProfile> dictionary = new Dictionary<string, GameProfile>(StringComparer.OrdinalIgnoreCase);
                HashSet<string> hashSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                Dictionary<string, string> dictionary2 = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                HashSet<string> hashSet2 = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                Dictionary<string, Dictionary<string, string>> dictionary3 = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
                Dictionary<string, string[]> sources = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
                int processedCount = 0;
                for (int i = 1; i < allLines.Length; i++)
                {
                    if (allLines[i].Length == 0)
                    {
                        throw new FormatException("empty profile record");
                    }
                    string[] parts = allLines[i].Split('|');
                    if (parts[0] == "P")
                    {
                        if (parts.Length != 6)
                        {
                            throw new FormatException("invalid P record");
                        }
                        string idValue = Decode(parts[1]);
                        string nameValue = Decode(parts[2]);
                        string rootValue = NullIfEmpty(Decode(parts[3]));
                        string executablePathValue = NullIfEmpty(Decode(parts[4]));
                        if (string.IsNullOrWhiteSpace(idValue) || string.IsNullOrWhiteSpace(nameValue))
                        {
                            throw new FormatException("profile identity missing");
                        }
                        ValidateRootPath(rootValue);
                        ValidateExecutablePath(executablePathValue);
                        GameProfile gameProfile = new GameProfile();
                        gameProfile.Id = idValue;
                        gameProfile.Name = nameValue;
                        gameProfile.Root = rootValue;
                        gameProfile.ExecutablePath = executablePathValue;
                        GameProfile gameProfile2 = gameProfile;
                        ParseEntries(gameProfile2.Entries, Decode(parts[5]));
                        if (dictionary.ContainsKey(idValue))
                        {
                            throw new FormatException("duplicate profile id");
                        }
                        if (!hashSet.Add(IdentityKey(idValue, rootValue, executablePathValue)))
                        {
                            throw new FormatException("duplicate profile identity");
                        }
                        dictionary.Add(idValue, gameProfile2);
                        list.Add(gameProfile2);
                        continue;
                    }
                    if (parts[0] == "L")
                    {
                        if (parts.Length != 3)
                        {
                            throw new FormatException("invalid L record");
                        }
                        string decodeResult = Decode(parts[1]);
                        string nullIfEmptyResult = NullIfEmpty(Decode(parts[2]));
                        if (string.IsNullOrWhiteSpace(decodeResult) || nullIfEmptyResult == null)
                        {
                            throw new FormatException("invalid L value");
                        }
                        ValidateExecutablePath(nullIfEmptyResult);
                        if (dictionary2.ContainsKey(decodeResult))
                        {
                            throw new FormatException("duplicate L record");
                        }
                        dictionary2.Add(decodeResult, nullIfEmptyResult);
                        continue;
                    }
                    if (parts[0] == "F")
                    {
                        if (parts.Length != 2)
                        {
                            throw new FormatException("invalid F record");
                        }
                        string decodeResult2 = Decode(parts[1]);
                        if (string.IsNullOrWhiteSpace(decodeResult2) || !hashSet2.Add(decodeResult2))
                        {
                            throw new FormatException("invalid or duplicate F record");
                        }
                        continue;
                    }
                    if (parts[0] == "D")
                    {
                        if (parts.Length != 4) throw new FormatException("invalid D record");
                        string id = Decode(parts[1]);
                        string source = Decode(parts[2]);
                        string executablePath = Decode(parts[3]);
                        ValidateDiscoverySource(source, executablePath);
                        if (string.IsNullOrWhiteSpace(id) || sources.ContainsKey(id))
                            throw new FormatException("invalid or duplicate D record");
                        sources.Add(id, new[] { source, executablePath });
                        continue;
                    }
                    if (parts[0] == "O")
                    {
                        if (parts.Length != 4)
                        {
                            throw new FormatException("invalid O record");
                        }
                        string decodeResult3 = Decode(parts[1]);
                        string decodeResult4 = Decode(parts[2]);
                        string decodeResult5 = Decode(parts[3]);
                        if (string.IsNullOrWhiteSpace(decodeResult3) || string.IsNullOrEmpty(decodeResult4))
                        {
                            throw new FormatException("invalid O value");
                        }
                        if (UseLolOptimizationStorage && decodeResult4 == PolicyCatalog.KeySuppressFamily)
                        {
                            migratedOverrides = true;
                            continue;
                        }
                        if (decodeResult4 == LolOptimizationStorageKey)
                        {
                            if (!UseLolOptimizationStorage) continue;
                            decodeResult4 = PolicyCatalog.KeySuppressFamily;
                        }
                        if (!ThreadBoostSelection.IsLegacy(decodeResult4) && GameProfile.IsRetiredOverrideKey(decodeResult4))
                        {
                            if (decodeResult4 == "BackgroundGovernanceMode" || GameProfile.IsRetiredIGpuOverride(decodeResult4))
                                migratedOverrides = true;
                            if (PerformancePolicy.IsRetiredSceneRule(decodeResult4))
                            {
                                processedCount++;
                            }
                            continue;
                        }
                        if (!ThreadBoostSelection.IsLegacy(decodeResult4) && !PolicyCatalog.Knows(decodeResult4) && PolicyCatalog.IsKeyName(decodeResult4))
                        {
                            Logger.InfoFormat("游戏档案中有当前版本不认识的设置 已跳过 {0}", "Skipped a game setting this version does not know: {0}", decodeResult4);
                            continue;
                        }
                        string canonicalResult = ((!ThreadBoostSelection.IsLegacy(decodeResult4)) ? PolicyCatalog.Canonical(decodeResult4, decodeResult5) : ((decodeResult5 == "0" || decodeResult5 == "1") ? decodeResult5 : null));
                        if (decodeResult4 == PolicyCatalog.KeyGameFrameMultiplier && decodeResult5 != canonicalResult)
                        {
                            decodeResult5 = canonicalResult;
                            migratedOverrides = true;
                        }
                        if (canonicalResult == null || !string.Equals(canonicalResult, decodeResult5, StringComparison.Ordinal))
                        {
                            throw new FormatException("invalid O value");
                        }
                        Dictionary<string, string> value;
                        if (!dictionary3.TryGetValue(decodeResult3, out value))
                        {
                            value = (dictionary3[decodeResult3] = new Dictionary<string, string>(StringComparer.Ordinal));
                        }
                        if (value.ContainsKey(decodeResult4))
                        {
                            throw new FormatException("duplicate O record");
                        }
                        value.Add(decodeResult4, decodeResult5);
                        continue;
                    }
                    throw new FormatException("unknown profile record");
                }
                foreach (KeyValuePair<string, string> item in dictionary2)
                {
                    if (!dictionary.ContainsKey(item.Key))
                    {
                        throw new FormatException("dangling L record");
                    }
                }
                foreach (string item2 in hashSet2)
                {
                    GameProfile value3;
                    if (!dictionary.TryGetValue(item2, out value3))
                    {
                        throw new FormatException("dangling F record");
                    }
                    value3.ForceTrigger = true;
                }
                // 旧文件没有 D 记录时保持来源未知 不能根据已有库行或读取次数推断人工确认
                foreach (KeyValuePair<string, string[]> source in sources)
                {
                    GameProfile profile;
                    if (!dictionary.TryGetValue(source.Key, out profile)) throw new FormatException("dangling D record");
                    profile.DiscoverySource = source.Value[0];
                    profile.DiscoverySourcePath = source.Value[1];
                }
                foreach (KeyValuePair<string, Dictionary<string, string>> item3 in dictionary3)
                {
                    GameProfile value4;
                    if (!dictionary.TryGetValue(item3.Key, out value4))
                    {
                        throw new FormatException("dangling O record");
                    }
                    foreach (KeyValuePair<string, string> item4 in item3.Value)
                    {
                        value4.Overrides.Add(item4.Key, item4.Value);
                    }
                    if (!ThreadBoostSelection.MigrateOverrides(value4.Overrides))
                    {
                        throw new FormatException("Legacy thread preferences could not be read; original profile data retained");
                    }
                }
                int skippedRenderers;
                int mergedRenderers = MergeLegacyRenderers(list, dictionary2, out skippedRenderers);
                ValidateProfiles(list);
                readLegacyRendererRecords = dictionary2.Count > 0;
                if (mergedRenderers > 0 || skippedRenderers > 0)
                {
                    Logger.Log(() => Logger.Format("游戏库：旧的渲染进程记录已并入登记路径 {0} 条，另有 {1} 条因路径已登记给其他游戏而丢弃", "Game library: merged {0} old renderer record(s) into the registered path; dropped {1} whose path is already registered to another game", mergedRenderers, skippedRenderers));
                }
                if (processedCount > 0)
                {
                    Logger.Log(() => Logger.Text("游戏库：已忽略 ", "Game library: ignored ") + processedCount + Logger.Text(" 条旧的逐游戏“扩大后台范围／智能自适应升档”覆盖，已改由场景规则决定", " old per-game broader-scope / Smart adaptive escalation override(s); the scene rules now decide"));
                }
            }
            catch (Exception error)
            {
                loadFailed = true;
                readUnavailable = error is ProfileReadUnavailableException;
                list.Clear();
                Logger.LogFailure(Lang.T("log.gameprofiles.9"), error);
            }
            return list;
        }

        // 旧档案在登记路径之外另存一条学到的渲染进程 读档时并成一条登记路径 之后不再写这种记录
        // 只看档案里的数据 不查磁盘 留下的路径不对时 下次对局的渲染确认会照常改正
        private static int MergeLegacyRenderers(List<GameProfile> profiles, Dictionary<string, string> legacy, out int skipped)
        {
            skipped = 0;
            int merged = 0;
            if (legacy.Count == 0)
            {
                return 0;
            }
            HashSet<string> registered = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (GameProfile profile in profiles)
            {
                if (!string.IsNullOrEmpty(profile.ExecutablePath))
                {
                    registered.Add(profile.ExecutablePath);
                }
            }
            foreach (GameProfile profile in profiles)
            {
                string renderer;
                if (!legacy.TryGetValue(profile.Id, out renderer) || string.Equals(profile.ExecutablePath, renderer, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                // 两款游戏不能登记同一个文件 这条路径已经登记给另一款游戏时不并入
                if (registered.Contains(renderer))
                {
                    skipped++;
                    // 强制接管必须有明确的文件 并不进来又没有登记路径时只能关掉
                    if (string.IsNullOrEmpty(profile.ExecutablePath))
                    {
                        profile.ForceTrigger = false;
                    }
                    continue;
                }
                if (!string.IsNullOrEmpty(profile.ExecutablePath))
                {
                    registered.Remove(profile.ExecutablePath);
                }
                registered.Add(renderer);
                profile.ExecutablePath = renderer;
                profile.RecordSource(renderer, false);
                string entry = Path.GetFileNameWithoutExtension(renderer);
                if (!string.IsNullOrWhiteSpace(entry))
                {
                    profile.Entries.Clear();
                    profile.Entries.Add(entry);
                }
                merged++;
            }
            return merged;
        }

        public static GameProfile NewProfile(string name, string root)
        {
            return NewProfile(name, root, null);
        }

        public static GameProfile NewProfile(string name, string root, string executablePath)
        {
            GameProfile gameProfile = new GameProfile();
            gameProfile.Id = Guid.NewGuid().ToString("N");
            gameProfile.Name = (string.IsNullOrEmpty(name) ? "Game" : name);
            gameProfile.Root = NormalizeRoot(root);
            gameProfile.ExecutablePath = NormalizePath(executablePath);
            GameProfile gameProfile2 = gameProfile;
            if (!string.IsNullOrEmpty(name))
            {
                gameProfile2.Entries.Add(StripExe(name));
            }
            return gameProfile2;
        }

        internal static string NormalizeRoot(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return null;
            }
            try
            {
                return Path.GetFullPath(value.Trim().Trim('"')).TrimEnd('\\');
            }
            catch
            {
                return null;
            }
        }

        internal static string NormalizePath(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return null;
            }
            try
            {
                return Path.GetFullPath(value.Trim().Trim('"'));
            }
            catch
            {
                return null;
            }
        }

        private static string StripExe(string s)
        {
            string trimmed = (s ?? "").Trim();
            if (!trimmed.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            {
                return trimmed;
            }
            return trimmed.Substring(0, trimmed.Length - 4);
        }

        private static void ParseEntries(HashSet<string> set, string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return;
            }
            string[] parts = text.Split(new char[1] { '\n' }, StringSplitOptions.None);
            foreach (string entryText in parts)
            {
                if (string.IsNullOrWhiteSpace(entryText) || entryText.IndexOf('\r') >= 0 || !set.Add(entryText))
                {
                    throw new FormatException("invalid or duplicate profile entry");
                }
            }
        }

        private static string Join(IEnumerable<string> values)
        {
            List<string> list = new List<string>(values);
            list.Sort(StringComparer.OrdinalIgnoreCase);
            return string.Join("\n", list.ToArray());
        }

        private static string B64(string s)
        {
            return Convert.ToBase64String(StrictUtf8.GetBytes(s ?? ""));
        }

        private static string Decode(string s)
        {
            byte[] fromBase64StringResult = Convert.FromBase64String(s ?? "");
            if (!string.Equals(Convert.ToBase64String(fromBase64StringResult), s, StringComparison.Ordinal))
            {
                throw new FormatException("non-canonical base64");
            }
            return StrictUtf8.GetString(fromBase64StringResult);
        }

        private static string NullIfEmpty(string value)
        {
            if (value.Length != 0)
            {
                return value;
            }
            return null;
        }
    }
}
