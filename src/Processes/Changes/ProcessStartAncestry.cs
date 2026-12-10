using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace PaviseApp
{
    internal static class ProcessStartAncestry
    {
        internal const int Capacity = 2048;
        private static readonly long RetentionTicks = Stopwatch.Frequency * 60L;
        private static readonly object sync = new object();
        private static readonly Dictionary<int, LinkedListNode<Start>> starts = new Dictionary<int, LinkedListNode<Start>>();
        private static readonly LinkedList<Start> byArrival = new LinkedList<Start>();

        internal struct Start
        {
            internal int Pid, ParentPid, Session;
            internal long Creation;
            internal ulong Sequence, ParentSequence;
            internal long Observed;
        }

        internal static bool TryRead(byte version, IntPtr payload, int length, out Start start)
        {
            start = default(Start);
            // 内核进程事件从版本 3 起同时带父子的序列号 旧布局只用来通知扫描
            if ((version != 3 && version != 4) || payload == IntPtr.Zero || length < 36) return false;
            start.Pid = Marshal.ReadInt32(payload, 0);
            start.Sequence = unchecked((ulong)Marshal.ReadInt64(payload, 4));
            start.Creation = Marshal.ReadInt64(payload, 12);
            start.ParentPid = Marshal.ReadInt32(payload, 20);
            start.ParentSequence = unchecked((ulong)Marshal.ReadInt64(payload, 24));
            start.Session = Marshal.ReadInt32(payload, 32);
            return start.Pid > 4 && start.ParentPid > 4 && start.ParentPid != start.Pid && start.Creation > 0
                && start.Session >= 0 && start.Sequence != 0 && start.ParentSequence != 0 && start.Sequence != start.ParentSequence;
        }

        internal static void Observe(Start start)
        {
            lock (sync)
            {
                start.Observed = Stopwatch.GetTimestamp();
                while (byArrival.First != null && start.Observed - byArrival.First.Value.Observed > RetentionTicks)
                    Remove(byArrival.First);
                LinkedListNode<Start> previous;
                if (starts.TryGetValue(start.Pid, out previous))
                {
                    if (previous.Value.Creation >= start.Creation) return;
                    Remove(previous);
                }
                if (starts.Count == Capacity) Remove(byArrival.First);
                starts.Add(start.Pid, byArrival.AddLast(start));
            }
        }

        private static void Remove(LinkedListNode<Start> node)
        {
            starts.Remove(node.Value.Pid);
            byArrival.Remove(node);
        }

        internal static bool TryGet(int pid, out Start start)
        {
            lock (sync)
            {
                LinkedListNode<Start> node;
                if (starts.TryGetValue(pid, out node))
                {
                    if (Stopwatch.GetTimestamp() - node.Value.Observed <= RetentionTicks)
                    {
                        start = node.Value;
                        return true;
                    }
                    Remove(node);
                }
            }
            start = default(Start);
            return false;
        }
    }
}
