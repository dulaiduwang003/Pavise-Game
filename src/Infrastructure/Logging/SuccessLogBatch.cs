using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace PaviseApp
{
    internal sealed class SuccessLogBatch : IDisposable
    {
        private const int MaximumTargets = 32;
        private const int MaximumMessageBytes = 4000;
        private const int MaximumGroups = 8;
        [ThreadStatic] private static SuccessLogBatch current;
        private readonly SuccessLogBatch parent;
        private readonly string context;
        private List<Group> groups;
        private bool disposed;

        private SuccessLogBatch(string phase)
        {
            parent = current;
            if (parent != null) parent.Flush();
            context = phase;
            current = this;
        }

        internal static SuccessLogBatch Begin(string phase) { return new SuccessLogBatch(phase); }

        internal static void Record(string action, string name, int pid, long birth, string detail)
        {
            if (!Logger.WritesEnabled) return;
            string target = name + "(pid=" + pid.ToString(CultureInfo.InvariantCulture)
                + ",birth=" + birth.ToString(CultureInfo.InvariantCulture) + ")";
            if (current == null)
            {
                using (var batch = Begin("single")) batch.Add(action, target, detail);
            }
            else current.Add(action, target, detail);
        }

        internal static void FlushPending() { if (current != null) current.Flush(); }

        private sealed class Group
        {
            internal readonly string Action, Detail;
            private readonly string context;
            private readonly List<string> targets = new List<string>();
            private readonly HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);
            private readonly int headerBytesWithoutCount;
            private int targetBytes;
            private DateTime first, last;
            internal Group(string context, string action, string detail)
            {
                this.context = context; Action = action; Detail = detail;
                // 时间戳是定宽 ASCII 字节长度只随数量和目标变化
                headerBytesWithoutCount = Encoding.UTF8.GetByteCount(Header(""));
            }

            private string Header(string count)
            {
                return "SUPPRESSION success phase=" + context + " action=" + Action
                    + " count=" + count
                    + " time=" + first.ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture)
                    + ".." + last.ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture)
                    + (string.IsNullOrEmpty(Detail) ? "" : " detail=" + Detail) + " targets=";
            }

            internal void Add(string target)
            {
                last = DateTime.Now;
                if (seen.Contains(target)) return;
                int bytes = Encoding.UTF8.GetByteCount(target);
                if (targets.Count != 0)
                {
                    int countWidth = (targets.Count + 1).ToString(CultureInfo.InvariantCulture).Length;
                    if ((long)headerBytesWithoutCount + countWidth + targetBytes + 1 + bytes > MaximumMessageBytes)
                        Flush();
                }
                if (targets.Count == 0) first = last;
                else targetBytes++; // Semicolon between targets.
                targetBytes += bytes;
                targets.Add(target); seen.Add(target);
                if (targets.Count >= MaximumTargets) Flush();
            }

            internal void Flush()
            {
                if (targets.Count == 0) return;
                string message = Header(targets.Count.ToString(CultureInfo.InvariantCulture)) + string.Join(";", targets);
                targets.Clear(); seen.Clear(); targetBytes = 0;
                Write(message);
            }
        }

        private void Add(string action, string target, string detail)
        {
            if (groups == null) groups = new List<Group>();
            foreach (Group existing in groups)
            {
                if (existing.Action == action && existing.Detail == detail)
                {
                    existing.Add(target);
                    return;
                }
            }
            if (groups.Count == MaximumGroups) { groups[0].Flush(); groups.RemoveAt(0); }
            Group group = new Group(context, action, detail);
            groups.Add(group);
            group.Add(target);
        }

        private void Flush() { if (groups != null) foreach (Group group in groups) group.Flush(); }

        private static void Write(string message)
        {
            // 限制日志长度时 不能丢弃目标细节或拆开 UTF-16 代理项对
            if (Encoding.UTF8.GetByteCount(message) <= MaximumMessageBytes) { Logger.Info(message); return; }
            for (int offset = 0, part = 1; offset < message.Length; part++)
            {
                int end = offset, bytes = 0;
                while (end < message.Length)
                {
                    char value = message[end];
                    bool pair = char.IsHighSurrogate(value) && end + 1 < message.Length && char.IsLowSurrogate(message[end + 1]);
                    int size = pair ? 4 : value < 128 ? 1 : value < 2048 ? 2 : 3;
                    if (bytes + size > MaximumMessageBytes - 80) break;
                    bytes += size; end += pair ? 2 : 1;
                }
                Logger.Info(Logger.Format("后台压制成功，续批编号={0} 数据={1}", "SUPPRESSION success continuation part={0} data={1}", part.ToString(CultureInfo.InvariantCulture), message.Substring(offset, end - offset)));
                offset = end;
            }
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            try { Flush(); }
            finally { if (ReferenceEquals(current, this)) current = parent; }
        }
    }
}
