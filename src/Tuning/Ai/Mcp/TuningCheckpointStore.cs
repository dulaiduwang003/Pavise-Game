using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace PaviseApp
{
    internal sealed class TuningCheckpointGame
    {
        internal string Id, Name, ExecutablePath, BoostScope;
        internal bool ForceTrigger;
        internal readonly Dictionary<string, string> Overrides = new Dictionary<string, string>(StringComparer.Ordinal);
    }

    internal sealed class TuningCheckpointGameResult
    {
        internal bool ProfileChanged, BoostScopeChanged;
        internal string ProfileError, BoostScopeError;
    }

    internal sealed class TuningCheckpoint
    {
        internal readonly string Id, Label, CreatedUtc;
        internal readonly Dictionary<string, string> Globals;
        internal readonly List<TuningCheckpointGame> Games;

        internal TuningCheckpoint(string id, string label, string createdUtc, Dictionary<string, string> globals, List<TuningCheckpointGame> games)
        {
            Id = id;
            Label = label;
            CreatedUtc = createdUtc;
            Globals = globals;
            Games = games;
        }
    }

    // 只在显式创建检查点时写入 保存失败不能覆盖上一次可恢复的数据
    internal sealed class TuningCheckpointStore
    {
        internal const string FileName = "Pavise.checkpoints.json";
        private const int MaxEntries = 20, MaxFileBytes = 8 * 1024 * 1024;
        private static readonly Encoding Utf8 = new UTF8Encoding(false, true);
        private static readonly object gate = new object();
        private readonly string path;

        internal TuningCheckpointStore(string directory) { path = Path.Combine(directory, FileName); }

        internal bool TryCreate(string label, Dictionary<string, string> globals, List<TuningCheckpointGame> games, out TuningCheckpoint created)
        {
            created = null;
            lock (gate)
            {
                List<TuningCheckpoint> items;
                bool exists;
                if (!TryRead(out items, out exists)) return false;
                var item = new TuningCheckpoint(Guid.NewGuid().ToString("N"), label,
                    DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture), globals, games);
                items.Insert(0, item);
                if (items.Count > MaxEntries) items.RemoveAt(MaxEntries);
                if (!TryWrite(items, exists)) return false;
                created = item;
                return true;
            }
        }

        internal bool TryFind(string id, out TuningCheckpoint checkpoint)
        {
            checkpoint = null;
            lock (gate)
            {
                List<TuningCheckpoint> items;
                bool exists;
                if (!TryRead(out items, out exists)) return false;
                if (id == "latest") checkpoint = items.Count == 0 ? null : items[0];
                else checkpoint = items.Find(item => string.Equals(id, item.Id, StringComparison.OrdinalIgnoreCase));
                return true;
            }
        }

        private bool TryRead(out List<TuningCheckpoint> items, out bool exists)
        {
            items = new List<TuningCheckpoint>();
            exists = false;
            try
            {
                string text;
                using (var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                using (var reader = new StreamReader(file, Utf8))
                {
                    exists = true;
                    if (file.Length > MaxFileBytes) return false;
                    text = reader.ReadToEnd();
                }
                var root = McpJson.ParseStrict(text) as Dictionary<string, object>;
                object version, rawItems;
                if (root == null || !root.TryGetValue("version", out version) || !Equals(version, 1.0)
                    || !root.TryGetValue("checkpoints", out rawItems)) return false;
                var entries = rawItems as List<object>;
                if (entries == null || entries.Count > MaxEntries) return false;
                var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (object entry in entries)
                {
                    TuningCheckpoint item = Parse(entry as Dictionary<string, object>);
                    if (item == null || !ids.Add(item.Id)) return false;
                    items.Add(item);
                }
                return true;
            }
            catch (FileNotFoundException) { return !exists; }
            catch (DirectoryNotFoundException) { return !exists; }
            catch (Exception) { return false; }
        }

        private bool TryWrite(List<TuningCheckpoint> items, bool exists)
        {
            string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                var entries = new List<object>();
                foreach (TuningCheckpoint item in items) entries.Add(Serialize(item));
                string text = McpJson.Write(new Dictionary<string, object> { { "version", 1 }, { "checkpoints", entries } });
                byte[] data = Utf8.GetBytes(text);
                if (data.Length > MaxFileBytes) return false;
                using (var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    file.Write(data, 0, data.Length);
                    file.Flush(true);
                }
                if (exists) File.Replace(temporary, path, null);
                else File.Move(temporary, path);
                return true;
            }
            catch (Exception) { return false; }
            finally { try { File.Delete(temporary); } catch { } }
        }

        private static Dictionary<string, object> Serialize(TuningCheckpoint item)
        {
            var games = new List<object>();
            foreach (TuningCheckpointGame game in item.Games)
            {
                games.Add(new Dictionary<string, object>
                {
                    { "id", game.Id }, { "name", game.Name }, { "exe", game.ExecutablePath },
                    { "forceTrigger", game.ForceTrigger }, { "boostScope", game.BoostScope }, { "overrides", SerializeSettings(game.Overrides) }
                });
            }
            return new Dictionary<string, object>
            {
                { "id", item.Id }, { "label", item.Label }, { "createdUtc", item.CreatedUtc },
                { "globals", SerializeSettings(item.Globals) }, { "games", games }
            };
        }

        private static Dictionary<string, object> SerializeSettings(Dictionary<string, string> values)
        {
            var result = new Dictionary<string, object>(StringComparer.Ordinal);
            foreach (KeyValuePair<string, string> value in values) result.Add(value.Key, value.Value);
            return result;
        }

        private static TuningCheckpoint Parse(Dictionary<string, object> entry)
        {
            string id = Field(entry, "id") as string, label = Field(entry, "label") as string, date = Field(entry, "createdUtc") as string;
            Guid parsedId;
            DateTime parsedDate;
            var rawGames = Field(entry, "games") as List<object>;
            var globals = new Dictionary<string, string>(StringComparer.Ordinal);
            if (!Guid.TryParseExact(id, "N", out parsedId) || !DateTime.TryParseExact(date, "o", CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out parsedDate)
                || label == null || rawGames == null || !ParseSettings(Field(entry, "globals"), globals)) return null;
            var games = new List<TuningCheckpointGame>();
            var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (object raw in rawGames)
            {
                var row = raw as Dictionary<string, object>;
                var game = new TuningCheckpointGame { Id = Field(row, "id") as string, Name = Field(row, "name") as string, ExecutablePath = Field(row, "exe") as string };
                object force = Field(row, "forceTrigger"), scope;
                if (string.IsNullOrEmpty(game.Id) || !ids.Add(game.Id) || game.Name == null || game.ExecutablePath == null || !(force is bool)
                    || !row.TryGetValue("boostScope", out scope) || (scope != null && Array.IndexOf(BoostScope.Choices, scope as string) < 0)
                    || !ParseSettings(Field(row, "overrides"), game.Overrides)) return null;
                game.ForceTrigger = (bool)force;
                game.BoostScope = scope as string;
                games.Add(game);
            }
            return new TuningCheckpoint(id, label, date, globals, games);
        }

        private static bool ParseSettings(object raw, Dictionary<string, string> settings)
        {
            var map = raw as Dictionary<string, object>;
            if (map == null) return false;
            foreach (KeyValuePair<string, object> item in map)
            {
                string value = item.Value as string;
                if (item.Key.Length == 0 || value == null) return false;
                settings.Add(item.Key, value);
            }
            return true;
        }

        private static object Field(Dictionary<string, object> entry, string key)
        {
            object value;
            return entry != null && entry.TryGetValue(key, out value) ? value : null;
        }
    }
}
