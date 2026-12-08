using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace PaviseApp
{
    // 台架记录 每次台架结束存一条 最多留 MaxRecords 条 新的在前
    // 记录就是 JSON 对象 界面和 MCP 直接读同一份 文件在数据目录的 bench-history.json
    internal static class BenchHistory
    {
        internal const int MaxRecords = 30;
        internal const string FileName = "bench-history.json";
        private static readonly object gate = new object();

        // 测试改到临时目录
        internal static string PathForTest;

        private static string FilePath
        {
            get
            {
                if (PathForTest != null) return PathForTest;
                string data = Paths.Data;
                return string.IsNullOrEmpty(data) ? null : Path.Combine(data, FileName);
            }
        }

        internal static List<Dictionary<string, object>> Load()
        {
            lock (gate) return LoadLocked();
        }

        internal static Dictionary<string, object> Find(string id)
        {
            foreach (Dictionary<string, object> record in Load())
            {
                object value;
                if (record.TryGetValue("id", out value) && string.Equals(value as string, id, StringComparison.Ordinal)) return record;
            }
            return null;
        }

        internal static bool Add(Dictionary<string, object> record)
        {
            lock (gate)
            {
                string path = FilePath;
                if (path == null || record == null) return false;
                List<Dictionary<string, object>> records = LoadLocked();
                records.Insert(0, record);
                if (records.Count > MaxRecords) records.RemoveRange(MaxRecords, records.Count - MaxRecords);
                try
                {
                    var list = new List<object>(records.Count);
                    foreach (Dictionary<string, object> item in records) list.Add(item);
                    var document = new Dictionary<string, object>(StringComparer.Ordinal) { { "schema", 1 }, { "records", list } };
                    WriteAtomic(path, Encoding.UTF8.GetBytes(McpJson.Write(document)));
                    return true;
                }
                catch (IOException) { return false; }
                catch (UnauthorizedAccessException) { return false; }
            }
        }

        internal static bool Delete(string id)
        {
            lock (gate)
            {
                string path = FilePath;
                if (path == null) return false;
                List<Dictionary<string, object>> records = LoadLocked();
                int removed = records.RemoveAll(r => { object v; return r.TryGetValue("id", out v) && string.Equals(v as string, id, StringComparison.Ordinal); });
                if (removed == 0) return false;
                try
                {
                    var list = new List<object>(records.Count);
                    foreach (Dictionary<string, object> item in records) list.Add(item);
                    var document = new Dictionary<string, object>(StringComparer.Ordinal) { { "schema", 1 }, { "records", list } };
                    WriteAtomic(path, Encoding.UTF8.GetBytes(McpJson.Write(document)));
                    return true;
                }
                catch (IOException) { return false; }
                catch (UnauthorizedAccessException) { return false; }
            }
        }

        // 文件损坏或读不了时当作没有记录 下次写入会覆盖
        private static List<Dictionary<string, object>> LoadLocked()
        {
            var result = new List<Dictionary<string, object>>();
            string path = FilePath;
            if (path == null || !File.Exists(path)) return result;
            try
            {
                var document = McpJson.Parse(File.ReadAllText(path, Encoding.UTF8)) as Dictionary<string, object>;
                object records;
                if (document == null || !document.TryGetValue("records", out records)) return result;
                var list = records as List<object>;
                if (list == null) return result;
                foreach (object item in list)
                {
                    var record = item as Dictionary<string, object>;
                    if (record != null) result.Add(record);
                    if (result.Count >= MaxRecords) break;
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            catch (FormatException) { }
            return result;
        }

        private static void WriteAtomic(string path, byte[] bytes)
        {
            string temporary = path + ".tmp";
            File.WriteAllBytes(temporary, bytes);
            if (File.Exists(path)) File.Replace(temporary, path, null);
            else File.Move(temporary, path);
        }
    }
}
