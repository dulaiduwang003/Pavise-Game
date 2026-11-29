using System;
using System.Collections.Generic;

namespace PaviseApp
{
    internal sealed partial class SuppressionCore
    {
        private const uint IdlePriorityClass = 0x40, BelowNormalPriorityClass = 0x4000, NormalPriorityClass = 0x20;

        [Flags]
        private enum InheritanceFields { None = 0, Priority = 1, Io = 2, Page = 4, All = 7 }

        private struct ChildInheritance
        {
            internal long Birth;
            internal InheritanceFields Settled;
        }

        private readonly Dictionary<int, ChildInheritance> childInheritance = new Dictionary<int, ChildInheritance>();
        private readonly Queue<KeyValuePair<int, long>> childInheritanceOrder = new Queue<KeyValuePair<int, long>>();
        private const int ChildInheritancePruneThreshold = 64;

        private InheritanceFields SettledChildFields(int pid, long birth)
        {
            ChildInheritance record;
            return childInheritance.TryGetValue(pid, out record) && record.Birth == birth ? record.Settled : InheritanceFields.None;
        }

        private void RememberSettledChild(int pid, long birth, InheritanceFields settled)
        {
            ChildInheritance saved;
            if (!childInheritance.TryGetValue(pid, out saved) || saved.Birth != birth)
            {
                if (childInheritanceOrder.Count >= ChildInheritancePruneThreshold)
                    for (int i = 0; i < 2; i++)
                    {
                        KeyValuePair<int, long> oldest = childInheritanceOrder.Dequeue();
                        if (!childInheritance.TryGetValue(oldest.Key, out saved) || saved.Birth != oldest.Value) continue;
                        if (ResourceJobPlatform != null && ResourceJobPlatform.Probe(oldest.Key, oldest.Value) == 1)
                            childInheritance.Remove(oldest.Key);
                        else childInheritanceOrder.Enqueue(oldest);
                    }
                childInheritanceOrder.Enqueue(new KeyValuePair<int, long>(pid, birth));
            }
            childInheritance[pid] = new ChildInheritance { Birth = birth, Settled = settled };
        }

        // 子进程继承父进程的低优先级和资源优先级
        // 只向创建于压制期间的子进程传递已知原值
        private void AdoptInheritedOriginalsLocked(IntPtr child, int childPid, long childCreation, ref uint priority, ref int ioPriority, ref int pagePriority)
        {
            if (childCreation <= 0) return;
            int parentPid = Native.ParentProcessId(child);
            Entry parent;
            if (parentPid <= 4 || parentPid == childPid || !map.TryGetValue(parentPid, out parent) || parent.OrigPri == uint.MaxValue
                || parent.Creation <= 0 || parent.Creation >= childCreation
                || parent.PressedSince <= 0 || childCreation <= parent.PressedSince) return;
            IntPtr handle = Native.OpenProcess(0x1000, false, parentPid);
            if (handle == IntPtr.Zero) return;
            try
            {
                long creation, cpu;
                ulong io;
                if (!Native.QueryProcessSample(handle, out creation, out cpu, out io) || creation != parent.Creation) return;
                uint originalPriority = OriginalPriorityForInheritance(parent);
                InheritanceFields settled = SettledChildFields(childPid, childCreation);
                uint parentPriority = priority == IdlePriorityClass || priority == BelowNormalPriorityClass
                    ? RestorablePressedPriority(handle, parent) : 0;
                int parentIo = Native.QueryIoPriority(handle);
                int parentPage = Native.QueryPagePriority(handle);
                if ((settled & InheritanceFields.Priority) == 0 && parentPriority != 0 && priority == parentPriority && parentPriority != originalPriority)
                    priority = ChildPriorityOf(originalPriority);
                if ((settled & InheritanceFields.Io) == 0 && parent.OrigIo >= 0 && parentIo >= 0 && ioPriority == parentIo && parentIo != parent.OrigIo) ioPriority = parent.OrigIo;
                if ((settled & InheritanceFields.Page) == 0 && parent.OrigPg >= 0 && parentPage >= 0 && pagePriority == parentPage && parentPage != parent.OrigPg) pagePriority = parent.OrigPg;
            }
            finally { Native.CloseHandle(handle); }
        }

