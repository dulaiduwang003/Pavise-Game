using System.Collections.Generic;

namespace PaviseApp
{
    // 同一进程的探测结论不变时只合并次数 结论改变时记下本次读数和省略次数
    internal sealed class RendererProbeLogFilter
    {
        private sealed class Probe
        {
            internal long Birth, LastSeen;
            internal RendererProof Verdict;
            internal int Repeats;
        }

        private const int Capacity = 128;
        private readonly object gate = new object();
        private readonly Dictionary<int, Probe> history = new Dictionary<int, Probe>();
        private long sequence;

        internal string Filter(int pid, long birth, RendererProof verdict, string line)
        {
            lock (gate)
            {
                Probe probe;
                if (!history.TryGetValue(pid, out probe))
                {
                    if (history.Count >= Capacity) RemoveOldest();
                    history.Add(pid, new Probe { Birth = birth, Verdict = verdict, LastSeen = ++sequence });
                    return line;
                }
                probe.LastSeen = ++sequence;
                if (probe.Birth == birth && probe.Verdict == verdict)
                {
                    if (probe.Repeats < int.MaxValue) probe.Repeats++;
                    return null;
                }
                int repeats = probe.Birth == birth ? probe.Repeats : 0;
                probe.Birth = birth;
                probe.Verdict = verdict;
                probe.Repeats = 0;
                return repeats == 0 ? line : line + Logger.Text("；上一结论另有 ", "; previous verdict repeated ")
                    + repeats + Logger.Text(" 次未重复记录", " more times without being logged");
            }
        }

        private void RemoveOldest()
        {
            int oldestPid = 0;
            long oldest = long.MaxValue;
            foreach (KeyValuePair<int, Probe> row in history)
            {
                if (row.Value.LastSeen >= oldest) continue;
                oldest = row.Value.LastSeen;
                oldestPid = row.Key;
            }
            history.Remove(oldestPid);
        }
    }
}