        // 只有 Idle 和低于正常会传给子进程 父进程原值是别的档位时子进程本来是正常档
        private static uint ChildPriorityOf(uint parentOriginal)
        { return parentOriginal == IdlePriorityClass || parentOriginal == BelowNormalPriorityClass ? parentOriginal : NormalPriorityClass; }

        // 产品启动时注入 按进程快照找出父进程被压以后新建的子孙 返回编号和创建时间 反作弊 系统组件和其他会话已排除
        // 空着表示不处理没登记过的子孙
        internal static Func<int, long, long, List<KeyValuePair<int, long>>> InheritanceCandidates;

        internal void RestoreProtectedChildInheritance(ProcEntry child)
        {
            int parentPid = child.ParentPid;
            if (child.Creation <= 0 || parentPid <= 4 || parentPid == child.Pid) return;
            string parentName;
            lock (sync)
            {
                Entry parent, trackedChild;
                if (!map.TryGetValue(parentPid, out parent) || !parent.Applied || parent.RestoreInFlight
                    || (parent.Reasons & SuppressReason.Background) == 0 || parent.OrigPri == uint.MaxValue
                    || parent.Creation <= 0 || child.Creation <= parent.Creation
                    || parent.PressedSince <= 0 || child.Creation <= parent.PressedSince) return;
                if (map.TryGetValue(child.Pid, out trackedChild) && trackedChild.Creation == child.Creation) return;
                if (!string.IsNullOrEmpty(child.Path) && !InheritedDescendants.CanRestore(child)) return;
                if (SettledChildFields(child.Pid, child.Creation) == InheritanceFields.All) return;

                IntPtr handle = Native.OpenProcess(0x1000, false, parentPid);
                if (handle == IntPtr.Zero) return;
                InheritedPriorities inherited;
                try
                {
                    if (Native.QueryProcessIdentityState(handle, parent.Creation) != 0) return;
                    uint expectedPriority = parent.OrdinaryValues ? IdlePriorityClass : DesiredPriority(parent.Level, parent.OrigPri, false);
                    int expectedIo = DesiredIoPriority(parent.Level);
                    int expectedPage = DesiredPagePriority(parent.Level, false);
                    inherited = new InheritedPriorities(parent, OriginalPriorityForInheritance(parent),
                        RestorablePressedPriority(handle, parent) == expectedPriority ? expectedPriority : 0,
                        Native.QueryIoPriority(handle) == expectedIo ? expectedIo : -1,
                        Native.QueryPagePriority(handle) == expectedPage ? expectedPage : -1);
                }
                finally { Native.CloseHandle(handle); }
                if (!inherited.HasChanges || !RestoreInheritedChild(child.Pid, child.Creation, inherited, child)) return;
                parentName = parent.Name;
            }
            Logger.Info(Logger.Format("后台治理 写回受保护子进程继承的压制值：进程={0} 编号={1} 父进程={2}",
                "Background control wrote back suppressed priorities inherited by a protected child: process={0} pid={1} parent={2}", child.Name, child.Pid, parentName));
        }

        private uint OriginalPriorityForInheritance(Entry entry)
        { return FocusPriorityStillOwned(entry) ? entry.FocusJob.Priority : entry.OrigPri; }

        private InheritedPriorities ReadInheritedPriorities(IntPtr handle, Entry entry)
        {
            lock (sync)
            {
                return new InheritedPriorities(entry, OriginalPriorityForInheritance(entry), RestorablePressedPriority(handle, entry),
                    Native.QueryIoPriority(handle), Native.QueryPagePriority(handle));
            }
        }

        private struct InheritedPriorities
        {
            internal readonly uint OriginalPriority, PressedPriority;
            internal readonly int OriginalIo, PressedIo, OriginalPage, PressedPage;

            internal InheritedPriorities(Entry parent, uint originalPriority, uint priority, int io, int page)
            {
                OriginalPriority = ChildPriorityOf(originalPriority);
                OriginalIo = parent.OrigIo;
                OriginalPage = parent.OrigPg;
                PressedPriority = (priority == IdlePriorityClass || priority == BelowNormalPriorityClass) && priority != originalPriority ? priority : 0;
                PressedIo = OriginalIo >= 0 && io >= 0 && io != OriginalIo ? io : -1;
                PressedPage = OriginalPage >= 0 && page >= 0 && page != OriginalPage ? page : -1;
            }

            internal bool HasChanges { get { return PressedPriority != 0 || PressedIo >= 0 || PressedPage >= 0; } }
        }

        // 只写当前值等于父进程被压值的项 子进程自己改过的项保留
        private bool RestoreInheritedChild(int pid, long birth, InheritedPriorities inherited, ProcEntry protectedChild = null)
        {
            InheritanceFields settled = SettledChildFields(pid, birth);
            if (settled == InheritanceFields.All) return false;
            IntPtr handle = Native.OpenProcess(0x1200, false, pid);
            if (handle == IntPtr.Zero) return false;
            try
            {
                if (Native.QueryProcessIdentityState(handle, birth) != 0) return false;
                if (protectedChild != null && (Native.ParentProcessId(handle) != protectedChild.ParentPid
                    || (string.IsNullOrEmpty(protectedChild.Path)
                        && !InheritedDescendants.CanRestore(protectedChild.Session, protectedChild.Name, Native.ImagePath(handle))))) return false;
                bool wrote = false;
                if (inherited.PressedPriority != 0 && (settled & InheritanceFields.Priority) == 0)
                {
                    uint current = Native.GetPriorityClass(handle);
                    if (current != 0 && current != inherited.PressedPriority) settled |= InheritanceFields.Priority;
                    else if (current == inherited.PressedPriority && Native.SetPriorityClass(handle, inherited.OriginalPriority)
                        && Native.GetPriorityClass(handle) == inherited.OriginalPriority)
                    {
                        settled |= InheritanceFields.Priority;
                        wrote = true;
                    }
                }
                if (inherited.PressedIo >= 0 && (settled & InheritanceFields.Io) == 0)
                {
                    int current = Native.QueryIoPriority(handle);
                    if (current >= 0 && current != inherited.PressedIo) settled |= InheritanceFields.Io;
                    else if (current == inherited.PressedIo && Native.TrySetIoPriority(handle, inherited.OriginalIo) && Native.QueryIoPriority(handle) == inherited.OriginalIo)
                    {
                        settled |= InheritanceFields.Io;
                        wrote = true;
                    }
                }
                if (inherited.PressedPage >= 0 && (settled & InheritanceFields.Page) == 0)
                {
                    int current = Native.QueryPagePriority(handle);
                    if (current >= 0 && current != inherited.PressedPage) settled |= InheritanceFields.Page;
                    else if (current == inherited.PressedPage && Native.TrySetPagePriority(handle, inherited.OriginalPage) && Native.QueryPagePriority(handle) == inherited.OriginalPage)
                    {
                        settled |= InheritanceFields.Page;
                        wrote = true;
                    }
                }
                if (settled != InheritanceFields.None) RememberSettledChild(pid, birth, settled);
                return wrote;
            }
            finally { Native.CloseHandle(handle); }
        }

        // 父进程写回时同时处理没有单独登记的子孙
        private void RestoreInheritedDescendants(int pid, Entry parent, InheritedPriorities inherited)
        {
            Func<int, long, long, List<KeyValuePair<int, long>>> source = InheritanceCandidates;
            if (source == null || parent.PressedSince <= 0 || parent.OrigPri == uint.MaxValue || parent.Creation <= 0) return;
            if (!inherited.HasChanges) return;
            List<KeyValuePair<int, long>> candidates;
            try { candidates = source(pid, parent.Creation, parent.PressedSince); }
            catch (Exception) { return; }
            if (candidates == null || candidates.Count == 0) return;
            int restored = 0;
            foreach (KeyValuePair<int, long> candidate in candidates)
            {
                // 本方登记过的按它自己记下的原值恢复
                lock (sync)
                {
                    Entry tracked;
                    if (map.TryGetValue(candidate.Key, out tracked) && tracked.Creation == candidate.Value) continue;
                    if (RestoreInheritedChild(candidate.Key, candidate.Value, inherited)) restored++;
                }
            }
            if (restored > 0) Logger.Info(Logger.Format("后台治理 写回继承了压制值的子进程：父进程={0} 进程数={1}", "Background control wrote back children that inherited suppressed values: parent={0} processes={1}", parent.Name, restored));
        }
    }
}
